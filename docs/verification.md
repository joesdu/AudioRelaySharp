# AudioRelaySharp verification · 验证记录

<a id="release-062"></a>

## 0.6.2 Desktop memory and Linux language · 桌面内存与 Linux 界面语言

We compared the 0.6.1 release with a local build of the memory changes before adding first-launch language selection. Both used .NET 11 NativeAOT and the release UPX settings. The Linux x64 run used Wayland, Vulkan, an 1100 × 744 window and isolated PipeWire devices. The table gives end-of-phase readings in MiB. RSS counts shared pages in each process. PSS apportions those pages among their users.

| Linux x64 | Window RSS · 窗口 | Service RSS · 服务 | Combined PSS · 合计 |
| --- | ---: | ---: | ---: |
| Dashboard after 45 s · 首页空闲 | 199.7 → 168.9 | 68.9 → 30.6 | 117.4 → 82.1 |
| Duplex after 85 s · 双向传输 | 203.0 → 171.0 | 89.5 → 42.4 | 137.6 → 92.0 |
| 20 s after disconnect · 断开后 | 203.5 → 171.3 | 85.5 → 39.7 | 137.5 → 90.8 |
| Standalone CLI after 24 s · 单独运行服务 | — | 47.6 → 29.2 | 28.1 → 21.4 |

A separate 310-second UDP loopback run used Opus at 128 and 32 kbps. Both endpoints sent and received over 62,000 packets each with zero missing or late packets. On a Windows 7 SP1 x64 VM with software rendering, the combined working set after 45 seconds fell from 95.3 to 83.9 MiB. The standalone Windows CLI stayed close to 24 MiB. Driver, desktop and audio device choices affect these numbers. These tests used virtual audio without optional AI models.

The [profile tests](../tests/Relay.Tests/PreferenceTests.cs) cover Linux locale precedence and saved language preferences. The [service test](../tests/Linux/service.py) starts two profiles in different locales and checks device discovery against a large PipeWire graph. The [window test](../tests/Linux/window_service.py) checks that the initial dashboard skips device enumeration and opening Routing starts it.

上表对比 0.6.1 与加入首次启动语言选择前的本地内存优化构建。两版都保留 UPX。RSS 包含共享页，PSS 按使用进程分摊共享页。另一次 310 秒的双向 UDP 回环中，两端分别收发超过 6.2 万个包，丢失和迟到计数均为零。Windows 7 SP1 x64 虚拟机使用软件渲染，首页空闲 45 秒时窗口与服务的工作集合计从 95.3 降至 83.9 MiB，单独运行的 CLI 仍约 24 MiB。测试使用虚拟设备，未加载可选 AI 模型，实际结果会随桌面、驱动和音频设备变化。

<a id="release-061"></a>

## 0.6.1 Independent audio service · 独立音频服务

The [tag build](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/52442131538) passed 170 tests on each of .NET 11 and .NET 10 Compatible, plus 19 browser tests. The [build guide](build.md) describes how to run the service, window and shortcut checks with an isolated PipeWire session.

- With **Stop service when the window closes** disabled, six close and reopen cycles kept the same service process and duplex connection. In one 13.4 s Linux loopback run, the service sent and received 2,662 packets each, with zero missing or late packets. Canceling a stop left audio running. Confirming it stopped the service and kept the window open. The [window test](../tests/Linux/window_service.py) also checks the default shutdown behavior and attaching to a service started from a terminal.
- The **microphone shortcut** handled releasing a modifier first on X11. A controlled Wayland portal tested press, release, reassignment and loss of the binding. In isolated compositor sessions, niri and labwc toggled mute, and Sway and Wayfire sent paired press and release commands. Hyprland's Lua configuration passed its parser. GNOME and KDE permission dialogs and a full Hyprland session still need desktop testing.
- On an **Android 8.0** x86_64 emulator, installing the signed APK over 0.6.0 preserved the device identity, automatic reconnection setting and reduced motion preference. Both battery settings shortcuts opened the expected system screens. On an **Android 16** x86_64 emulator, the preview build streamed Opus in both directions for a minute with the screen off. After disconnection, the foreground service stopped and released the wake lock. The test used synthetic audio and TCP over ADB reverse. Wi-Fi conditions and vendor-specific battery restrictions can differ.

