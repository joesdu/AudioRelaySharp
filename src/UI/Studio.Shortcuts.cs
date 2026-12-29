using AwAUI.Platform;
using AwAUI.UI;
using A = AwA.Arc.ArcIcons;

namespace Relay;

public sealed partial class Studio
{
    GlobalHotKeyRegistration? shortcut;
    IShortcutPortal? portal;
    CancellationTokenSource? shortcutStop;
    MicGesture boundKey, draftKey;
    KeyModifiers recordingModifiers;
    PhysicalKey consumedKey;
    ShortcutState shortcutState;
    int shortcutEpoch, keyActive;
    bool recording, localDown, portalDown;
    string shortcutParent = "", shortcutError = "", bindingDesktop = "";
    readonly object keyboard = new();
    readonly Ref<Element> keyTarget = new();
    UIRoot? keyRoot;
    Window? keyWindow;

    void AttachKeyboard(UIRoot root, Window window)
    {
        keyRoot = root;
        keyWindow = window;
        root.Input.PreviewKeyDown += ShortcutDown;
        root.FocusManager.FocusChanged += KeyFocusChanged;
        window.Deactivated += WindowDeactivated;
    }

    void DetachKeyboard()
    {
        if (keyRoot == null) return;
        keyRoot.Input.PreviewKeyDown -= ShortcutDown;
        keyRoot.FocusManager.FocusChanged -= KeyFocusChanged;
        keyWindow!.Deactivated -= WindowDeactivated;
        keyRoot = null;
        keyWindow = null;
    }

    void KeyFocusChanged(FocusChangedEventArgs _)
    {
        if (keyRoot?.FocusManager.FocusedElement == null) EndLocal();
    }


    static string Label(MicGesture gesture) => gesture.Label(OperatingSystem.IsMacOS(), OperatingSystem.IsWindows());
    MicGesture SavedKey => MicGesture.TryRead(C.MicShortcut, out var key) ? key : MicGesture.Default;

    void OpenShortcut()
    {
        shortcutParent = popup;
        draftKey = SavedKey;
        shortcutError = "";
        bindingDesktop = host.WaylandKeys?.Desktop ?? "";
        popup = "shortcut";
        Invalidate();
    }

    void EndRecording()
    {
        recording = false;
        recordingModifiers = 0;
    }

    void WindowDeactivated(Window _)
    {
        consumedKey = PhysicalKey.Unknown;
        ReleaseTalk();
        EndLocal();
        if (!recording) return;
        EndRecording();
        Invalidate();
    }

    void UnbindShortcut()
    {
        ++shortcutEpoch;
        EndLocal();
        EndRecording();
        portalDown = false;
        Voice.Hold(keyboard, false);
        shortcutStop?.Cancel();
        shortcutStop?.Dispose();
        shortcutStop = null;
        shortcut?.Dispose();
        shortcut = null;
        portal?.Dispose();
        portal = null;
        boundKey = default;
        shortcutState = default;
    }

    string ShortcutStatus() => shortcutState.Scope switch
    {
        ShortcutScope.Disabled => "已关闭",
        ShortcutScope.Pending => "正在等待系统授权…",
        ShortcutScope.Global => "全局可用",
        ShortcutScope.Occupied => "按键冲突，仅限窗口内",
        ShortcutScope.Rejected => "未获授权，仅限窗口内",
        ShortcutScope.Unassigned => "请在系统中分配按键",
        ShortcutScope.Lost => "系统连接中断，仅限窗口内",
        _ => "仅限窗口内"
    };

    Node ShortcutField()
    {
        string key = shortcutState.Trigger ?? Label(SavedKey);
        return Picker.Field("麦克风快捷键", key + " · " + L(ShortcutStatus()), OpenShortcut, icon: I(A.Keyboard));
    }

