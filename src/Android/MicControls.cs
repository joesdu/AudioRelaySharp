using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Service.QuickSettings;
using Android.Views;
using Android.Widget;
using Settings = Android.Provider.Settings;

namespace Relay;

// The tile is only a control for an existing stream. Android may create
// this service in a cold process, in which case no microphone is opened.
[Service(Name = "org.audiorelaysharp.app.MicTile", Label = "AudioRelaySharp Mic", Icon = "@drawable/mic",
    Exported = true, Permission = "android.permission.BIND_QUICK_SETTINGS_TILE")]
[IntentFilter(["android.service.quicksettings.action.QS_TILE"])]
public sealed class MicTile : TileService
{
    VoiceControl? voice;
    readonly Handler main = new(Looper.MainLooper!);

    public override void OnStartListening()
    {
        base.OnStartListening();
        if (voice != null) voice.StateChanged -= Changed;
        voice = MainActivity.Engine?.Voice;
        if (voice != null) voice.StateChanged += Changed;
        Refresh();
    }

    public override void OnStopListening()
    {
        if (voice != null) voice.StateChanged -= Changed;
        voice = null;
        base.OnStopListening();
    }

    public override void OnClick()
    {
        base.OnClick();
        if (voice is { MicrophoneInUse: true } && (!IsLocked || !voice.Muted) &&
            (MainActivity.Engine?.Profile.Read.PushToTalk != true || !voice.Muted))
            voice.Mute();
        Refresh();
    }

    void Changed() => main.Post(Refresh);

    void Refresh()
    {
        if (QsTile is not { } tile) return;
        bool en = MainActivity.Engine?.Profile.Read.English == true;
        bool active = voice?.MicrophoneInUse == true;
        bool hold = MainActivity.Engine?.Profile.Read.PushToTalk == true;
        tile.State = !active || hold && voice!.Muted ? TileState.Unavailable :
            voice!.Muted ? TileState.Inactive : TileState.Active;
        tile.Label = "AudioRelaySharp";
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            tile.Subtitle = !active ? (en ? "No mic stream" : "未使用麦克风") :
                hold && voice!.Muted ? (en ? "Push to talk" : "按住说话") :
                voice!.Muted ? (en ? "Muted" : "已闭麦") : (en ? "Mic on" : "麦克风开启");
        tile.UpdateTile();
    }
}

internal sealed class FloatingMic(Context context, RelayEngine engine) : IDisposable
{
    readonly IWindowManager manager = context.GetSystemService(Context.WindowService)!.JavaCast<IWindowManager>()!;
    readonly float scale = context.Resources?.DisplayMetrics?.Density ?? 1;
    TextView? button;
    WindowManagerLayoutParams? layout;
    float x, y;
    int left, top, lastX = -1, lastY = -1;
    bool dragging, pressed;

    public void Refresh()
    {
        var voice = engine.Voice;
        if (MainActivity.Visible || !engine.Profile.Read.FloatingMic || !voice.MicrophoneInUse || !Settings.CanDrawOverlays(context))
        {
            Hide();
            return;
        }
        if (button == null)
        {
            var pad = (int)(scale * 12);
            var view = new TextView(context)
            {
                TextSize = 13, Gravity = GravityFlags.Center, Clickable = true,
                ContentDescription = "AudioRelaySharp Mic"
            };
            view.SetPadding(pad, pad, pad, pad);
            view.SetTextColor(Color.Rgb(16, 30, 38));
            view.Touch += Touch;
            layout = new WindowManagerLayoutParams(-2, -2, WindowManagerTypes.ApplicationOverlay,
                WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchModal, Format.Translucent)
            {
                Gravity = GravityFlags.Top | GravityFlags.Left,
                X = lastX < 0 ? pad : lastX,
                Y = lastY < 0 ? pad * 8 : lastY
            };
            try { manager.AddView(view, layout); button = view; }
            catch { view.Touch -= Touch; view.Dispose(); layout.Dispose(); layout = null; throw; }
        }
        bool en = engine.Profile.Read.English;
        bool muted = voice.Muted;
        button.Text = !muted ? (en ? "Mic on" : "麦克风开") :
            engine.Profile.Read.PushToTalk ? (en ? "Hold" : "按住说话") : (en ? "Muted" : "已闭麦");
        using var shape = new GradientDrawable();
        shape.SetCornerRadius(24 * scale);
        shape.SetColor(muted ? Color.Rgb(255, 171, 158) : Color.Rgb(92, 231, 202));
        button.Background = shape;
    }

    void Touch(object? sender, View.TouchEventArgs args)
    {
        if (args.Event is not { } e || layout == null || button == null) return;
        args.Handled = true;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                x = e.RawX;
                y = e.RawY;
                left = layout.X;
                top = layout.Y;
                dragging = false;
                pressed = engine.Profile.Read.PushToTalk;
                if (pressed) engine.Voice.Hold(this, true);
                break;
            case MotionEventActions.Move:
                if (!dragging && MathF.Max(MathF.Abs(e.RawX - x), MathF.Abs(e.RawY - y)) > 9 * scale)
                {
                    dragging = true;
                    engine.Voice.Hold(this, false);
                }
                if (dragging)
                {
                    layout.X = Math.Max(0, left + (int)(e.RawX - x));
                    layout.Y = Math.Max(0, top + (int)(e.RawY - y));
                    try { manager.UpdateViewLayout(button, layout); }
                    catch (Java.Lang.Exception) { Hide(); }
                }
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                if (pressed) engine.Voice.Hold(this, false);
                else if (!dragging && e.ActionMasked == MotionEventActions.Up && !engine.Profile.Read.PushToTalk)
                    engine.Voice.Mute();
                pressed = false;
                break;
        }
    }

    void Hide()
    {
        engine.Voice.Hold(this, false);
        if (button == null) return;
        if (layout != null) (lastX, lastY) = (layout.X, layout.Y);
        button.Touch -= Touch;
        try { manager.RemoveViewImmediate(button); }
        catch (Java.Lang.Exception) { /* The system revoked the overlay. */ }
        button.Dispose();
        button = null;
        layout?.Dispose();
        layout = null;
    }

    public void Dispose() => Hide();
}
