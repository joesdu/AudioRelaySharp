using System.IO.Pipes;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class ServiceTests
{
    sealed class Backend : IAudioBackend
    {
        public IReadOnlyList<Device> Devices() =>
        [
            new("mic", "Microphone", true), new("monitor", "Computer", true),
            new("default", "Speaker", false), new("virtual", "Virtual microphone", false),
            new("out:a", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false),
            new("out:b", "Built-in", false), new("loop:b", "Built-in", true),
            new("out:c", "BlackHole 2ch", false)
        ];
        public IDisposable Open(bool capture, string id, string peer, AudioRing ring, Action<string> fail) =>
            throw new InvalidOperationException("A settings command should never open audio.");
    }

    string root = null!;
    RelayEngine engine = null!;
    AudioService service = null!;

    [TestInitialize]
    public void Setup()
    {
        root = Directory.CreateTempSubdirectory().FullName;
        engine = new RelayEngine(new Profile(root), new Backend(), loopbackOnly: true);
        service = new AudioService(engine, _ => Task.CompletedTask);
    }

    [TestCleanup]
    public void Cleanup()
    {
        engine.Dispose();
        Directory.Delete(root, true);
    }

    [TestMethod]
    public async Task ScenePreviewNeverPersistsOrStartsTheService()
    {
        var c = engine.Profile.Read;
        var result = await service.ExecuteAsync(["scene", "host", "headset", "preview"]);
        Assert.IsTrue(result.Ok);
        Assert.AreSame(c, engine.Profile.Read);
        Assert.IsNotNull(result.Plan);
        var scene = result.Plan;
        Assert.IsTrue(scene.Hosting && scene.Ready);
        Assert.IsFalse(engine.Hosting);
        Assert.IsTrue((await service.ExecuteAsync(["scene", "host", "headset"])).Ok);
        Assert.AreEqual(scene.Source, engine.Profile.Read.HostSource);
        Assert.AreEqual(scene.Sink, engine.Profile.Read.HostSink);
        Assert.IsFalse(engine.Hosting);
        Assert.IsTrue((await service.ExecuteAsync(["scene", "client", "mic"])).Ok);
        Assert.AreEqual("mic", engine.Profile.Read.ClientSource);
        Assert.AreEqual("off", engine.Profile.Read.ClientSink);
    }

    [TestMethod]
    public async Task TerminalAndAutomationShareTheSameLiveServiceAndPersistPreferences()
    {
        using var server = new LocalControl(service);
        foreach (string command in new[]
        {
            "set name \"My desk\"", "quality 256 32", "route client mic default 128 10", "buffer 85",
            "voice noisy", "voice eq -1 -2 0 0 0 1 2 3 2 1", "voice gate -50", "set ptt on", "transport udp", "fec off"
        })
        {
            var result = await LocalControl.SendAsync(root, Terminal.Split(command), CancellationToken.None);
            Assert.IsTrue(result.Ok, command + result.Text);
        }
        var state = (await LocalControl.SendAsync(root, ["status"], CancellationToken.None)).State;
        Assert.IsNotNull(state);
        Assert.AreEqual("My desk", state.Name);
        Assert.IsTrue(state.MicMuted);
        Assert.IsTrue(state.PushToTalk);
        Assert.AreEqual(EncodingMode.Opus128, state.Client.Codec);
        Assert.AreEqual(EncodingMode.Opus10, state.Client.Uplink);
        Assert.AreEqual(85, state.Client.BufferMs);
        Assert.IsTrue(state.Client.CustomBuffer);
        Assert.AreEqual(TransportMode.Udp, state.Transport);
        Assert.AreEqual(RepairMode.Off, state.Repair);
        Assert.AreEqual(3, state.Voice.Eq[7]);
        Assert.AreEqual(-50, state.Voice.GateDb);
        var reopened = new Profile(root);
        using var certificate = reopened.Certificate;
        Assert.AreEqual(state.Voice, reopened.Read.Voice);
        Assert.AreEqual(state.Client, reopened.Read.Defaults(false));
        using var parsed = JsonDocument.Parse(AudioService.Json(new(true, "OK", state)));
        Assert.AreEqual("Opus10", parsed.RootElement.GetProperty("state").GetProperty("client").GetProperty("uplink").GetString());
    }

    [TestMethod]
    public async Task DisconnectingDuringARequestDoesNotConsumeAPipeInstance()
    {
        Assert.AreEqual(LocalControl.Endpoint(root), LocalControl.Endpoint(Path.Combine(root, ".")));
        Assert.AreNotEqual(LocalControl.Endpoint(root), LocalControl.Endpoint(Path.Combine(root, "other")));
        using var server = new LocalControl(service);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (int i = 0; i < 12; i++)
        {
            using var client = new NamedPipeClientStream(".", LocalControl.Endpoint(root), PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(2000, timeout.Token);
            await client.WriteAsync(new byte[] { 42, 0, 0, 0, 91 }, timeout.Token);
        }
        for (int i = 0; i < 4; i++)
        {
            var calls = Enumerable.Range(0, 4).Select(_ => LocalControl.SendAsync(root, ["status"], timeout.Token));
            foreach (var reply in await Task.WhenAll(calls)) Assert.IsTrue(reply.Ok, reply.Text);
        }
    }

    [TestMethod]
    public void NarrowTerminalPreservesUnicodePathsAndShowsTheActiveEndOfInput()
    {
        const string path = "/模型/🎤/gtcrn.onnx";
        var lines = Terminal.Wrap("Models\n" + path + "\n\nDone", 6);
        CollectionAssert.AreEqual(new[] { "Models", "/模型/", "🎤/gtc", "rn.onn", "x", "", "Done" }, lines);
        Assert.AreEqual(".onnx", Terminal.Tail(path, 5));
        Assert.AreEqual("🎤", Terminal.Tail("abc🎤", 2));
        Assert.AreEqual("", Terminal.Tail("abc🎤", 1));
        Assert.AreEqual("idle", service.Snapshot().MicState);
        engine.Voice.Mute(true);
        Assert.AreEqual("muted", service.Snapshot().MicState);
    }

    [TestMethod]
    public async Task InvalidCommandsLeaveProfileAloneAndTerminalRemovesControlCharacters()
    {
        var original = engine.Profile.Read;
        foreach (var command in new[]
        {
            "buffer 11", "buffer -5", "quality 448", "quality 128 17", "voice eq 1 2 3",
            "voice eq 1 2 3 4 5 6 7 8 9 13", "voice gate -6", "voice ai unknown", "voice ai df3",
            "transport UDP", "fec test", "host maybe", "volume 177", "gain missing send 110",
            "route client missing default", "route host monitor virtual 128", "scene fake mic",
            "allow 123456", "set name", "mic open", "mic on extra", "test-mic bogus", "connect [::1]:99999"
        })
        {
            var reply = await service.ExecuteAsync(Terminal.Split(command));
            Assert.IsFalse(reply.Ok, command);
            Assert.AreSame(original, engine.Profile.Read, command);
        }
        Assert.IsFalse((await service.ExecuteAsync(["set", "name", "line\nbreak"])).Ok);
        Assert.Throws<FormatException>(() => Terminal.Split("set name 'open"));
        Assert.AreEqual("a[2J\r\nbc".Replace("\r", ""), Terminal.Plain("a\u001b[2J\r\nb\u202ec"));
    }

    [TestMethod]
    public async Task UsbBridgeSelectsAUniqueAuthorizedUsbDeviceAndPreservesOtherRules()
    {
        var commands = new List<string>();
        string existing = "";
        Task<string> Adb(string[] args)
        {
            commands.Add(string.Join(' ', args));
            return Task.FromResult(args switch
            {
                ["devices", "-l"] => "List of devices attached\n" +
                    "emulator-5554 device product:test\nusbA unauthorized\n10.0.0.1:5555 device\n" +
                    "trusted_1 device usb:2-1 product:pixel\nadb-phone._adb-tls-connect._tcp. device\n",
                [_, _, "reverse", "--list"] => existing,
                _ => ""
            });
        }
        await UsbBridge.Run(["on"], 25002, Adb);
        Assert.AreEqual("-s trusted_1 reverse --no-rebind tcp:24832 tcp:25002", commands[^1]);
        existing = "UsbFfs tcp:24832 tcp:25002";
        await UsbBridge.Run(["on"], 25002, Adb);
        Assert.AreEqual("-s trusted_1 reverse --list", commands[^1]);
        await UsbBridge.Run(["off", "trusted_1"], 25002, Adb);
        Assert.AreEqual("-s trusted_1 reverse --remove tcp:24832", commands[^1]);
        existing = "UsbFfs tcp:24832 tcp:24001";
        await Assert.ThrowsAsync<IOException>(() => UsbBridge.Run(["off"], 25002, Adb));
        Assert.AreEqual("-s trusted_1 reverse --list", commands[^1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => UsbBridge.Run(["on", "usbA"], 25002, Adb));
        await Assert.ThrowsAsync<InvalidOperationException>(() => UsbBridge.Run(["on"], 25002,
            _ => Task.FromResult("a device\nb device\n")));
    }
}
