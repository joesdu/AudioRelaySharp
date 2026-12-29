using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media.Projection;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Mobile.Android;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Permission = Android.Content.PM.Permission;

namespace Relay;

[Activity(
    Name = "org.audiorelaysharp.app.MainActivity",
    Label = "AudioRelaySharp",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = DefaultConfigurationChanges | ConfigChanges.FontScale)]
public sealed class MainActivity : WowUiAndroidActivity
{
    internal static RelayEngine? Engine;
    internal static AndroidAudio? AudioBackend;
    internal static bool Visible { get; private set; }
    private TaskCompletionSource<bool>? _record;
    private TaskCompletionSource<Intent?>? _projectionGrant;
    private WifiManager.MulticastLock? _wifi;
    private Studio? _studio;
    private AndroidStudioPlatform? _studioPlatform;
    private const int MicRequest = 221, LocalRequest = 222, ScreenRequest = 223;

    protected override void ConfigureApplication(WowUIMobileApplicationBuilder builder)
    {
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
        });
    }

    protected override WowUIMobileSession CreateSession(WowUIMobileApplication app)
    {
        if (Engine == null)
        {
            var profile = new Profile(FilesDir!.AbsolutePath);
            AudioBackend = new AndroidAudio(ApplicationContext!, profile);
            Engine = new RelayEngine(profile, AudioBackend);
            profile.Update(c => c with { Host = false, AutoStart = false, Web = false });
        }

        var session = app.CreateSession();
        _studioPlatform = new AndroidStudioPlatform(this, session, PlatformHost!);
        var host = new StudioHost(Engine)
        {
            Prepare = Prepare,
            StopService = StopAudio,
            ApplyDarkMode = SetBarContrast,
            PlatformServices = _studioPlatform
        };
        _studio = new Studio(host);
        session.Mount(_studio, ownsComponent: false);
        return session;
    }

    protected override void OnSessionCreated(WowUIMobileSession session)
    {
        base.OnSessionCreated(session);
        SetBarContrast(Engine?.Profile.Read.Dark ?? true);
    }

    protected override void OnFrameRendered(string reason, WowUI.Rendering.Abstractions.FrameMetrics frame)
    {
        _studioPlatform?.NotifyFrameCompleted();
        base.OnFrameRendered(reason, frame);
    }

    private void SetBarContrast(bool dark)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
        const int lightBars = (int)(WindowInsetsControllerAppearance.LightStatusBars |
                                    WindowInsetsControllerAppearance.LightNavigationBars);
        Window?.PeekDecorView()?.WindowInsetsController?.SetSystemBarsAppearance(dark ? 0 : lightBars, lightBars);
    }

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        List<string> permissions = [];
        if (OperatingSystem.IsAndroidVersionAtLeast(37)) permissions.Add(Android.Manifest.Permission.AccessLocalNetwork);
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) permissions.Add(Android.Manifest.Permission.PostNotifications);
        var missing = permissions.Where(p => CheckSelfPermission(p) != Permission.Granted).ToArray();
        if (missing.Length > 0) RequestPermissions(missing, LocalRequest);
    }

    protected override void OnResume()
    {
        Visible = true;
        base.OnResume();
        if (Engine != null) SetBarContrast(Engine.Profile.Read.Dark);
        if (ApplicationContext?.GetSystemService(WifiService) is WifiManager manager)
        {
            _wifi ??= manager.CreateMulticastLock("AudioRelaySharp.discovery");
            if (_wifi?.IsHeld == false) _wifi.Acquire();
        }
        Engine?.Radar?.Refresh();
    }

    protected override void OnPause()
    {
        Visible = false;
        if (_wifi?.IsHeld == true) _wifi.Release();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        Visible = false;
        _studio?.Dispose();
        _studio = null;
        _studioPlatform = null;
        base.OnDestroy();
    }

    private async Task Prepare(string source)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(37) && CheckSelfPermission(Android.Manifest.Permission.AccessLocalNetwork) != Permission.Granted)
        {
            RequestPermissions([Android.Manifest.Permission.AccessLocalNetwork], LocalRequest);
            throw new InvalidOperationException("请允许访问局域网后重试");
        }
        if (source != "off" && CheckSelfPermission(Android.Manifest.Permission.RecordAudio) != Permission.Granted)
        {
            if (_record != null) throw new InvalidOperationException("正在等待录音权限");
            _record = new();
            RequestPermissions([Android.Manifest.Permission.RecordAudio], MicRequest);
            if (!await _record.Task) throw new InvalidOperationException("需要录音权限，请在系统设置中允许");
        }
        Intent? grant = null;
        if (source == "monitor" && AudioBackend!.Projection == null)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(29)) throw new NotSupportedException("系统内录需要 Android 10 或更高版本");
            var manager = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
            if (_projectionGrant != null) throw new InvalidOperationException("请先完成系统授权");
            _projectionGrant = new();
            StartActivityForResult(manager.CreateScreenCaptureIntent(), ScreenRequest);
            grant = await _projectionGrant.Task ?? throw new InvalidOperationException("未授权系统内录");
        }
        var result = new TaskCompletionSource<bool>();
        Relay.AudioService.Ready = result;
        var intent = new Intent(this, typeof(AudioService));
        intent.PutExtra("source", source);
        if (grant != null) intent.PutExtra("grant", grant);
        StartForegroundService(intent);
        await result.Task.WaitAsync(TimeSpan.FromSeconds(6));
    }

    private void StopAudio() => StopService(new Intent(this, typeof(AudioService)));

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ScreenRequest) return;
        var grant = _projectionGrant;
        _projectionGrant = null;
        grant?.TrySetResult(resultCode == Result.Ok ? data : null);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == MicRequest)
        {
            var pending = _record;
            _record = null;
            pending?.TrySetResult(grantResults.FirstOrDefault(Permission.Denied) == Permission.Granted);
        }
        if (requestCode == LocalRequest) Engine?.Radar?.Refresh();
    }

    private sealed class AndroidStudioPlatform(Activity activity, WowUIMobileSession session, MobilePlatformHost host) : IStudioPlatformServices
    {
        private readonly Handler _mainHandler = new(Looper.MainLooper!);
        private Action? _frameCompleted;
        public void NotifyFrameCompleted() => _frameCompleted?.Invoke();

        public IClipboard Clipboard => host.Clipboard;

        public Task<bool> LaunchUriAsync(Uri uri)
        {
            try
            {
                var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(uri.AbsoluteUri));
                intent.AddFlags(ActivityFlags.NewTask);
                activity.StartActivity(intent);
                return Task.FromResult(true);
            }
            catch (Exception)
            {
                return Task.FromResult(false);
            }
        }

        public void Post(Action action) => _mainHandler.Post(action);
        public void RequestFrame() => session.RequestRender();
        public bool IsVisible => true;
        public bool PrefersReducedMotion => false;
        public float ViewportWidth => host.CurrentMetrics.LogicalWidth;
        public float ViewportHeight => host.CurrentMetrics.LogicalHeight;
        public float ScaleFactor => host.CurrentMetrics.ScaleFactor;
        public string PlatformName => "Android";
        public string RendererName => session.Backend.BackendName;
        public bool HasBackButton => true;
        public event Action? BackRequested { add { } remove { } }
        public event Action? FrameCompleted
        {
            add => _frameCompleted += value;
            remove => _frameCompleted -= value;
        }
        public IWindowChromeController? Chrome => null;
        public void HideWindow() => activity.MoveTaskToBack(true);
        public void ShowWindow() { }
        public bool MinimizeToBackground { get; set; }
        public void ApplyDarkMode(bool dark)
        {
            if (activity is MainActivity ma) ma.SetBarContrast(dark);
        }
        public void EnableOverlayScrollbar() => session.Pipeline.EnableAutoFadingScrollbars = true;
        public NodeArena? Arena => session.Arena;
        public LayoutStyleTable? LayoutTable => LayoutStyleTable.For(session.Arena);
        public VectorPathTable? VectorPaths => VectorPathTable.For(session.Arena);
        public AnimationController? Animations => session.Pipeline.Animations;
        public TextInputStateTable? TextInputs => TextInputStateTable.For(session.Arena);
        public ITextMeasurer? TextMeasurer => session.Pipeline.TextMeasurer;
        public RenderFramePipeline? Pipeline => session.Pipeline;
        public IDisposable SubscribeWindowState(Action handler) => new StudioCallbackDisposable(() => { });
        public IDisposable SubscribeFocusExit(Action handler) => new StudioCallbackDisposable(() => { });
        public void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider) { }
    }
}

