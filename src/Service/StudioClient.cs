using System.Diagnostics;

namespace Relay;

// Desktop-side mirror. Only Tick mutates live link objects and meter readings
// after the initial handshake. Draw callbacks keep stable references between
// samples, and do not deserialize, open devices or call the service.
public sealed class StudioClient(string home, Action start) : IStudioSession, IStudioPreferences, IStudioVoice,
    IDesktopService, ICableSetup, IDisposable
{
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock pressLock = new();
    readonly CancellationTokenSource closing = new();
    volatile StudioPipe? pipe;
    volatile Config config = new();
    Config confirmed = new();
    StudioFrame? latest;
    Task<StudioReply>? poll;
    object? press;
    int edits, editVersion, pollVersion, refresh;
    long lastPoll, trialSerial;
    volatile string? problem;
    bool disposed;

    public IStudioPreferences Profile => this;
    public IStudioVoice Voice => this;
    public string Id => latest?.Fingerprint ?? "";
    public Config Read => config;
    public int Grants => latest?.Grants ?? 0;
    public bool Hosting => latest?.Hosting == true;
    public bool Paused => latest?.Paused == true;
    public Link[] Links { get; private set; } = [];
    public Request[] Requests { get; private set; } = [];
    public Nearby[] Nearby => latest?.Nearby ?? [];
    public string Status
    {
        get => problem ?? latest?.Status ?? "";
        set
        {
            problem = value.Length == 0 ? null : value;
            if (problem == null && Running) Post(new(StudioOp.ClearStatus));
        }
    }
    public bool MicrophoneInUse => latest?.InUse == true;
    public bool Muted => latest?.MicMuted ?? true;
    public string? Warning => latest?.Warning;
    public VoiceOptions Options => latest?.Voice ?? config.Voice;
    public VoiceModels Models { get; } = new(home);
    public bool Bundled => latest?.Bundled == true;
    public int ProcessId => latest?.Pid ?? 0;
    public bool Managed => latest?.Managed == true;
    public bool Running => pipe is { Connected: true } && latest != null;
    public void Report(string text) => problem = text;

    public async Task ChangeAsync(ServiceAction action)
    {
        var stop = closing.Token;
        await lifecycle.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (action != ServiceAction.Start && Running) await CloseAsync(true).ConfigureAwait(false);
            if (action != ServiceAction.Stop && !Running) await OpenAsync(stop).ConfigureAwait(false);
        }
        catch (Exception e) { problem = e.Message; throw; }
        finally { lifecycle.Release(); }
    }

    async Task OpenAsync(CancellationToken stop)
    {
        Reset();
        StudioPipe connection;
        try { connection = await StudioPipe.Open(home, 120, stop).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            // 0.6.0 owns the profile but has no window endpoint. Do not
            // spawn a duplicate or interrupt an existing stream on upgrade.
            var existing = await FindOwner(stop).ConfigureAwait(false);
            if (existing is { ServiceVersion: null or "" })
                throw new InvalidOperationException("旧版音频服务仍在运行。请先退出旧版，或在终端运行 audiorelaysharp-cli shutdown，再启动服务。");
            stop.ThrowIfCancellationRequested();
            if (existing == null) start();
            connection = await StudioPipe.Open(home, 10000, stop).ConfigureAwait(false);
        }
        try
        {
            var answer = await connection.Send(new(StudioOp.Hello)).WaitAsync(TimeSpan.FromSeconds(5), stop).ConfigureAwait(false);
            if (answer.Frame is not { Settings: not null } frame) throw new InvalidDataException("Invalid studio handshake.");
            problem = null;
            Apply(frame, true);
            pipe = connection;
        }
        catch { connection.Dispose(); throw; }
    }

    async Task<ServiceStatus?> FindOwner(CancellationToken stop)
    {
        if (!File.Exists(Path.Combine(home, "instance.lock"))) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(800);
        try { return (await LocalControl.SendAsync(home, ["status"], timeout.Token, 80).ConfigureAwait(false)).State; }
        catch (IOException) { return null; }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return null; }
    }

    async Task CloseAsync(bool shutdown)
    {
        if (pipe is not { } connection) return;
        bool wait = shutdown || Read.StopServiceOnClose;
        int pid = ProcessId;
        try
        {
            lock (pressLock) press = null;
            if (connection.Connected)
                await connection.Send(new(shutdown ? StudioOp.Stop : StudioOp.Detach))
                    .WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        }
        finally { Reset(); }
        if (wait && pid != Environment.ProcessId && pid > 0)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (ArgumentException) { /* Exited before the acknowledgement arrived. */ }
        }
    }

    void Reset()
    {
        var old = pipe;
        pipe = null;
        old?.Dispose();
        lock (pressLock) press = null;
        latest = null;
        poll = null;
        lastPoll = 0;
        foreach (var link in Links) link.Connected = false;
        Links = [];
        Requests = [];
    }

    public bool Tick(bool visible)
    {
        if (pipe is not { } connection || lifecycle.CurrentCount == 0) return false;
        if (!connection.Connected)
        {
            Reset();
            problem = "音频服务连接已断开";
            return true;
        }
        if (poll is { IsCompleted: true } task)
        {
            poll = null;
            if (task.IsCompletedSuccessfully && task.Result.Frame is { } frame)
                Apply(frame, Volatile.Read(ref edits) == 0 && pollVersion == Volatile.Read(ref editVersion));
            else if (task.Exception != null) Report(task.Exception.GetBaseException().Message);
        }
        if (poll != null) return false;
        long now = Environment.TickCount64;
        bool force = Interlocked.Exchange(ref refresh, 0) != 0;
        // A reply can move us straight from idle to pairing. Use the new
        // state immediately so a resolved prompt stops blocking shortcuts.
        int interval = !visible ? 900 : Links.Length == 0 && Requests.Length == 0 ? 400 : 90;
        if (!force && lastPoll != 0 && now - lastPoll < interval) return false;
        lastPoll = now;
        pollVersion = Volatile.Read(ref editVersion);
        // A pending local edit needs a full response, even when the service
        // rejected it and the authoritative settings never changed.
        poll = connection.Send(new(StudioOp.Poll, Flag: !force && ReferenceEquals(config, confirmed)));
        return false;
    }

    void Apply(StudioFrame frame, bool accept)
    {
        latest = frame;
        if (frame.Settings != null) confirmed = frame.Settings;
        if (accept) config = confirmed;

        var previous = Links;
        var peers = frame.Peers;
        bool same = previous.Length == peers.Length;
        for (int i = 0; same && i < peers.Length; i++) same = previous[i].Session == peers[i].Session;
        if (!same)
        {
            foreach (var link in previous) link.Connected = false;
            Links = peers.Length == 0 ? [] : new Link[peers.Length];
        }
        for (int i = 0; i < peers.Length; i++)
        {
            var peer = peers[i];
            var old = same ? previous[i] : Array.Find(previous, l => l.Session == peer.Session);
            Links[i] = peer.Apply(old);
        }

        var tickets = frame.Tickets;
        if (tickets.Length == 0) Requests = [];
        else if (Requests.Length != tickets.Length || !SameTickets())
            Requests = Array.ConvertAll(tickets, static t => new Request(t.Name, t.Code, t.Description, t.Address) { Ticket = t.Ticket });

        bool SameTickets()
        {
            for (int i = 0; i < tickets.Length; i++)
                if (Requests[i].Ticket != tickets[i].Ticket) return false;
            return true;
        }
    }

    StudioPipe Connection => pipe ?? throw new IOException("音频服务连接已断开");
    async Task<StudioReply> Send(StudioCommand command, Action<CableStep>? progress = null)
    {
        var answer = await Connection.Send(command, progress).ConfigureAwait(false);
        Volatile.Write(ref refresh, 1);
        return answer;
    }

    void Post(StudioCommand command) => _ = Observe(command);

    async Task Observe(StudioCommand command)
    {
        try { await Send(command).ConfigureAwait(false); }
        catch (Exception e) { Report(e.Message); }
        finally
        {
            if (command.Op == StudioOp.Preferences)
            {
                Interlocked.Increment(ref editVersion);
                Interlocked.Decrement(ref edits);
            }
        }
    }

    public void Update(Func<Config, Config> edit)
    {
        if (!Running) throw new IOException("音频服务连接已断开");
        var before = config;
        var next = edit(before);
        if (before == next) return;
        Interlocked.Increment(ref edits);
        Interlocked.Increment(ref editVersion);
        config = next;
        Post(new(StudioOp.Preferences, Edit: PreferenceEdit.Between(before, next)));
    }

    void IStudioVoice.Update(Func<VoiceOptions, VoiceOptions> edit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Model validation and the voice editor run on a worker.
        Send(new(StudioOp.Voice, Voice: edit(Options))).GetAwaiter().GetResult();
    }

    public void Hold(object owner, bool down)
    {
        lock (pressLock)
        {
            if (down)
            {
                if (press != null || !Running || !MicrophoneInUse || !Read.PushToTalk) return;
                press = owner;
            }
            else
            {
                if (press != owner) return;
                press = null;
            }
            Post(new(down ? StudioOp.Press : StudioOp.Release));
        }
    }

    public bool Mute(bool? value = null)
    {
        if (!Running || Read.PushToTalk && (value == false || value == null && Muted)) return false;
        Post(new(StudioOp.Mute, Flag: value.HasValue, Value: value == true ? 1 : 0));
        return true;
    }

    public void SetPushToTalk(bool enabled) => Post(new(StudioOp.PushToTalk, Flag: enabled));
    public void Scan() => Post(new(StudioOp.Scan));
    public IReadOnlyList<Device> Devices() =>
        Send(new(StudioOp.Devices)).GetAwaiter().GetResult().Devices ?? [];
    public async Task ShareAsync(bool enable)
    {
        var connection = Connection;
        await Send(new(StudioOp.Host, Flag: enable));
        if (pipe == connection && latest != null)
        {
            latest = latest with { Hosting = enable };
            Volatile.Write(ref refresh, 1);
        }
    }
    public Task WebAsync(bool enable) => Send(new(StudioOp.Web, Flag: enable));
    public void Connect(Target target, Route? desired) => Post(new(StudioOp.Connect, Target: target, Route: desired));
    public void Disconnect(Link link) => Post(new(StudioOp.Disconnect, link.Session));
    public void Answer(Request request, bool accept) => Post(new(StudioOp.Answer, request.Ticket, accept, Text: request.Code));
    public void SetPaused(bool pause) => Post(new(StudioOp.Pause, Flag: pause));
    public void SetBuffer(PlaybackBuffer buffer) => Post(new(StudioOp.Buffer, Flag: buffer.Custom, Value: buffer.Ms));
    public void SetRoute(string identity, Route? route) => Post(new(StudioOp.Route, Text: identity, Route: route));
    public void ClearRoutes() => Post(new(StudioOp.ClearRoutes));
    public void ForgetAll() => Post(new(StudioOp.Forget));
    public Task ApplySceneAsync(RoutingPlan plan, Link? link) => Send(new(StudioOp.Scene, link?.Session ?? 0, Plan: plan));
    public void RequestRouting(Link link) => Post(new(StudioOp.AskRouting, link.Session));
    public void DismissRouting(Link link) => Post(new(StudioOp.DismissRouting, link.Session));
    public void Mix(Link link, MixControl control, int value)
    {
        link.Stats.Adjust(control, value);
        Post(new(StudioOp.Mix, link.Session, Value: value, Mix: control));
    }

    public async Task<CableResult> InstallAsync(Action<CableStep> progress) =>
        (await Send(new(StudioOp.InstallCable), progress).ConfigureAwait(false)).Cable ?? new(CableStatus.Failed);

    public IStudioTrial CreateTrial() => new RemoteTrial(this, Connection, Interlocked.Increment(ref trialSerial));

    sealed class RemoteTrial(StudioClient owner, StudioPipe channel, long number) : IStudioTrial
    {
        int disposed;
        public bool Available { get; private set; }
        public async Task RecordAsync(string source, Meter? remote = null)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            long peer = remote == null ? 0 : owner.Links.FirstOrDefault(l => l.Stats == remote)?.Session
                ?? throw new InvalidOperationException("连接已结束");
            await channel.Send(new(StudioOp.Record, peer, Text: source, Trial: number)).ConfigureAwait(false);
            Available = true;
        }
        public Task PlayAsync(bool processed, string sink = "default")
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            return channel.Send(new(StudioOp.Play, Flag: processed, Text: sink, Trial: number));
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0 && owner.pipe == channel)
                owner.Post(new(StudioOp.EndTrial, Trial: number));
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        closing.Cancel();
        lifecycle.Wait();
        try { CloseAsync(false).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException) { }
        finally { lifecycle.Dispose(); closing.Dispose(); }
    }
}
