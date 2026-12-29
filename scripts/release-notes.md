## AudioRelaySharp 0.6.1 · Independent audio service / 独立音频服务

- Start, stop or restart the audio service in **Settings**. Closing the window stops the service by default. Turn this off to keep streaming, then reopen the window to reconnect.
- The desktop window, CLI and TUI now control the same separate **audiorelaysharp-cli** process. Keep both executables together when updating a portable build.
- Record a microphone shortcut for mute or push to talk. Settings shows the active key and whether it works in the background.
- Wayland uses the system shortcut portal when available. Copy a compositor binding from Settings if needed. Some desktops can only toggle mute in the background.
- On Android, check background restrictions and open system battery settings from **Settings → Background operation**. The status refreshes when you return.
- See the [desktop and Android guide](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/docs/guide.md) and [terminal commands](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/docs/cli.md). Close older windows and stop any old service before upgrading.

- 「设置 → 音频服务」可以启动、停止和重启服务。默认随窗口退出。关闭「关闭窗口时停止服务」后，退出窗口仍可继续传输，重新打开即可接管。
- 桌面窗口、命令行和终端界面共用独立的 audiorelaysharp-cli 进程。便携版升级时请一起替换两个程序。
- 麦克风快捷键支持自定义，可切换静音或按住说话。设置中会显示实际按键和能否在后台使用。
- Wayland 优先使用系统授权。需要时可以复制适合当前桌面的绑定配置，部分桌面的后台绑定仅支持切换静音。
- Android 新增「设置 → 后台运行」，可查看后台限制、打开应用信息和电池优化设置，返回后自动刷新状态。
- 详见[使用指南](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/docs/guide.zh-CN.md)与[终端命令](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/docs/cli.md)。升级前请退出旧版窗口，停止仍在运行的旧版服务。

### Downloads · 下载

Most computers can use **Standard**. For older x64 CPUs without SSE4.2 or POPCNT, choose **Compatible**. Both editions share settings and pairings.

大多数电脑选**常规版**。如果旧电脑的 64 位 CPU 缺少 SSE4.2 或 POPCNT，请选 **Compatible 兼容版**。两版共用设置和配对记录。

| Platform / 平台 | Standard · .NET 11 常规版 | Compatible · .NET 10 兼容版 |
| --- | --- | --- |
| Windows x64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-x64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-x64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-x64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-x64-compatible.zip) |
| Windows ARM64 | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-arm64-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-arm64.zip) | [Setup](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-arm64-compatible-setup.exe) · [ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-win-arm64-compatible.zip) |
| Linux x64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-x64-compatible.tar.gz) |
| Linux ARM64 | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64.tar.gz) | [DEB](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64-compatible.deb) · [AppImage](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64-compatible.AppImage) · [tar.gz](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-linux-arm64-compatible.tar.gz) |
| Arch Linux x64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/audiorelaysharp-bin-0.6.1-1-x86_64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/audiorelaysharp-compatible-bin-0.6.1-1-x86_64.pkg.tar.zst) |
| Arch Linux ARM64 | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/audiorelaysharp-bin-0.6.1-1-aarch64.pkg.tar.zst) | [pacman](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/audiorelaysharp-compatible-bin-0.6.1-1-aarch64.pkg.tar.zst) |

[Android 8+ · APK](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-android.apk) · [macOS 15+ · DMG](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-osx-universal.dmg) · [Mac ZIP](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-osx-universal.zip) · [Web](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-web.zip) · [Source](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/AudioRelaySharp-0.6.1-source.zip) · [SHA256SUMS](https://github.com/mysteriousmy/AudioRelaySharp/releases/download/v0.6.1/SHA256SUMS)

### Compatibility · 兼容范围

- **x64** · Standard requires x86-64-v2. Compatible still needs CX16 (CMPXCHG16B). We tested the latter on a QEMU Penryn CPU. 常规版需要 x86-64-v2，兼容版仍需 CX16。兼容版已通过 QEMU 模拟的酷睿 2 双核 Penryn 测试。
- **Windows** · Both x64 builds target Windows 7 SP1 or newer. Windows 7 support is experimental. Use WSS when WebRTC is unavailable. ARM64 requires Windows 10 or newer and only Standard requires LSE. Win7 SP1 x64 属于实验支持，网页端可回退到 WSS。ARM64 需要 Windows 10 或更新版本，常规版还需要 LSE。
- **Linux** · Both editions target glibc 2.27 (Ubuntu 18.04) with PipeWire or PulseAudio. Both ARM64 builds target Armv8-A. 两版都以 glibc 2.27 为最低目标，支持 X11 和 Wayland。ARM64 的指令集要求相同。
- **Android, macOS and Web** · The existing builds stay on .NET 11. Every desktop package includes the same browser player. 这三个平台沿用 .NET 11，桌面包均内置网页播放器。

[English guide](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/README.md) · [简体中文教程](https://github.com/mysteriousmy/AudioRelaySharp/blob/v0.6.1/README.zh-CN.md) · [Tests / 兼容性验证](https://github.com/mysteriousmy/AudioRelaySharp/blob/main/docs/verification.md#release-061) · [Changes / 变更记录](https://github.com/mysteriousmy/AudioRelaySharp/compare/v0.6.0...v0.6.1)

Verify downloads against `SHA256SUMS`. Windows programs are unsigned. macOS builds are ad-hoc signed without Developer ID or notarization. The optional [VB-CABLE from VB-Audio](https://www.vb-cable.com/) is donationware. [Please support the authors](https://vb-audio.com/Services/licensing.htm). First-time Windows setup preselects VB-CABLE. Clear the checkbox if you only want to listen. You can install it later in Routing. Setup selects CABLE In 16 Ch for incoming audio when available.

请核对下载文件的 SHA-256。Windows 程序未签名，macOS 仅有临时签名，未通过 Apple 公证。首次交互安装默认勾选 VB-CABLE，仅收听电脑声音时可取消。也可以在「音频路由」中安装，检测到 CABLE In 16 Ch 后自动将其设为接收端。VB-CABLE 由 [VB-Audio](https://www.vb-cable.com/) 提供，欢迎[捐赠支持](https://vb-audio.com/Services/licensing.htm)。
