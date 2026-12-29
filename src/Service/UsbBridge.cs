using System.Diagnostics;

namespace Relay;

// USB debugging is optional. Only an explicitly authorized, USB-connected
// target can be used. Never run a shell, replace another mapping, or change
// Android's debugging or audio permissions.
public static class UsbBridge
{
    static string Executable()
    {
        string adb = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        foreach (string variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            if (Environment.GetEnvironmentVariable(variable) is { } sdk)
                paths = [Path.Combine(sdk, "platform-tools"), .. paths];
        foreach (string dir in paths)
        {
            if (!Path.IsPathFullyQualified(dir)) continue;
            var path = Path.Combine(dir, adb);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("找不到 adb，请安装 Android SDK Platform-Tools 并添加到 PATH。");
    }

    public static Task<string> Command(string[] args, int port, CancellationToken token) =>
        Run(args, port, parts => Exec(parts, token));

    static async Task<string> Exec(string[] args, CancellationToken token)
    {
        var info = new ProcessStartInfo(Executable())
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("无法启动 adb");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new IOException((await stderr).Trim());
            return await stdout;
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            throw;
        }
    }

    internal static async Task<string> Run(string[] args, int port, Func<string[], Task<string>> adb)
    {
        if (args is not (["list"] or ["on" or "off"] or ["on" or "off", _]) || port is < 1 or > 65535)
            throw new ArgumentException("Use usb list or usb on|off [SERIAL].");
        var targets = (await adb(["devices", "-l"])).Split('\n')
            .Select(s => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length >= 2 && p[1] == "device" && !p[0].StartsWith("emulator-", StringComparison.Ordinal)
                && p[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                && !p[0].Contains("_adb-tls-", StringComparison.Ordinal)).ToArray();
        if (targets.Length == 0) throw new InvalidOperationException("未找到已授权的 USB 设备，请连接数据线并在手机上确认 USB 调试。");
        if (args[0] == "list") return string.Join('\n', targets.Select(p => string.Join(" ", p)));
        var selected = targets.Where(p => args.Length == 1 || p[0] == args[1]).ToArray();
        if (selected.Length != 1) throw new InvalidOperationException("请用 usb list 确认设备序列号。");
        string serial = selected[0][0], remote = $"tcp:{Config.DefaultPort}", local = $"tcp:{port}";
        var existing = (await adb(["-s", serial, "reverse", "--list"])).Split('\n')
            .Select(s => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length >= 2 && p[^2] == remote);
        if (existing != null && existing[^1] != local) throw new IOException("USB 端口已被其他转发占用。");
        if (args[0] == "on")
        {
            if (existing == null) await adb(["-s", serial, "reverse", "--no-rebind", remote, local]);
            return $"USB · {serial} → 127.0.0.1:{Config.DefaultPort} (TCP)";
        }
        if (existing != null) await adb(["-s", serial, "reverse", "--remove", remote]);
        return $"USB · {serial} · off";
    }
}
