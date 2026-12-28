## Touch and trackpad scrolling · 触屏与触控板滚动回弹

- Scroll past either end of a list to see it slide back on Windows and Linux, bounce on macOS or stretch on Android. Turn on **Settings → Reduce motion** to disable the effect. Mouse wheels and keyboards keep their usual behavior.
- Updated [AwAUI to 0.3.28](https://github.com/AwAUI/AwAUI/releases/tag/v0.3.28) and [AwAUI.Arc.Core to 0.3.11](https://github.com/AwAUI/AwA.Arc/releases/tag/v0.3.11). The update also improves Chinese font selection on systems using another display language.
- Hearing yourself when using your phone as a microphone and headphones? Follow the [illustrated two-way audio guide](https://github.com/mysteriousmy/AudioRelaySharp/wiki/Two-way-audio-without-echo).
- This release uses [MIT + NO CLAUDE (MITNC-1.0)](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.3.5/LICENSE). Section 2 excludes Anthropic, PBC and the other parties it defines. Earlier copies distributed under MIT retain their original terms.

- 用触屏或触控板滑到列表顶部或底部，Windows 和 Linux 会平移回位，macOS 会弹性回弹，Android 会拉伸后复位。在**设置 → 减少动态效果**中可关闭回弹。鼠标滚轮和键盘滚动保持原有操作方式。
- 升级至 **AwAUI 0.3.28** 和 **AwAUI.Arc.Core 0.3.11**，改善非中文系统上的中文字体选择。
- 用手机同时收听和发送麦克风声音时，耳机里听到了自己？可按[双向传输与消除耳返图文教程](https://github.com/mysteriousmy/AudioRelaySharp/wiki/双向传输与消除耳返)检查音频路由。
- 本版采用 [MIT + NO CLAUDE（MITNC-1.0）](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.3.5/LICENSE)，第 2 节排除 Anthropic, PBC 及该节定义的其他主体。此前已按 MIT 分发的副本仍适用原许可。

### Downloads · 下载

Most computers can use **Standard**. For older x64 CPUs without SSE4.2 or POPCNT, choose **Compatible**. Both editions share settings and pairings.

大多数电脑选**常规版**。如果旧电脑的 64 位 CPU 缺少 SSE4.2 或 POPCNT，请选 **Compatible 兼容版**。两版共用设置和配对记录。

| Platform / 平台 | Standard · .NET 11 常规版 | Compatible · .NET 10 兼容版 |
| --- | --- | --- |
| Windows x64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-x64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-x64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-x64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-x64-compatible.zip) |
| Windows ARM64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-arm64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-arm64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-arm64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-win-arm64-compatible.zip) |
| Linux x64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-x64-compatible.tar.gz) |
| Linux ARM64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-linux-arm64-compatible.tar.gz) |
| Arch Linux x64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/audiorelaysharp-bin-0.3.5-1-x86_64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/audiorelaysharp-compatible-bin-0.3.5-1-x86_64.pkg.tar.zst) |
| Arch Linux ARM64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/audiorelaysharp-bin-0.3.5-1-aarch64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/audiorelaysharp-compatible-bin-0.3.5-1-aarch64.pkg.tar.zst) |

[Android 8+ · APK](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-android.apk) · [macOS 15+ · DMG](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-osx-universal.dmg) · [Mac ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-osx-universal.zip) · [Web](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-web.zip) · [Source](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/AudioRelaySharp-0.3.5-source.zip) · [SHA256SUMS](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.3.5/SHA256SUMS)

### Compatibility · 兼容范围

- **x64** · Standard requires x86-64-v2. Compatible still needs CX16 (CMPXCHG16B). We tested the latter on a QEMU Penryn CPU. 常规版需要 x86-64-v2，兼容版仍需 CX16。兼容版已通过 QEMU 模拟的酷睿 2 双核 Penryn 测试。
- **Windows** · Both x64 builds target Windows 7 SP1 or newer. Windows 7 support is experimental. Use WSS when WebRTC is unavailable. ARM64 requires Windows 10 or newer and only Standard requires LSE. Win7 SP1 x64 属于实验支持，网页端可回退到 WSS。ARM64 需要 Windows 10 或更新版本，常规版还需要 LSE。
- **Linux** · Both editions target glibc 2.27 (Ubuntu 18.04) with PipeWire or PulseAudio. Both ARM64 builds target Armv8-A. 两版都以 glibc 2.27 为最低目标，支持 X11 和 Wayland。ARM64 的指令集要求相同。
- **Android, macOS and Web** · The existing builds stay on .NET 11. Every desktop package includes the same browser player. 这三个平台沿用 .NET 11，桌面包均内置网页播放器。

[English guide](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.3.5/README.md) · [简体中文教程](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.3.5/README.zh-CN.md) · [Tests / 兼容性验证](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.3.5/docs/verification.md) · [Changes / 变更记录](https://github.com/mysteriousmy/AudioRelaySharp/compare/v0.3.4...v0.3.5)

Verify downloads against `SHA256SUMS`. Windows programs are unsigned. macOS builds are ad-hoc signed without Developer ID or notarization. The optional [VB-CABLE from VB-Audio](https://www.vb-cable.com/) is donationware. [Please support the authors](https://vb-audio.com/Services/licensing.htm). First-time Windows setup preselects VB-CABLE. Clear the checkbox if you only want to listen. You can install it later in Routing. Setup selects CABLE In 16 Ch for incoming audio when available.

请核对下载文件的 SHA-256。Windows 程序未签名，macOS 仅有临时签名，未通过 Apple 公证。首次交互安装默认勾选 VB-CABLE，仅收听电脑声音时可取消。也可以在「音频路由」中安装，检测到 CABLE In 16 Ch 后自动将其设为接收端。VB-CABLE 由 [VB-Audio](https://www.vb-cable.com/) 提供，欢迎[捐赠支持](https://vb-audio.com/Services/licensing.htm)。
