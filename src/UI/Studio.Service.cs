using AwAUI.UI;
using A = AwA.Arc.ArcIcons;

namespace Relay;

public sealed partial class Studio
{
    ServiceAction pendingService;
    bool serviceBusy;

    string OfflineState => Engine.Status.Length == 0 ? "已停止" : "未连接";

    Node ServiceCard(IDesktopService service)
    {
        bool running = service.Running;
        string state = serviceBusy ? pendingService switch
        {
            ServiceAction.Stop => "正在停止…", ServiceAction.Restart => "正在重启…", _ => "正在启动…"
        } : running ? "运行中" : OfflineState;
        return D("card",
            D("split wrap", D("row", I(A.Activity), T("音频服务", "h2")), Badge(state, running && !serviceBusy)),
            serviceBusy ? null : !running
                ? T("启动音频服务后即可连接设备、设置路由和使用麦克风。", "quiet")
                : T((service.Managed ? L("由窗口启动") : L("由终端启动")) + $"  ·  PID {service.ProcessId}", "quiet"),
            !running || serviceBusy ? null : Toggle("关闭窗口时停止服务", C.Tray && host.TrayAvailable
                ? "关闭到托盘只会隐藏窗口。此设置在退出时生效。"
                : "关闭此选项后，退出窗口仍会继续传输。重新打开应用即可接管。", C.StopServiceOnClose,
                on => Update(c => c with { StopServiceOnClose = on })),
            serviceBusy ? null : running ? D("row wrap",
                B("停止服务", A.Square, () => RequestService(ServiceAction.Stop), "stop"),
                B("重启服务", A.RefreshCw, () => RequestService(ServiceAction.Restart), "secondary"))
                : B("启动服务", A.Play, () => RequestService(ServiceAction.Start), "main"));
    }

    void RequestService(ServiceAction action)
    {
        pendingService = action;
        if (action != ServiceAction.Start && (Engine.Hosting || Engine.Links.Length > 0))
            popup = "service";
        else ChangeService();
    }

    Node ServiceSheet() => Sheet(pendingService == ServiceAction.Restart ? "重启服务" : "停止服务",
        T("这会断开所有设备，并结束当前音频传输。窗口会保持打开。", "quiet"),
        D("row", B("取消", A.X, CloseSheet, "grow"),
            B(pendingService == ServiceAction.Restart ? "重启服务" : "停止服务", A.Check, ChangeService, "stop grow")));

    void ChangeService()
    {
        if (serviceBusy || host.Service is not { } service) return;
        popup = "";
        serviceBusy = true;
        FlushVolume();
        ReleaseTalk();
        UnbindShortcut();
        Run(async () =>
        {
            try { await service.ChangeAsync(pendingService); }
            finally
            {
                serviceBusy = false;
                if (Root != null) ServiceChanged();
            }
        });
    }

    void ServiceChanged()
    {
        ReleaseTalk();
        UnbindShortcut();
        popup = "";
        volumeDraft = null;
        editing = null;
        scenePeer = null;
        devices = [];
        devicesRequested = refreshAgain = false;
        if (host.Service?.Running == true)
        {
            draftName = C.Name;
            SetTheme();
            if (C.MicHotkeys) BindShortcut(true, false);
            RefreshOverview();
        }
        Invalidate();
    }
}
