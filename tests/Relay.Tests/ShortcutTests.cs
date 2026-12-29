using AwAUI.Platform;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class ShortcutTests
{
    [TestMethod]
    public void ValidateAndTranslateBindings()
    {
        var key = MicGesture.Default;
        Assert.AreEqual("Control+Alt+KeyM", key.Stored);
        Assert.AreEqual("CTRL+ALT+m", key.Portal);
        Assert.AreEqual("⌃⌥M", key.Label(true, false));
        foreach (string valid in new[] { key.Stored, "F1", "Meta+Space", "Alt+Digit9", "Shift+F12", "Control+Shift+KeyA" })
        {
            Assert.IsTrue(MicGesture.TryRead(valid, out var chord), valid);
            Assert.AreEqual(valid, chord.Stored);
        }
        foreach (string invalid in new[] { "", "Shift+Space", "KeyA", "Control+KeyM; shutdown",
            "Alt+Alt+KeyR", "Control+F13", "Control+1", "Control+Unknown", "Ctrl+Alt+M", "Shift+Control+KeyA" })
            Assert.IsFalse(MicGesture.TryRead(invalid, out _), invalid);

        Assert.IsTrue(key.ReleasedBy(PhysicalKey.AltRight));
        Assert.IsTrue(key.ReleasedBy(PhysicalKey.ControlLeft));
        Assert.IsTrue(key.ReleasedBy(PhysicalKey.KeyM));
        Assert.IsFalse(key.ReleasedBy(PhysicalKey.ShiftLeft));
        Assert.IsFalse(key.ReleasedBy(PhysicalKey.KeyO));
    }

    [TestMethod]
    public void CompositorBindingsAlwaysIncludeReleaseOrUseToggleOnly()
    {
        var keys = new WaylandKeys();
        CollectionAssert.Contains(keys.Choices, keys.Desktop);
        foreach (string desktop in keys.Choices)
        {
            string text = keys.Binding(desktop, MicGesture.Default, false).Replace("\"", "");
            Assert.Contains("audiorelaysharp-cli shortcut ", text, desktop);
            if (desktop is "GNOME" or "KDE Plasma" or "niri" or "Xfce / labwc" or "Other")
                Assert.Contains("toggle Control+Alt+KeyM", text, desktop);
            else
            {
                Assert.Contains("down Control+Alt+KeyM", text, desktop);
                Assert.Contains("up Control+Alt+KeyM", text, desktop);
            }
        }
        var portal = keys.Binding("Hyprland (Lua)", MicGesture.Default, true);
        Assert.Contains("hl.dsp.global", portal);
        Assert.Contains("AudioRelaySharp:microphone", portal);
        Assert.DoesNotContain("exec_cmd", portal);
        Assert.Throws<ArgumentException>(() => keys.Binding("Sway", default, false));
    }
}