[Service(
    Name = "org.audiorelaysharp.app.AudioService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaPlayback | ForegroundService.TypeMicrophone | ForegroundService.TypeMediaProjection)]
public sealed class AudioService : Service
{
    internal static TaskCompletionSource<bool>? Ready;
    private ForegroundService _types;
    private const string Channel = "relay-active";
    private PowerManager.WakeLock? _wake;
    private Timer? _idle;
    private long _lastBusy;
    private ProjectionCallback? _callback;

    public override IBinder? OnBind(Intent? intent) => null;
    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == "stop" || MainActivity.Engine == null)
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        try
        {
            var manager = (NotificationManager)GetSystemService(NotificationService)!;
            manager.CreateNotificationChannel(new NotificationChannel(Channel, "音频传输", NotificationImportance.Low));
            if (intent?.Action == "pause")
            {
                MainActivity.Engine.SetPaused(!MainActivity.Engine.Paused);
                return StartCommandResult.NotSticky;
            }
            string source = intent?.GetStringExtra("source") ?? "off";
            var notification = NotificationFor(MainActivity.Engine.Paused);
            MainActivity.Engine.PauseChanged -= Refresh;
            MainActivity.Engine.PauseChanged += Refresh;
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                _types |= ForegroundService.TypeMediaPlayback;
                if (source == "monitor") _types |= ForegroundService.TypeMediaProjection;
                else if (source != "off" && OperatingSystem.IsAndroidVersionAtLeast(30)) _types |= ForegroundService.TypeMicrophone;
                StartForeground(42, notification!, _types);
            }
            else StartForeground(42, notification!);
            if (source == "monitor" && MainActivity.AudioBackend!.Projection == null)
            {
                var projectionManager = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
                var data = (OperatingSystem.IsAndroidVersionAtLeast(33) ? intent?.GetParcelableExtra("grant", Java.Lang.Class.FromType(typeof(Intent))) : intent?.GetParcelableExtra("grant")) as Intent ?? throw new InvalidOperationException("缺少系统授权");
                var projection = projectionManager.GetMediaProjection((int)Result.Ok, data)!;
                _callback = new ProjectionCallback();
                projection.RegisterCallback(_callback, new Handler(Looper.MainLooper!));
                MainActivity.AudioBackend.Projection = projection;
            }
            if (_wake == null)
            {
                _wake = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "AudioRelaySharp:Stream");
                _wake?.Acquire();
            }
            _lastBusy = System.Environment.TickCount64;
            _idle ??= new Timer(_ =>
            {
                if (MainActivity.Engine is { } e && (e.Hosting || e.Links.Length > 0)) Interlocked.Exchange(ref _lastBusy, System.Environment.TickCount64);
                else if (System.Environment.TickCount64 - Interlocked.Read(ref _lastBusy) > 15000) StopSelf();
            }, null, 5000, 5000);
            Ready?.TrySetResult(true);
        }
        catch (Exception e) { Ready?.TrySetException(e); StopSelf(); }
        return StartCommandResult.NotSticky;
    }

    private Notification NotificationFor(bool paused)
    {
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable);
        var stop = PendingIntent.GetService(this, 1, new Intent(this, typeof(AudioService)).SetAction("stop"), PendingIntentFlags.Immutable);
        var pause = PendingIntent.GetService(this, 2, new Intent(this, typeof(AudioService)).SetAction("pause"), PendingIntentFlags.Immutable);
        bool en = MainActivity.Engine?.Profile.Read.English == true;
        return new Notification.Builder(this, Channel)
            .SetSmallIcon(paused ? Android.Resource.Drawable.IcMediaPause : Android.Resource.Drawable.IcMediaPlay)!
            .SetContentTitle("AudioRelaySharp")!
            .SetContentText(paused ? (en ? "Audio paused" : "收发声音已暂停") : (en ? "Audio service active" : "音频服务运行中 · 点击返回传输台"))!
            .SetContentIntent(open)!.SetOngoing(true)!.SetOnlyAlertOnce(true)!
            .AddAction(new Notification.Action.Builder((Android.Graphics.Drawables.Icon?)null,
                paused ? (en ? "Resume" : "继续") : (en ? "Pause" : "暂停"), pause).Build())!
            .AddAction(new Notification.Action.Builder((Android.Graphics.Drawables.Icon?)null, en ? "Stop all" : "停止全部", stop).Build())!
            .Build()!;
    }

    private void Refresh(bool paused)
    {
        if (!paused) MainActivity.AudioBackend?.ResumeFocus();
        ((NotificationManager)GetSystemService(NotificationService)!).Notify(42, NotificationFor(paused));
    }

    private sealed class ProjectionCallback : MediaProjection.Callback
    {
        public override void OnStop()
        {
            if (MainActivity.AudioBackend != null) MainActivity.AudioBackend.Projection = null;
            if (MainActivity.Engine is not { } engine) return;
            foreach (var l in engine.Links.Where(l => l.Route?.Source == "monitor")) l.Disconnect();
            if (engine.Profile.Read.HostSource == "monitor") engine.Serve(false);
            engine.Report("系统音频授权已结束");
        }
    }

    public override void OnDestroy()
    {
        _idle?.Dispose();
        if (MainActivity.Engine is { } engine)
        {
            engine.PauseChanged -= Refresh;
            engine.Serve(false);
            engine.SetPaused(false);
            foreach (var l in engine.Links) l.Disconnect();
        }
        if (MainActivity.AudioBackend?.Projection is { } p)
        {
            if (_callback != null) p.UnregisterCallback(_callback);
            p.Stop();
            MainActivity.AudioBackend.Projection = null;
        }
        if (_wake?.IsHeld == true) _wake.Release();
        base.OnDestroy();
    }
}
