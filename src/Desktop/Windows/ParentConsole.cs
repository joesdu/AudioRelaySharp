using System.Runtime.InteropServices;
using System.Text;

namespace Relay;

// Keep the GUI subsystem for double-click launches. Attach only when
// explicitly running a console command. Preserve redirected standard handles.
internal static partial class ParentConsole
{
    [LibraryImport("kernel32")] private static partial int AttachConsole(uint process);
    [LibraryImport("kernel32")] private static partial nint GetStdHandle(int handle);
    [LibraryImport("kernel32")] private static partial int GetConsoleMode(nint handle, out uint mode);
    [LibraryImport("kernel32")] private static partial int SetConsoleMode(nint handle, uint mode);

    public static void Attach()
    {
        if (GetStdHandle(-11) is 0 or -1) AttachConsole(uint.MaxValue);
        var output = GetStdHandle(-11);
        if (GetConsoleMode(output, out uint mode) != 0 && SetConsoleMode(output, mode | 4) == 0)
            Environment.SetEnvironmentVariable("TERM", "dumb");
        Console.OutputEncoding = new UTF8Encoding(false);
    }
}
