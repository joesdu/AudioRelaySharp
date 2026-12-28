using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class ScenarioTests
{
    static readonly Device[] desktop =
    [
        new("monitor", "System mix", true), new("mic", "Microphone", true), new("default", "Speaker", false),
        new("out:stereo", "CABLE Input (VB-Audio Virtual Cable)", false),
        new("out:wide", "CABLE In 16 Ch (VB-Audio Virtual Cable)", false),
        new("loop:wide", "CABLE In 16 Ch", true),
        new("out:a", "Audio A", false), new("loop:a", "Audio A", true),
        new("out:b", "Audio B", false) { Primary = true }, new("loop:b", "Audio B", true) { Primary = true }
    ];

    [TestMethod]
    public void HeadsetUsesPrimarySpeakersAndPrefersTheWideCableWithoutChangingDefaults()
    {
        var route = new Route("monitor", "default", EncodingMode.Opus128, 10);
        Assert.IsTrue(AudioScenarios.FeedbackRisk(route, desktop));
        Assert.IsTrue(AudioScenarios.FeedbackRisk(route with { Sink = "out:b" }, desktop));
        var scene = AudioScenarios.Plan(AudioScenario.Headset, true, desktop, RoutePlatform.Windows);
        Assert.IsTrue(scene.Ready);
        Assert.AreEqual("loop:b", scene.Source);
        Assert.AreEqual("out:wide", scene.Sink);
        Assert.IsFalse(AudioScenarios.FeedbackRisk(scene.WithDevices(route), desktop));
        var fallback = AudioScenarios.Plan(AudioScenario.Headset, true,
            desktop.Where(d => d.Id != "out:wide").ToArray(), RoutePlatform.Windows);
        Assert.IsTrue(fallback.Ready);
        Assert.AreEqual("out:stereo", fallback.Sink);
    }

    [TestMethod]
    public void CableAsDefaultIsNeverCapturedOrChosenAsAnAuditionTarget()
    {
        Device[] devices = [..desktop[..6], new("out:abc", "Speakers", false), new("loop:abc", "Speakers", true)];
        devices[4] = devices[4] with { Primary = true };
        devices[5] = devices[5] with { Primary = true };
        var scene = AudioScenarios.Plan(AudioScenario.Headset, true, devices, RoutePlatform.Windows);
        Assert.AreEqual("loop:abc", scene.Source);
        Assert.IsFalse(AudioScenarios.FeedbackRisk(scene.WithDevices(new Config().Defaults(true)), devices));
        var noSpeaker = AudioScenarios.Plan(AudioScenario.Headset, true, devices[..6], RoutePlatform.Windows);
        Assert.IsFalse(noSpeaker.Ready);
        var noCable = AudioScenarios.Plan(AudioScenario.Headset, true, devices[..3], RoutePlatform.Windows);
        Assert.IsFalse(noCable.Ready);
        Assert.Throws<InvalidOperationException>(() => AudioScenarios.Apply(new Config(), noCable));
        var micOnly = AudioScenarios.Plan(AudioScenario.Microphone, true, devices[..6], RoutePlatform.Windows);
        Assert.IsTrue(micOnly.Ready);
        Assert.AreEqual("off", micOnly.Source);
    }

    [TestMethod]
    public void HostAndClientAgreeOnDirectionsAcrossSystems()
    {
        Device[] linux = [..desktop[..3], new("virtual", "Microphone", false)];
        Device[] mac = [..desktop[..3], new("out:bh", "BlackHole 2ch", false)];
        foreach (var scene in Enum.GetValues<AudioScenario>())
        {
            var client = AudioScenarios.Plan(scene, false, desktop[..3], RoutePlatform.Android);
            Assert.IsTrue(client.Ready);
            foreach (var server in new[]
            {
                AudioScenarios.Plan(scene, true, linux, RoutePlatform.Linux),
                AudioScenarios.Plan(scene, true, mac, RoutePlatform.Mac),
                AudioScenarios.Plan(scene, true, desktop, RoutePlatform.Windows)
            })
            {
                Assert.IsTrue(server.Ready);
                Assert.AreEqual(client.Source != "off", server.Sink != "off");
                Assert.AreEqual(client.Sink != "off", server.Source != "off");
            }
        }
        Assert.IsFalse(AudioScenarios.Plan(AudioScenario.Headset, true, desktop[..3], RoutePlatform.Mac).Ready);
        Assert.IsFalse(AudioScenarios.Plan(AudioScenario.Headset, true, desktop[..3], RoutePlatform.Android).Ready);
    }

    [TestMethod]
    public void PeerScenePreservesQualityBufferAndOtherPeers()
    {
        string a = new('A', 64), b = new('B', 64);
        var custom = new Route("off", "default", EncodingMode.Opus450, 85) { Uplink = EncodingMode.Opus32, CustomBuffer = true };
        var before = new Config { HostSource = "monitor", HostSink = "off", Routes = new() { [a] = custom, [b] = custom } };
        var plan = AudioScenarios.Plan(AudioScenario.Headset, true, desktop, RoutePlatform.Windows);
        var after = AudioScenarios.Apply(before, plan, a);
        Assert.AreEqual("monitor", after.HostSource);
        Assert.AreEqual("out:wide", after.HostSink);
        Assert.AreEqual(custom with { Source = "loop:b", Sink = "out:wide" }, after.Routes[a]);
        Assert.AreSame(custom, after.Routes[b]);
        Assert.AreSame(custom, before.Routes[a]);
        Assert.AreEqual(before.Defaults(false), after.Defaults(false));
        Assert.AreSame(before.Trusted, after.Trusted);
    }
}
