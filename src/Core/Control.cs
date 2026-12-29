using System.Buffers;
using System.Buffers.Binary;
using System.Threading.Channels;

namespace Relay;

// Only one writer touches SslStream. The heartbeat runs independently of audio, including
// when the sound card is idle. A congested TCP connection must not build a long backlog.
internal sealed class Control(Link link, Stream tls, UdpMedia? udp)
{
    const int Header = 10;
    const short Ping = 0, Pong = -1, Goodbye = -2, Pause = -3, Gain = -4, Feedback = -5, RoutingHelp = -6;
    readonly Meter meter = link.Stats;
    long sent, pongValue;
    int pending;
    const int Heartbeat = 1, Reply = 2;
    readonly record struct Frame(byte[]? Data, int Count, long Deadline)
    {
        public void Release(Meter? dropped = null)
        {
            if (Data == null) return;
            if (dropped != null) Interlocked.Increment(ref dropped.Stale);
            ArrayPool<byte>.Shared.Return(Data, clearArray: true);
        }
    }

    readonly Channel<Frame> writes = Channel.CreateBounded<Frame>(
        new BoundedChannelOptions(8) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
        item => item.Release(link.Stats));

    static void HeaderBytes(Span<byte> destination, short type, long value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(destination, type);
        BinaryPrimitives.WriteInt64LittleEndian(destination[2..], value);
    }

    public void Send(ReadOnlySpan<byte> packet)
    {
        int count = Header + packet.Length;
        var data = ArrayPool<byte>.Shared.Rent(count);
        HeaderBytes(data, (short)packet.Length, sent++);
        packet.CopyTo(data.AsSpan(Header));
        var frame = new Frame(data, count, Environment.TickCount64 + 45);
        if (!writes.Writer.TryWrite(frame)) frame.Release();
    }

    // Queue only a wake-up. A full TCP audio queue can evict this marker
    // without losing the control state. The sole writer sends the latest
    // values in one TLS write before considering the next media frame.
    void Signal(int flag)
    {
        if (Interlocked.Or(ref pending, flag) == 0) writes.Writer.TryWrite(default);
    }

    int Commands(Span<byte> buffer)
    {
        int flags = Interlocked.Exchange(ref pending, 0);
        int length = 0;
        if ((flags & Reply) != 0)
        {
            HeaderBytes(buffer, Pong, Volatile.Read(ref pongValue));
            length += Header;
        }
        if ((flags & Heartbeat) != 0)
        {
            HeaderBytes(buffer[length..], Ping, Environment.TickCount64);
            length += Header;
            if (link.Route?.Send == true)
            {
                HeaderBytes(buffer[length..], Gain, meter.PeerGain);
                length += Header;
            }
            if (udp?.Reports == true)
            {
                HeaderBytes(buffer[length..], Feedback, udp.Feedback());
                length += Header;
            }
        }
        if (link.AskForRouting && link.CanAskForRouting)
        {
            link.AskForRouting = false;
            HeaderBytes(buffer[length..], RoutingHelp, 0);
            length += Header;
        }
        return length;
    }

    public async Task Run()
    {
        using var lifetime = new CancellationTokenSource();
        using var cancel = link.Token.Register(() => writes.Writer.TryComplete());
        var read = ReadLoop(lifetime.Token);
        var write = WriteLoop(lifetime.Token);
        var pulse = Pulse(lifetime.Token);
        try
        {
            var completed = await Task.WhenAny(write, read, pulse);
            await completed;
        }
        finally
        {
            writes.Writer.TryComplete();
            lifetime.Cancel();
            try { await Task.WhenAll(read, write, pulse); }
            catch (Exception) when (lifetime.IsCancellationRequested) { }
            while (writes.Reader.TryRead(out var leftover)) leftover.Release();
        }
    }

    async Task Pulse(CancellationToken token)
    {
        int round = 0;
        while (!token.IsCancellationRequested)
        {
            Signal(Heartbeat);
            // Control may still be healthy when a Wi-Fi roam loses the UDP mapping.
            // Re-dial to re-negotiate a path, even when the source is currently silent.
            if (!link.Incoming && udp != null && ++round % 2 == 0)
            {
                if (udp.Expired(Environment.TickCount64)) throw new IOException("UDP 传输已中断");
                udp.Probe();
            }
            await Task.Delay(700, token);
        }
    }

    async Task WriteLoop(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var commands = new byte[5 * Header];
        // Run completes the channel before cancelling its lifetime.
        // Completion also wakes an empty reader during link shutdown.
        while (await writes.Reader.WaitToReadAsync())
        {
            while (writes.Reader.TryRead(out var item))
            {
                try
                {
                    if (link.Token.IsCancellationRequested) continue;
                    if (Volatile.Read(ref pending) != 0 || link.AskForRouting)
                    {
                        int length = Commands(commands);
                        timeout.CancelAfter(3500);
                        await tls.WriteAsync(commands.AsMemory(0, length), timeout.Token);
                    }
                    if (item.Data == null || link.Token.IsCancellationRequested) continue;
                    // Conceal gaps instead of playing a burst of stale audio.
                    if (Environment.TickCount64 > item.Deadline)
                    {
                        Interlocked.Increment(ref meter.Stale);
                        continue;
                    }
                    timeout.CancelAfter(3500);
                    await tls.WriteAsync(item.Data.AsMemory(0, item.Count), timeout.Token);
                }
                finally { item.Release(); }
            }
        }
        if (!link.Token.IsCancellationRequested) return;
        var close = new byte[Header];
        BinaryPrimitives.WriteInt16LittleEndian(close, link.RetryAllowed ? Pause : Goodbye);
        timeout.CancelAfter(400);
        await tls.WriteAsync(close, timeout.Token);
    }

    async Task ReadLoop(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var head = new byte[Header];
        var data = new byte[Audio.Bytes];
        long epoch = Environment.TickCount64;
        int count = 0;
        bool asked = false;
        while (true)
        {
            timeout.CancelAfter(5500);
            await tls.ReadExactlyAsync(head, timeout.Token);
            long now = Environment.TickCount64;
            if (now - epoch >= 1000) { count = 0; epoch = now; }
            if (++count > 600) throw new InvalidDataException("控制帧过于频繁");
            short n = BinaryPrimitives.ReadInt16LittleEndian(head);
            long value = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(2));
            switch (n)
            {
                case Ping:
                    Volatile.Write(ref pongValue, value);
                    Signal(Reply);
                    break;
                case Pong: meter.Rtt = (int)Math.Clamp(now - value, 0, 60000); break;
                case Gain: meter.RemoteGain = (int)Math.Clamp(value, 0, 100); break;
                case Feedback when udp != null && meter.RepairNegotiated:
                    udp.Observe(value);
                    break;
                case RoutingHelp when link.Incoming && link.Route is { Send: true, Receive: true }:
                    // A peer may ask for help once per connection. It cannot
                    // choose a device, change permissions or restart a route.
                    if (!asked) link.RoutingRequested = asked = true;
                    break;
                case Goodbye: link.Disconnect(); return;
                case Pause: return;
                default:
                    if (udp != null || n < 1 || n > Audio.Bytes || link.Route?.Receive != true || value < 0)
                        throw new InvalidDataException("无效的音频帧");
                    await tls.ReadExactlyAsync(data.AsMemory(0, n), timeout.Token);
                    meter.Queue.Push(value, data.AsSpan(0, n));
                    meter.LastAudio = now;
                    meter.Received++;
                    break;
            }
        }
    }
}
