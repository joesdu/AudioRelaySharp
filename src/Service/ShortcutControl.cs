namespace Relay;

// For compositors with user-installed exec bindings. Unlike window/portal
// presses, short-lived CLI clients have no persistent connection to watch.
internal sealed class ShortcutControl(RelayEngine engine, int maxHoldMs = 15000)
{
    readonly object gate = new();
    string? held;
    long ignoreUntil, deadline;
    Timer? timer;

    public void Apply(PreferenceEdit edit)
    {
        if (edit.MicHotkeys == null && edit.MicShortcut == null)
        {
            engine.Profile.Update(edit.Apply);
            return;
        }
        lock (gate)
        {
            Release();
            engine.Profile.Update(edit.Apply);
        }
    }

    public void SetPushToTalk(bool enabled)
    {
        lock (gate)
        {
            Release();
            engine.Voice.SetPushToTalk(enabled);
        }
    }

    public ServiceReply Invoke(string edge, string key)
    {
        if (edge is not ("up" or "down" or "toggle")) return ServiceReply.Error("Invalid shortcut action.");
        lock (gate)
        {
            long now = Environment.TickCount64;
            if (edge == "up")
            {
                // A very short tap can launch the release process first.
                if (held == key) Release();
                else if (held == null && key == engine.Profile.Read.MicShortcut) ignoreUntil = now + 150;
                return new(true, "Released");
            }

            var cfg = engine.Profile.Read;
            if (!cfg.MicHotkeys || key != cfg.MicShortcut)
                return ServiceReply.Error("Shortcut disabled or changed. Copy the current binding from Settings.");
            if (engine.Requests.Length != 0) return ServiceReply.Error("Pairing in progress.");
            if (edge == "toggle" && cfg.PushToTalk)
                return ServiceReply.Error("Push-to-talk requires paired press and release bindings.");
            if (edge == "down")
            {
                if (held != null || now < ignoreUntil) return new(true, "Ignored duplicate or late press");
                if (cfg.PushToTalk && !engine.Voice.MicrophoneInUse) return ServiceReply.Error("No active microphone.");
                held = key;
                deadline = now + maxHoldMs;
                timer ??= new Timer(_ => Expire());
                timer.Change(maxHoldMs, Timeout.Infinite);
            }
            if (cfg.PushToTalk) engine.Voice.Hold(this, true);
            else engine.Voice.Mute();
            return new(true, engine.Voice.Muted ? "Microphone muted" : "Microphone open");
        }
    }

    void Expire()
    {
        lock (gate)
        {
            if (held == null) return;
            long left = deadline - Environment.TickCount64;
            if (left > 0) timer!.Change(left, Timeout.Infinite);
            else Release();
        }
    }

    void Release()
    {
        if (held == null) return;
        held = null;
        timer?.Change(Timeout.Infinite, Timeout.Infinite);
        engine.Voice.Hold(this, false);
    }
}
