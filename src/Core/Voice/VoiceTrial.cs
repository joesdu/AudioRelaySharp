namespace Relay;

// One short, explicitly requested A/B sample kept in memory only. The source
// and destination are opened separately. Never monitor to the mic cable.
public sealed class VoiceTrial(RelayEngine engine) : IStudioTrial
{
    const int Size = Audio.Rate * Audio.Channels * 4;
    readonly CancellationTokenSource stop = new();
    readonly Lock gate = new();
    short[]? clip;
    bool disposed, busy;
    public bool Available { get { lock (gate) return clip != null; } }

    void Begin()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (busy) throw new InvalidOperationException("试音正在进行中");
            busy = true;
        }
    }

    void End()
    {
        lock (gate)
        {
            busy = false;
            if (disposed) Clear();
        }
    }

    void Clear()
    {
        if (clip != null) Array.Clear(clip);
        clip = null;
    }

    public async Task RecordAsync(string source, Meter? remote = null)
    {
        Begin();
        var recording = new Recording(Size);
        try
        {
            if (engine.Voice.Muted || engine.Paused) throw new InvalidOperationException("请先解除静音");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var device = remote == null
                ? engine.Devices.Open(true, VoiceControl.IsMic(source) ? source : throw new InvalidOperationException("请选择麦克风"),
                    "Mic test", new AudioRing(recording.Append), recording.Fail)
                : null;
            if (remote != null && (!remote.MicSink || Interlocked.CompareExchange(ref remote.Recording, recording, null) != null))
                throw new InvalidOperationException("虚拟麦克风不可用");
            try
            {
                while (!recording.Done)
                {
                    if (recording.Error != null) throw new IOException(recording.Error);
                    if (engine.Voice.Muted || engine.Paused || remote?.Mute == true) throw new InvalidOperationException("试音已停止");
                    await Task.Delay(20, timeout.Token).ConfigureAwait(false);
                }
                lock (gate)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    Clear();
                    clip = recording.Data.ToArray();
                }
            }
            finally
            {
                if (remote != null) Interlocked.CompareExchange(ref remote.Recording, null, recording);
            }
        }
        finally { recording.Erase(); End(); }
    }

    public async Task PlayAsync(bool processed, string sink = "default")
    {
        Begin();
        short[]? samples = null;
        try
        {
            if (sink == "default" && engine.Backend.Devices().FirstOrDefault(d => !d.Capture && d.Primary) is { } primary)
                sink = primary.Id;
            if (engine.Backend.IsMicrophoneSink(sink) || sink == "off") throw new InvalidOperationException("请选择耳机或扬声器");
            samples = clip?.ToArray() ?? throw new InvalidOperationException("请先录制试音");
            if (processed) engine.Voice.TestProcessor().Process(samples);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var ring = new AudioRing();
            string? error = null;
            // Do not relay the local comparison through an open loopback
            // route. Keep the return path gated through the final callback.
            using var privacy = engine.Voice.Preview();
            using var output = engine.Devices.Open(false, sink, "Mic test", ring, message => Volatile.Write(ref error, message));
            int offset = 0;
            while (offset < samples.Length || ring.Count > 0)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (Volatile.Read(ref error) is { } text) throw new IOException(text);
                int count = Math.Min(samples.Length - offset, Audio.Samples * 4);
                if (count > 0 && ring.Count < Math.Max(Audio.Samples * 3, ring.Quantum) && ring.Write(samples.AsSpan(offset, count)))
                    offset += count;
                else await Task.Delay(3, timeout.Token).ConfigureAwait(false);
            }
            await Task.Delay(160, timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            if (samples != null) Array.Clear(samples);
            End();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            stop.Cancel();
            if (!busy) Clear();
        }
    }
}

internal sealed class Recording(int count)
{
    public short[] Data { get; } = new short[count];
    int written, stopped, writers;
    public volatile string? Error;
    public void Fail(string error) => Error = error;
    public bool Done => Volatile.Read(ref written) >= Data.Length;

    public bool Append(ReadOnlySpan<short> data)
    {
        Interlocked.Increment(ref writers);
        if (Volatile.Read(ref stopped) == 0)
        {
            int n = Math.Min(data.Length, Data.Length - written);
            data[..n].CopyTo(Data.AsSpan(written));
            Volatile.Write(ref written, written + n);
        }
        Interlocked.Decrement(ref writers);
        return true;
    }

    public void Erase()
    {
        Volatile.Write(ref stopped, 1);
        SpinWait.SpinUntil(() => Volatile.Read(ref writers) == 0);
        Array.Clear(Data);
    }
}
