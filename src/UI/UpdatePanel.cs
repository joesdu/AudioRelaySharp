using System.Globalization;
using AwAUI.Platform;
using AwAUI.Threading;
using AwAUI.UI;

namespace Relay;

// This is mounted once per view. Rebuilding a card or switching tabs must
// never initiate another HTTP request or interrupt an active connection.
internal sealed class UpdatePanel(UpdateSettings initial, Action<UpdateSettings> save,
    Func<string, string> translate, Action redraw, PlatformServices platform, IDispatcher? dispatcher, Action<bool> present) : IDisposable
{
    UpdateSettings state = initial;
    CancellationTokenSource? active;
    long nextPoll = Environment.TickCount64 + 15000;
    UpdateError error;
    string feedback = "";
    bool automatic, disposed;
    static Version Current => ReleaseUpdates.Installed;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public void Tick()
    {
        if (Environment.TickCount64 < nextPoll) return;
        nextPoll = Environment.TickCount64 + 60000;
        if (state.Due(Now)) Check(true);
    }

    void Change(UpdateSettings settings)
    {
        state = settings;
        try { save(settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            feedback = "更新偏好仅在本次运行中有效";
        }
        redraw();
    }

    void Enable(bool enabled)
    {
        if (!enabled && automatic) Cancel();
        feedback = "";
        error = UpdateError.None;
        Change(state with { Disabled = !enabled });
        if (state.Due(Now)) Check(true);
    }

    void Check(bool background)
    {
        if (disposed || active != null) return;
        active = new CancellationTokenSource();
        automatic = background;
        error = UpdateError.None;
        feedback = "";
        redraw();
        _ = FetchAsync(active);
    }

    async Task FetchAsync(CancellationTokenSource request)
    {
        var token = request.Token;
        UpdateResult result;
        try
        {
            result = OperatingSystem.IsBrowser()
                ? await ReleaseUpdates.CheckAsync(token)
                : await Task.Run(() => ReleaseUpdates.CheckAsync(token), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Some mobile HTTP backends surface platform exceptions directly.
            result = new(null, UpdateError.Offline);
        }
        if (token.IsCancellationRequested) return;
        void Complete()
        {
            if (active != request || disposed) return;
            active = null;
            request.Dispose();
            error = result.Error;
            Change(state.Record(result, Now));
            if (result.Version != null && (!automatic || state.ShouldNotify(Current))) present(automatic);
        }
        if (dispatcher != null) dispatcher.Post(Complete);
        else Complete();
    }

    async void Open(Uri address)
    {
        bool launched;
        try { launched = await platform.Launcher.LaunchUriAsync(address); }
        catch (Exception e) when (e is not OutOfMemoryException) { launched = false; }
        if (launched || disposed) return;
        feedback = "无法打开浏览器，请在 GitHub 搜索 AudioRelaySharp";
        redraw();
    }

    void Cancel()
    {
        var request = active;
        active = null;
        request?.Cancel();
        request?.Dispose();
    }

    public void Dispose()
    {
        disposed = true;
        Cancel();
    }

    static Div D(string cls, params Node?[] nodes) => new() { Class = cls, Children = new NodeList(nodes.AsSpan()) };
    static Text T(string label, string cls) => new(label) { Class = cls };
    Button B(string label, string cls, Action click, bool disabled = false) => new()
    {
        Class = "btn small " + cls + (disabled ? " dim" : ""), Disabled = disabled,
        OnClick = disabled ? null : _ => click(), Children = [new Text(translate(label))]
    };

    string Title => translate("发现新版本") + "  v" + state.Latest;
    string Detail => OperatingSystem.IsBrowser() ? translate("请在共享端更新，然后刷新此页面。") :
        translate("查看发行说明并选择适合此设备的安装包。");

    string? Notes => translate("发现新版本") == "发现新版本" ? state.Notes ?? state.NotesEnglish : state.NotesEnglish ?? state.Notes;
    Uri? Package => ReleaseUpdates.Package(state.Latest, state.Asset);
    void Show() => present(false);

    public Node Dialog(Action close)
    {
        var download = Package;
        var rows = D("sheetbody");
        rows.Children.Add(T(state.HasUpdate(Current) ? Title : translate("已是最新版本") + "  v" + state.Latest, "h2"));
        if (Notes is { Length: > 0 } notes)
        {
            rows.Children.Add(T(translate("本版新功能与改进"), "strong bright"));
            foreach (var item in notes.Split('\n', 7).Take(6)) rows.Children.Add(T("•  " + item, "quiet"));
        }
        if (OperatingSystem.IsBrowser()) rows.Children.Add(T(Detail, "quiet"));
        if (download != null && state.HasUpdate(Current))
        {
            rows.Children.Add(T(state.Asset!, "tiny"));
            rows.Children.Add(T(translate("从 GitHub 下载，完成后打开文件安装或替换。"), "quiet"));
        }
        if (feedback != "") rows.Children.Add(T(translate(feedback), "quiet"));
        return D("overlay", D("sheet dialog updates",
            D("split", T(translate("软件更新"), "strong"), B("关闭", "ghost", close)),
            rows,
            D("row wrap",
                download != null && state.HasUpdate(Current) ? B("下载对应版本", "main", () => Open(download)) : null,
                B("发行说明", "", () => Open(ReleaseUpdates.Details(state.Latest))),
                state.ShouldNotify(Current) ? B("忽略此版本", "ghost", () =>
                {
                    Change(state with { Dismissed = state.Latest });
                    close();
                }) : null)));
    }

    public Node? Announcement(bool narrow)
    {
        if (!state.ShouldNotify(Current)) return null;
        return D(narrow ? "card updates highlight" : "card updates highlight split-update",
            D(narrow ? "stack" : "stack grow", T(Title, "strong bright"),
                T(feedback.Length > 0 ? translate(feedback) : Notes?.Split('\n', 2)[0] ?? Detail, "quiet")),
            D("row wrap", B("查看新版", "main", Show),
                B("忽略此版本", "ghost", () => Change(state with { Dismissed = state.Latest }))));
    }

    public Node Card(ThemePicker themes, bool narrow)
    {
        bool newer = state.HasUpdate(Current);
        bool busy = active != null;
        string? problem = error switch
        {
            UpdateError.Timeout => "检查超时，请稍后重试",
            UpdateError.Offline => "无法连接 GitHub，请检查网络",
            UpdateError.RateLimit => "GitHub 暂时限制了请求，请稍后再试",
            UpdateError.InvalidRelease => "无法识别发行信息，请稍后重试",
            _ => null
        };
        string status = newer ? Title : busy ? translate("正在检查更新…") :
            problem != null ? translate(problem) :
            ReleaseUpdates.ParseVersion(state.Latest) != null ? translate("已是最新版本") : translate("尚未检查");
        string hint = state.Disabled ? translate("仅手动检查 GitHub 正式版") : translate("每天检查 GitHub 正式版");
        if (state.LastSuccess > 0 && state.LastSuccess <= Now)
            hint += "  ·  " + translate("上次检查") + " " +
                DateTimeOffset.FromUnixTimeSeconds(state.LastSuccess).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        return D("card updates",
            D("split wrap", D("row", T(translate("软件更新"), "h2"), T("v" + Current, "quiet")),
                themes.Toggle("自动检查更新", !state.Disabled, Enable)),
            D(narrow ? "col" : "split",
                D(narrow ? "stack" : "stack grow", T(status, newer ? "strong bright" : "strong"), T(hint, "quiet"),
                    newer ? T(problem == null ? Detail : translate(problem), "quiet") : null,
                    feedback.Length > 0 ? T(translate(feedback), "quiet") : null),
                D("row wrap", B(busy ? "检查中…" : "检查更新", newer ? "" : "solid", () => Check(false), busy),
                    newer ? B("查看新版", "main", Show) : problem != null ? B("前往发布页", "", () => Open(ReleaseUpdates.Downloads)) : null)));
    }
}
