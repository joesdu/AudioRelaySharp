using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using A = AwA.Arc.ArcIcons;
using Button = AwAUI.UI.Button;

namespace Relay;

public sealed partial class Studio
{
    CancellationTokenSource? voiceJob;
    volatile int voiceProgress = -1;
    VoiceTrial? trial;
    VoiceOptions voiceDraft;
    readonly int[] eq = new int[10];
    string voiceStep = "", trialStep = "", trialSource = "mic", trialSink = "default";
    Link? trialPeer;
    long? talkPointer;
    bool talkKey;
    VoiceControl Voice => Engine.Voice;

    void ReleaseTalk()
    {
        if (!talkKey && talkPointer == null) return;
        talkKey = false;
        talkPointer = null;
        Voice.Hold(this, false);
    }

    Button MicButton()
    {
        if (!C.PushToTalk)
            return B(Voice.Muted ? "打开麦克风" : "闭麦", Voice.Muted ? A.Mic : A.BellOff,
                () => Voice.Mute(), Voice.Muted ? "small stop" : "small");
        var press = new Button
        {
            Class = Voice.Muted ? "btn small" : "btn small main",
            Children = [I(A.Mic), T(Voice.Muted ? "按住说话" : "正在说话")],
            OnPointerDown = e =>
            {
                if (!e.IsPrimary || e.Button != PointerButtons.Left || e.DefaultPrevented || talkPointer != null) return;
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
                talkPointer = e.PointerId;
                Voice.Hold(this, true);
            },
            OnPointerUp = End, OnPointerCancel = End,
            OnKeyDown = e =>
            {
                if (e.Key is not (" " or "Space" or "Enter") || talkKey) return;
                e.PreventDefault();
                talkKey = true;
                Voice.Hold(this, true);
            },
            OnKeyUp = e => { if (e.Key is " " or "Space" or "Enter") ReleaseTalk(); },
            OnBlur = _ => ReleaseTalk()
        };
        return press;

        void End(PointerEvent e)
        {
            if (talkPointer != e.PointerId) return;
            ReleaseTalk();
            e.CurrentTarget?.ReleasePointerCapture(e.PointerId);
        }
    }

    void OpenVoice()
    {
        popup = "voice";
        RefreshDevices();
    }

    // Loading a model, creating a new stream state and running a trial can
    // all involve blocking work. Only post the result back to the UI.
    void ImportModel() => Run(async () =>
    {
        var file = await Platform.Files.OpenFileAsync(new FilePickerOptions { Title = L("导入降噪模型") });
        if (file != null && popup == "models" && Root != null) ApplyVoice(o => o, file: file);
    });