桌面端关闭「关闭窗口时停止服务」后，连续六次退出并重开窗口，服务进程和双向连接均未改变。取消停止时传输继续，确认停止后仍可在窗口中重新启动。Wayland 测试覆盖了快捷键授权丢失后的回退。GNOME、KDE 的授权界面和完整的 Hyprland 桌面会话仍待实测。

Android 8.0 模拟器用正式签名包从 0.6.0 覆盖升级，设备身份、自动重连和减少动态效果设置均保留。Android 16 模拟器使用预构建包，熄屏一分钟仍可双向传输，断开后释放了唤醒锁。测试使用本机合成音频和 ADB 转发，未覆盖真机 Wi-Fi 或厂商省电策略。

## 0.6.0 Voice, routing and local control · 语音、路由与本地控制

### Integration checks

- Release builds of .NET 11 and .NET 10 Compatible each passed 162 tests with `TestMacInterop=true`. The browser suite passed all 19 audio and preference tests. The desktop smoke test ran both Linux x64 NativeAOT editions in isolated PipeWire sessions. Each paired two processes, controlled the session from a second terminal and passed duplex Opus 256/32 kbps audio. No physical sound card was needed.
- A fresh Windows 7 SP1 x64 guest used a Penryn CPU profile and an isolated Intel HDA endpoint. The [rehearsal installer](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/52363124116) installed the Compatible edition, and the installed EXE matched the ZIP byte for byte. WASAPI loopback returned 998 audible blocks out of 999. The local service started, changed codecs, imported all three optional models offline, played processed mic tests with GTCRN and DeepFilterNet 3, opened Studio, reflected a model change back to the CLI, shut down and uninstalled. No VB-CABLE driver was installed in this test.
- A 56-column pseudo-terminal checked mic mute, wrapped model URLs, long command entry and exit from the interactive dashboard. The redirected line interface is covered by [service.py](../tests/Linux/service.py).
- Separate 0.3.5 and 0.6.0 engines exchanged Opus 128 over UDP and TCP, with each taking a turn as host. Duplex connections fell back to one quality and did not negotiate repair. Chromium used a synthetic microphone to run 128/10 kbps over WebRTC and 10/256, PCM/32 and 64/PCM over WSS. A simulated release with English and Chinese notes tested the update dialog, package selection and scrolling on narrow windows.
- An Android 8.0 (API 26) x86_64 emulator connected to a Linux host over ADB reverse with duplex Opus 128 kbps, confirmed matching codes on both devices and used the notification controls to resume audio, mute the microphone and disconnect in the background. The Android 16 (API 36) x86_64 emulator tested TCP via ADB reverse, duplex 128/32, mic mute, permission prompts, the notification, Quick Settings tile, floating control, recording and playback, a host-confirmed sidetone fix, model download and offline import. This checks software paths. Physical headsets, actual mobile power consumption, acoustic quality, Windows audio drivers and macOS device permissions need real hardware validation.

### Repeatable UDP loss test

[RecoveryTests](../tests/Relay.Tests/RecoveryTests.cs) injects two isolated losses and a two-packet burst per 140 packets. It keeps the same loss schedule and RTT ramp across 14,000 5 ms audio frames. Frames too late to play count as misses. Repair packets are counted separately from media.

| Mode | Playout target | Injected losses | Recovered | Misses | Repair packets |
| --- | ---: | ---: | ---: | ---: | ---: |
| Off | 10 ms | 400 | 0 | 400 | 0 |
| Auto | 10 ms | 400 | 184 | 216 | 6,440 |
| Auto, burst interleaving available | 25 ms | 400 | 368 | 32 | 4,292 |

