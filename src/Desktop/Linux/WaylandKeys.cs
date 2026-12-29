namespace Relay;

// On a Wayland session the portal is always tried first. Desktop detection
// only preselects the format of an optional, user-installed binding.
internal sealed class WaylandKeys : IWaylandKeys
{
    public string[] Choices { get; } = ["GNOME", "KDE Plasma", "Hyprland (Lua)", "Hyprland", "niri",
        "niri (press/release)", "Sway", "Xfce / labwc", "Xfce / Wayfire", "Other"];
    public string Desktop { get; } = Detect();

    static string Detect()
    {
        static bool Set(string name) => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name));
        var desktop = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") + ":" +
            Environment.GetEnvironmentVariable("XDG_SESSION_DESKTOP")).Split(':');
        bool Is(string name) => desktop.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (Is("niri") || Set("NIRI_SOCKET")) return "niri";
        if (Is("sway") || Set("SWAYSOCK")) return "Sway";
        if (Is("Hyprland") || Set("HYPRLAND_INSTANCE_SIGNATURE")) return "Hyprland (Lua)";
        if (Is("wayfire") || Set("WAYFIRE_SOCKET")) return "Xfce / Wayfire";
        if (Is("labwc") || Set("LABWC_PID") || Is("XFCE")) return "Xfce / labwc";
        if (Is("KDE") || Is("plasma")) return "KDE Plasma";
        if (Is("GNOME")) return "GNOME";
        return "Other";
    }

    public IShortcutPortal Bind(MicGesture gesture, bool english, bool interactive, Action<bool> press,
        Action<ShortcutState> change) => new ShortcutPortal(gesture, english, interactive, press, change);

    public string Binding(string desktop, MicGesture key, bool portal)
    {
        if (!key.Valid) throw new ArgumentException(nameof(key));
        // All command text is built from enum values. Do not substitute
        // translated trigger descriptions or arbitrary config-file strings.
        string command = "audiorelaysharp-cli shortcut ";
        string token = key.Stored;
        string down = command + "down " + token, up = command + "up " + token, toggle = command + "toggle " + token;
        string sym = key.XkbKey;
        switch (desktop)
        {
            case "niri" or "niri (press/release)":
                string chord = key.Keys("Ctrl+", "Alt+", "Shift+", "Super+") + sym;
                string Spawn(string action) => $"spawn \"audiorelaysharp-cli\" \"shortcut\" \"{action}\" \"{token}\";";
                return desktop == "niri"
                    ? $"{chord} repeat=false {{ {Spawn("toggle")} }}"
                    : $"{chord} {{\n    press {{ {Spawn("down")} }}\n    release {{ {Spawn("up")} }}\n}}";
            case "Sway":
                string sway = key.Keys("Ctrl+", "Mod1+", "Shift+", "Mod4+") + sym;
                return $"bindsym --no-repeat {sway} exec {down}\nbindsym --release {sway} exec {up}";
            case "Hyprland":
                string mods = key.Keys("CTRL ", "ALT ", "SHIFT ", "SUPER ").TrimEnd();
                string pattern = $"{mods}, {sym}, ";
                return portal ? $"bind = {pattern}global, {ShortcutPortal.Global}"
                    : $"bind = {pattern}exec, {down}\nbindr = {pattern}exec, {up}";
            case "Hyprland (Lua)":
                string lua = key.Keys("CTRL + ", "ALT + ", "SHIFT + ", "SUPER + ") + sym;
                return portal ? $"hl.bind(\"{lua}\", hl.dsp.global(\"{ShortcutPortal.Global}\"))"
                    : $"hl.bind(\"{lua}\", hl.dsp.exec_cmd(\"{down}\"))\n" +
                      $"hl.bind(\"{lua}\", hl.dsp.exec_cmd(\"{up}\"), {{ release = true }})";
            case "Xfce / Wayfire":
                string wf = key.Keys("<ctrl> ", "<alt> ", "<shift> ", "<super> ") + "KEY_" + sym.ToUpperInvariant();
                return $"binding_ars_down = {wf}\ncommand_ars_down = {down}\n" +
                    $"release_binding_ars_up = {wf}\ncommand_ars_up = {up}";
            case "Xfce / labwc":
                // labwc only dispatches the first matching keybind. Two
                // independent entries for the same chord would strand a hold.
                string lab = key.Keys("C-", "A-", "S-", "W-") + sym;
                return $"<keybind key=\"{lab}\" onRelease=\"yes\">\n" +
                    $"    <action name=\"Execute\" command=\"{toggle}\" />\n</keybind>";
            default: return toggle;
        }
    }
}
