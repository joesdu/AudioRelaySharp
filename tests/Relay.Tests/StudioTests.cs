using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class StudioTests
{
    sealed class Backend : IAudioBackend
    {
        public IReadOnlyList<Device> Devices() => [new("mic", "Test input", true), new("default", "Test output", false)];
        public IDisposable Open(bool capture, string id, string peer, AudioRing ring, Action<string> fail) =>
            throw new InvalidOperationException("Unexpected hardware access.");
    }

    string home = null!;
    RelayEngine engine = null!;
    AudioService service = null!;
    TaskCompletionSource stopped = null!;

    [TestInitialize]
    public void Setup()
    {
        home = Directory.CreateTempSubdirectory().FullName;
        engine = new(new Profile(home), new Backend(), loopbackOnly: true);
        stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service = new(engine, _ => Task.CompletedTask) { Shutdown = () => stopped.TrySetResult() };
    }

    [TestCleanup]
    public void Cleanup()
    {
        engine.Dispose();
        Directory.Delete(home, true);
    }

    StudioClient NewClient() => new(home, () => Assert.Fail("A running service must be reused."));

    static async Task Until(Func<bool> ready)
    {
        for (int i = 0; i < 300 && !ready(); i++) await Task.Delay(10);
        Assert.IsTrue(ready());
    }

    [TestMethod]
    public async Task IdleWindowCanSkipUnchangedPayloadsWithoutLosingTransitions()
    {
        using var server = new StudioServer(service);
        using var pipe = await StudioPipe.Open(home, 1000, default);
        var hello = await pipe.Send(new(StudioOp.Hello));
        Assert.IsNotNull(hello.Frame?.Settings);
        async Task<StudioFrame?> Poll(bool skip = true) =>
            (await pipe.Send(new(StudioOp.Poll, Flag: skip))).Frame;

        Assert.IsNull(await Poll());
        Assert.IsNotNull(await Poll(false));
        engine.SetPaused(true);
        Assert.IsTrue((await Poll())!.Paused);
        Assert.IsNull(await Poll());
        engine.SetPaused(false);
        Assert.IsFalse((await Poll())!.Paused);
        engine.Profile.Update(c => c with { Name = "客厅的电脑" });
        Assert.AreEqual("客厅的电脑", (await Poll())?.Settings?.Name);
        Assert.IsNull(await Poll());
    }

    [TestMethod]
    public async Task IdleWindowRollsBackARejectedEditWhenServerStateHasNotChanged()
    {
        using var server = new StudioServer(service);
        using var window = NewClient();
        await window.ChangeAsync(ServiceAction.Start);
        int volume = window.Read.Volume;
        window.Update(c => c with { Volume = 151 });
        Assert.AreEqual(151, window.Read.Volume);
        await Until(() =>
        {
            window.Tick(true);
            return window.Read.Volume == volume;
        });
        Assert.AreEqual(volume, engine.Profile.Read.Volume);
    }

    [TestMethod]
    public async Task WindowEditsPreserveConcurrentCliChangesAndNeverCopyGrants()
    {
        string grant = new string('0', 64) + ":mic";
        engine.Profile.Update(c => c with { Trusted = [grant] });
        using var server = new StudioServer(service);
        using var window = NewClient();
        await window.ChangeAsync(ServiceAction.Start);
        Assert.IsTrue(window.Running && !window.Managed);
        Assert.AreEqual(engine.Profile.Id, window.Id);
        Assert.AreEqual(1, window.Grants);
        Assert.IsEmpty(window.Read.Trusted);
        Assert.AreEqual(2, window.Devices().Count);
        Assert.IsTrue((await service.ExecuteAsync(["quality", "256"])).Ok);
        window.Update(c => c with { Dark = false, MicShortcut = "Alt+KeyK", StopServiceOnClose = false });
        window.SetBuffer(new(55, true));
        window.SetPaused(true);
        await Until(() =>
        {
            window.Tick(true);
            return window.Paused && window.Read.BufferMs == 55 && !window.Read.Dark;
        });
        Assert.AreEqual("Alt+KeyK", engine.Profile.Read.MicShortcut);
        Assert.AreEqual(engine.Profile.Read.Codec, window.Read.Codec);
        CollectionAssert.AreEqual(new[] { grant }, engine.Profile.Read.Trusted);
        window.Dispose();
        await Until(() => !server.Attached);
        Assert.IsFalse(stopped.Task.IsCompleted);
        using var next = NewClient();
        await next.ChangeAsync(ServiceAction.Start);
        Assert.IsTrue(next.Paused);
        await next.ChangeAsync(ServiceAction.Stop);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.IsFalse(next.Running);
    }

    [TestMethod]
    public async Task DefaultCloseStopsServiceAfterFlushingLastEdit()
    {
        using var server = new StudioServer(service, true);
        using var window = NewClient();
        await window.ChangeAsync(ServiceAction.Start);
        Assert.IsTrue(window.Managed && window.Read.StopServiceOnClose);
        window.Update(c => c with { Volume = 46 });
        window.Dispose();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.AreEqual(46, engine.Profile.Read.Volume);
    }

    [TestMethod]
    public async Task ManualShortcutHonorsPreferencesAndClosesOnRebind()
    {
        const string key = "Control+Alt+KeyM";
        using var mic = engine.Voice.Attach(new(), new("mic", "off", AudioQuality.Default, 10), false);
        Assert.IsFalse((await service.ExecuteAsync(["shortcut", "toggle", key])).Ok);
        service.Shortcuts.Apply(new() { MicHotkeys = true });
        Assert.IsTrue((await service.ExecuteAsync(["shortcut", "toggle", key])).Ok);
        Assert.IsTrue(engine.Voice.Muted);
        Assert.IsTrue((await service.ExecuteAsync(["set", "ptt", "on"])).Ok);
        Assert.IsFalse((await service.ExecuteAsync(["shortcut", "toggle", key])).Ok);
        Assert.IsFalse((await service.ExecuteAsync(["shortcut", "down", "F10"])).Ok);
        Assert.IsTrue(engine.Voice.Muted);
        Assert.IsTrue((await service.ExecuteAsync(["shortcut", "down", key])).Ok);
        Assert.IsFalse(engine.Voice.Muted);
        await service.ExecuteAsync(["shortcut", "up", "F10"]);
        Assert.IsFalse(engine.Voice.Muted);
        service.Shortcuts.Apply(new() { MicShortcut = "F10" });
        Assert.IsTrue(engine.Voice.Muted);
        Assert.IsFalse((await service.ExecuteAsync(["shortcut", "down", key])).Ok);
        await service.ExecuteAsync(["shortcut", "down", "F10"]);
        Assert.IsFalse(engine.Voice.Muted);
        service.Shortcuts.Apply(new() { MicHotkeys = false });
        Assert.IsTrue(engine.Voice.Muted);
    }

    [TestMethod]
    public async Task ManualShortcutHasBoundedHoldAndRespectsOtherPressOwners()
    {
        const string key = "Control+Alt+KeyM";
        using var mic = engine.Voice.Attach(new(), new("mic", "off", AudioQuality.Default, 10), false);
        var keys = new ShortcutControl(engine, maxHoldMs: 125);
        keys.Apply(new() { MicHotkeys = true });
        keys.SetPushToTalk(true);
        keys.Invoke("down", key);
        Assert.IsFalse(engine.Voice.Muted);
        await Until(() => engine.Voice.Muted);
        var owner = new object();
        engine.Voice.Hold(owner, true);
        keys.Invoke("down", key);
        keys.Invoke("up", key);
        Assert.IsFalse(engine.Voice.Muted);
        engine.Voice.Hold(owner, false);
        keys.Invoke("down", key);
        engine.Voice.Mute(true);
        keys.Invoke("down", key);
        Assert.IsTrue(engine.Voice.Muted, "Auto-repeat must not reopen a manually muted mic");
        keys.Invoke("up", key);
        keys.Invoke("up", key);
        keys.Invoke("down", key);
        Assert.IsTrue(engine.Voice.Muted, "A late press must not open the mic after release");
    }

    [TestMethod]
    public async Task LostWindowReleasesOnlyItsOwnPress()
    {
        engine.Voice.SetPushToTalk(true);
        using var mic = engine.Voice.Attach(new(), new("mic", "off", AudioQuality.Default, 10), false);
        using var server = new StudioServer(service);
        using (var pipe = await StudioPipe.Open(home, 1000, default))
        {
            await pipe.Send(new(StudioOp.Hello));
            await pipe.Send(new(StudioOp.Press));
            Assert.IsFalse(engine.Voice.Muted);
        }
        await Until(() => engine.Voice.Muted && !server.Attached);
        object other = new();
        engine.Voice.Hold(other, true);
        using (var pipe = await StudioPipe.Open(home, 1000, default))
        {
            await pipe.Send(new(StudioOp.Hello));
            await pipe.Send(new(StudioOp.Press));
        }
        await Until(() => !server.Attached);
        Assert.IsFalse(engine.Voice.Muted);
        engine.Voice.Hold(other, false);
        Assert.IsTrue(engine.Voice.Muted);
    }

    [TestMethod]
    public async Task DelayedApprovalCannotAcceptReplacementRequestForSameCode()
    {
        using var server = new StudioServer(service);
        using var pipe = await StudioPipe.Open(home, 1000, default);
        await pipe.Send(new(StudioOp.Hello));
        var first = new Request("Device", "123456", "Mic", "localhost");
        var approve = engine.Approve(first, CancellationToken.None);
        var ticket = (await pipe.Send(new(StudioOp.Poll))).Frame!.Tickets.Single();
        Assert.AreEqual(ticket, (await pipe.Send(new(StudioOp.Poll, Flag: true))).Frame!.Tickets.Single());
        first.Answer(false);
        Assert.IsFalse(await approve);
        Assert.IsEmpty((await pipe.Send(new(StudioOp.Poll, Flag: true))).Frame!.Tickets);
        Assert.IsNull((await pipe.Send(new(StudioOp.Poll, Flag: true))).Frame);
        var second = new Request("Device", first.Code, "Playback", "localhost");
        var replace = engine.Approve(second, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipe.Send(new(StudioOp.Answer, ticket.Ticket, true, Text: first.Code)));
        Assert.IsFalse(replace.IsCompleted);
        second.Answer(false);
        Assert.IsFalse(await replace);
    }
}
