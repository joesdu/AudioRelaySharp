using AwAUI.Platform;

namespace Relay;

// Store the physical key and platform-neutral modifiers. Display symbols,
// portal accelerators and compositor config all derive from the same value.
public readonly record struct MicGesture(PhysicalKey Key, KeyModifiers Modifiers)
{
    const KeyModifiers Allowed = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta;
    public static MicGesture Default => new(PhysicalKey.KeyM, KeyModifiers.Control | KeyModifiers.Alt);

    public bool Valid => (Modifiers & ~Allowed) == 0 &&
        (Key is >= PhysicalKey.F1 and <= PhysicalKey.F12 ||
        (Key is >= PhysicalKey.KeyA and <= PhysicalKey.Digit9 or PhysicalKey.Space &&
            (Modifiers & ~KeyModifiers.Shift) != 0));

    public GlobalHotKeyGesture Gesture => new(Key, Modifiers);
    public string Stored => Gesture.ToString();

    public static bool TryRead(string? text, out MicGesture result)
    {
        result = default;
        if (text is not { Length: > 0 and < 64 }) return false;
        var parts = text.Split('+');
        KeyModifiers mods = 0;
        foreach (var token in parts.AsSpan(0, parts.Length - 1))
        {
            var flag = token switch
            {
                "Control" => KeyModifiers.Control, "Alt" => KeyModifiers.Alt,
                "Shift" => KeyModifiers.Shift, "Meta" => KeyModifiers.Meta, _ => KeyModifiers.None
            };
            if (flag == 0 || (mods & flag) != 0) return false;
            mods |= flag;
        }
        if (!Enum.TryParse<PhysicalKey>(parts[^1], out var key) || key.ToString() != parts[^1]) return false;
        var gesture = new MicGesture(key, mods);
        if (!gesture.Valid || text != gesture.Stored) return false;
        result = gesture;
        return true;
    }

    public static KeyModifiers Modifier(PhysicalKey key) => key switch
    {
        PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight => KeyModifiers.Shift,
        PhysicalKey.ControlLeft or PhysicalKey.ControlRight => KeyModifiers.Control,
        PhysicalKey.AltLeft or PhysicalKey.AltRight => KeyModifiers.Alt,
        PhysicalKey.MetaLeft or PhysicalKey.MetaRight => KeyModifiers.Meta,
        _ => KeyModifiers.None
    };

    public bool ReleasedBy(PhysicalKey key) => key == Key || (Modifiers & Modifier(key)) != 0;
    public string KeyName => Key switch
    {
        >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => ((char)('A' + (Key - PhysicalKey.KeyA))).ToString(),
        >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => ((char)('0' + (Key - PhysicalKey.Digit0))).ToString(),
        PhysicalKey.Unknown => "", _ => Key.ToString()
    };

    public string Keys(string control, string alt, string shift, string meta) =>
        ((Modifiers & KeyModifiers.Control) != 0 ? control : "") +
        ((Modifiers & KeyModifiers.Alt) != 0 ? alt : "") +
        ((Modifiers & KeyModifiers.Shift) != 0 ? shift : "") +
        ((Modifiers & KeyModifiers.Meta) != 0 ? meta : "");

    public string Label(bool mac, bool win) => (mac ? Keys("⌃", "⌥", "⇧", "⌘") :
        Keys("Ctrl+", "Alt+", "Shift+", win ? "Win+" : "Super+")) + KeyName;

    public string XkbKey => Key is >= PhysicalKey.F1 and <= PhysicalKey.F12 ? KeyName : KeyName.ToLowerInvariant();
    public string Portal => Keys("CTRL+", "ALT+", "SHIFT+", "LOGO+") + XkbKey;
}

public enum ShortcutScope { Disabled, Pending, Global, Occupied, Local, Rejected, Unassigned, Lost }

public readonly record struct ShortcutState(ShortcutScope Scope, string? Trigger = null, bool Configurable = false);

public interface IShortcutPortal : IDisposable
{
    void Configure();
}

public interface IWaylandKeys
{
    string Desktop { get; }
    IShortcutPortal Bind(MicGesture gesture, bool english, bool interactive, Action<bool> press, Action<ShortcutState> change);
    string[] Choices { get; }
    string Binding(string desktop, MicGesture gesture, bool portal);
}
