using AwAUI.Platform;
using AwAUI.UI;

namespace Relay;

internal static class LinuxDesktop
{
    public static void Mount(StudioHost host, Window window)
    {
        var handle = window.TryGetPlatformHandle();
        if (handle is { HandleDescriptor: "XID" })
            host.BindCaption = new X11Caption(window).Bind;
        else if (handle is { HandleDescriptor: "wl_surface" })
            host.WaylandKeys = new WaylandKeys();

        // niri has no traditional minimized state. Launching the window
        // again restores it over the same per-profile activation pipe.
        host.MinimizeToBackground = handle is { HandleDescriptor: "wl_surface" } &&
            Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Split(':')
                .Contains("niri", StringComparer.OrdinalIgnoreCase) == true;
    }
}
