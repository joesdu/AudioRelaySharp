namespace Relay;

public sealed partial class Studio
{
    private string pickerParent = "";
    private PlaybackPicker Picker => picker ??= new(L);
    private PlaybackPicker? picker;

    private Route? PickerRoute => pickerParent switch { "connect" => connecting, "route" => custom, _ => null };
    private PlaybackBuffer CurrentBuffer => PickerRoute is { } r
        ? new(r.BufferMs, r.CustomBuffer)
        : new(C.BufferMs, C.CustomBuffer);

    private void OpenPicker(string name)
    {
        pickerParent = popup;
        popup = name;
        Invalidate();
    }

    private void CloseSheet()
    {
        popup = popup switch
        {
            "buffer" => "modes",
            "modes" or "quality" => pickerParent,
            _ => ""
        };
        Invalidate();
    }

    private void SetBuffer(PlaybackBuffer value) => Do(() =>
    {
        if (pickerParent == "connect")
            connecting = connecting! with { BufferMs = value.Ms, CustomBuffer = value.Custom };
        else if (pickerParent == "route")
            custom = custom! with { BufferMs = value.Ms, CustomBuffer = value.Custom };
        else Engine.SetBuffer(value);
        popup = pickerParent;
    });

    private void SetQuality(EncodingMode value) => Do(() =>
    {
        if (pickerParent == "connect") connecting = connecting! with { Codec = value };
        else if (pickerParent == "route") custom = custom! with { Codec = value };
        else Prefs.Update(c => c with { Codec = value });
        popup = pickerParent;
    });

    private StudioNode QualityField(EncodingMode value, string? reason = null) =>
        Picker.Field("音频质量", value.Label(), () => OpenPicker("quality"), reason, I(StudioIcons.Activity));

    private StudioNode BufferField(PlaybackBuffer value, string? reason = null) =>
        Picker.Field("播放缓冲", Picker.Summary(value), () => OpenPicker("modes"), reason, I(StudioIcons.SlidersHorizontal));

    private StudioNode QualitySheet()
    {
        var current = PickerRoute?.Codec ?? C.Codec;
        return Sheet("音频质量",
            T("Opus 为目标码率。发起连接的一端选择音质，双向共用。", "quiet"),
            pickerParent != "connect" && Engine.Links.Any(l => l.Connected) ? T("音质更改将在下次连接时生效。", "tiny") : null,
            Picker.Quality(current, SetQuality));
    }

    private StudioNode ModeSheet()
    {
        var current = CurrentBuffer;
        return Sheet("播放缓冲",
            T("只影响本机收听。实际缓冲还受音频帧长和播放设备限制。", "quiet"),
            Picker.Modes(current, SetBuffer, () =>
            {
                bufferDraft = current.Ms == 0 ? 15 : current.Ms;
                popup = "buffer";
                Invalidate();
            }));
    }

    private StudioNode BufferSheet() => Sheet("自定义播放缓冲",
        Picker.Slider(bufferDraft, v => { bufferDraft = v; Invalidate(); }),
        B("应用缓冲", StudioIcons.Check, () => SetBuffer(new(bufferDraft, true)), "main"));

    private StudioNode Quick(Link[] links)
    {
        var cfg = C;
        var state = TransferContext.For(cfg, Engine.Hosting, links);
        string? qualityReason = !state.HasNative ? "浏览器发起连接，由网页选择音质。"
            : !state.CanChooseQuality ? "对方发起连接时，由对方选择音质。"
            : !state.HasDefaultQuality ? "正在使用独立路由，请在连接卡片里调整。" : null;
        string? bufferReason = !state.CanReceive ? "本机未接收音频，接收音量和播放缓冲暂不可用。"
            : !state.HasDefaultBuffer ? "正在使用独立路由，请在连接卡片里调整。" : null;

        string Actual(IEnumerable<string> values, string fallback)
        {
            var unique = values.Distinct().Take(2).ToArray();
            return unique.Length > 1 ? "各设备不同" : unique.FirstOrDefault() ?? fallback;
        }

        var streams = links.Where(l => l.Connected && l.Route != null);
        var quality = qualityReason == null ? cfg.Codec.Label() :
            Actual(streams.Select(l => l.Route!.Codec.Label()), "等待对方选择");
        var buffer = bufferReason == null ? Picker.Summary(new(cfg.BufferMs, cfg.CustomBuffer)) :
            Actual(streams.Where(l => l.Route!.Receive).Select(l =>
                Picker.Summary(new(l.Stats.BufferMs, cfg.Preferred(l.Identity, l.Incoming).CustomBuffer))), "未接收");
        string detail = !state.HasNative ? "浏览器优先用 WebRTC，不可用时切换到 WSS。" : cfg.Transport switch
        {
            TransportMode.Tcp => "本机指定 TCP，优先于对方的协议偏好。",
            TransportMode.Udp => "对方指定 TCP 时使用 TCP，否则仅使用 UDP。",
            _ => "遵循对方指定的协议。双方都选自动时，优先 UDP，失败后改用 TCP。"
        };

        return D("card",
            D("split", T("传输偏好", "h2"), B("音频路由", StudioIcons.ArrowUpRight, () => Tab(1), "small ghost")),
            D("split" + (state.CanReceive ? "" : " dim"),
                D("row", I(StudioIcons.Volume2), T("接收音量", "strong")),
                T((volumeDraft ?? cfg.Volume) + "%", "bright strong")),
            StudioControls.Slider(
                minimum: 0,
                maximum: 150,
                value: volumeDraft ?? cfg.Volume,
                onChanged: state.CanReceive ? v => ChangeVolume((int)v) : null,
                disabled: !state.CanReceive),
            Picker.Field("播放缓冲", buffer, () => OpenPicker("modes"), bufferReason, I(StudioIcons.SlidersHorizontal),
                showHint: bufferReason != qualityReason),
            Line(),
            Picker.Field("音频质量", quality, () => OpenPicker("quality"), qualityReason, I(StudioIcons.Activity)),
            D("split", T("传输协议", "strong"), T(state.HasNative ? "下次连接生效" : "由浏览器协商", "quiet")),
            Tabs(["自动", "UDP", "TCP"], (int)cfg.Transport, i => Update(c => c with { Transport = (TransportMode)i }), state.HasNative),
            T(detail, "tiny"));
    }
}
