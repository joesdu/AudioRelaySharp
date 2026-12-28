using Relay;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;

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
Directory.CreateDirectory(home);
using var instance = TryClaim(home);
if (instance == null) return 0;
var profile = new Profile(home);
using var engine = new RelayEngine(profile, CreateBackend(() => profile.Read.English));
using var web = new WebAccess(engine);
bool exiting = false;

StudioHost host = new(engine)
{
    Web = web.Set,
#if MACOS_DESKTOP
    Prepare = MacPermissions.Prepare,
#endif
#if WIN32_DESKTOP
    Cable = CableInstaller.Create(profile, engine.Backend, allowDownload: true),
#endif
};

try
{
    if (OperatingSystem.IsWindows()) WasapiBackend.timeBeginPeriod(1);
    try
    {
#if WIN32_DESKTOP
        if (profile.Read.PendingCable16)
        {
            try { CableRoute.ApplyPending(profile, engine.Backend.Devices()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { engine.Report(e.Message); }
        }
#endif
        engine.Start();
        if (profile.Read.Web && engine.Hosting) web.Set(true).GetAwaiter().GetResult();
    }
    catch (Exception e)
    {
        profile.Update(cfg => cfg with { Web = false });
        engine.Report(e.Message);
    }

    var builder = WowUIDesktopApplication.CreateSlimBuilder(args);
    DesktopStudioPlatform.ApplyInitialWindowSize(builder.Window);
    builder.Window.ChromeMode = Studio.CustomTitleBar ? WindowChromeMode.Borderless : WindowChromeMode.System;
    builder.Window.Fonts = Studio.CreateFontOptions();
    builder.Window.UseNativeMacOsTrafficLights = true;
    builder.Window.ConfigureNativeWindow = win =>
    {
        if (OperatingSystem.IsWindows()) DesktopStudioPlatform.ApplyWin32WindowIcon(win.NativeWindowHandle);
    };

    using var app = builder.Build();
    return app.Run(session =>
    {
        var platform = new DesktopStudioPlatform(session);
        host.PlatformServices = platform;
        platform.ApplyDarkMode(profile.Read.Dark);

#if LINUX_DESKTOP
        LinuxDesktop.Mount(host, session, instance.Name);
#endif
        SetupTray(session, platform, profile, engine, host, ref exiting);

        using var studio = new Studio(host);
        session.Mount(studio, ownsComponent: false);

        return session.Run();
    });
}
finally
{
    if (OperatingSystem.IsWindows()) WasapiBackend.timeBeginPeriod(1);
}

static void SetupTray(
    WowUIDesktopSession session,
    DesktopStudioPlatform platform,
    Profile profile,
    RelayEngine engine,
    StudioHost host,
    ref bool exiting)
{
    try
    {
        var tray = session.Platform.SystemTray;
        if (!tray.IsSupported) return;
        tray.SetTooltip("AudioRelaySharp");
        var icon = new byte[32 * 32 * 4];
        int[] heights = [5, 10, 14, 7, 11, 4];
        for (int x = 0; x < 32; x++)
        for (int y = 0; y < 32; y++)
        {
            int p = (y * 32 + x) * 4;
            if (x == 0 || x == 31 || (x - 1) % 5 >= 3 || Math.Abs(y - 16) > heights[(x - 1) / 5]) continue;
            icon[p] = 86; icon[p + 1] = 226; icon[p + 2] = 194; icon[p + 3] = 255;
        }
        tray.SetIcon(new TrayIconImage(32, 32, icon));

        string L(string s) => profile.Read.English ? Words.En(s) : s;
        tray.SetMenu(
        [
            TrayMenuItem.Action("open", L("打开传输台")),
            TrayMenuItem.Action("mute", L("全部静音")),
            TrayMenuItem.Action("unmute", L("恢复声音")),
            TrayMenuItem.Action("disconnect", L("断开全部连接")),
            TrayMenuItem.Separator(),
            TrayMenuItem.Action("exit", L("退出"))
        ]);

        bool localExiting = exiting;
        tray.Clicked += _ => session.Dispatcher.Post(() => platform.ShowWindow());
        tray.MenuItemActivated += id => session.Dispatcher.Post(() =>
        {
            switch (id)
            {
                case "open": platform.ShowWindow(); break;
                case "mute": engine.SetPaused(true); break;
                case "unmute": engine.SetPaused(false); break;
                case "disconnect":
                    foreach (var l in engine.Links) l.Disconnect();
                    break;
                case "exit":
                    localExiting = true;
                    session.Window.RequestClose();
                    break;
            }
        });
        if (tray.Show())
        {
            host.TrayAvailable = true;
            session.Closing += e =>
            {
                if (profile.Read.Tray && !localExiting && e.Reason == WindowCloseReason.User)
                {
                    e.Cancel = true;
                    platform.HideWindow();
                }
            };
        }
    }
    catch (Exception e) { engine.Report("托盘不可用 · " + e.Message); }
}

static FileStream? TryClaim(string home)
{
    string path = Path.Combine(home, "instance.lock");
    try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
    catch (IOException) when (File.Exists(path))
    {
#if LINUX_DESKTOP
        if (LinuxDesktop.RequestActivation(path)) return null;
#endif
        Console.Error.WriteLine("AudioRelaySharp is already running. Check the system tray.");
        return null;
    }
}