The comparison at 10 ms holds the playback budget fixed. The 25 ms case allows a wider repair group. More redundancy consumes bandwidth, and more buffering adds latency. Neither is a guarantee on actual Wi-Fi. The steady-state test also checks managed allocations.

A separate local exercise injected the same drop positions into each receive path after UDP delivery in a disposable test build. Two real engines used Opus 128 and 32 kbps over loopback. Of 56 losses in each direction, the 10 ms test recovered 26 on each side. With 25 ms, the two sides recovered 45 and 49. The three runs reported zero codec errors. Timing varies with scheduling. The release build contains no drop injector.

### Model validation and CPU cost

The [optional reference check](build.md#服务终端与降噪测试) ran 32 deterministic steps per model against ONNX Runtime. Maximum absolute differences were 1.854 × 10⁻⁵ for GTCRN, 7.451 × 10⁻⁷ for DeepFilterNet 3 and 1.192 × 10⁻⁶ for DeepFilterNet 2. A separately published Linux x64 NativeAOT test executable stayed below 0.00002 absolute error for all three models. These checks measure numerical agreement only.

BenchmarkDotNet 0.15.8 on Linux x64, Intel Core Ultra 7 270K Plus. A warmed operation copied a 5 ms block of noisy synthetic speech at 48 kHz, ran the specified voice processing, then encoded and decoded it using native Opus at 32 kbps. Weights and workspaces were loaded before measurement. No managed allocation was measured per operation. Times below are means.

| Processing | .NET 11.0.0 JIT, in-process | .NET 10.0.16 JIT, separate process |
| --- | ---: | ---: |
| Original | 16.50 µs | 16.51 µs |
| Call | 17.82 µs | 17.68 µs |
| Call + GTCRN | 75.00 µs | 76.84 µs |
| Call + DeepFilterNet 3 | 176.50 µs | 175.68 µs |
| Call + DeepFilterNet 2 | 176.89 µs | 175.71 µs |

These are average CPU costs for one steady stream in a local harness. Model hops span multiple audio blocks. The means exclude startup, rendering, device I/O and network delay. NativeAOT, ARM devices, slow CPUs and several simultaneous streams may behave differently.

以上数据来自本机测试。14,000 帧的注入测试中，10 ms 缓冲恢复了 400 个缺包中的 184 个，25 ms 缓冲恢复了 368 个，均有额外修复流量。模型对照检查数值一致性，表中的微秒数为处理一块音频的平均耗时。端到端延迟还包括算法窗口、音频设备和网络。Android 8.0 和 16 使用 x86_64 模拟器验证。Android 8.0 已跑通 USB 直连的双向配对和传输，以及通知栏的继续、闭麦和停止操作。

## 0.3.5 Touch and trackpad scrolling · 触屏与触控板滚动

Both .NET 11 and .NET 10 passed 127 tests with the Mac interop fixture enabled. All 18 browser tests passed. The two Linux x64 NativeAOT builds passed all nine Opus bitrates and the local UDP audio check. Local packaging checks passed for the WebAssembly AOT player and the dual-ABI Android APK, including 16 KiB alignment.

An AwAUI headless window rendered the actual `Studio` screen at 390 × 520. A local probe sent touch drags, precise trackpad events and wheel notches at both ends of the list. Overpan, Elastic and Stretch returned to the boundary on .NET 11. The .NET 10 Compatible build also passed Overpan. Stretch kept the logical offset at the boundary. Ordinary wheel input never bounced. **Reduce motion** disabled overscroll and preserved in-range scrolling.

以上滚动测试使用模拟输入，覆盖主界面列表的顶部、底部及「减少动态效果」开关。测试没有测量真机触控延迟或帧率。

On an Android 17 x86_64 emulator with 16 KiB pages, the app opened the buffer picker and switched from Movies & games (10 ms) to Music (100 ms). In Chromium, the WebAssembly player loaded at 390 × 760 with Brotli and 1060 × 872 without compression. The buffer and quality values stayed inside their rows on initial load and after changing languages at 320 and 390 pixels wide.

## 0.3.4 Streaming overhead and playback diagnostics · 传输开销与播放诊断

The .NET 11 and .NET 10 suites each passed 127 tests with the Mac interop fixture enabled. All 18 browser tests passed. Local pre-release measurements used 48 kHz synthetic audio and the default 128 kbps Opus mode unless specified. The comparison build was [0.3.3](https://github.com/mysteriousmy/AudioRelaySharp/tree/81706739c60841cbcf50718653153cfd93226a85). Each row has a different scope. Allocation counts measure managed allocations, not resident memory. Thread switches do not measure battery life.

| Check | Observations |
| --- | --- |
| Windows x64 NativeAOT under Wine | After 500 warm-up frames, 5,000 calls per direction averaged 0 managed bytes per encode and decode with static libopus 1.6.1. The previous build without native Opus allocated about 51,327 and 10,347 bytes per call respectively. |
| Linux x64 NativeAOT | A pending connection allocated 368 bytes before negotiating the audio direction, down from 194,160. The application also passed the local audio test with the system Opus library hidden. |
| Live UI on X11 | In a software-rendered window with four simulated connections, managed allocations fell from 985 to 721 KiB/s at 60 FPS. Opening the live chart, changing language and reconnecting were checked separately. |
| Private PipeWire loopback | With 128-frame callbacks and a 10 ms buffer, voluntary switches on the receive thread fell from about 1,054/s to 235/s in a 35 s sample. A 180 s run delivered 36,230/36,230 packets without rebuffering. A separate 80 s run delivered 16,230/16,230 packets with three rebuffer events. |
| Windows 7 SP1 x64 | QEMU Nehalem (Standard) and Penryn (Compatible) passed all nine native Opus bitrates and local playback with UPX-packed cross-builds. |
| Local HTTPS and WebSocket | A NativeAOT test client verified the server certificate, loaded the Brotli player and sent fragmented messages over TLS. Across .NET 11 and 10, 18 listening, microphone and duplex sessions delivered all 10,800 audio packets in sequence using Opus 10, Opus 128 and PCM. All client close handshakes completed and released the session. |
| Android 17 emulator | On x86_64 with 16 KiB pages, checked libopus, UDP, TCP via ADB, rotation, reconnect and live statistics. Some runs rebuffered, particularly at TCP startup. Repeated reinstalls with SwiftShader produced intermittent visual corruption on both 0.3.3 and 0.3.4. No physical Android device or battery measurement was involved. |

测试使用合成音频。默认档在本机减少了托管内存分配和接收线程切换，5 ms 极低缓冲时仍会更频繁地检查播放余量。模拟器和隔离回环中仍观察到重新缓冲。实际延迟、耗电与系统调度、硬件驱动及网络相关。

## 0.3.3 Update checks and packaging · 更新检查与主程序压缩

Both .NET 11 and .NET 10 passed 118 tests with the Mac interop fixture enabled. The 18 browser tests cover audio, transport and site preferences. The update tests cover version ordering, skipped releases, malformed responses, rate limiting, timeouts, cancellation and the retry schedule.

| Local check / 本地验证 | Result / 结果 |
| --- | --- |
| Windows 7 SP1 x64 | In [pre-release builds](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/51722763844), both Standard on QEMU Nehalem and Compatible on Penryn passed installation, file comparison with the ZIP, local Opus, VB-CABLE archive validation, WASAPI loopback and uninstall. These offline Windows 7 guests use a virtual HDA device and the November 19 test clock. |
| Linux graphics and audio | The packed x64 app rendered via Vulkan on a Radeon RX 9070 XT in isolated Wayland and X11 sessions. A separate Wayland resize test used Mesa lavapipe. A private 60-second PipeWire loopback received all 12,229 packets with no rebuffer during the tone. |
| Linux x64 | Both UPX-packed editions ran from the tarball, DEB and AppImage on Ubuntu 18.04. Each 8-second PulseAudio tone test received 1,830 of 1,830 packets with no rebuffer during the tone. The Compatible build also passed the local check under QEMU Penryn. |
| WebAssembly | Chromium at 1060 × 872 and 390 × 760 loaded the player with and without HTTP Brotli. A simulated newer release produced a reminder on reload. Manual checking left automatic checks disabled. |
| Android | On an Android 17 x86_64 emulator with 16 KiB pages, settings survived rotation and returning from the background. Manual and automatic checks reached GitHub. Both ABI checks rejected a test ELF with a 4 KiB load segment. |

Windows 和 Linux 打包时对主程序执行 UPX 校验和解压检查，安装测试运行压缩后的程序。测试用 Android 包在强制压缩共享库后出现启动崩溃或 16 KiB 对齐问题，正式 APK 保留原始 NativeAOT 库。模拟器结果只覆盖该测试环境。网页的新版提示用模拟响应验证，查询时未发送引用页地址。

## 0.3.2 Windows microphone setup and AwAUI · 虚拟麦克风和窗口验证

Both .NET 11 and .NET 10 passed 97 tests with the Mac interop fixture enabled. The browser suite passed 17 tests. These include VB-CABLE package validation, route selection and busy-device recovery. The app uses the published AwAUI 0.3.10 and AwA.Arc 0.3.4 packages.

| Local check / 本地验证 | Result / 结果 |
| --- | --- |
| Linux x64 NativeAOT | Xfwm4 on X11 and labwc and niri on Wayland passed dragging, maximize and restore by button and double-click, eight resize directions, minimize, reactivate and close at 390 × 520. |
| Linux backend selection | With X11 and headless Weston both available and no server-side decorations, automatic selection used native Wayland. Both explicit overrides worked. A missing Wayland socket fell back to X11. |
| PipeWire | The 30-second virtual PCM/UDP loopback received 6,229 of 6,229 packets with no playback underruns or rebuffers during the tone. |
| Android | Built the arm64 and x86_64 APK with .NET Android 37.2.31. On the Android 17 x86_64 emulator, the settings screen returned after three landscape/portrait cycles and three background/resume cycles in the same process. |
| WebAssembly AOT | The player loaded in Chromium at 1060 × 766 and 390 × 760. All 51 Brotli and 51 gzip files decompressed to the original bytes. |

常规版和兼容版各通过 97 项测试，浏览器端通过 17 项。Linux 窗口验证覆盖 Xfwm4、labwc 和 niri。只用 X11 的默认标题栏手势时，Xfwm4 可能接管第二次点击。因此应用等指针移动后再开始拖动，最大化由 AwAUI 完成。Weston 测试还验证了自绘标题栏应用优先使用原生 Wayland、手动指定后端和连接失败回退。Android 和音频测试分别使用模拟器和虚拟设备，不能据此推断真机驱动表现或端到端延迟。

## 0.3.1 Standard and Compatible · 双版本验证

Windows and Linux ship in two editions. Standard uses .NET 11 NativeAOT. Compatible uses .NET 10 NativeAOT from the same source and reuses the same browser client. The [release rehearsal](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50936502130) built and checked 29 packages. Both SDKs passed 83 tests, including older profiles with omitted fields and explicit zero values.

| Platform | Standard | Compatible |
| --- | --- | --- |
| Windows x64 | x86-64-v2, Windows 7 SP1 or newer | x86-64 with CX16, Windows 7 SP1 or newer |
| Linux x64 | x86-64-v2, glibc 2.27+ | x86-64 with CX16, glibc 2.27+ |
| Windows ARM64 | Armv8-A with LSE, Windows 10+ | Armv8-A, Windows 10+ |
| Linux ARM64 | Armv8-A, glibc 2.27+ | Armv8-A, glibc 2.27+ |

- **CPU tests** · Linux CI ran the Compatible local audio check under QEMU Penryn-v1 and Cortex-A53 using Ubuntu 18.04 libraries. Penryn lacks SSE4.2 and POPCNT. On x64 the .NET 10 compiler baseline is `x86-64`, but removing CX16 caused an illegal instruction at CMPXCHG16B in the NativeAOT runtime. Check the [Standard hardware requirements](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#updated-minimum-hardware-requirements) as well as the OS and drivers.
- **Windows 7 SP1 x64** · Experimental. In a QEMU guest with a Penryn CPU model, installed the Compatible x64 rehearsal build, compared its executable, datachannel DLL and player index with the ZIP, opened the GUI, enumerated audio devices, paired, streamed over UDP / Opus, checked WASAPI loopback and uninstalled. A test client verified the server certificate, completed pairing and decoded 600 WSS / Opus 128 packets from the virtual sound card without a sequence gap. The optional WebRTC library failed to initialize on this OS. The Windows runners tested WebRTC on modern Windows.
- **Linux** · The workflows launched the portable archive, DEB and AppImage on Ubuntu 18.04 on both native architectures. The private PulseAudio and X11 checks ran on the runners' native CPUs. Separately, two isolated Linux x64 desktops exchanged a synthetic stereo signal with one edition on each end. Each direction matched 120 of 120 signal windows over 12 seconds. Switching editions and switching back preserved both identity files, saved devices and trust records. Both reconnects passed without a pairing prompt. On Ubuntu 18.04 x64 we installed the Standard DEB, replaced it with Compatible and switched back, checking local audio after each step.

These are project checks with virtual audio devices. They do not establish vendor support, real hardware latency or compatibility with every old CPU, sound card or GPU.

常规版沿用 .NET 11，兼容版使用 .NET 10 NativeAOT。两版同源、协议相同，可互相连接。在隔离的 Linux 桌面上分别测试了两个传输方向，切换两端版本后再换回，设备身份和信任记录均保留，两次都能自动重连。Ubuntu 18.04 x64 上通过 APT 在两个 DEB 之间往返切换，每次都通过了本地音频自检。Linux x64 兼容版在缺少 SSE4.2 和 POPCNT 的 Penryn 模型上通过音频自检。禁用 CX16 时，.NET 10 运行时在 CMPXCHG16B 指令处退出，因此仍需 CX16。Linux ARM64 两版都以 Armv8-A 为目标。

Windows 7 SP1 x64 属于实验兼容。QEMU 的 Penryn 虚拟机通过安装、回采、UDP / Opus、WSS / Opus 和卸载测试。WebRTC 在该系统中未能初始化。上述测试使用虚拟音频设备，不能推断实体旧电脑的驱动兼容性或实际延迟。

## 0.3.0 Desktop compatibility · 桌面兼容

The [pre-release workflow](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50864129593) and [v0.3.0 release workflow](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50866057746) each verified 17 packages. Both used native x64 and ARM64 runners with Ubuntu 18.04 user space in containers. The audio checks used private devices and a generated 1 kHz tone. They do not measure Wi-Fi or physical end-to-end latency. The Windows 7 checks used an isolated QEMU guest. Compatibility with these older platforms is maintained by this project, outside the .NET 11 [supported OS list](https://github.com/dotnet/core/blob/main/release-notes/11.0/supported-os.md).

| Target | Checks |
| --- | --- |
| Ubuntu 18.04 x64 | Verified glibc 2.27, APT installation, AppImage extract-and-run, portable launch, X11 window and local pairing. PulseAudio 11.1 virtual speaker → monitor → Opus/UDP or PCM/TCP → virtual microphone. Verified module removal. |
| Ubuntu 18.04 ARM64 | Verified glibc 2.27 on a native ARM64 runner. Installed the deb and checked all three formats, X11 and PulseAudio monitor → Opus/UDP → virtual microphone. Also verified local pairing under QEMU user emulation. |
| Modern Linux x64 | Tested native PipeWire per-peer routing, monitor capture and Opus/UDP in a private graph. |
| Windows 7 SP1 x64 | Ran the x64 Setup and uninstaller. The installed EXE matched the portable build byte for byte. Started the desktop, enumerated HDA endpoints and checked WASAPI loopback, identity reload, pairing, UDP/Opus and HTTPS. The desktop received music from a second local peer. A protocol test client received PCM over WSS after interactive approval. The optional WebRTC DLL was unavailable in this guest. The built-in web player connected in Supermium over WSS with Opus at 128 kbps and 48 kHz. |

Ubuntu 18.04 的两种架构都在对应的原生 CPU 上使用容器验证，覆盖三种发行格式、X11 和 PulseAudio。Windows 7 SP1 x64 在 QEMU 中完成安装、播放、回采和卸载测试。安装后的主程序与便携包逐字节一致。测试使用隔离虚拟声卡，未测试实体声卡或第三方虚拟驱动。额外在虚拟机内用 Supermium 打开网页、核对证书指纹和配对码，确认 WSS / Opus 128 kbps 连接成功。Linux 的音频诊断和安装包验证步骤见[构建指南](build.md#linux-x64)。

### Older CPUs · 旧处理器

The v0.3.0 Linux binaries were also tested with `--check-local` using Ubuntu 18.04 libraries and QEMU user mode. These checks cover CPU features and local audio. Timing in emulation does not predict hardware performance.

| Linux build | QEMU CPU | Local Opus / UDP |
| --- | --- | --- |
| x64 | Penryn-v1 | Cannot start. This CPU lacks SSE4.2 and POPCNT. |
| x64 | Nehalem-v1, SandyBridge-v1 | Passed on both |
| ARM64 | cortex-a53 | Passed |

The [.NET 11 NativeAOT CPU baseline](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#updated-minimum-hardware-requirements) applies alongside the OS version. Windows and Linux x64 require x86-64-v2. Windows ARM64 also needs LSE.

Linux 正式包在 QEMU 用户模式中模拟早期处理器，Nehalem、Sandy Bridge 和 Cortex-A53 通过本机音频回环，Penryn 在运行时检查阶段退出。Windows 和 Linux 的 x64 版还需处理器满足 x86-64-v2，含 SSE4.2 和 POPCNT 等。模拟测试不代表这些旧设备的实际帧率或延迟。

## 0.2.6 Android startup · Android 启动修复

Before merging [#1](https://github.com/mysteriousmy/AudioRelaySharp/pull/1), we reproduced the v0.2.5 crash on the Android 17 API 37.0 image. Android reported a successful launch, then the process exited in `PhoneWindow.getInsetsController()`. We checked the foreground activity, process and crash log for each run. The [merged revision](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50837956275) also passed 76 .NET tests and 16 browser tests.

| Android 17 x86_64 image | Official v0.2.5 | Cold starts with the fix |
| --- | --- | --- |
| 37.0, 4 KiB pages | Crashed | 5/5 |
| 37.1, 16 KiB pages | Started | 5/5 |

The test APK was built from the patch with NativeAOT and a development certificate. Both emulators kept the correct status and navigation bar icon contrast after a theme change, restart and resume. Both also reached the main screen after declining the initial permissions. These checks cover emulators only.

旧版在 Android 17 的 37.0 镜像上报告启动成功后闪退。在两台 x86_64 模拟器上，修补版各通过 5 次冷启动，切换主题、重启、从后台恢复以及首次拒绝通知和局域网权限后都能正常显示。上述结果来自合并前的开发签名包，未覆盖 ARM64 真机。

## 0.2.5 release rehearsal · 发布演练

The [GitHub Actions rehearsal](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50798344804) on 2026-12-21 used [commit dd38188](https://github.com/mysteriousmy/AudioRelaySharp/commit/dd381884b6ace9776b04976439a75d7e16a88248). All 76 .NET tests and 16 browser tests passed with no skips. The rehearsal produced 15 packages. Tag builds repeat these checks and add Android release signing and publication. See the [release guide](releasing.md) for the certificate digest and steps to repeat the checks.

| Target | What ran in the rehearsal |
| --- | --- |
| Linux x64 and ARM64 | Extracted the Debian package, checked the desktop entry and compared the installed files against the portable build. Ran the local audio check in all three layouts, including the AppImage in extract-and-run mode. |
| Windows x64 and ARM64 | Installed per user to a path containing spaces. Compared the files to the portable ZIP. Ran the audio loopback and WebRTC configuration checks, then uninstalled. |
| macOS 15 | Ran the idle UDP shutdown test. Built a universal app, mounted the DMG, checked both CPU slices, the signature and Applications link, then ran an Opus loopback inside the image. |
| Android | Checked two NativeAOT ABIs and 16 KiB ZIP alignment. A rehearsal APK uses a development certificate. |
| Web and source | Checked the WebAssembly modules and compared all desktop web assets to the web archive. Compared source files against the checkout. |

These tests use synthetic audio. They do not measure physical microphone or speaker latency, authorize OS capture prompts, test SmartScreen or Gatekeeper, or install a third-party audio driver. The Mac job launches the runner's native architecture. Both slices are inspected, but only one executes. Android package checks do not launch the app on a phone.

## Local PipeWire loopback · 本机音频回环

A separate run used the Linux x64 portable package downloaded from the rehearsal. The sender and receiver used a private PipeWire session, a virtual source and sink, and loopback networking. This test uses a generated 1 kHz signal without accessing a physical microphone.

```sh
# In the repository, with the portable archive extracted to the current directory
bash scripts/test-pipewire.sh ./AudioRelaySharp-0.2.5-linux-x64/AudioRelaySharp 30 --opus=128 --buffer=10
```

| 观测项 | 本次结果 |
| --- | --- |
| 音频设置 | 48 kHz，Opus 128 kbps，5 ms 帧，10 ms 缓冲，UDP |
| 测试长度与检测频率 | 30 秒，1000.00 Hz |
| 含预热的发送与接收 | 6,229 包发出，6,229 包收到 |
| 缺包、迟到、重新缓冲 | 均为 0 |
| 采集跳过、播放跳过、有效信号期间短读 | 均为 0 |
| 播放队列峰值 | 10 ms |

本机测试将两端放在同一个隔离网络中，只启用回环接口。结果反映该次软件音频链路的表现。真实局域网、蓝牙、系统驱动和硬件延迟仍需在目标设备上单独测量。

[试构建记录](https://github.com/mysteriousmy/AudioRelaySharp/actions/runs/50798344804)包含 Windows 双架构安装与卸载、Linux 三种包的运行、Mac 磁盘映像挂载和签名检查、Android 双架构检查，以及网页和源码内容比对。正式签名和公开发布仅在版本标签上执行。[发布指南](releasing.md#中文操作速查)列出了复核步骤。Windows 程序未签名，Mac 使用 ad-hoc 签名，未经过 Apple 公证。本轮没有在实体手机上验证录音授权和音频采集。

## Earlier tests · 历史记录

- [0.2.4 — Linux 窗口操作、Wayland、X11 与音频](verification-0.2.4.md)
- [0.2.3 — Windows、macOS 与浏览器](verification-0.2.3.md)
- [0.2.2](verification-0.2.2.md) · [0.2.1](verification-0.2.1.md) · [0.2.0](verification-0.2.0.md) · [0.1.0](verification-0.1.0.md)
