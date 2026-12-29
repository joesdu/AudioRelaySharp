using System.Buffers;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;

namespace Relay;

// One GUI per profile. The command-line workers stay independent of this pipe
// so a long device refresh or trial cannot block CLI clients or push-to-talk.
public sealed class StudioServer : IDisposable
{
    readonly AudioService service;
    readonly ICableSetup? cable;
    readonly bool managed;
    readonly CancellationTokenSource stop = new();
    readonly Task listener;
    readonly ManualResetEventSlim firstWindow = new();
    public bool WaitForFirstWindow(TimeSpan timeout, CancellationToken token) => firstWindow.Wait(timeout, token);
    int attached;
    public bool Attached => Volatile.Read(ref attached) != 0;

    public StudioServer(AudioService service, bool managed = false, ICableSetup? cable = null)
    {
        this.service = service;
        this.managed = managed;
        this.cable = cable;
        var server = new NamedPipeServerStream(StudioWire.Endpoint(service.Engine.Profile.DirectoryPath),
            PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        listener = Listen(server, stop.Token);
    }

    async Task Listen(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            while (!token.IsCancellationRequested)
            {
                bool connected = false;
                var view = new Connection(this);
                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    connected = true;
                    await view.Run(pipe, token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException
                    or JsonException or UnauthorizedAccessException or ObjectDisposedException) { }
                finally
                {
                    if (connected)
                    {
                        try { pipe.Disconnect(); }
                        catch (IOException) { }
                    }
                    Volatile.Write(ref attached, 0);
                }
                if (view.StopRequested || managed && view.Accepted && service.Engine.Profile.Read.StopServiceOnClose)
                {
                    if (!token.IsCancellationRequested) service.Shutdown?.Invoke();
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { listener.GetAwaiter().GetResult(); }
        finally { firstWindow.Dispose(); stop.Dispose(); }
    }

    sealed class Connection(StudioServer owner)
    {
        readonly RelayEngine engine = owner.service.Engine;
        readonly Channel<StudioCommand> work = Channel.CreateBounded<StudioCommand>(new BoundedChannelOptions(128)
        {
            SingleReader = true, SingleWriter = true
        });
        readonly Channel<StudioReply> output = Channel.CreateBounded<StudioReply>(new BoundedChannelOptions(128)
        {
            SingleReader = true
        });
        Config? sent;
        StudioFrame? idle;
        VoiceTrial? trial;
        long trialId;
        public bool StopRequested { get; private set; }
        public bool Accepted { get; private set; }

        public async Task Run(Stream pipe, CancellationToken token)
        {
            using var life = CancellationTokenSource.CreateLinkedTokenSource(token);
            var input = life.Token;
            life.CancelAfter(TimeSpan.FromSeconds(5));
            byte[] header = new byte[4];
            var hello = await StudioWire.Read(pipe, StudioJson.Default.StudioCommand, header, input).ConfigureAwait(false);
            if (hello.Op != StudioOp.Hello) return;
            life.CancelAfter(Timeout.Infinite);
            using var writer = new Utf8JsonWriter(Stream.Null);
            var bytes = new ArrayBufferWriter<byte>(4096);
            await StudioWire.Write(pipe, new StudioReply(hello.Id, Frame: Snapshot()), StudioJson.Default.StudioReply,
                bytes, writer, input).ConfigureAwait(false);
            Accepted = true;
            Volatile.Write(ref owner.attached, 1);
            owner.firstWindow.Set();
            var sending = Send();
            var controls = Execute(input);
            bool holding = false;
            try
            {
                while (!input.IsCancellationRequested)
                {
                    var msg = await StudioWire.Read(pipe, StudioJson.Default.StudioCommand, header, input).ConfigureAwait(false);
                    if (holding) life.CancelAfter(TimeSpan.FromSeconds(4));
                    // These commands must never queue behind a driver install,
                    // a slow disk write, a permissions prompt or a model load.
                    switch (msg.Op)
                    {
                        case StudioOp.Press:
                            if (!holding)
                            {
                                holding = true;
                                life.CancelAfter(TimeSpan.FromSeconds(4));
                                engine.Voice.Hold(this, true);
                            }
                            break;
                        case StudioOp.Release:
                            engine.Voice.Hold(this, false);
                            holding = false;
                            life.CancelAfter(Timeout.Infinite);
                            break;
                        case StudioOp.Mute:
                            engine.Voice.Mute(msg.Flag ? msg.Value != 0 : null);
                            break;
                        case StudioOp.EndTrial:
                            if (Volatile.Read(ref trialId) == msg.Trial) Volatile.Read(ref trial)?.Dispose();
                            if (!work.Writer.TryWrite(msg)) throw new IOException("Too many controls.");
                            continue;
                        case StudioOp.Poll:
                            if (!output.Writer.TryWrite(new(msg.Id, Frame: Snapshot(msg.Flag)))) throw new IOException("Stalled window.");
                            continue;
                        default:
                            if (!work.Writer.TryWrite(msg)) throw new IOException("Too many controls.");
                            continue;
                    }
                    if (!output.Writer.TryWrite(new(msg.Id))) throw new IOException("Stalled window.");
                }
            }
            finally
            {
                // Covers crashes, timeouts and normal shutdown. A second
                // controller cannot release a press owned by somebody else.
                engine.Voice.Hold(this, false);
                life.Cancel();
                Volatile.Read(ref trial)?.Dispose();
                work.Writer.TryComplete();
                output.Writer.TryComplete();
                try { await Task.WhenAll(controls, sending).ConfigureAwait(false); }
                finally { trial?.Dispose(); }
            }

            async Task Send()
            {
                try
                {
                    await foreach (var result in output.Reader.ReadAllAsync(input).ConfigureAwait(false))
                        await StudioWire.Write(pipe, result, StudioJson.Default.StudioReply, bytes, writer, input)
                            .ConfigureAwait(false);
                }
                finally { life.Cancel(); }
            }
        }

        StudioFrame? Snapshot(bool allowUnchanged = false)
        {
            var config = engine.Profile.Read;
            var settings = sent == config ? null : config with { Trusted = [] };
            sent = config;
            var links = engine.Links;
            var requests = engine.Requests;
            var nearby = engine.Radar?.Devices ?? [];
            if (idle != null && nearby.AsSpan().SequenceEqual(idle.Nearby)) nearby = idle.Nearby;
            var frame = new StudioFrame(Environment.ProcessId, owner.managed, engine.Profile.Id, settings, config.Trusted.Length,
                engine.Hosting, engine.Paused, engine.Voice.Muted, engine.Voice.MicrophoneInUse, engine.Voice.Options,
                engine.Voice.Warning, engine.Status, links.Length == 0 ? [] : Array.ConvertAll(links, PeerFrame.Capture),
                requests.Length == 0 ? [] : Array.ConvertAll(requests,
                    static r => new TicketFrame(r.Ticket, r.Code, r.Name, r.Address, r.Description)),
                nearby, owner.cable?.Bundled == true);
            // Keep the heartbeat and request ID, but skip the repeated JSON
            // payload. Older windows never opt in. Never cache live meters or
            // approval requests, including the transition back to idle.
            if (allowUnchanged && frame == idle) return null;
            idle = frame.Peers.Length != 0 || frame.Tickets.Length != 0 ? null :
                settings == null ? frame : frame with { Settings = null };
            return frame;
        }

        async Task Execute(CancellationToken stop)
        {
            await foreach (var msg in work.Reader.ReadAllAsync(stop).ConfigureAwait(false))
            {
                stop.ThrowIfCancellationRequested();
                StudioReply result;
                try { result = await Handle(msg, stop).ConfigureAwait(false); }
                catch (Exception e) { result = new(msg.Id, e.Message); }
                await output.Writer.WriteAsync(result, stop).ConfigureAwait(false);
            }
        }

        async Task<StudioReply> Handle(StudioCommand msg, CancellationToken stop)
        {
            Link Peer() => engine.Links.FirstOrDefault(l => l.Session == msg.Session)
                ?? throw new InvalidOperationException("连接已结束");
            string Text() => msg.Text ?? throw new InvalidDataException();
            switch (msg.Op)
            {
                case StudioOp.Preferences when msg.Edit != null:
                    owner.service.Shortcuts.Apply(msg.Edit);
                    break;
                case StudioOp.Voice when msg.Voice is { } options:
                    engine.Voice.Update(_ => options, stop);
                    break;
                case StudioOp.PushToTalk: owner.service.Shortcuts.SetPushToTalk(msg.Flag); break;
                case StudioOp.Devices:
                    var devices = engine.Backend.Devices();
                    if (owner.cable != null) CableRoute.ApplyPending(engine.Profile, devices);
                    return new(msg.Id, Devices: devices.ToArray());
                case StudioOp.Scan: engine.Radar?.Refresh(); break;
                case StudioOp.Host or StudioOp.Web:
                    var answer = await owner.service.ExecuteAsync(
                        [msg.Op == StudioOp.Host ? "host" : "web", msg.Flag ? "on" : "off"], stop).ConfigureAwait(false);
                    if (!answer.Ok) return new(msg.Id, answer.Text);
                    break;
                case StudioOp.Pause: engine.SetPaused(msg.Flag); break;
                case StudioOp.Connect when msg.Target is { } target:
                    if (owner.service.Prepare != null)
                        await owner.service.Prepare((msg.Route ?? engine.Profile.Read.Preferred(target.Id, false)).Source)
                            .ConfigureAwait(false);
                    engine.Connect(target, msg.Route);
                    break;
                case StudioOp.Disconnect: Peer().Disconnect(); break;
                case StudioOp.Answer:
                    var ticket = engine.Requests.FirstOrDefault(r => r.Ticket == msg.Session && r.Code == msg.Text)
                        ?? throw new InvalidOperationException("连接已结束");
                    ticket.Answer(msg.Flag);
                    break;
                case StudioOp.Buffer when msg.Value is >= 0 and <= PlaybackBuffer.Maximum:
                    engine.SetBuffer(new(msg.Value, msg.Flag)); break;
                case StudioOp.Route: engine.SetRoute(Text(), msg.Route); break;
                case StudioOp.ClearRoutes: engine.ClearRoutes(); break;
                case StudioOp.Forget: engine.ForgetAll(); break;
                case StudioOp.Scene when msg.Plan is { Ready: true } plan:
                    engine.ApplyScene(plan, msg.Session == 0 ? null : Peer()); break;
                case StudioOp.AskRouting: engine.RequestRouting(Peer()); break;
                case StudioOp.DismissRouting: Peer().RoutingRequested = false; break;
                case StudioOp.Mix: Peer().Stats.Adjust(msg.Mix, msg.Value); break;
                case StudioOp.ClearStatus: engine.Status = ""; break;
                case StudioOp.InstallCable when owner.cable != null:
                    var result = await owner.cable.InstallAsync(step => output.Writer.TryWrite(new(msg.Id, Progress: step)))
                        .ConfigureAwait(false);
                    return new(msg.Id, Cable: result);
                case StudioOp.Record when msg.Trial > 0:
                    trial?.Dispose();
                    Volatile.Write(ref trial, new VoiceTrial(engine));
                    Volatile.Write(ref trialId, msg.Trial);
                    using (stop.Register(trial.Dispose))
                    {
                        if (msg.Session == 0 && owner.service.Prepare != null)
                            await owner.service.Prepare(Text()).ConfigureAwait(false);
                        await trial.RecordAsync(Text(), msg.Session == 0 ? null : Peer().Stats).ConfigureAwait(false);
                    }
                    break;
                case StudioOp.Play when trial != null && msg.Trial == trialId:
                    await trial.PlayAsync(msg.Flag, Text()).ConfigureAwait(false);
                    break;
                case StudioOp.EndTrial:
                    if (msg.Trial == trialId) { trial?.Dispose(); trial = null; }
                    break;
                case StudioOp.Stop: StopRequested = true; break;
                case StudioOp.Detach: StopRequested = engine.Profile.Read.StopServiceOnClose; break;
                default: throw new InvalidDataException("Unknown studio operation.");
            }
            return new(msg.Id);
        }
    }
}
