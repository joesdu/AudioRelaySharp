using System.Globalization;

namespace Relay;

// Mounted once per view. Rebuilding a card or switching tabs must
// never initiate another HTTP request or interrupt an active connection.
internal sealed class UpdatePanel(
    UpdateSettings initial,
    Action<UpdateSettings> save,
    Func<string, string> translate,
    Action redraw,
    IStudioPlatformServices platform) : IDisposable
{
    private UpdateSettings _state = initial;
    private CancellationTokenSource? _active;
    private long _nextPoll = Environment.TickCount64 + 15000;
    private UpdateError _error;
    private string _feedback = "";
    private bool _automatic;
    private bool _disposed;
    private static Version Current => ReleaseUpdates.Installed;
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public void Tick()
    {
        if (Environment.TickCount64 < _nextPoll) return;
        _nextPoll = Environment.TickCount64 + 60000;
        if (_state.Due(Now)) Check(true);
    }

    private void Change(UpdateSettings settings)
    {
        _state = settings;
        try { save(settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _feedback = "更新偏好仅在本次运行中有效";
        }
        redraw();
    }

    private void Enable(bool enabled)
    {
        if (!enabled && _automatic) Cancel();
        _feedback = "";
        _error = UpdateError.None;
        Change(_state with { Disabled = !enabled });
        if (_state.Due(Now)) Check(true);
    }

    private void Check(bool background)
    {
        if (_disposed || _active != null) return;
        _active = new CancellationTokenSource();
        _automatic = background;
        _error = UpdateError.None;
        _feedback = "";
        redraw();
        _ = FetchAsync(_active);
    }

    private async Task FetchAsync(CancellationTokenSource request)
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
            result = new(null, UpdateError.Offline);
        }
        if (token.IsCancellationRequested) return;
        platform.Post(() =>
        {
            if (_active != request || _disposed) return;
            _active = null;
            request.Dispose();
            _error = result.Error;
            Change(_state.Record(result, Now));
        });
    }

    private async void Open()
    {
        bool launched;
        try { launched = await platform.LaunchUriAsync(ReleaseUpdates.Downloads); }
        catch (Exception e) when (e is not OutOfMemoryException) { launched = false; }
        if (launched || _disposed) return;
        _feedback = "无法打开浏览器，请在 GitHub 搜索 AudioRelaySharp";
        redraw();
    }

    private void Cancel()
    {
        var request = _active;
        _active = null;
        request?.Cancel();
        request?.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }

    private static StudioNode D(string cls, params StudioNode?[] nodes) => StudioNode.Div(cls, nodes);
    private static StudioNode T(string label, string cls) => StudioNode.TextNode(label, cls);
    private StudioNode B(string label, string cls, Action click, bool disabled = false)
    {
        var btn = StudioNode.Button("btn small " + cls + (disabled ? " dim" : ""), disabled ? null : click, T(translate(label), ""));
        btn.Disabled = disabled;
        return btn;
    }

    private string Title => translate("发现新版本") + "  v" + _state.Latest;
    private string Detail => OperatingSystem.IsBrowser()
        ? translate("请在共享端更新，然后刷新此页面。")
        : translate("查看发行说明并选择适合此设备的安装包。");

    public StudioNode? Announcement(bool narrow)
    {
        if (!_state.ShouldNotify(Current)) return null;
        return D(narrow ? "card updates highlight" : "card updates highlight split-update",
            D(narrow ? "stack" : "stack grow", T(Title, "strong bright"),
                T(_feedback.Length > 0 ? translate(_feedback) : Detail, "quiet")),
            D("row wrap", B("查看新版", "main", Open),
                B("忽略此版本", "ghost", () => Change(_state with { Dismissed = _state.Latest }))));
    }

    public StudioNode Card(ThemePicker themes, bool narrow)
    {
        bool newer = _state.HasUpdate(Current);
        bool busy = _active != null;
        string? problem = _error switch
        {
            UpdateError.Timeout => "检查超时，请稍后重试",
            UpdateError.Offline => "无法连接 GitHub，请检查网络",
            UpdateError.RateLimit => "GitHub 暂时限制了请求，请稍后再试",
            UpdateError.InvalidRelease => "无法识别发行信息，请稍后重试",
            _ => null
        };
        string status = newer ? Title : busy ? translate("正在检查更新…") :
            problem != null ? translate(problem) :
            ReleaseUpdates.ParseVersion(_state.Latest) != null ? translate("已是最新版本") : translate("尚未检查");
        string hint = _state.Disabled ? translate("仅手动检查 GitHub 正式版") : translate("每天检查 GitHub 正式版");
        if (_state.LastSuccess > 0 && _state.LastSuccess <= Now)
            hint += "  ·  " + translate("上次检查") + " " +
                DateTimeOffset.FromUnixTimeSeconds(_state.LastSuccess).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        return D("card updates",
            D("split wrap", D("row", T(translate("软件更新"), "h2"), T("v" + Current, "quiet")),
                themes.Toggle("自动检查更新", !_state.Disabled, Enable)),
            D(narrow ? "col" : "split",
                D(narrow ? "stack" : "stack grow", T(status, newer ? "strong bright" : "strong"), T(hint, "quiet"),
                    newer ? T(problem == null ? Detail : translate(problem), "quiet") : null,
                    _feedback.Length > 0 ? T(translate(_feedback), "quiet") : null),
                D("row wrap", B(busy ? "检查中…" : "检查更新", newer ? "" : "solid", () => Check(false), busy),
                    newer ? B("查看新版", "main", Open) : problem != null ? B("前往发布页", "", Open) : null)));
    }
}
