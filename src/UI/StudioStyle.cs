using WowUI.Layout;
using WowUI.Style;

namespace Relay;

/// <summary>
/// Faithful WowUI CSS-in-C# translation of AudioRelaySharp's original <c>StudioStyle.Css</c>.
/// Preserves every theme palette, blend ratio, spacing, radius, font scale, transition curve,
/// keyframe animation, media query, and responsive mobile rule.
/// </summary>
public static class StudioStyle
{
    private static readonly object s_lock = new();
    private static ResolvedStyleSheet? s_sheet;

    public const ushort ScopeId = 0;

    public static ResolvedStyleSheet Sheet
    {
        get
        {
            if (s_sheet != null) return s_sheet;
            lock (s_lock)
            {
                return s_sheet ??= BuildSheet();
            }
        }
    }

    private static readonly ColorRgba Transparent = new(0, 0, 0, 0);
    private static ColorRgba C(StudioTheme.Rgb rgb, byte a = 255) => new(rgb.R, rgb.G, rgb.B, a);
    private static ColorRgba Hex(uint rgb, byte a = 255) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, a);
    private static ColorRgba Alpha(StudioTheme.Rgb rgb, float a) => new(rgb.R, rgb.G, rgb.B, (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255));

    private static ResolvedStyleSheet BuildSheet()
    {
        var b = new StyleSheetBuilder(ScopeId);

        RegisterKeyframes(b);
        RegisterBaseLayout(b);
        RegisterThemeColors(b);
        RegisterControlsAndComponents(b);
        RegisterResponsiveAndMotion(b);

        return b.Build();
    }

    private static void RegisterKeyframes(StyleSheetBuilder b)
    {
        b.Keyframe(new KeyframeAnimation("appear",
        [
            new KeyframeStop(0f) { Opacity = 0f },
            new KeyframeStop(1f) { Opacity = 1f }
        ]));

        b.Keyframe(new KeyframeAnimation("rise",
        [
            new KeyframeStop(0f) { Opacity = 0f, TranslateY = 10f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateY = 0f }
        ]));

        b.Keyframe(new KeyframeAnimation("panel",
        [
            new KeyframeStop(0f) { Opacity = 0f, TranslateY = 15f, ScaleX = 0.975f, ScaleY = 0.975f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateY = 0f, ScaleX = 1f, ScaleY = 1f }
        ]));

        b.Keyframe(new KeyframeAnimation("enter",
        [
            new KeyframeStop(0f) { Opacity = 0.1f, TranslateX = 10f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateX = 0f }
        ]));

        b.Keyframe(new KeyframeAnimation("select",
        [
            new KeyframeStop(0f) { ScaleX = 0.6f, ScaleY = 0.6f, Opacity = 0.3f },
            new KeyframeStop(0.72f) { ScaleX = 1.12f, ScaleY = 1.12f, Opacity = 1f },
            new KeyframeStop(1f) { ScaleX = 1f, ScaleY = 1f }
        ]));

        b.Keyframe(new KeyframeAnimation("scan",
        [
            new KeyframeStop(0f) { RotationDeg = 0f },
            new KeyframeStop(1f) { RotationDeg = 360f }
        ]));
    }

    private static void RegisterBaseLayout(StyleSheetBuilder b)
    {
        const byte RowStart = (byte)JustifyContent.Start;
        const byte RowCenter = (byte)JustifyContent.Center;
        const byte RowBetween = (byte)JustifyContent.SpaceBetween;
        const byte AlignCenter = (byte)AlignItems.Center;
        const byte AlignStretch = (byte)AlignItems.Stretch;

        var colorEase = "background-color 300ms ease-out, border-color 270ms ease-out, color 240ms ease-out";
        var interactiveEase = "background-color 160ms ease-out, color 145ms ease-out, border-color 150ms ease-out, transform 160ms cubic-bezier(0.2, 0.8, 0.25, 1), opacity 120ms ease-out";

        // Root shell
        b.Rule(".app")
            .Width(CssLength.Percent(100))
            .Height(CssLength.Percent(100))
            .Color(Hex(0xf0f4fa))
            .FontSize(14f)
            .FlexColumn()
            .Transition(colorEase);
        b.Rule(".app.light").Color(Hex(0x172a37));

        // Common flex primitives
        b.Rule(".row").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart).Gap(10f);
        b.Rule(".top").FlexRow().AlignItems(AlignCenter).JustifyContent(RowBetween).Gap(10f)
            .Height(74f).Padding(0f, 36f).BorderBottomWidth(1f).Transition(colorEase);
        b.Rule(".brand").FlexRow().AlignItems(AlignCenter).Gap(11f);
        b.Rule(".brandbadge").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .Width(39f).Height(39f).BorderRadius(12f).Transition(colorEase);
        b.Rule(".brandmark").Width(29f).Height(29f);
        b.Rule(".wordmark").FontWeight(700).FontSize(19f).LetterSpacing(-0.35f);

        b.Rule(".extended .top").Height(68f);
        b.Rule(".extended .top.with-controls").Padding(new CssEdgeInsets(0f, 0f, 0f, 26f));
        b.Rule(".extended .locked .top-actions").Opacity(0.5f);
        b.Rule(".extended .locked .nav").Opacity(0.5f);

        b.Rule(".window-tools").FlexRow().AlignItems(AlignCenter).Height(CssLength.Percent(100));
        b.Rule(".caption-buttons").FlexRow().AlignItems(AlignCenter).Height(CssLength.Percent(100));
        b.Rule(".caption-divider").Width(1f).Height(22f).Margin(new CssEdgeInsets(0f, 10f, 0f, 2f));
        b.Rule(".caption-button").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .Width(40f).Height(CssLength.Percent(100)).Padding(0f)
            .Background(Transparent).BorderWidth(0f).BorderRadius(0f).Cursor(CssCursor.Default);
        b.Rule(".caption-button.close").Width(50f).PaddingRight(10f);
        b.Rule(".caption-face").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .Width(36f).Height(34f).BorderRadius(9f)
            .Transition("background-color 130ms ease-out, color 130ms ease-out, transform 110ms ease-out");
        b.Rule(".caption-button .icon").Width(17f).Height(17f);
        b.Rule(".caption-button.maximize .icon").Width(15f).Height(15f);
        b.Rule(".caption-button:active .caption-face").Scale(0.92f);
        b.Rule(".caption-button.close:hover .caption-face").Background(Hex(0xd53648)).Color(Hex(0xffffff));
        b.Rule(".caption-button.close:active .caption-face").Background(Hex(0xb52236)).Color(Hex(0xffffff));

        b.Rule(".col").FlexColumn().Gap(12f);
        b.Rule(".card").FlexColumn().Padding(20f, 23f).BorderWidth(1f).BorderRadius(18f).Gap(16f).Transition(colorEase);
        b.Rule(".stage").FlexColumn().FlexGrow(1f).Width(CssLength.Percent(100)).AlignItems(AlignCenter);
        b.Rule(".body").FlexColumn().Width(CssLength.Percent(100)).Padding(new CssEdgeInsets(26f, 36f, 18f, 36f)).Gap(20f)
            .Animation("rise 195ms ease-out forwards");
        b.Rule(".inset-scroll .body").PaddingLeft(31f).PaddingRight(31f);
        b.Rule(".pane").FlexColumn().Gap(18f).FlexGrow(1f);
        b.Rule(".blank").FlexColumn().Padding(12f, 4f).Gap(9f).AlignItems(AlignCenter).JustifyContent(RowCenter).FlexGrow(1f);
        b.Rule(".stack").FlexColumn().Gap(5f);
        b.Rule(".detail").FlexColumn().BorderRadius(12f).Padding(16f).Gap(12f).Transition(colorEase);
        b.Rule(".hero").FlexColumn().BorderRadius(20f).BorderWidth(1f).Padding(25f, 28f).Gap(12f).Color(Hex(0xf3fffc)).Transition(colorEase);
        b.Rule(".sheet").FlexColumn().Width(CssLength.Percent(100)).Padding(20f, 24f).Gap(13f)
            .BorderRadius(20f).BorderWidth(1f)
            .Animation("panel 190ms cubic-bezier(0.2, 0.8, 0.25, 1) forwards").Transition(colorEase);
        b.Rule(".sheetbody").FlexColumn().Gap(13f).Margin(0f, -14f).Padding(0f, 14f);
        b.Rule(".split").FlexRow().AlignItems(AlignCenter).JustifyContent(RowBetween).Gap(10f);
        b.Rule(".grow").FlexGrow(1f);
        b.Rule(".columns").FlexRow().AlignItems(AlignStretch).Gap(20f);
        b.Rule(".columns .card").FlexGrow(1f);
        b.Rule(".fill").FlexGrow(1f);

        // Nav & Buttons
        b.Rule(".nav").FlexRow().AlignItems(AlignCenter).Gap(6f);
        b.Rule(".navbtn").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .BorderRadius(10f).Cursor(CssCursor.Pointer).Height(39f).Padding(0f, 16f).Gap(8f)
            .FontSize(14f).FontWeight(500).Background(Transparent).Border(1f, Transparent)
            .Transition(interactiveEase);
        b.Rule(".radio").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .BorderRadius(10f).Cursor(CssCursor.Pointer).Height(34f).Padding(0f, 9f).Gap(8f)
            .FontSize(13f).FontWeight(500).FlexGrow(1f)
            .Background(Transparent).Border(1f, Transparent)
            .Transition(interactiveEase);
        b.Rule(".btn").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .BorderRadius(10f).Cursor(CssCursor.Pointer).Height(39f).Padding(0f, 16f).Gap(8f)
            .FontSize(14f).FontWeight(500).BorderWidth(1f)
            .Transition(interactiveEase);
        b.Rule(".btn:active").Opacity(0.75f).Scale(0.964f);
        b.Rule(".navbtn:active").Opacity(0.75f).Scale(0.964f);
        b.Rule(".radio:active").Scale(0.964f);
        b.Rule(".btn:hover").Translate(0f, -1f);
        b.Rule(".btn:disabled").Opacity(0.52f).Cursor(CssCursor.Default);
        b.Rule(".btn.main").FontWeight(650);
        b.Rule(".btn.stop").BorderColor(Hex(0x8a4247)).Color(Hex(0xffaca7)).Background(Hex(0x3b2027));
        b.Rule(".btn.ghost").Background(Transparent).BorderColor(Transparent);
        b.Rule(".btn.square").Width(38f).Padding(0f);
        b.Rule(".btn.small").Height(34f).FontSize(13f).Padding(0f, 12f).BorderRadius(9f);

        // Icons & Typography
        b.Rule(".icon").Width(18f).Height(18f);
        b.Rule(".icon.big").Width(24f).Height(24f);
        b.Rule(".iconbox").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .BorderRadius(12f).Width(41f).Height(41f).Transition(interactiveEase);
        b.Rule(".quiet").FontSize(13f).Transition(colorEase);
        b.Rule(".tiny").FontSize(12f).Transition(colorEase);
        b.Rule(".bright").Transition(colorEase);
        b.Rule(".strong").FontWeight(600);
        b.Rule(".h1").FontSize(26f).FontWeight(700).LetterSpacing(-0.3f);
        b.Rule(".h2").FontSize(17f).FontWeight(650);
        b.Rule(".h3").FontSize(15f).FontWeight(600);
        b.Rule(".tag").FontWeight(600).LetterSpacing(1.6f).FontSize(11f).Transition(colorEase);
        b.Rule(".pill").FlexRow().AlignItems(AlignCenter).Gap(7f).Padding(6f, 11f).FontSize(12f).BorderRadius(20f).Transition(colorEase);
        b.Rule(".dot").Height(7f).Width(7f).BorderRadius(7f).Transition(colorEase);

        // Hero & visual surfaces
        b.Rule(".hero .h1").Color(Hex(0xf7faff));
        b.Rule(".hero .heroaction").MarginTop(5f);
        b.Rule(".hero .btn.main").Color(Hex(0x0a1420));
        b.Rule(".hero .btn.main:hover").Opacity(0.86f);
        b.Rule(".hero .secondary").Color(Hex(0xecf3ff));
        b.Rule(".wave").Width(CssLength.Percent(100)).Height(142f);
        b.Rule(".visual").Width(CssLength.Percent(49));
        b.Rule(".rule").Height(1f).Transition(colorEase);
        b.Rule(".radar").Width(82f).Height(72f);
        b.Rule(".blank .quiet").TextAlignCenter();

        // Compact desktop tweaks
        b.Rule(".desktophero").Padding(19f, 26f);
        b.Rule(".desktophero .col").Gap(9f);
        b.Rule(".console .card").Gap(10f).Padding(16f, 22f);
        b.Rule(".tabs").FlexRow().AlignItems(AlignCenter).Gap(5f).Padding(4f).BorderRadius(12f).Transition(colorEase);
        b.Rule(".languages").Width(190f);
        b.Rule(".preferences .card").Gap(12f);
        b.Rule(".preferences .toggle").Padding(3f, 0f);
        b.Rule(".card.updates").Gap(12f).Padding(16f, 22f);
        b.Rule(".updates.split-update").FlexRow().AlignItems(AlignCenter);

        b.Rule(".notice").BorderRadius(12f).Padding(10f, 14f).Animation("enter 210ms ease-out forwards").Transition(colorEase);
        b.Rule(".session").Animation("enter 210ms ease-out forwards");
        b.Rule(".peer").Animation("enter 210ms ease-out forwards");
        b.Rule(".overlay").FlexColumn().AlignItems(AlignCenter).JustifyContent(RowCenter).Padding(16f)
            .Background(Hex(0x030811, 0xbb)).Animation("appear 135ms ease-out forwards");
        b.Rule(".code").FontSize(36f).FontWeight(700).LetterSpacing(7f).Transition(colorEase);
        b.Rule(".qr").Width(194f).Height(194f);
        b.Rule(".sheet .quiet").LineHeight(1.48f);
        b.Rule(".runtime").BorderTopWidth(1f).Padding(new CssEdgeInsets(12f, 0f, 0f, 0f));
        b.Rule(".meter").Height(5f).Width(CssLength.Percent(100));
        b.Rule(".chart").Height(94f).Width(CssLength.Percent(100));
        b.Rule(".readout").FontSize(20f).FontWeight(600);
        b.Rule(".comparison").Transition(colorEase);
    }

    private static void RegisterControlsAndComponents(StyleSheetBuilder b)
    {
        const byte RowStart = (byte)JustifyContent.Start;
        const byte RowCenter = (byte)JustifyContent.Center;
        const byte RowBetween = (byte)JustifyContent.SpaceBetween;
        const byte AlignCenter = (byte)AlignItems.Center;
        const byte AlignStretch = (byte)AlignItems.Stretch;

        var interactiveEase = "background-color 160ms ease-out, color 145ms ease-out, border-color 150ms ease-out, transform 160ms cubic-bezier(0.2, 0.8, 0.25, 1), opacity 120ms ease-out";

        // TextBox (.entry)
        b.Rule(".app .entry")
            .FlexRow().AlignItems(AlignCenter)
            .Height(40f).FlexGrow(1f).Padding(0f, 12f)
            .BorderWidth(1f).BorderRadius(10f).FontSize(14f)
            .Transition(interactiveEase);

        // Select / ComboBox (.select-wrap / .field / .select-menu / .select-item)
        b.Rule(".select-wrap").FlexColumn().Width(CssLength.Percent(100));
        b.Rule(".field").FlexRow().AlignItems(AlignCenter).JustifyContent(RowBetween)
            .Width(CssLength.Percent(100)).Height(40f).Padding(0f, 12f).Gap(8f)
            .BorderWidth(1f).BorderRadius(10f).FontSize(14f).Cursor(CssCursor.Pointer)
            .Transition(interactiveEase);
        b.Rule(".field-label").TextAlignLeft().WhiteSpaceNoWrap().TextOverflowEllipsis();
        b.Rule(".field-chevron").Width(7f).Height(7f).BorderRightWidth(1.6f).BorderBottomWidth(1.6f).Rotate(45f).Margin(new CssEdgeInsets(-3f, 2f, 0f, 0f));
        b.Rule(".select-menu").FlexColumn().Gap(3f).Padding(5f).BorderWidth(1f).BorderRadius(11f).MarginTop(4f)
            .BoxShadow(new BoxShadowLayer(0f, 10f, 24f, 0f, Hex(0x000000, 0x55)));
        b.Rule(".select-item").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart)
            .Height(34f).Padding(0f, 10f).BorderRadius(8f).BorderWidth(0f).Background(Transparent)
            .FontSize(13f).Cursor(CssCursor.Pointer).Transition(interactiveEase);

        // Slider (.aw-slider)
        b.Rule(".aw-slider").FlexRow().AlignItems(AlignCenter).Height(26f).Width(CssLength.Percent(100)).Cursor(CssCursor.Pointer);
        b.Rule(".aw-slider.disabled").Opacity(0.52f).Cursor(CssCursor.Default);
        b.Rule(".aw-slider-track").FlexRow().AlignItems(AlignCenter).Height(4f).Width(CssLength.Percent(100)).BorderRadius(2f);
        b.Rule(".aw-slider-range").Height(4f).BorderRadius(2f);
        b.Rule(".aw-slider-thumb").Width(18f).Height(18f).BorderRadius(9f).BorderWidth(2f).Transition(interactiveEase);

        // Picker rows (.selectfield, .choice, .choices)
        b.Rule(".selectfield").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart)
            .Width(CssLength.Percent(100)).Padding(10f, 13f).Gap(10f).BorderWidth(1f).BorderRadius(11f)
            .FontSize(14f).TextAlignLeft().Cursor(CssCursor.Pointer).Transition(interactiveEase);
        b.Rule(".selectfield .icon").Width(16f).Height(16f);
        b.Rule(".selection").FontWeight(600).FontSize(13f).WhiteSpaceNoWrap().Transition("color 240ms ease-out");
        b.Rule(".selectfield .selection").TextAlignRight();
        b.Rule(".chevron").Width(8f).Height(8f).BorderTopWidth(1.6f).BorderRightWidth(1.6f)
            .Margin(new CssEdgeInsets(0f, 3f, 0f, 1f)).Rotate(45f).Transition(interactiveEase);
        b.Rule(".selectfield:hover .chevron").Translate(2f, 0f).Rotate(45f);
        b.Rule(".selectfield:active").Scale(0.964f);

        b.Rule(".choices").FlexColumn().AlignItems(AlignStretch).Gap(8f);
        b.Rule(".choice").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart)
            .Width(CssLength.Percent(100)).Padding(13f, 14f).Gap(12f).BorderWidth(1f).BorderRadius(11f)
            .FontSize(14f).TextAlignLeft().Cursor(CssCursor.Pointer).Transition(interactiveEase);
        b.Rule(".choice .stack").Gap(3f);
        b.Rule(".choice .quiet").LineHeight(1.4f);
        b.Rule(".choice.compact").Padding(8f, 12f);
        b.Rule(".choice:active").Scale(0.964f);
        b.Rule(".quality").Gap(6f);
        b.Rule(".rate").Width(75f);
        b.Rule(".checkring").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .Width(18f).Height(18f).BorderRadius(12f).BorderWidth(1.6f).Transition(interactiveEase);
        b.Rule(".checkcore").Width(10f).Height(10f).BorderRadius(6f).Opacity(0f).Scale(0.45f);
        b.Rule(".chosen .checkcore").Opacity(1f).Scale(1f).Animation("select 230ms ease-out forwards");
        b.Rule(".selectedtick").Width(7f).Height(13f).BorderBottomWidth(2f).BorderRightWidth(2f)
            .MarginRight(4f).Rotate(45f);

        // Toggle switch
        b.Rule(".toggle").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart)
            .Width(CssLength.Percent(100)).Padding(5f, 0f).Gap(16f)
            .Background(Transparent).BorderWidth(0f).Cursor(CssCursor.Pointer)
            .TextAlignLeft().Transition(interactiveEase);
        b.Rule(".track").FlexRow().AlignItems(AlignCenter).JustifyContent(RowStart)
            .Width(44f).Height(25f).Padding(3f).BorderWidth(1f).BorderRadius(16f).Transition(interactiveEase);
        b.Rule(".knob").Width(17f).Height(17f).BorderRadius(12f)
            .Transition("transform 200ms cubic-bezier(0.2, 0.85, 0.3, 1.15), background-color 165ms ease-out");
        b.Rule(".checked .knob").Translate(19f, 0f);
        b.Rule(".toggle:active .track").Scale(0.964f);
        b.Rule(".toggle.short").Width(CssLength.Auto).Gap(11f).Padding(0f);

        // Theme gallery & swatches
        b.Rule(".palettes").FlexColumn().Gap(12f);
        b.Rule(".palette-row").FlexRow().AlignItems(AlignCenter).Gap(12f);
        b.Rule(".swatch").FlexColumn().AlignItems(AlignStretch).JustifyContent(RowBetween)
            .FlexGrow(1f).Height(86f).Padding(new CssEdgeInsets(11f, 0f, 0f, 0f)).Gap(3f)
            .BorderRadius(13f).BorderWidth(1.5f).FontSize(14f).Cursor(CssCursor.Pointer)
            .Transition(interactiveEase);
        b.Rule(".swatch-label").FlexRow().AlignItems(AlignCenter).JustifyContent(RowBetween).Padding(0f, 12f).Gap(3f);
        b.Rule(".swatch-badge").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter)
            .Width(17f).Height(17f).BorderRadius(9f).Scale(0.6f).Opacity(0f).Transition(interactiveEase);
        b.Rule(".swatch-tick").Width(5f).Height(9f).MarginBottom(2f).BorderRightWidth(1.8f).BorderBottomWidth(1.8f).Rotate(45f);
        b.Rule(".swatch:hover").Translate(0f, -2f);
        b.Rule(".swatch:active").Scale(0.964f);
        b.Rule(".swatch.selected .swatch-badge").Opacity(1f).Scale(1f).Animation("select 230ms ease-out forwards");
        b.Rule(".swatch-art").Width(CssLength.Percent(100)).Height(47f);

        b.Rule(".palette-icon").FlexRow().AlignItems(AlignCenter).JustifyContent(RowCenter).Width(22f).Height(22f).Gap(3f);
        b.Rule(".chip").Height(12f).Width(4f).BorderRadius(3f).Transition("background-color 300ms ease-out");
        b.Rule(".chip.center").Height(20f);
        b.Rule(".chip.last").Height(15f);

        b.Rule(".dim").Opacity(0.51f).Cursor(CssCursor.Default);
        b.Rule(".selectfield.unavailable").Opacity(0.51f).Cursor(CssCursor.Default);
        b.Rule(".refreshing .icon").Animation("scan 830ms ease-in-out forwards");
        b.Rule(".navbtn.active .icon").Animation("select 230ms ease-out forwards");

        // Browser web-tools
        b.Rule(".app .web-tools").Gap(7f);
        b.Rule(".app .web-tools .btn").Padding(0f, 9f).Height(34f);
    }

    private static void RegisterThemeColors(StyleSheetBuilder b)
    {
        var white = new StudioTheme.Rgb(0xffffff);
        var night = new StudioTheme.Rgb(0x090d16);

        foreach (var theme in StudioTheme.All)
        {
            var bright = theme.Signal;
            var deep = theme.Accent(false);
            var activeDark = theme.Active(true);
            var activeLight = theme.Active(false);

            // Dark palette
            var bgD = C(theme.Background(true));
            var surfaceD = C(new StudioTheme.Rgb(0x131722).Blend(bright, 0.027f));
            var raisedD = C(new StudioTheme.Rgb(0x1b202e).Blend(bright, 0.039f));
            var lineD = C(new StudioTheme.Rgb(0x232938).Blend(bright, 0.061f));
            var accentD = C(bright);
            var activeD = C(activeDark);
            var compareD = C(theme.Echo);
            var onAccentD = C(night.Blend(bright, 0.10f));
            var hoverD = C(bright.Blend(white, 0.26f));
            var haloD = C(bright, 0x30);
            var pressedD = C(bright, 0x52);
            var inkD = Hex(0xf0f4fa);
            var mutedD = Hex(0xa4b1c2);
            var dangerD = Hex(0xff908a);
            var heroBg = C(night.Blend(bright, 0.105f));
            var heroEdge = C(night.Blend(bright, 0.32f));
            var heroStart = night.Blend(bright, 0.195f);
            var heroSub = C(new StudioTheme.Rgb(0xc1ccd9).Blend(bright, 0.16f));
            var heroSecondary = C(night.Blend(bright, 0.21f));
            var heroGrad = $"linear-gradient(108deg, {heroStart.Hex} 0%, {night.Blend(bright, 0.105f).Hex} 50%, {theme.Edge.Hex} 100%)";

            ApplyModePalette(b, $".app.hue-{theme.Key}", isLight: false,
                bgD, surfaceD, raisedD, lineD, accentD, activeD, compareD, onAccentD, hoverD, haloD, pressedD,
                inkD, mutedD, dangerD, heroBg, heroEdge, heroGrad, heroSub, heroSecondary, accentD, activeD);

            // Light palette
            var bgL = C(theme.Background(false));
            var surfaceL = C(white);
            var raisedL = C(white.Blend(bright, 0.086f));
            var lineL = C(new StudioTheme.Rgb(0xdce3eb).Blend(deep, 0.043f));
            var accentL = C(deep);
            var activeL = C(activeLight);
            var compareL = C(theme.Companion(false));
            var onAccentL = C(white);
            var hoverL = C(deep.Blend(night, 0.14f));
            var haloL = C(deep, 0x20);
            var pressedL = C(deep, 0x38);
            var inkL = Hex(0x172a37);
            var mutedL = Hex(0x4d6174);
            var dangerL = Hex(0xac4141);

            ApplyModePalette(b, $".app.hue-{theme.Key}.light", isLight: true,
                bgL, surfaceL, raisedL, lineL, accentL, activeL, compareL, onAccentL, hoverL, haloL, pressedL,
                inkL, mutedL, dangerL, heroBg, heroEdge, heroGrad, heroSub, heroSecondary, accentD, activeD);

            // Swatch tiles (dark + light)
            var tileInkD = C(bright);
            var tileBgD = C(night.Blend(bright, 0.115f));
            var tileOnD = C(activeDark);
            var tileEdgeD = C(night.Blend(bright, 0.22f));
            ApplySwatchPalette(b, $".tile-{theme.Key}", tileInkD, tileBgD, tileOnD, tileEdgeD);

            var tileInkL = C(deep);
            var tileBgL = C(white.Blend(bright, 0.102f));
            var tileOnL = C(activeLight);
            var tileEdgeL = C(white.Blend(deep, 0.18f));
            ApplySwatchPalette(b, $".light .tile-{theme.Key}", tileInkL, tileBgL, tileOnL, tileEdgeL);
        }
    }

    private static void ApplySwatchPalette(StyleSheetBuilder b, string sel, ColorRgba ink, ColorRgba bg, ColorRgba on, ColorRgba edge)
    {
        b.Rule(sel).Background(bg).BorderColor(edge).Color(ink);
        b.Rule($"{sel}:hover").BorderColor(ink);
        b.Rule($"{sel}.selected").Background(on).BorderColor(ink);
        b.Rule($"{sel} .swatch-badge").Background(ink);
        b.Rule($"{sel} .swatch-tick").BorderColor(bg);
    }

    private static void ApplyModePalette(
        StyleSheetBuilder b,
        string root,
        bool isLight,
        ColorRgba bg,
        ColorRgba surface,
        ColorRgba raised,
        ColorRgba line,
        ColorRgba accent,
        ColorRgba active,
        ColorRgba compare,
        ColorRgba onAccent,
        ColorRgba hover,
        ColorRgba halo,
        ColorRgba pressed,
        ColorRgba ink,
        ColorRgba muted,
        ColorRgba danger,
        ColorRgba heroBg,
        ColorRgba heroEdge,
        string heroGrad,
        ColorRgba heroSub,
        ColorRgba heroSecondary,
        ColorRgba signal,
        ColorRgba badge)
    {
        b.Rule(root).Background(bg).Color(ink);
        b.Rule($"{root} .top").Background(surface).BorderBottomColor(line);
        b.Rule($"{root} .brandbadge").Background(badge);
        b.Rule($"{root} .caption-divider").Background(line);
        b.Rule($"{root} .caption-button").Color(muted);
        b.Rule($"{root} .caption-button:hover .caption-face").Background(raised).Color(ink);
        b.Rule($"{root} .caption-button:active .caption-face").Background(pressed);
        b.Rule($"{root} .card").Background(surface).BorderColor(line);
        b.Rule($"{root} .detail").Background(raised);
        b.Rule($"{root} .notice").Background(raised);
        b.Rule($"{root} .rule").Background(line);
        b.Rule($"{root} .runtime").BorderTopColor(line);
        b.Rule($"{root} .tabs").Background(bg);
        b.Rule($"{root} .languages .tabs").Background(surface);
        b.Rule($"{root} .sheet").Background(surface).BorderColor(line);
        b.Rule($"{root} .pill").Background(raised).Color(muted);
        b.Rule($"{root} .pill.on").Color(accent).Background(active);
        b.Rule($"{root} .dot").Background(muted);
        b.Rule($"{root} .on .dot").Background(accent);
        b.Rule($"{root} .quiet").Color(muted);
        b.Rule($"{root} .tiny").Color(muted);
        b.Rule($"{root} .bright").Color(accent);
        b.Rule($"{root} .danger").Color(danger);
        b.Rule($"{root} .comparison").Color(compare);
        b.Rule($"{root} .tag").Color(accent);
        b.Rule($"{root} .code").Color(accent);
        b.Rule($"{root} .iconbox").Color(accent).Background(active);
        b.Rule($"{root} .selection").Color(accent);
        b.Rule($"{root} .chip").Background(accent);
        b.Rule($"{root} .chip.center").Background(compare);

        // Nav / Radio / Buttons
        b.Rule($"{root} .navbtn").Color(muted);
        b.Rule($"{root} .navbtn:hover").Background(raised).Color(ink);
        b.Rule($"{root} .navbtn.active").Color(accent).Background(active);
        b.Rule($"{root} .radio").Color(muted);
        b.Rule($"{root} .radio:hover").Background(raised).Color(ink);
        b.Rule($"{root} .radio.active").Color(accent).Background(active);
        b.Rule($"{root} .btn").Color(ink).BorderColor(line).Background(raised);
        b.Rule($"{root} .btn:hover").Background(raised).Color(ink).BorderColor(muted);
        b.Rule($"{root} .btn.main").Background(accent).Color(onAccent).BorderColor(accent);
        b.Rule($"{root} .btn.main:hover").Background(hover).BorderColor(hover).Color(onAccent);
        b.Rule($"{root} .btn.ghost").Background(Transparent).BorderColor(Transparent).Color(muted);
        b.Rule($"{root} .btn.ghost:hover").Background(raised).Color(accent).BorderColor(Transparent);
        b.Rule($"{root} .btn.solid").Color(accent).Background(active).BorderColor(active);
        b.Rule($"{root} .refreshing").Color(accent);
        b.Rule($"{root} .updates.highlight").Background(active).BorderColor(accent);

        // Hero always keeps dark high-contrast aesthetics in both light & dark modes (exact original design!)
        b.Rule($"{root} .hero").Background(heroBg).BackgroundGradient(heroGrad).BorderColor(heroEdge);
        b.Rule($"{root} .hero .tag").Color(signal);
        b.Rule($"{root} .hero .quiet").Color(heroSub);
        b.Rule($"{root} .hero .btn.main").Color(Hex(0x0a1420)).Background(signal).BorderColor(signal);
        b.Rule($"{root} .hero .secondary").Background(heroSecondary).Color(Hex(0xecf3ff)).BorderColor(heroEdge);
        b.Rule($"{root} .hero .secondary:hover").BorderColor(signal);

        // Inputs & Select dropdown
        b.Rule($"{root} .entry").Background(bg).Color(ink).BorderColor(line);
        b.Rule($"{root} .entry.placeholder").Color(muted);
        b.Rule($"{root} .entry:hover").Background(bg).BorderColor(muted);
        b.Rule($"{root} .entry:focus").BorderColor(accent);
        b.Rule($"{root} .field").Background(bg).Color(ink).BorderColor(line);
        b.Rule($"{root} .field:hover").BorderColor(accent);
        b.Rule($"{root} .field.open").BorderColor(accent);
        b.Rule($"{root} .field-chevron").BorderColor(muted);
        b.Rule($"{root} .select-menu").Background(surface).BorderColor(line);
        b.Rule($"{root} .select-item").Color(ink);
        b.Rule($"{root} .select-item:hover").Background(raised);
        b.Rule($"{root} .select-item.active").Background(active).Color(accent);

        // Slider
        b.Rule($"{root} .aw-slider-track").Background(isLight ? Hex(0xd0dae5) : Hex(0x2d3646));
        b.Rule($"{root} .aw-slider-range").Background(accent);
        b.Rule($"{root} .aw-slider-thumb").Background(surface).BorderColor(accent);
        b.Rule($"{root} .aw-slider:hover .aw-slider-thumb").BoxShadow(new BoxShadowLayer(0f, 0f, 0f, 5f, halo));
        b.Rule($"{root} .aw-slider:active .aw-slider-thumb").BoxShadow(new BoxShadowLayer(0f, 0f, 0f, 7f, pressed));

        // Pickers & Toggles
        b.Rule($"{root} .selectfield").Color(ink).BorderColor(line).Background(raised);
        b.Rule($"{root} .selectfield .icon").Color(muted);
        b.Rule($"{root} .chevron").BorderColor(muted);
        b.Rule($"{root} .selectfield:hover").BorderColor(accent);
        b.Rule($"{root} .selectfield:hover .chevron").BorderColor(accent);
        b.Rule($"{root} .selectfield.unavailable").BorderColor(line).Background(bg);
        b.Rule($"{root} .selectfield.unavailable .selection").Color(muted);
        b.Rule($"{root} .choice").Color(ink).BorderColor(line).Background(raised);
        b.Rule($"{root} .choice:hover").BorderColor(accent);
        b.Rule($"{root} .checkring").BorderColor(muted);
        b.Rule($"{root} .checkcore").Background(accent);
        b.Rule($"{root} .choice.chosen").BorderColor(accent).Color(accent).Background(active);
        b.Rule($"{root} .chosen .checkring").BorderColor(accent);
        b.Rule($"{root} .choice:hover .checkring").BorderColor(accent);
        b.Rule($"{root} .selectedtick").BorderColor(accent);
        b.Rule($"{root} .toggle:hover .h3").Color(accent);
        b.Rule($"{root} .track").Background(raised).BorderColor(line);
        b.Rule($"{root} .knob").Background(muted);
        b.Rule($"{root} .toggle:hover .track").BorderColor(muted);
        b.Rule($"{root} .checked .track").Background(accent).BorderColor(accent);
        b.Rule($"{root} .checked .knob").Background(surface);

        // Focus-visible rings
        var outline = accent;
        b.Rule($"{root} .btn:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .navbtn:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .radio:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .choice:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .selectfield:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .toggle:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
        b.Rule($"{root} .swatch:focus-visible").Outline(2f, CssBorderStyle.Solid, outline).OutlineOffset(2f);
    }

    private static void RegisterResponsiveAndMotion(StyleSheetBuilder b)
    {
        const byte RowBetween = (byte)JustifyContent.SpaceBetween;

        // Compact extended titlebar below 1020px
        b.Rule(".extended .top .navbtn").Media("(max-width: 1020px)").Padding(0f, 10f);

        // Mobile breakpoint overrides
        b.Rule(".mobile .top").Height(60f).Padding(0f, 16f);
        b.Rule(".mobile .top.with-controls").Padding(new CssEdgeInsets(0f, 0f, 0f, 14f)).Gap(6f);
        b.Rule(".mobile .with-controls .wordmark").FontSize(15f);
        b.Rule(".mobile .with-controls .square").Width(32f).Height(34f);
        b.Rule(".mobile .caption-divider").Margin(new CssEdgeInsets(0f, 5f, 0f, 2f));
        b.Rule(".mobile .caption-button").Width(34f);
        b.Rule(".mobile .caption-button.close").Width(40f).PaddingRight(6f);
        b.Rule(".mobile .caption-face").Width(32f).Height(32f);
        b.Rule(".mobile .body").Padding(new CssEdgeInsets(16f, 14f, 38f, 14f)).Gap(14f);
        b.Rule(".mobile .inset-scroll .body").PaddingLeft(9f).PaddingRight(9f);
        b.Rule(".mobile .card").Padding(17f, 16f).Gap(14f).BorderRadius(16f);
        b.Rule(".mobile .hero").Padding(19f, 18f).Gap(10f);
        b.Rule(".mobile .wordmark").FontSize(17f);
        b.Rule(".mobile .h1").FontSize(22f);
        b.Rule(".mobile .btn").Padding(0f, 12f);
        b.Rule(".mobile .square").Padding(0f);
        b.Rule(".mobile .nav").Padding(new CssEdgeInsets(9f, 10f, 12f, 10f)).JustifyContent(RowBetween);
        b.Rule(".mobile .navbtn").FlexGrow(1f).Padding(0f, 7f).Height(42f).FontSize(13f).Gap(5f);
        b.Rule(".mobile .visual").Width(CssLength.Percent(100));
        b.Rule(".mobile .wave").Height(76f);
        b.Rule(".mobile .brand").Gap(7f);
        b.Rule(".mobile .top .row").Gap(4f);
        b.Rule(".mobile .iconbox").Width(34f).Height(34f);
        b.Rule(".mobile .brandbadge").Width(34f).Height(34f);
        b.Rule(".mobile .radio").Padding(0f, 5f);
        b.Rule(".mobile .sheet").Padding(18f).Gap(13f);
        b.Rule(".mobile .sheetbody").Gap(13f);
        b.Rule(".mobile .overlay").Padding(12f);
        b.Rule(".mobile .selectfield").Gap(8f).Padding(10f);
        b.Rule(".mobile .choice").Gap(10f).Padding(11f);
        b.Rule(".mobile .compact").Gap(8f).Padding(9f, 10f);
        b.Rule(".mobile .rate").Width(67f).FontSize(13f);
        b.Rule(".mobile .quality .quiet").FontSize(12f);
        b.Rule(".mobile .languages").Width(170f);
        b.Rule(".mobile .palettes").Gap(9f);
        b.Rule(".mobile .palette-row").Gap(9f);
        b.Rule(".mobile .swatch").Height(77f).Padding(new CssEdgeInsets(10f, 0f, 0f, 0f)).FontSize(13f);
        b.Rule(".mobile .swatch-label").Padding(0f, 9f);
        b.Rule(".mobile .swatch-art").Height(40f);
        b.Rule(".mobile .gallery").Gap(10f);
        b.Rule(".mobile .card.appearance.low").Padding(11f, 16f);
    }

    /// <summary>
    /// Resolves <see cref="ExtendedLayoutStyle"/> properties that live in WowUI's <see cref="LayoutStyleTable"/>
    /// (position, inset, overflow, min/max size, flex-wrap, flex-shrink, align-self, display).
    /// </summary>
    internal static ExtendedLayoutStyle? ResolveExtendedLayout(string? className, float? explicitMaxWidth, ExtendedLayoutStyle? explicitOverride)
    {
        if (string.IsNullOrEmpty(className) && !explicitMaxWidth.HasValue && !explicitOverride.HasValue) return null;
        var ext = explicitOverride ?? default;
        bool touched = explicitOverride.HasValue;

        if (!string.IsNullOrEmpty(className))
        {
            foreach (var raw in className.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                switch (raw)
                {
                    case "top":
                    case "nav":
                    case "brand":
                    case "navbtn":
                    case "btn":
                    case "radio":
                    case "icon":
                    case "iconbox":
                    case "rule":
                    case "window-tools":
                    case "caption-buttons":
                    case "caption-button":
                    case "caption-face":
                    case "selectfield":
                    case "choice":
                    case "toggle":
                    case "choices":
                    case "track":
                    case "checkring":
                    case "rate":
                    case "sheetbody-item":
                    case "aw-slider-thumb":
                        ext.HasFlexShrink = true;
                        ext.FlexShrink = 0f;
                        touched = true;
                        break;
                    case "stack":
                    case "col":
                    case "grow":
                    case "pane":
                    case "entry":
                    case "field":
                    case "swatch":
                    case "select-wrap":
                        ext.MinWidth = LayoutLength.Px(0f);
                        ext.Position = PositionType.Relative;
                        touched = true;
                        break;
                    case "wrap":
                        ext.FlexWrap = FlexWrap.Wrap;
                        touched = true;
                        break;
                    case "stage":
                        ext.MinHeight = LayoutLength.Px(0f);
                        ext.OverflowX = OverflowMode.Hidden;
                        ext.OverflowY = OverflowMode.Scroll;
                        touched = true;
                        break;
                    case "body":
                        ext.MaxWidth = LayoutLength.Px(1200f);
                        ext.HasFlexShrink = true;
                        ext.FlexShrink = 0f;
                        touched = true;
                        break;
                    case "hero":
                    case "swatch-art":
                    case "chart":
                        ext.OverflowX = OverflowMode.Hidden;
                        ext.OverflowY = OverflowMode.Hidden;
                        touched = true;
                        break;
                    case "overlay":
                        ext.Position = PositionType.Absolute;
                        ext.SetInset(LayoutLength.Px(0f));
                        ext.HasZIndex = true;
                        ext.ZIndex = 100;
                        touched = true;
                        break;
                    case "overlay-extended":
                        ext.Position = PositionType.Absolute;
                        ext.SetInset(LayoutLength.Px(68f), LayoutLength.Px(0f), LayoutLength.Px(0f), LayoutLength.Px(0f));
                        ext.HasZIndex = true;
                        ext.ZIndex = 100;
                        touched = true;
                        break;
                    case "overlay-extended-mobile":
                        ext.Position = PositionType.Absolute;
                        ext.SetInset(LayoutLength.Px(60f), LayoutLength.Px(0f), LayoutLength.Px(0f), LayoutLength.Px(0f));
                        ext.HasZIndex = true;
                        ext.ZIndex = 100;
                        touched = true;
                        break;
                    case "sheet":
                        ext.MaxWidth = LayoutLength.Px(440f);
                        ext.MaxHeight = LayoutLength.Percent(96f);
                        ext.OverflowX = OverflowMode.Hidden;
                        ext.OverflowY = OverflowMode.Scroll;
                        touched = true;
                        break;
                    case "dialog":
                        ext.OverflowX = OverflowMode.Hidden;
                        ext.OverflowY = OverflowMode.Hidden;
                        touched = true;
                        break;
                    case "appearance-wide":
                        ext.MaxWidth = LayoutLength.Px(748f);
                        touched = true;
                        break;
                    case "sheetbody":
                        ext.HasFlexShrink = true;
                        ext.FlexShrink = 1f;
                        ext.MinHeight = LayoutLength.Px(0f);
                        ext.OverflowX = OverflowMode.Hidden;
                        ext.OverflowY = OverflowMode.Scroll;
                        touched = true;
                        break;
                    case "qr":
                        ext.AlignSelf = AlignSelf.Center;
                        touched = true;
                        break;
                    case "select-menu":
                        ext.Position = PositionType.Absolute;
                        ext.InsetTop = LayoutLength.Px(40f);
                        ext.InsetLeft = LayoutLength.Px(0f);
                        ext.InsetRight = LayoutLength.Px(0f);
                        ext.MaxHeight = LayoutLength.Px(320f);
                        ext.OverflowY = OverflowMode.Scroll;
                        ext.HasZIndex = true;
                        ext.ZIndex = 50;
                        touched = true;
                        break;
                    case "aw-slider":
                        ext.Position = PositionType.Relative;
                        touched = true;
                        break;
                    case "aw-slider-thumb-abs":
                        ext.Position = PositionType.Absolute;
                        touched = true;
                        break;
                }
            }
        }

        if (explicitMaxWidth is { } mw)
        {
            ext.MaxWidth = LayoutLength.Px(mw);
            touched = true;
        }

        return touched ? ext : null;
    }
}
