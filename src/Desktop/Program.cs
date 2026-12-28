using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using Relay;
#if WIN32_DESKTOP
using PlatformRenderer = AwAUI.Rhi.D3D11.D3D11Renderer;
#elif !MACOS_DESKTOP
using PlatformRenderer = AwAUI.Rhi.Gles.GlesRenderer;
#endif

static IAudioBackend CreateBackend(Func<bool>? english = null)
{
#if MACOS_DESKTOP
    if (OperatingSystem.IsMacOSVersionAtLeast(15)) return new CoreAudioBackend();
    throw new PlatformNotSupportedException("AudioRelaySharp requires macOS 15 or later.");
#elif LINUX_DESKTOP
    return LinuxAudio.Create();
#else
    if (OperatingSystem.IsWindows()) return new WasapiBackend(english);
    throw new PlatformNotSupportedException("WASAPI requires Windows.");
#endif
}

#if WIN32_DESKTOP
if (args.Length != 0 && !args[0].StartsWith("--install-", StringComparison.Ordinal)) ParentConsole.Attach();
#endif
if (args.FirstOrDefault() is "--help" or "-h" or "help")
{
    Console.WriteLine(AudioService.Help);
    return 0;
}
if (args.FirstOrDefault() == "--version")
{
    string mode = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT";
    Console.WriteLine($"AudioRelaySharp {typeof(Studio).Assembly.GetName().Version?.ToString(3)} " +
        $"{Studio.RuntimeLabel} · {mode} {Environment.Version} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    return 0;
}
if (args.FirstOrDefault() == "--check-rtc")
{
    try { return BrowserRtc.CheckLibrary(); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
}
if (args.FirstOrDefault() == "--check-opus")
{
    try { return Diagnostics.OpusCheck(); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
}
if (args.FirstOrDefault() == "--check-local")
{
    try
    {
#if MACOS_DESKTOP
        var unit = AudioUnit.Create();
        AudioHardware.Check(AudioUnit.AudioComponentInstanceDispose(unit), "close AUHAL");
        Console.WriteLine($"Core Audio · AUHAL available, {AudioHardware.Endpoints().Count} hardware routes");
#endif
        return Diagnostics.LocalCheck();
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
}
#if LINUX_DESKTOP
if (args.FirstOrDefault() is "--check-pipewire" or "--check-pulse")
{
    var quality = args.FirstOrDefault(a => a.StartsWith("--opus=", StringComparison.Ordinal));
    EncodingMode mode = args.Contains("--opus") ? AudioQuality.Default : EncodingMode.Pcm;
    if (quality != null)
    {
        if (!int.TryParse(quality.AsSpan(7), out int rate) ||
            !AudioQuality.TryFromKbps(rate, out mode) || mode == EncodingMode.Pcm)
        {
            Console.Error.WriteLine("Unknown Opus bitrate");
            return 2;
        }
    }
    var buffer = args.FirstOrDefault(a => a.StartsWith("--buffer=", StringComparison.Ordinal));
    int bufferMs = PlaybackBuffer.LowLatencyMs;
    if (buffer != null && (!int.TryParse(buffer.AsSpan(9), out bufferMs) ||
        bufferMs is < 0 or > PlaybackBuffer.Maximum || bufferMs % PlaybackBuffer.Step != 0))
    {
        Console.Error.WriteLine("Use --buffer=0 for automatic, or 5–200 in steps of 5 ms.");
        return 2;
    }
    int duration = 5;
    if (args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) &&
        (!int.TryParse(args[1], out duration) || duration < 1))
    {
        Console.Error.WriteLine("Expected a positive duration in seconds.");
        return 2;
    }
    IAudioBackend backend = args[0] == "--check-pulse" ? new PulseAudioBackend() : new PipeWireBackend();
    return Diagnostics.LinuxCheck(backend, duration, mode, bufferMs,
        args.Contains("--tcp") ? TransportMode.Tcp : TransportMode.Auto);
}
#endif
if (OperatingSystem.IsWindows() && args.FirstOrDefault() == "--check-wasapi")
{
    WasapiBackend.timeBeginPeriod(1);
    try { return Diagnostics.WindowsCheck(); }
    finally { WasapiBackend.timeEndPeriod(1); }
}
if (args.FirstOrDefault() == "--devices")
{
    try
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var backend = CreateBackend();
        foreach (var d in backend.Devices())
            Console.WriteLine($"{(d.Capture ? "IN " : "OUT")} {d.Id}   {d.Name}");
        return 0;
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
}

string home = Environment.GetEnvironmentVariable("ARS_PROFILE") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "AudioRelaySharp");
#if WIN32_DESKTOP
if (args.FirstOrDefault() is "--install-vb-cable" or "--check-vb-cable")
{
    try
    {
        if (args[0] == "--check-vb-cable")
            return CablePackage.RunAsync(_ => { }, download: false, verifyOnly: true).GetAwaiter().GetResult();
        Directory.CreateDirectory(home);
        using var claim = TryClaim(home);
        if (claim == null) return (int)CableStatus.Busy;
        var settings = new Profile(home);
        using var certificate = settings.Certificate;
        var setup = CableInstaller.Create(settings, CreateBackend(), allowDownload: false);
        var result = setup.InstallAsync(_ => { }).GetAwaiter().GetResult();
        return (int)result.Status;
    }
    catch (Exception e) { Console.Error.WriteLine(e.Message); return (int)CableStatus.Failed; }
}
#endif
bool serve = args.FirstOrDefault() == "serve";
bool tui = args.FirstOrDefault() == "tui";
if (!serve && !tui && args.Length > 0 && (!args[0].StartsWith('-') || args[0] == "--json"))
{
    bool json = args.Contains("--json");
    var command = args.Where(x => x != "--json").ToArray();
    if (json || command is not ["gui"]) return Terminal.Command(home, command, json);
}
Directory.CreateDirectory(home);
using var instance = TryClaim(home, activate: false);
if (instance == null)
{
    if (serve) { Console.Error.WriteLine("This profile already has a running service."); return 1; }
    if (tui) return Terminal.RunAsync(home, CancellationToken.None).GetAwaiter().GetResult();
    try
    {
        var activated = LocalControl.SendAsync(home, ["gui"], CancellationToken.None).GetAwaiter().GetResult();
        if (activated.Ok) return 0;
        Console.Error.WriteLine(Terminal.Plain(activated.Text));
        return 1;
    }
    catch (IOException) { }
#if LINUX_DESKTOP
    if (LinuxDesktop.RequestActivation(Path.Combine(home, "instance.lock"))) return 0;
#endif
    Console.Error.WriteLine("This profile is already open. Check the system tray.");
    return 1;
}
var profile = new Profile(home);
bool local = Environment.GetEnvironmentVariable("ARS_LOCAL_ONLY") == "1";
using var engine = new RelayEngine(profile, CreateBackend(() => profile.Read.English), loopbackOnly: local);
using var web = new WebAccess(engine);
TrayIcon? tray = null;
using var lifetime = new DesktopLifetime(serve, tui);
StudioHost host = null!;
host = new StudioHost(engine)
{
    MountWindow = Mount, Web = web.Set, Background = serve,
    Usb = command => UsbBridge.Command([command], profile.Read.Port, CancellationToken.None),
#if MACOS_DESKTOP
    Prepare = MacPermissions.Prepare,
#endif
#if WIN32_DESKTOP
    Cable = CableInstaller.Create(profile, engine.Backend, allowDownload: true),
#endif
};
var service = new AudioService(engine, web.Set)
{
    Activate = lifetime.Show, Shutdown = lifetime.Quit, Prepare = host.Prepare,
    InstallCable = host.Cable == null ? null : () => host.Cable.InstallAsync(_ => { })
};
try
{
    if (OperatingSystem.IsWindows()) WasapiBackend.timeBeginPeriod(1);
    try
    {
#if WIN32_DESKTOP
        // Complete a pending driver install before an auto-started host can accept requests.
        if (profile.Read.PendingCable16)
        {
            try { CableRoute.ApplyPending(profile, engine.Backend.Devices()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { engine.Report(e.Message); }
        }
#endif
        service.StartAsync().GetAwaiter().GetResult();
    }
    catch (Exception e)
    {
        profile.Update(cfg=>cfg with { Web = false });
        engine.Report(e.Message);
    }
    using var control = new LocalControl(service);
    if (serve && args.Length > 1)
    {
        var reply = service.ExecuteAsync(args[1..], lifetime.Token).GetAwaiter().GetResult();
        Console.WriteLine(Terminal.Plain(reply.Text));
        if (!reply.Ok) return 1;
    }
    if ((serve || tui) && !lifetime.WaitForGui(home, service, out int code)) return code;
    if (serve || tui || args.FirstOrDefault() == "gui") args = [];
#if MACOS_DESKTOP
    // Let AwAUI's AppKit host choose Metal or the requested software backend.
    return AwAppBuilder.Create().ConfigureFonts(StudioApp.RegisterFallback).RunApplication(new StudioApp(host), args);
#else
    using var renderer = VulkanFirstRenderer.Create(static () => PlatformRenderer.CreateDeferred(),
        !DesktopPlatform.IsGpuRendererEnabled || AppLaunchOptions.SoftwareRendererRequested);
    using var windowIcon = LoadWindowIcon();
    return AwAppBuilder.Create().UseRenderer(renderer).ConfigureFonts(StudioApp.RegisterFallback)
#if LINUX_DESKTOP
        .UseClientSideWindowDecorations().UseAppId("AudioRelaySharp")
#endif
        .UseWindow(options => options.Icon = windowIcon)
        .ConfigureHost((ui, context) => LogRenderer(ui, renderer, context.Platform.Name))
        .RunApplication(new StudioApp(host), args);
#endif
}
finally
{
    tray?.Dispose();
    if (OperatingSystem.IsWindows()) WasapiBackend.timeEndPeriod(1);
}

#if !MACOS_DESKTOP
static Bitmap LoadWindowIcon()
{
    using var stream = typeof(Program).Assembly.GetManifestResourceStream("Relay.Window.png")!;
    var bytes = new byte[stream.Length];
    stream.ReadExactly(bytes);
    return AwAUI.Imaging.PngCodec.Decode(bytes);
}

static void LogRenderer(UIHost ui, RenderBackend renderer, string platform)
{
    if (!OperatingSystem.IsLinux()) return;
    string? path = Environment.GetEnvironmentVariable("AWAUI_LINUX_LOG");
    bool debug = Environment.GetEnvironmentVariable("AWAUI_X11_DEBUG") == "1";
    if (string.IsNullOrWhiteSpace(path) && !debug) return;
    var device = renderer.GetFeature<AwAUI.Rhi.Vulkan.VulkanRenderBackend>()?.Device;
    string message = $"[{DateTime.UtcNow:O}] [AudioRelaySharp] renderer: {ui.BackendName} backend: {platform}";
    if (device != null) message += $" device '{device.Name}'";
    if (renderer is VulkanFirstRenderer { FallbackReason: { } reason }) message += $" (Vulkan unavailable: {reason})";
    if (debug) Console.Error.WriteLine(message);
    if (string.IsNullOrWhiteSpace(path)) return;
    try { File.AppendAllText(path, message + Environment.NewLine); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
}

#endif

void Mount(Window win)
{
    lifetime.Mount(win);
#if LINUX_DESKTOP
    if (win.TryGetPlatformHandle() is { HandleDescriptor: "XID" })
#endif
        host.HoldShortcut = MicShortcut.Hold;
    if (serve)
        win.ClosingRequested += e => { if (!lifetime.Exiting) { e.Cancel = true; win.Hide(); } };
#if LINUX_DESKTOP
    LinuxDesktop.Mount(host, win, instance.Name);
#endif
    try
    {
        var provider = Application.Current!.Platform.Tray;
        if (!provider.IsSupported || tray != null) return;
        tray = provider.Create();
        tray.Title = tray.ToolTip = "AudioRelaySharp";
        var icon = new byte[32 * 32 * 4];
        int[] heights = [5,10,14,7,11,4];
        for (int x = 0; x < 32; x++)
        for (int y = 0; y < 32; y++)
        {
            int p = (y * 32 + x)*4;
            if (x == 0 || x == 31 || (x-1)%5 >= 3 || Math.Abs(y - 16) > heights[(x-1)/5]) continue;
            icon[p] = 86; icon[p+1] = 226; icon[p+2] = 194; icon[p+3] = 255;
        }
        tray.Icon = Bitmap.FromRgbaUnpremultiplied(icon, new PixelSize(32,32));
        void Show() { if (!win.IsVisible) win.Show(); win.Activate(); }
        tray.Clicked += Show;
        var menu = new NativeMenu();
        string L(string s) => profile.Read.English ? Words.En(s) : s;
        menu.Items.Add(new NativeMenuItem(L("打开传输台"),Show));
        menu.Items.Add(new NativeMenuItem(L("切换麦克风静音"), () =>
        {
            if (!profile.Read.PushToTalk || !engine.Voice.Muted) engine.Voice.Mute();
        }));
        menu.Items.Add(new NativeMenuItem(L("全部静音"),()=> engine.SetPaused(true)));
        menu.Items.Add(new NativeMenuItem(L("恢复声音"),()=> engine.SetPaused(false)));
        menu.Items.Add(new NativeMenuItem(L("断开全部连接"),()=> { foreach (var l in engine.Links) l.Disconnect(); }));
        menu.Items.Add(NativeMenuItem.Separator());
        menu.Items.Add(new NativeMenuItem(L("退出"),lifetime.Quit));
        tray.Menu = menu;
        tray.IsVisible = true;
        host.TrayAvailable = true;
        win.ClosingRequested += e =>
        {
            if (profile.Read.Tray && !lifetime.Exiting && !e.IsProgrammatic) { e.Cancel = true; win.Hide(); }
        };
    }
    catch (Exception e) { engine.Report("托盘不可用 · " + e.Message); }
}


static FileStream? TryClaim(string home, bool activate = true)
{
    string path = Path.Combine(home,"instance.lock");
    try { return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
    catch (IOException) when (File.Exists(path))
    {
        if (!activate) return null;
#if LINUX_DESKTOP
        if (LinuxDesktop.RequestActivation(path)) return null;
#endif
        Console.Error.WriteLine("AudioRelaySharp is already running. Check the system tray.");
        return null;
    }
}
