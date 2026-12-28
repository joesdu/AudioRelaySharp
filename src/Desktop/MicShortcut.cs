using System.Runtime.InteropServices;

namespace Relay;

// AwAUI registers the global shortcut. It only signals activation, so check
// the trigger key while a press is in progress, never when the mic is idle.
// A missing API or denied permission fails closed. No keyboard hooks.
internal static partial class MicShortcut
{
    public static async Task Hold(VoiceControl voice, CancellationToken stop)
    {
        using var key = new Trigger();
        if (!key.Down || stop.IsCancellationRequested || !voice.MicrophoneInUse) return;
        try
        {
            voice.Hold(key, true);
            while (!stop.IsCancellationRequested && voice.MicrophoneInUse && !voice.Muted && key.Down)
                await Task.Delay(10, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { voice.Hold(key, false); }
    }

    sealed partial class Trigger : IDisposable
    {
#if WIN32_DESKTOP
        [LibraryImport("user32.dll")]
        private static partial short GetAsyncKeyState(int key);
        public bool Down => GetAsyncKeyState('M') < 0;
        public void Dispose() { }
#elif MACOS_DESKTOP
        [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static partial byte CGEventSourceKeyState(int state, ushort key);
        public bool Down => CGEventSourceKeyState(0, 0x2e) != 0;
        public void Dispose() { }
#else
        // A separate connection avoids accessing the UI's X11 display on a
        // worker. The X server reports 256 bits. Only the M bit is tested.
        const string Lib = "libX11.so.6";
        [LibraryImport(Lib)] private static partial nint XOpenDisplay(nint name);
        [LibraryImport(Lib)] private static partial int XCloseDisplay(nint display);
        [LibraryImport(Lib)] private static partial byte XKeysymToKeycode(nint display, nuint keysym);
        [LibraryImport(Lib)] private static unsafe partial int XQueryKeymap(nint display, byte* keys);

        readonly nint display = XOpenDisplay(0);
        readonly byte code;

        public Trigger()
        {
            if (display != 0) code = XKeysymToKeycode(display, 'm');
        }

        public unsafe bool Down
        {
            get
            {
                byte* keys = stackalloc byte[32];
                return code != 0 && XQueryKeymap(display, keys) != 0 && (keys[code / 8] & 1 << (code % 8)) != 0;
            }
        }

        public void Dispose() { if (display != 0) XCloseDisplay(display); }
#endif
    }
}
