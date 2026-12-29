using System.Runtime.InteropServices;
using AwAUI.Platform;

namespace Relay;

// AwAUI desktop backends only notify activation. Check the selected chord
// during push-to-talk, never when idle. Wayland uses paired portal signals.
internal static partial class MicShortcut
{
    public static async Task Hold(IStudioVoice voice, MicGesture gesture, CancellationToken stop)
    {
        using var key = new Trigger(gesture);
        if (!key.Down || stop.IsCancellationRequested || !voice.MicrophoneInUse) return;
        try
        {
            voice.Hold(key, true);
            // A remote snapshot can still say muted until the next UI tick.
            // Do not re-acquire the press if a tray or CLI mute wins.
            while (!stop.IsCancellationRequested && voice.MicrophoneInUse && key.Down)
                await Task.Delay(10, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { voice.Hold(key, false); }
    }

    sealed partial class Trigger : IDisposable
    {
        readonly KeyModifiers mods;
        bool Needs(KeyModifiers mask) => (mods & mask) != 0;
#if WIN32_DESKTOP
        [LibraryImport("user32.dll")]
        private static partial short GetAsyncKeyState(int key);
        static bool Pressed(int code) => GetAsyncKeyState(code) < 0;
        readonly int code;

        public Trigger(MicGesture gesture)
        {
            mods = gesture.Modifiers;
            code = gesture.Key switch
            {
                >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => 'A' + (gesture.Key - PhysicalKey.KeyA),
                >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => '0' + (gesture.Key - PhysicalKey.Digit0),
                >= PhysicalKey.F1 and <= PhysicalKey.F12 => 0x70 + (gesture.Key - PhysicalKey.F1),
                PhysicalKey.Space => 0x20, _ => 0
            };
        }
        public bool Down => code != 0 && Pressed(code)
            && (!Needs(KeyModifiers.Control) || Pressed(0x11))
            && (!Needs(KeyModifiers.Shift) || Pressed(0x10))
            && (!Needs(KeyModifiers.Alt) || Pressed(0x12))
            && (!Needs(KeyModifiers.Meta) || Pressed(0x5b) || Pressed(0x5c));
        public void Dispose() { }
#elif MACOS_DESKTOP
        [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static partial byte CGEventSourceKeyState(int state, ushort key);
        static bool Pressed(ushort code) => CGEventSourceKeyState(0, code) != 0;
        readonly ushort code;

        public Trigger(MicGesture gesture)
        {
            mods = gesture.Modifiers;
            // Carbon virtual key codes in A-Z, 0-9 and F1-F12 order.
            ReadOnlySpan<byte> letters = [0,11,8,2,14,3,5,4,34,38,40,37,46,45,31,35,12,15,1,17,32,9,13,7,16,6];
            ReadOnlySpan<byte> digits = [29,18,19,20,21,23,22,26,28,25];
            ReadOnlySpan<byte> function = [122,120,99,118,96,97,98,100,101,109,103,111];
            code = gesture.Key switch
            {
                >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => letters[gesture.Key - PhysicalKey.KeyA],
                >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => digits[gesture.Key - PhysicalKey.Digit0],
                >= PhysicalKey.F1 and <= PhysicalKey.F12 => function[gesture.Key - PhysicalKey.F1],
                PhysicalKey.Space => 49, _ => ushort.MaxValue
            };
        }
        public bool Down => code != ushort.MaxValue && Pressed(code)
            && (!Needs(KeyModifiers.Control) || Pressed(59) || Pressed(62))
            && (!Needs(KeyModifiers.Shift) || Pressed(56) || Pressed(60))
            && (!Needs(KeyModifiers.Alt) || Pressed(58) || Pressed(61))
            && (!Needs(KeyModifiers.Meta) || Pressed(54) || Pressed(55));
        public void Dispose() { }
#else
        const string Lib = "libX11.so.6";
        [LibraryImport(Lib)] private static partial nint XOpenDisplay(nint name);
        [LibraryImport(Lib)] private static partial int XCloseDisplay(nint display);
        [LibraryImport(Lib)] private static partial byte XKeysymToKeycode(nint display, nuint keysym);
        [LibraryImport(Lib)] private static unsafe partial int XQueryKeymap(nint display, byte* keys);

        // Keep the UI's Xlib connection on the UI thread. Resolve the
        // keysyms once, then query all required keys in one round trip.
        readonly nint display = XOpenDisplay(0);
        readonly byte code;
        readonly (byte Left, byte Right) ctrl, shift, alt, meta;

        public Trigger(MicGesture gesture)
        {
            mods = gesture.Modifiers;
            if (display == 0) return;
            int sym = gesture.Key switch
            {
                >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => 'a' + (gesture.Key - PhysicalKey.KeyA),
                >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => '0' + (gesture.Key - PhysicalKey.Digit0),
                >= PhysicalKey.F1 and <= PhysicalKey.F12 => 0xffbe + (gesture.Key - PhysicalKey.F1),
                PhysicalKey.Space => 0x20, _ => 0
            };
            code = XKeysymToKeycode(display, (nuint)sym);
            ctrl = Pair(KeyModifiers.Control, 0xffe3);
            shift = Pair(KeyModifiers.Shift, 0xffe1);
            alt = Pair(KeyModifiers.Alt, 0xffe9);
            meta = Pair(KeyModifiers.Meta, 0xffeb);
        }

        (byte, byte) Pair(KeyModifiers modifier, nuint left) => !Needs(modifier) ? default :
            (XKeysymToKeycode(display, left), XKeysymToKeycode(display, left + 1));

        public unsafe bool Down
        {
            get
            {
                byte* keys = stackalloc byte[32];
                return code != 0 && XQueryKeymap(display, keys) != 0 && Pressed(code)
                    && Required(KeyModifiers.Control, ctrl) && Required(KeyModifiers.Shift, shift)
                    && Required(KeyModifiers.Alt, alt) && Required(KeyModifiers.Meta, meta);

                bool Pressed(byte c) => c != 0 && (keys[c / 8] & 1 << (c % 8)) != 0;
                bool Required(KeyModifiers mod, (byte Left, byte Right) codes) =>
                    !Needs(mod) || Pressed(codes.Left) || Pressed(codes.Right);
            }
        }

        public void Dispose() { if (display != 0) XCloseDisplay(display); }
#endif
    }
}
