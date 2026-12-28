using WowUI.Desktop;
using WowUI.Platform.Abstractions;

namespace Relay;

internal static class LinuxDesktop
{
    public static void Mount(StudioHost host, WowUIDesktopSession session, string lockPath)
    {
        var window = session.Window;
        var dispatcher = session.Dispatcher;
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(Path.GetDirectoryName(lockPath)!, Path.GetFileName(lockPath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Attributes
            };
            watcher.Changed += (_, _) => dispatcher.Post(() =>
            {
                if (!window.IsVisible || window.IsMinimized)
                {
                    window.Restore();
                    window.TryActivate();
                }
            });
            watcher.Error += (_, _) => dispatcher.Post(() =>
            {
                host.MinimizeToBackground = false;
                if (!window.IsVisible)
                {
                    window.Restore();
                    window.TryActivate();
                }
            });
            watcher.EnableRaisingEvents = true;
            window.Destroying += () => watcher.Dispose();

            var desktops = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Split(':');
            host.MinimizeToBackground = desktops?.Contains("niri", StringComparer.OrdinalIgnoreCase) == true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
        }
    }

    public static bool RequestActivation(string lockPath)
    {
        try
        {
            File.SetLastWriteTimeUtc(lockPath, DateTime.UtcNow);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
