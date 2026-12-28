using WowUI.Core;

namespace Relay;

internal sealed class ThemePicker(Func<string, string> translate, StudioMotion motion)
{
    private static StudioNode D(string cls, params StudioNode?[] nodes) => StudioNode.Div(cls, nodes);
    private StudioNode T(string name, string cls) => StudioNode.TextNode(translate(name), cls);

    public StudioNode Toggle(string title, bool on, Action<bool> change)
    {
        var toggle = StudioNode.Button(
            on ? "toggle short checked" : "toggle short",
            () => change(!on),
            T(title, "strong"),
            D("track", D("knob")));
        toggle.AriaLabel = translate(title);
        toggle.AriaChecked = on;
        return toggle;
    }

    public static int Columns(double width) => width switch
    {
        >= 706 => 6,
        > 0 and < 355 => 2,
        _ => 3
    };

    public StudioNode Gallery(int columns, Action<string> choose, Action<bool> setDark)
    {
        var grid = D("palettes");
        grid.Role = SemanticsRole.Group;
        grid.AriaLabel = translate("主题颜色");
        for (int i = 0; i < StudioTheme.All.Length; i += columns)
        {
            var row = D("palette-row");
            foreach (var theme in StudioTheme.All.Slice(i, Math.Min(columns, StudioTheme.All.Length - i)))
                row.Add(Tile(theme, choose));
            grid.Add(row);
        }
        return D("col gallery", D("split", T("主题颜色", "h2"), Toggle("深色模式", motion.Dark, setDark)), grid);
    }

    private StudioNode Tile(StudioTheme item, Action<string> choose)
    {
        bool active = item == motion.Theme;
        var tile = StudioNode.Button(
            "swatch tile-" + item.Key + (active ? " selected" : ""),
            () => { if (!active) choose(item.Key); },
            D("swatch-label", T(item.Name, "strong"), D("swatch-badge", D("swatch-tick"))),
            motion.Preview(item));
        tile.Key = item.Key;
        tile.Role = SemanticsRole.RadioButton;
        tile.AriaLabel = translate(item.Name);
        tile.AriaChecked = active;
        return tile;
    }
}