    void BindShortcut(bool enabled, bool save, MicGesture? choice = null)
    {
        shortcutError = "";
        var key = choice ?? SavedKey;
        if (!enabled)
        {
            UnbindShortcut();
            if (save) Prefs.Update(c => c with { MicHotkeys = false });
            return;
        }
        if (!key.Valid || host.Service?.Running == false) return;
        if (!save && !MicGesture.TryRead(C.MicShortcut, out _))
        {
            // Never enable an unintended global binding for a damaged preference.
            Prefs.Update(c => c with { MicHotkeys = false });
            return;
        }
        if (shortcut != null && key == boundKey) return;
        var dispatcher = Root?.Host?.Dispatcher;
        if (dispatcher == null) return;

        int epoch = shortcutEpoch + 1;
        GlobalHotKeyRegistration? replacement = null;
        if (host.WaylandKeys == null)
        {
            try
            {
                replacement = Platform.HotKeys.Register(key.Gesture, () =>
                {
                    if (epoch == shortcutEpoch) ShortcutPressed();
                });
            }
            catch (Exception e) { Engine.Report(e.Message); }
            if (replacement == null && shortcut != null)
            {
                shortcutError = "组合键已被占用，原快捷键仍然有效。";
                return;
            }
        }

        UnbindShortcut();
        boundKey = key;
        shortcut = replacement;
        if (save) Prefs.Update(c => c with { MicHotkeys = true, MicShortcut = key.Stored });
        if (host.WaylandKeys is { } backend)
        {
            shortcutState = new(ShortcutScope.Pending);
            portal = backend.Bind(key, C.English, save, down => dispatcher.Post(() =>
            {
                if (epoch != shortcutEpoch) return;
                PortalPress(down);
            }), status => dispatcher.Post(() =>
            {
                if (epoch != shortcutEpoch || Root == null) return;
                PortalPress(false);
                EndLocal();
                shortcutState = status;
                Invalidate();
            }));
        }
        else
        {
            shortcutState = new(shortcut == null ? ShortcutScope.Occupied : ShortcutScope.Global);
            if (shortcut != null) shortcutStop = new();
        }
    }

    void AcceptRecording(MicGesture gesture)
    {
        if (!gesture.Valid)
        {
            shortcutError = "请加上 Ctrl、Alt 或系统键，或单独使用 F1–F12。";
        }
        else
        {
            draftKey = gesture;
            shortcutError = "";
            EndRecording();
        }
        Invalidate();
    }

    void ShortcutDown(KeyEvent e)
    {
        if (recording && popup == "shortcut")
        {
            e.PreventDefault();
            e.StopPropagation();
            if (e.IsRepeat) return;
            consumedKey = e.PhysicalKey;
            if (e.PhysicalKey == PhysicalKey.Escape)
            {
                EndRecording();
                shortcutError = "";
                Invalidate();
            }
            else if (MicGesture.Modifier(e.PhysicalKey) is var mod && mod != 0)
            {
                recordingModifiers = e.Modifiers | mod;
                Invalidate();
            }
            else AcceptRecording(new(e.PhysicalKey, e.Modifiers));
            return;
        }

        if (!boundKey.Valid || e.IsComposing || e.PhysicalKey != boundKey.Key || e.Modifiers != boundKey.Modifiers ||
            shortcutState.Scope is ShortcutScope.Global or ShortcutScope.Disabled || Engine.Requests.Length != 0)
            return;
        e.PreventDefault();
        e.StopPropagation();
        if (e.IsRepeat || localDown || portalDown) return;
        // Without a focused child AwAUI dispatches to the document root
        // above the app. Give the matching key-up an attached target.
        if (keyRoot?.FocusManager.FocusedElement == null && keyTarget.Current?.Focus() != true) return;
        consumedKey = e.PhysicalKey;
        localDown = true;
        ActivateKeyboard();
    }

    void ShortcutUp(KeyEvent e)
    {
        if (recording)
        {
            recordingModifiers &= ~MicGesture.Modifier(e.PhysicalKey);
            Invalidate();
        }
        if (e.PhysicalKey != PhysicalKey.Unknown && e.PhysicalKey == consumedKey)
            consumedKey = PhysicalKey.Unknown;
        else if (!recording && (!localDown || !boundKey.ReleasedBy(e.PhysicalKey))) return;
        e.PreventDefault();
        e.StopPropagation();
        EndLocal();
    }

    void EndLocal()
    {
        if (!localDown) return;
        localDown = false;
        Voice.Hold(keyboard, false);
    }

    void ActivateKeyboard()
    {
        if (C.PushToTalk) Voice.Hold(keyboard, true);
        else Voice.Mute();
    }

    void PortalPress(bool down)
    {
        if (portalDown == down) return;
        if (!down)
        {
            portalDown = false;
            Voice.Hold(keyboard, false);
            return;
        }
        if (recording) { AcceptRecording(boundKey); return; }
        if (localDown || Engine.Requests.Length != 0) return;
        portalDown = true;
        ActivateKeyboard();
    }

    void ShortcutPressed()
    {
        if (shortcutStop == null) return;
        if (recording) { AcceptRecording(boundKey); return; }
        if (Engine.Requests.Length != 0) return;
        if (!C.PushToTalk) { Voice.Mute(); return; }
        if (host.HoldShortcut is not { } hold || !Voice.MicrophoneInUse ||
            Interlocked.CompareExchange(ref keyActive, 1, 0) != 0) return;
        var token = shortcutStop.Token;
        var key = boundKey;
        _ = Task.Run(async () =>
        {
            try { await hold(Voice, key, token).ConfigureAwait(false); }
            catch (Exception e) { Engine.Report(e.Message); }
            finally { Volatile.Write(ref keyActive, 0); }
        });
    }

