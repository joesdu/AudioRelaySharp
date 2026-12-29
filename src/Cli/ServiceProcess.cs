using System.Runtime.InteropServices;

namespace Relay;

internal static partial class ServiceProcess
{
    // A GUI launcher or a terminal may end its process group after the window
    // exits. A detached service has its own session. The GUI lease decides
    // whether the service should exit, even on a crash.
    [LibraryImport("libc")]
    private static partial int setsid();
    public static void Detach() => setsid();
}
