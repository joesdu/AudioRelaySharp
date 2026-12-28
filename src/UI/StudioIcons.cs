using WowUI.Lucide.Icons;
using WowUI.Style;

namespace Relay;

/// <summary>
/// Maps all 35 icons used by AudioRelaySharp onto <c>WowUI.Lucide.Icons</c> immutable GPU vector specs.
/// Zero central icon catalog is referenced so Native AOT trims every unused Lucide icon.
/// </summary>
internal static class StudioIcons
{
    public static NodeVectorPathSpec Activity => LucideActivity.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowDown => LucideArrowDown.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowDownUp => LucideArrowDownUp.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowLeft => LucideArrowLeft.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowRight => LucideArrowRight.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowUp => LucideArrowUp.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowUpFromLine => LucideArrowUpFromLine.Data.DefaultSpec;
    public static NodeVectorPathSpec ArrowUpRight => LucideArrowUpRight.Data.DefaultSpec;
    public static NodeVectorPathSpec BellOff => LucideBellOff.Data.DefaultSpec;
    public static NodeVectorPathSpec ChartLine => LucideChartLine.Data.DefaultSpec;
    public static NodeVectorPathSpec Check => LucideCheck.Data.DefaultSpec;
    public static NodeVectorPathSpec Copy => LucideCopy.Data.DefaultSpec;
    public static NodeVectorPathSpec Download => LucideDownload.Data.DefaultSpec;
    public static NodeVectorPathSpec ExternalLink => LucideExternalLink.Data.DefaultSpec;
    public static NodeVectorPathSpec Fingerprint => LucideFingerprint.Data.DefaultSpec;
    public static NodeVectorPathSpec Globe => LucideGlobe.Data.DefaultSpec;
    public static NodeVectorPathSpec Laptop => LucideLaptop.Data.DefaultSpec;
    public static NodeVectorPathSpec Layers => LucideLayers.Data.DefaultSpec;
    public static NodeVectorPathSpec Link => LucideLink.Data.DefaultSpec;
    public static NodeVectorPathSpec Minus => LucideMinus.Data.DefaultSpec;
    public static NodeVectorPathSpec Moon => LucideMoon.Data.DefaultSpec;
    public static NodeVectorPathSpec Pause => LucidePause.Data.DefaultSpec;
    public static NodeVectorPathSpec Play => LucidePlay.Data.DefaultSpec;
    public static NodeVectorPathSpec RefreshCw => LucideRefreshCw.Data.DefaultSpec;
    public static NodeVectorPathSpec RotateCcw => LucideRotateCcw.Data.DefaultSpec;
    public static NodeVectorPathSpec Settings => LucideSettings.Data.DefaultSpec;
    public static NodeVectorPathSpec ShieldCheck => LucideShieldCheck.Data.DefaultSpec;
    public static NodeVectorPathSpec SlidersHorizontal => LucideSlidersHorizontal.Data.DefaultSpec;
    public static NodeVectorPathSpec Smartphone => LucideSmartphone.Data.DefaultSpec;
    public static NodeVectorPathSpec Square => LucideSquare.Data.DefaultSpec;
    public static NodeVectorPathSpec Sun => LucideSun.Data.DefaultSpec;
    public static NodeVectorPathSpec Trash2 => LucideTrash2.Data.DefaultSpec;
    public static NodeVectorPathSpec Upload => LucideUpload.Data.DefaultSpec;
    public static NodeVectorPathSpec Volume2 => LucideVolume2.Data.DefaultSpec;
    public static NodeVectorPathSpec X => LucideX.Data.DefaultSpec;
}