    Node ShortcutSheet()
    {
        var key = recording ? new MicGesture(PhysicalKey.Unknown, recordingModifiers) : draftKey;
        var name = recording && recordingModifiers == 0 ? L("请按下组合键…") : Label(key).TrimEnd('+');
        var record = B(recording ? "取消录制" : "录制快捷键", recording ? A.X : A.Keyboard, () =>
        {
            EndLocal();
            shortcutError = "";
            recordingModifiers = 0;
            recording = !recording;
        }, recording ? "main grow" : "secondary grow");
        var apply = B(C.MicHotkeys ? "应用快捷键" : "应用并启用", A.Check,
            () => BindShortcut(true, true, draftKey), "main");
        apply.Disabled = recording || C.MicHotkeys && draftKey == boundKey &&
            shortcutState.Scope is ShortcutScope.Global or ShortcutScope.Pending;
        return Sheet("麦克风快捷键",
            Toggle("启用快捷键", C.PushToTalk ? "按住组合键说话，松开即闭麦。" : "每按一次切换麦克风静音。", C.MicHotkeys,
                enabled => BindShortcut(enabled, true, draftKey)),
            D("key-preview" + (recording ? " listening" : ""), T(name, "key-label")),
            D("row", record, B("恢复默认", A.RotateCcw, () =>
            {
                EndRecording();
                shortcutError = "";
                draftKey = MicGesture.Default;
            }, "ghost")),
            T(recording ? "按 Esc 取消录制。" : "可用字母、数字、空格或 F1–F12。普通按键须搭配 Ctrl、Alt 或系统键。", "quiet"),
            shortcutError.Length == 0 ? null : T(shortcutError, "danger"),
            apply,
            C.MicHotkeys ? D("split wrap", T("当前生效", "quiet"),
                T((shortcutState.Trigger ?? Label(boundKey)) + " · " + L(ShortcutStatus()), "bright")) : null,
            shortcutState.Configurable ? B("打开系统快捷键设置", A.ExternalLink, () => portal?.Configure(), "secondary") : null,
            WaylandBinding());
    }

    Node? WaylandBinding()
    {
        if (host.WaylandKeys is not { } keys || !C.MicHotkeys ||
            shortcutState.Scope is ShortcutScope.Global or ShortcutScope.Pending) return null;
        bool portalBind = shortcutState.Scope == ShortcutScope.Unassigned && bindingDesktop.StartsWith("Hyprland", StringComparison.Ordinal);
        var help = bindingDesktop switch
        {
            "niri" => "把配置放进 niri 的 binds。旧版只支持切换闭麦，按住说话请在窗口内使用。",
            "niri (press/release)" => "仅适用于支持 press 和 release 的 niri。把配置放进 binds。",
            "Sway" => "追加到 Sway 配置后重新加载。请同时保留按下和松开两行。",
            "Xfce / labwc" => "放进 labwc 的 rc.xml 的 keyboard 段并重新加载。仅支持切换闭麦。",
            "Xfce / Wayfire" => "放进 wayfire.ini 的 command 段，请启用 command 插件。",
            "Hyprland" or "Hyprland (Lua)" when portalBind =>
                "运行 hyprctl globalshortcuts，把配置中的应用标识换成列表里的实际值。",
            "Hyprland" or "Hyprland (Lua)" => "加入 Hyprland 配置，按下与松开必须成对使用。",
            _ => "在系统键盘设置中添加自定义快捷键，将复制的命令绑定到所选按键。仅支持切换闭麦。"
        };
        return D("col",
            Line(), T("Wayland 系统绑定", "strong"),
            T("窗口内可直接使用。需要后台控制时，可手动添加以下绑定。", "quiet"),
            new AwAUI.Controls.ComboBox
            {
                Class = "field", ItemsSource = keys.Choices, SelectedIndex = Array.IndexOf(keys.Choices, bindingDesktop),
                SelectedIndexChanged = i =>
                {
                    if ((uint)i < keys.Choices.Length) { bindingDesktop = keys.Choices[i]; Invalidate(); }
                }
            },
            T(help, "quiet"),
            !portalBind && C.PushToTalk && bindingDesktop is "Sway" or "niri (press/release)" or "Hyprland" or "Hyprland (Lua)" or "Xfce / Wayfire"
                ? T("手动绑定每次最多发言 15 秒，防止丢失松键指令后持续开麦。", "quiet") : null,
            B("复制系统绑定", A.Copy, () => Copy(keys.Binding(bindingDesktop, boundKey, portalBind)), "secondary"),
            T("改键后请替换旧绑定。便携版需要把命令改为实际程序路径。", "tiny"));
    }
}
