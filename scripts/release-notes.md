## AudioRelaySharp 0.6.0 · Wireless headset & voice studio / 手机无线耳麦与人声处理

- Pick **Headset** on the computer and phone to hear the computer and send your mic to a separate input. The phone can ask the host to fix sidetone.
- Compare four seconds of your voice before and after processing. Try voice presets, a 10-band EQ and optional local GTCRN, DeepFilterNet 3 or 2 downloads.
- Mute the mic while the game keeps playing. Use push-to-talk, a desktop shortcut, or the Android notification, Quick Settings tile and optional floating button.
- Set different rates for listening and talking. Native UDP can recover lost packets within your existing buffer and back off under congestion.
- Manage one audio service from the desktop, CLI or TUI. Connect by IPv6 address or use an authorized Android USB debugging connection.
- The update dialog shows release highlights and links to the matching GitHub package. See the [0.6 guide](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.0/docs/guide.md) for examples.

- 电脑和手机都选「耳机双向」，自动分开电脑回传和手机麦克风。耳机听到自己时，可从手机请电脑端检查防耳返。
- 录 4 秒对比原声与处理效果。新增人声预设、十段均衡器和本地 AI 降噪，GTCRN、DeepFilterNet 3 和 2 按需下载。
- 只闭麦，游戏声音继续播放。支持按住说话、桌面快捷键、Android 通知栏、快捷磁贴和可选悬浮按钮。
- 听和说可以分开设音质。原生 UDP 在现有缓冲内尝试修复丢包，网络拥堵时减少冗余。
- 桌面窗口、命令行和终端界面共用音频服务。支持手动输入 IPv6 地址，也可通过已授权的 Android USB 调试连接。
- 更新弹窗显示本版改进，一键直达匹配的 GitHub 下载包。操作示例见 [0.6 使用指南](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.0/docs/guide.zh-CN.md)。

### Downloads · 下载

Most computers can use **Standard**. For older x64 CPUs without SSE4.2 or POPCNT, choose **Compatible**. Both editions share settings and pairings.

大多数电脑选**常规版**。如果旧电脑的 64 位 CPU 缺少 SSE4.2 或 POPCNT，请选 **Compatible 兼容版**。两版共用设置和配对记录。

| Platform / 平台 | Standard · .NET 11 常规版 | Compatible · .NET 10 兼容版 |
| --- | --- | --- |
| Windows x64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-x64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-x64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-x64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-x64-compatible.zip) |
| Windows ARM64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-arm64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-arm64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-arm64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-win-arm64-compatible.zip) |
| Linux x64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-x64-compatible.tar.gz) |
| Linux ARM64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-linux-arm64-compatible.tar.gz) |
| Arch Linux x64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/audiorelaysharp-bin-0.6.0-1-x86_64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/audiorelaysharp-compatible-bin-0.6.0-1-x86_64.pkg.tar.zst) |
| Arch Linux ARM64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/audiorelaysharp-bin-0.6.0-1-aarch64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/audiorelaysharp-compatible-bin-0.6.0-1-aarch64.pkg.tar.zst) |

[Android 8+ · APK](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-android.apk) · [macOS 15+ · DMG](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-osx-universal.dmg) · [Mac ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-osx-universal.zip) · [Web](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-web.zip) · [Source](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/AudioRelaySharp-0.6.0-source.zip) · [SHA256SUMS](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.0/SHA256SUMS)

### Compatibility · 兼容范围

- **x64** · Standard requires x86-64-v2. Compatible still needs CX16 (CMPXCHG16B). We tested the latter on a QEMU Penryn CPU. 常规版需要 x86-64-v2，兼容版仍需 CX16。兼容版已通过 QEMU 模拟的酷睿 2 双核 Penryn 测试。
- **Windows** · Both x64 builds target Windows 7 SP1 or newer. Windows 7 support is experimental. Use WSS when WebRTC is unavailable. ARM64 requires Windows 10 or newer and only Standard requires LSE. Win7 SP1 x64 属于实验支持，网页端可回退到 WSS。ARM64 需要 Windows 10 或更新版本，常规版还需要 LSE。
- **Linux** · Both editions target glibc 2.27 (Ubuntu 18.04) with PipeWire or PulseAudio. Both ARM64 builds target Armv8-A. 两版都以 glibc 2.27 为最低目标，支持 X11 和 Wayland。ARM64 的指令集要求相同。
- **Android, macOS and Web** · The existing builds stay on .NET 11. Every desktop package includes the same browser player. 这三个平台沿用 .NET 11，桌面包均内置网页播放器。

[English guide](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.0/README.md) · [简体中文教程](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.0/README.zh-CN.md) · [Tests / 兼容性验证](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.0/docs/verification.md) · [Changes / 变更记录](https://github.com/mysteriousmy/AudioRelaySharp/compare/v0.3.5...v0.6.0)

Verify downloads against `SHA256SUMS`. Windows programs are unsigned. macOS builds are ad-hoc signed without Developer ID or notarization. The optional [VB-CABLE from VB-Audio](https://www.vb-cable.com/) is donationware. [Please support the authors](https://vb-audio.com/Services/licensing.htm). First-time Windows setup preselects VB-CABLE. Clear the checkbox if you only want to listen. You can install it later in Routing. Setup selects CABLE In 16 Ch for incoming audio when available.

请核对下载文件的 SHA-256。Windows 程序未签名，macOS 仅有临时签名，未通过 Apple 公证。首次交互安装默认勾选 VB-CABLE，仅收听电脑声音时可取消。也可以在「音频路由」中安装，检测到 CABLE In 16 Ch 后自动将其设为接收端。VB-CABLE 由 [VB-Audio](https://www.vb-cable.com/) 提供，欢迎[捐赠支持](https://vb-audio.com/Services/licensing.htm)。
