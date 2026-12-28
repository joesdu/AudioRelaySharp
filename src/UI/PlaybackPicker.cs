using WowUI.Core;

namespace Relay;

// Shared by the native studio and the WebAssembly player. The caller owns the
// draft and decides whether a selection updates a live stream or a route draft.
public sealed class PlaybackPicker(Func<string, string> translate)
{
    private static StudioNode D(string cls, params StudioNode?[] nodes) => StudioNode.Div(cls, nodes);
    private StudioNode T(string value, string cls = "") => StudioNode.TextNode(translate(value), cls);

    public string Summary(PlaybackBuffer value)
    {
        var name = translate(Name(value.Preset));
        return value.Ms == 0 ? name : $"{name} · {value.Ms} ms";
    }

    public StudioNode Field(string title, string value, Action open, string? reason = null, StudioNode? icon = null, bool showHint = true)
    {
        var button = StudioNode.Button(
            reason == null ? "selectfield" : "selectfield unavailable",
            reason == null ? open : null,
            icon,
            T(title, "strong grow"),
            T(value, "selection"),
            reason == null ? D("chevron") : null);
        button.Disabled = reason != null;
        button.AriaLabel = translate(title) + " · " + translate(value) + (reason == null ? "" : " · " + translate(reason));
        return reason == null || !showHint ? button : D("stack", button, T(reason, "tiny"));
    }

    public StudioNode Option(string name, string detail, string? value, bool selected, Action choose, bool compact = false)
    {
        var row = StudioNode.Button(
            "choice" + (compact ? " compact" : "") + (selected ? " chosen" : ""),
            choose,
            D("checkring", D("checkcore")),
            compact ? T(name, "rate strong") : null,
            compact ? T(detail, "quiet grow") : D("stack grow",
                D("split", T(name, "strong"), value == null ? null : T(value, "selection")), T(detail, "quiet")),
            selected && compact ? D("selectedtick") : null);
        row.Role = SemanticsRole.RadioButton;
        row.AriaLabel = translate(name) + (value == null ? "" : " " + translate(value)) + " · " + translate(detail);
        row.AriaChecked = selected;
        return row;
    }

    private static string Name(BufferPreset p) => p switch
    {
        BufferPreset.Auto => "自动",
        BufferPreset.Movies => "电影游戏",
        BufferPreset.Normal => "普通",
        BufferPreset.Music => "听音乐",
        _ => "自定义"
    };

    public StudioNode Quality(EncodingMode current, Action<EncodingMode> select)
    {
        var list = D("choices quality");
        list.Role = SemanticsRole.Group;
        list.AriaLabel = translate("音频质量");
        foreach (var mode in AudioQuality.Choices)
        {
            string desc = mode switch
            {
                EncodingMode.Opus10 => "通话 · 单声道 · 缓冲 ≥40 ms",
                EncodingMode.Opus24 => "语音聊天 · 单声道",
                EncodingMode.Opus32 => "有声书、播客 · 单声道",
                EncodingMode.Opus64 => "聊天、播客和视频",
                EncodingMode.Opus96 => "播客和日常听歌",
                EncodingMode.Opus128 => "音乐、电影和游戏 · 默认",
                EncodingMode.Opus160 => "音乐、电影和游戏",
                EncodingMode.Opus256 => "高音质音乐",
                EncodingMode.Opus450 => "高码率音乐 · 需稳定网络",
                _ => "无损 · 16 bit · 1536 kbps"
            };
            list.Add(Option(mode == EncodingMode.Pcm ? "PCM" : mode.Kbps() + " kbps",
                desc, null, current == mode, () => select(mode), compact: true));
        }
        return list;
    }

    public StudioNode Modes(PlaybackBuffer current, Action<PlaybackBuffer> select, Action custom)
    {
        var list = D("choices");
        list.Role = SemanticsRole.Group;
        list.AriaLabel = translate("播放缓冲");
        foreach (var item in PlaybackBuffer.Presets)
        {
            var desc = item.Preset switch
            {
                BufferPreset.Auto => "根据网络波动自动调整。",
                BufferPreset.Movies => "低缓冲，适合稳定的网络。",
                BufferPreset.Normal => "兼顾低延迟和播放稳定性。",
                _ => "提前缓冲，减少播放断续。"
            };
            var label = item.Preset switch
            {
                BufferPreset.Auto => null,
                BufferPreset.Movies => translate("默认") + " · " + item.Ms + " ms",
                _ => item.Ms + " ms"
            };
            list.Add(Option(Name(item.Preset), desc, label,
                item.Preset == current.Preset, () => select(item)));
        }
        list.Add(Option("自定义", "拖动滑条，每次调节 5 ms。",
            current.Custom ? current.Ms + " ms" : "5 – 200 ms", current.Custom, custom));
        return list;
    }

    public StudioNode Slider(int ms, Action<int> update) =>
        D("col", T("缓冲越短，播放越及时。若网络抖动较大，可增加缓冲或使用自动模式。", "quiet"),
            T(ms + " ms", "h1"),
            StudioControls.Slider(
                minimum: 1,
                maximum: PlaybackBuffer.Maximum / PlaybackBuffer.Step,
                value: ms / (double)PlaybackBuffer.Step,
                onChanged: v => update(PlaybackBuffer.FromSlider(v).Ms),
                valueText: ms + " ms",
                smallChange: 1),
            D("split", T("5 ms", "tiny"), T("200 ms", "tiny")));
}