    void ApplyVoice(Func<VoiceOptions, VoiceOptions> update, NoiseModel download = NoiseModel.None, StorageFile? file = null)
    {
        if (voiceJob != null || Root?.Host?.Dispatcher is not { } dispatcher) return;
        var job = voiceJob = new();
        voiceProgress = -1;
        voiceStep = file != null ? "正在导入并校验…" : download == NoiseModel.None ? "正在应用…" : "正在下载并校验…";
        _ = Task.Run(async () =>
        {
            string? error = null;
            try
            {
                if (file != null)
                {
                    await using var input = await file.OpenReadAsync().ConfigureAwait(false);
                    var id = await Voice.Models.ImportAsync(input, job.Token).ConfigureAwait(false);
                    Voice.Update(o => o with { Model = id }, job.Token);
                }
                else
                {
                    if (download != NoiseModel.None)
                        await Voice.Models.DownloadAsync(download, job.Token, n => voiceProgress = n).ConfigureAwait(false);
                    Voice.Update(update, job.Token);
                }
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            catch (Exception e) { error = e.Message; }
            dispatcher.Post(() =>
            {
                voiceJob = null;
                voiceStep = "";
                voiceProgress = -1;
                bool cancelled = job.IsCancellationRequested;
                job.Dispose();
                if (Root == null) return;
                if (error != null) Toast(error);
                else if (!cancelled && popup is "models" or "equalizer") popup = "voice";
                Invalidate();
            });
        });
    }

    Node VoiceSheet()
    {
        var current = Voice.Options;
        var model = current.Model == NoiseModel.None ? L("关闭") : VoiceModel.Get(current.Model).Title;
        var reset = B("还原为原声", A.RotateCcw, () => ApplyVoice(_ => default), "ghost small");
        reset.Disabled = current.Bypass || voiceJob != null;
        return Sheet("麦克风",
            D("split wrap", D("row", I(A.Mic), T(Voice.Muted ? "已闭麦" : Voice.MicrophoneInUse ? "麦克风开启" : "麦克风待命", "strong")), MicButton()),
            T("仅处理本机麦克风和送入虚拟麦克风的声音。建议只在一端启用降噪。", "quiet"),
            Voice.Warning is { } warning ? T(warning, "danger") : null,
            D("split", T("人声预设", "strong"), current.Preset == VoicePreset.Custom ? T("自定义", "bright") : null),
            Tabs(["平直", "会议", "嘈杂", "播客"], (int)current.Preset,
                i => ApplyVoice(o => VoiceOptions.For((VoicePreset)i) with { Model = o.Model }), voiceJob == null),
            Picker.Field("AI 降噪", model, () => Do(() => popup = "models"), voiceStep.Length > 0 ? voiceStep : null, I(A.Sparkles)),
            B("均衡器与语音处理", A.SlidersHorizontal, () =>
            {
                if (voiceJob != null) return;
                voiceDraft = current;
                for (int i = 0; i < eq.Length; i++) eq[i] = current.Eq[i];
                popup = "equalizer";
            }),
            B("4 秒试音 · 原声对比", A.Play, OpenTrial, "main"),
            Toggle("按住说话", "松开自动闭麦，开启后默认为静音", C.PushToTalk, Voice.SetPushToTalk),
            !OperatingSystem.IsAndroid() ? Toggle("全局麦克风快捷键", ShortcutStatus(),
                C.MicHotkeys, on => BindShortcut(on, true)) : null,
            host.FloatingMic != null ? Toggle("悬浮麦克风", "使用麦克风并切到后台时显示，可拖动", C.FloatingMic,
                on =>
                {
                    if (host.FloatingMic(on)) Update(c => c with { FloatingMic = on });
                    else Toast("请允许显示在其他应用上层，再回来开启。");
                }) : null,
            OperatingSystem.IsAndroid() ? T("可在系统快捷设置中添加麦克风磁贴，也可以在通知栏控制。", "quiet") : null,
            reset);
    }

    Node ModelsSheet()
    {
        var current = Voice.Options.Model;
        bool busy = voiceJob != null;
        var list = D("choices");
        foreach (var item in VoiceModel.All)
        {
            bool local = Voice.Models.Present(item.Id);
            bool active = item.Id == current;
            bool narrow = item.Id == NoiseModel.Gtcrn;
            string size = narrow ? $"{item.Bytes / 1024f:F0} KiB" : $"{item.Bytes / 1048576f:F2} MiB";
            var select = B(active ? "使用中" : local ? "启用" : "下载并启用", local ? A.Check : A.Download,
                () => ApplyVoice(o => o with { Model = item.Id }, local ? NoiseModel.None : item.Id),
                active ? "small solid" : "small");
            select.Disabled = busy || active;
            var copy = B("", A.Copy, () => Copy(item.Download.AbsoluteUri), "ghost square");
            copy.AriaLabel = L("复制下载链接");
            list.Children.Add(D("detail",
                D("split wrap", T(item.Title, "h3"), D("row", T(size, "quiet"), copy)),
                T(narrow ? "16 kHz · 轻量语音，适合移动设备" : item.Id == NoiseModel.DeepFilterNet3 ?
                    "48 kHz · 全频语音，推荐先试" : "48 kHz · 另一种全频降噪，可对比音色", "quiet"),
                D("split wrap", T($"+{item.DelayMs} ms", "bright"), select),
                !busy && local && !active ? B("重新下载", A.RefreshCw,
                    () => ApplyVoice(o => o with { Model = item.Id }, item.Id), "small ghost") : null));
        }
        return Sheet("AI 降噪",
            T("在本机处理。选中后才从 GitHub 下载。标注的是算法延迟，实际还受设备与缓冲影响。", "quiet"),
            busy ? D("split wrap", T(L(voiceStep) + (voiceProgress >= 0 ? $" {voiceProgress}%" : ""), "bright"), B("取消", A.X, () => voiceJob?.Cancel(), "small")) :
            current != NoiseModel.None ? B("关闭 AI 降噪", A.X, () => ApplyVoice(o => o with { Model = NoiseModel.None })) : null,
            list,
            !busy && Platform.Files.IsSupported ? B("导入降噪模型", A.Upload, ImportModel, "secondary") : null,
            T("也可复制链接，下载原文件后导入，无需解压。", "quiet"),
            !OperatingSystem.IsAndroid() ? B("复制模型目录", A.Copy, () => Copy(Voice.Models.Folder), "ghost small") : null);
    }

    Node EqualizerSheet()
    {
        void Draft(VoiceOptions next) { voiceDraft = next; Invalidate(); }
        var draft = voiceDraft;
        var bands = D("col");
        for (int i = 0; i < eq.Length; i++)
        {
            int band = i, hz = Equalizer.Frequencies[i];
            string name = hz < 1000 ? hz + " Hz" : hz / 1000 + " kHz";
            bands.Children.Add(D("row", T(name, "tiny band"),
                new AwAUI.Controls.Slider
                {
                    Class = "grow", Minimum = -12, Maximum = 12, Value = eq[i], SmallChange = 1,
                    AriaLabel = name, ValueText = eq[i] + " dB",
                    ValueChanged = v => { eq[band] = (int)Math.Round(v); Invalidate(); }
                }, T($"{eq[i]:+0;-0;0} dB", "bright bandvalue")));
        }
        return Sheet("均衡器与语音处理",
            Toggle("低切", "减轻风声和桌面震动", draft.LowCut, v => Draft(draft with { LowCut = v })),
            Toggle("自动增益", "平衡远近不同的说话声", draft.AutoGain, v => Draft(draft with { AutoGain = v })),
            Toggle("减弱尾音", "停顿时加快背景音衰减", draft.ReduceTail, v => Draft(draft with { ReduceTail = v })),
            Toggle("噪声门", "降低阈值以下的声音", draft.GateDb != 0, v => Draft(draft with { GateDb = v ? -52 : 0 })),
            draft.GateDb != 0 ? D("row", new AwAUI.Controls.Slider
            {
                Class = "grow", Minimum = -75, Maximum = -20, Value = draft.GateDb, SmallChange = 1,
                AriaLabel = L("噪声门"), ValueChanged = v => Draft(draft with { GateDb = (int)Math.Round(v) })
            }, T(draft.GateDb + " dB", "bright")) : null,
            Line(), D("split", T("十段均衡器", "h3"), B("重置", A.RotateCcw, () => Array.Clear(eq), "small ghost")),
            bands, B(voiceJob == null ? "应用" : voiceStep, A.Check, () =>
            {
                var value = voiceDraft with { Preset = VoicePreset.Custom, Eq = Equalizer.From(eq) };
                ApplyVoice(old => value with { Model = old.Model });
            }, "main"));
    }

    void StopTrial()
    {
        trial?.Dispose();
        trial = null;
        trialPeer = null;
        trialStep = "";
    }

    void OpenTrial()
    {
        StopTrial();
        var connected = Engine.Links;
        trialPeer = connected.FirstOrDefault(l => l.Connected && l.Stats.MicSink);
        trialSource = connected.FirstOrDefault(l => l.Connected && l.Stats.MicSource)?.Route?.Source ?? "mic";
        trialSink = "default";
        trial = new(Engine);
        popup = "trial";
    }

    void StartTrial(bool? processed)
    {
        if (trialStep.Length > 0 || trial is not { } current || Root?.Host?.Dispatcher is not { } dispatcher) return;
        trialStep = processed switch { null => "录制中…", false => "正在播放原声…", _ => "正在播放处理效果…" };
        var input = trialSource;
        var output = trialSink;
        var remote = trialPeer?.Stats;
        Run(async () =>
        {
            try
            {
                if (!processed.HasValue && remote == null && host.Prepare != null) await host.Prepare(input);
                if (trial != current) return;
                _ = Task.Run(async () =>
                {
                    string? error = null;
                    try
                    {
                        if (processed is bool enabled) await current.PlayAsync(enabled, output);
                        else await current.RecordAsync(input, remote);
                    }
                    catch (OperationCanceledException) { error = "试音超时，请检查设备"; }
                    catch (Exception e) { error = e.Message; }
                    dispatcher.Post(() =>
                    {
                        if (trial != current) return;
                        trialStep = "";
                        if (error != null) Toast(error);
                        Invalidate();
                    });
                });
            }
            catch { if (trial == current) trialStep = ""; throw; }
        });
    }

    Node TrialSheet()
    {
        bool busy = trialStep.Length > 0;
        var peers = Engine.Links.Where(l => l.Connected && l.Stats.MicSink).ToArray();
        var inputs = devices.Where(d => d.Capture && VoiceControl.IsMic(d.Id)).ToArray();
        var outputs = devices.Where(d => !d.Capture && d.Id != "virtual" &&
            !d.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) &&
            !d.Name.Contains("BlackHole", StringComparison.OrdinalIgnoreCase)).ToArray();
        var record = B(trial?.Available == true ? "重新录制" : "录制 4 秒", A.Mic, () => StartTrial(null), "main");
        record.Disabled = busy || Voice.Muted || Engine.Paused ||
            (trialPeer != null ? !peers.Contains(trialPeer) : !inputs.Any(d => d.Id == trialSource));
        var raw = B("原声", A.Play, () => StartTrial(false), "grow");
        var processed = B("处理后", A.Play, () => StartTrial(true), "grow secondary");
        raw.Disabled = processed.Disabled = busy || trial?.Available != true || !outputs.Any(d => d.Id == trialSink);
        return Sheet("4 秒试音 · 原声对比",
            T("试音片段只保存在内存，退出此页即清除。播放时会暂时静音本机发送的声音。", "quiet"),
            D("stack", T("录音来源", "quiet"), new AwAUI.Controls.ComboBox
            {
                Class = "field", Disabled = busy,
                ItemsSource = peers.Select(l => l.Name).Concat(inputs.Select(d => L(d.Name))).ToArray(),
                SelectedIndex = trialPeer != null ? Array.IndexOf(peers, trialPeer) :
                    Array.FindIndex(inputs, d => d.Id == trialSource) is int idx && idx >= 0 ? peers.Length + idx : -1,
                SelectedIndexChanged = i =>
                {
                    if (busy || i < 0 || i >= inputs.Length + peers.Length) return;
                    trialPeer = i < peers.Length ? peers[i] : null;
                    if (trialPeer == null) trialSource = inputs[i - peers.Length].Id;
                    Invalidate();
                }
            }),
            D("stack", T("试听设备", "quiet"), new AwAUI.Controls.ComboBox
            {
                Class = "field", Disabled = busy, ItemsSource = outputs.Select(d => L(d.Name)).ToArray(),
                SelectedIndex = Array.FindIndex(outputs, d => d.Id == trialSink),
                SelectedIndexChanged = i => { if (!busy && i >= 0 && i < outputs.Length) { trialSink = outputs[i].Id; Invalidate(); } }
            }),
            busy ? D("split", T(trialStep, "bright"), B("停止", A.Square, OpenTrial, "small stop")) : record,
            (Voice.Muted || Engine.Paused) && !busy ? T("请先解除静音", "quiet") : null,
            D("row", raw, processed),
            Voice.Options.Bypass ? T("当前为原声，请先选择一个人声预设或降噪模型。", "quiet") : null);
    }
}
