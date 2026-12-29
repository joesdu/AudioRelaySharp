using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class VoiceTests
{
    sealed class SoundCard : IAudioBackend
    {
        public bool DefaultIsCable;
        public volatile AudioRing? Input, Output;
        public IReadOnlyList<Device> Devices() =>
        [
            new("mic", "Microphone", true), new("default", "Default", false),
            new("out:1", "Speakers", false), new("out:2", "Cable", false) { Primary = DefaultIsCable }
        ];
        public bool IsMicrophoneSink(string id) => id is "virtual" or "out:2";

        public IDisposable Open(bool capture, string id, string peer, AudioRing ring, Action<string> fail)
        {
            if (capture) Input = ring;
            else Output = ring;
            return new MemoryStream();
        }
    }

    sealed class Download(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.AreEqual(VoiceModel.Get(NoiseModel.Gtcrn).Download, request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    DirectoryInfo root = null!;
    Profile profile = null!;
    [TestInitialize]
    public void Setup()
    {
        root = Directory.CreateTempSubdirectory();
        profile = new Profile(root.FullName);
    }

    [TestCleanup]
    public void Cleanup()
    {
        profile.Certificate.Dispose();
        root.Delete(true);
    }

    [TestMethod]
    public void LiveReconfigurationNeverFiltersMusicAndKeepsEachMicStreamIndependent()
    {
        var voice = new VoiceControl(profile);
        var call = new Route("mic", "default", EncodingMode.Opus32, 10);
        var remote = new Route("monitor", "virtual", EncodingMode.Opus128, 10);
        var a = new Meter(call);
        var b = new Meter(remote);
        var c = new Meter(remote);
        using var left = voice.Attach(a, call, false);
        using var right = voice.Attach(b, remote, true);
        using var music = voice.Attach(c, remote, false);
        Assert.IsNull(a.InputProcessor);
        Assert.IsNull(b.OutputProcessor);
        voice.Apply(VoiceOptions.For(VoicePreset.Meeting));
        Assert.IsNotNull(a.InputProcessor);
        Assert.IsNull(a.OutputProcessor);
        Assert.IsNotNull(b.OutputProcessor);
        Assert.IsNull(b.InputProcessor);
        Assert.IsNull(c.OutputProcessor);
        Assert.AreNotSame(a.InputProcessor, b.OutputProcessor);
        voice.Mute(true);
        Assert.IsTrue(a.MicMuted && a.MicSource && !a.MicSink);
        Assert.IsTrue(b.MicMuted && b.MicSink && !b.MicSource);
        Assert.IsFalse(b.MuteInput || b.Mute || c.MicSink || a.Mute);
        Assert.IsTrue(voice.MicrophoneInUse);
        voice.Apply(default);
        Assert.IsNull(a.InputProcessor);
        Assert.IsNull(b.OutputProcessor);
        left.Dispose();
        right.Dispose();
        Assert.IsFalse(voice.MicrophoneInUse);
    }

    [TestMethod]
    public void TalkKeyCannotReopenAfterMuteOrLeaveANewStreamOpen()
    {
        var voice = new VoiceControl(profile);
        object key = new(), second = new();
        using var link = voice.Attach(new(), new("mic", "off", EncodingMode.Pcm, 10), false);
        voice.SetPushToTalk(true);
        Assert.IsTrue(voice.Muted);
        Assert.IsFalse(voice.Mute());
        Assert.IsFalse(voice.Mute(false));
        Assert.IsTrue(voice.Muted);
        voice.Hold(key, true);
        Assert.IsFalse(voice.Muted);
        voice.Hold(second, false);
        Assert.IsFalse(voice.Muted);
        voice.Mute(true);
        voice.Hold(key, false);
        Assert.IsTrue(voice.Muted);
        voice.Hold(second, true);
        link.Dispose();
        Assert.IsTrue(voice.Muted);
        voice.Hold(key, true);
        Assert.IsTrue(voice.Muted);
        using var next = voice.Attach(new(), new("mic", "off", EncodingMode.Pcm, 10), false);
        voice.Hold(second, true);
        Assert.IsFalse(voice.Muted);
        voice.SetPushToTalk(false);
        voice.Hold(key, true);
        Assert.IsTrue(voice.Muted);
    }

    [TestMethod]
    public void OriginalIsBitExactAndDspHasNoPerBlockAllocationOrSignalAfterReset()
    {
        var pcm = new short[Audio.Samples * 4];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(16000 * Math.Sin(i * .04));
        var original = pcm.ToArray();
        new VoiceProcessor(default, null).Process(pcm);
        CollectionAssert.AreEqual(original, pcm);
        var processor = new VoiceProcessor(VoiceOptions.For(VoicePreset.Noisy), null);
        processor.Process(pcm);
        Assert.IsTrue(processor.Speaking);
        for (int i = 0; i < pcm.Length; i += 2) Assert.AreEqual(pcm[i], pcm[i + 1]);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 256; i++)
        {
            original.CopyTo(pcm, 0);
            processor.Process(pcm);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.AreEqual(0L, allocated);
        processor.Silence();
        Array.Clear(pcm);
        processor.Process(pcm);
        Assert.IsFalse(processor.Speaking);
        Assert.IsFalse(pcm.AsSpan().ContainsAnyExcept((short)0));
    }

    [TestMethod]
    public async Task CorruptOrIncompleteModelsKeepThePreviousFileAndProcessingSettings()
    {
        var voice = new VoiceControl(profile);
        var old = VoiceOptions.For(VoicePreset.Podcast);
        voice.Apply(old);
        Assert.IsFalse(Directory.Exists(voice.Models.Folder));
        var id = NoiseModel.Gtcrn;
        var file = voice.Models.Location(id);
        Directory.CreateDirectory(voice.Models.Folder);
        byte[] saved = [1, 3, 5, 7];
        File.WriteAllBytes(file, saved);
        foreach (var bytes in new[] { 0, 5, VoiceModel.Get(id).Bytes, VoiceModel.Get(id).Bytes + 1 })
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                voice.Models.DownloadAsync(id, new Download(new byte[bytes]), CancellationToken.None));
        CollectionAssert.AreEqual(saved, File.ReadAllBytes(file));
        Assert.AreEqual(1, Directory.GetFiles(voice.Models.Folder).Length);
        Assert.Throws<InvalidDataException>(() => voice.Apply(old with { Model = id }));
        Assert.AreEqual(old, voice.Options);
        Assert.AreEqual(old, profile.Read.Voice);
        profile.Update(c => c with { Voice = old with { Model = id } });
        var reopened = new VoiceControl(profile);
        Assert.AreEqual(old, reopened.Options);
        Assert.IsNotNull(reopened.Warning);
        reopened.Apply(old);
        Assert.IsNull(reopened.Warning);
        Assert.AreEqual(old, profile.Read.Voice);
    }

    [TestMethod]
    public async Task ImportIsBoundedAndCleansUpCancelledOrUnrecognizedFiles()
    {
        var store = new VoiceModels(root.FullName);
        using var cancel = new CancellationTokenSource();
        await using var bytes = new MemoryStream(new byte[VoiceModel.All.Max(m => m.Bytes) + 512]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(bytes, cancel.Token));
        Assert.AreEqual(VoiceModel.All.Max(m => m.Bytes) + 1L, bytes.Position);
        bytes.SetLength(VoiceModel.Get(NoiseModel.Gtcrn).Bytes);
        bytes.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(bytes, cancel.Token));
        var progress = new List<int>();
        await Assert.ThrowsAsync<OperationCanceledException>(() => store.DownloadAsync(NoiseModel.Gtcrn,
            new Download(bytes.ToArray()), cancel.Token, n => { progress.Add(n); cancel.Cancel(); }));
        Assert.HasCount(1, progress);
        Assert.IsTrue(progress[0] is > 0 and < 100);
        Assert.IsEmpty(Directory.GetFiles(store.Folder));
    }

    [TestMethod]
    public async Task TrialGatesEveryReturnPathAndErasesSamplesAfterCancellation()
    {
        var card = new SoundCard();
        using var engine = new RelayEngine(profile, card, loopbackOnly: true);
        using var trial = new VoiceTrial(engine);
        var voice = engine.Voice;
        var route = new Route("monitor", "off", EncodingMode.Pcm, 10);
        var meter = new Meter(route);
        using var track = voice.Attach(meter, route, false);
        var recording = trial.RecordAsync("mic");
        var data = new short[Audio.Rate * 2 * 4];
        Array.Fill(data, (short)7100);
        Assert.IsTrue(card.Input!.Write(data));
        await recording.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(trial.Available);
        card.DefaultIsCable = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => trial.PlayAsync(true));
        Assert.IsNull(card.Output);
        var playback = trial.PlayAsync(false, "out:1");
        Assert.IsTrue(meter.Previewing);
        var late = new Meter(route);
        using var later = voice.Attach(late, route, false);
        Assert.IsTrue(late.Previewing);
        var sound = new short[Audio.Samples];
        Assert.AreEqual(sound.Length, card.Output!.Read(sound));
        Assert.AreEqual((short)7100, sound[100]);
        var sent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pump = new MediaPump(engine.Devices, route, "loopback", meter,
            block => sent.TrySetResult(!block.ContainsAnyExcept((byte)0)), message => sent.TrySetException(new IOException(message)));
        card.Input!.Write(sound);
        Assert.IsTrue(await sent.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        trial.Dispose();
        await Assert.ThrowsAsync<OperationCanceledException>(() => playback);
        Assert.IsFalse(meter.Previewing || late.Previewing || trial.Available);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => trial.RecordAsync("mic"));
    }

    [TestMethod]
    public async Task TrialRejectsMutedMicrophonesAndUsesTheChosenRemoteStream()
    {
        var card = new SoundCard();
        using var engine = new RelayEngine(profile, card, loopbackOnly: true);
        using var trial = new VoiceTrial(engine);
        engine.Voice.Mute(true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => trial.RecordAsync("mic"));
        engine.Voice.Mute(false);
        var meter = new Meter();
        await Assert.ThrowsAsync<InvalidOperationException>(() => trial.RecordAsync("mic", meter));
        using var track = engine.Voice.Attach(meter, new("off", "virtual", EncodingMode.Pcm, 10), true);
        var task = trial.RecordAsync("mic", meter);
        var recording = Volatile.Read(ref meter.Recording);
        Assert.IsNotNull(recording);
        Assert.IsNull(card.Input);
        var data = new short[recording.Data.Length];
        Array.Fill(data, (short)9200);
        recording.Append(data);
        await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.IsNull(meter.Recording);
        Assert.IsTrue(trial.Available);
        Assert.IsFalse(recording.Data.AsSpan().ContainsAnyExcept((short)0));
    }
}
