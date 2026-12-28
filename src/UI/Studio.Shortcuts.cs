using AwAUI.Platform;

namespace Relay;

public sealed partial class Studio
{
    GlobalHotKeyRegistration? shortcut;
    CancellationTokenSource? shortcutStop;
    int keyActive;

    void UnbindShortcut()
    {
        shortcutStop?.Cancel();
        shortcutStop?.Dispose();
        shortcutStop = null;
        shortcut?.Dispose();
        shortcut = null;
    }

    string ShortcutStatus()
    {
        if (C.MicHotkeys && shortcut == null) return "快捷键已被占用或系统不支持。";
        if (host.HoldShortcut == null) return "Ctrl+Alt+M 切换闭麦。按住说话请用窗口内按钮。";
        return OperatingSystem.IsMacOS() ? "⌃⌥M 切换闭麦，按住说话时按住组合键" :
            "Ctrl+Alt+M 切换闭麦，按住说话时按住组合键";
    }

    void BindShortcut(bool enabled, bool save)
    {
        UnbindShortcut();
        try
        {
            if (enabled)
            {
                var gesture = new GlobalHotKeyGesture(PhysicalKey.KeyM, KeyModifiers.Control | KeyModifiers.Alt);
                shortcut = Platform.HotKeys.Register(gesture, ShortcutPressed);
                if (shortcut == null)
                {
                    if (save) Toast("快捷键已被占用或系统不支持。");
                    return;
                }
                shortcutStop = new();
            }
            if (save) Prefs.Update(c => c with { MicHotkeys = enabled });
        }
        catch (Exception e) { UnbindShortcut(); Toast(e.Message); }
    }

    void ShortcutPressed()
    {
        if (shortcutStop == null) return;
        if (!C.PushToTalk)
        {
            Voice.Mute();
            return;
        }
        if (host.HoldShortcut == null)
        {
            Voice.Mute(true);
            return;
        }
        if (!Voice.MicrophoneInUse || Interlocked.CompareExchange(ref keyActive, 1, 0) != 0) return;
        var token = shortcutStop.Token;
        _ = Task.Run(async () =>
        {
            try { await host.HoldShortcut(Voice, token).ConfigureAwait(false); }
            catch (Exception e) { Engine.Report(e.Message); }
            finally { Volatile.Write(ref keyActive, 0); }
        });
    }
}
