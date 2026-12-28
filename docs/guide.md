# Use your phone as a headset or microphone

**English** · [简体中文](guide.zh-CN.md)　|　[Download and install](../README.md#installation) · [CLI and TUI](cli.md) · [Illustrated tutorials](https://github.com/mysteriousmy/AudioRelaySharp/wiki/Home)

| What do you want to do? | Start here |
| --- | --- |
| Hear your game on your phone or use the phone as a mic | [Match the modes](#start) |
| Use the phone without installing an app | [Connect in a browser](#web) |
| Stop hearing your voice in your headphones | [Fix sidetone](#headset) |
| Cut keyboard and fan noise, then listen to a sample | [Compare voice settings](#voice) |
| Mute from a game | [Shortcuts and Android controls](#mute) |
| Deal with choppy sound or connect a cable | [Adjust the stream](#transport) · [Use USB](#usb) |

<a id="start"></a>

## Match the modes on both devices

Connect your computer and phone to the same trusted network. Plug headphones into the phone for two-way audio. In these examples the computer shares audio and the phone initiates the connection.

1. On the computer, open **Studio → Quick setup → When others connect**. Pick a mode below, review the audio devices, then select **Apply and start sharing** or **Apply**.
2. In the Android app, tap **Connect** next to your computer in Studio. If needed, enter its LAN address manually. Choose the same mode, start the connection and allow microphone access when prompted.
3. For a new pairing, compare the six digits and requested directions on both screens before accepting. To test listening, play something on the computer. To test the mic, select the **input** below in your game, call or recording app. Speak into your phone and watch the input meter.

| Mode | What you hear on your phone | What reaches the computer |
| --- | --- | --- |
| Listen | Computer playback | No phone audio |
| Mic only | No return audio | Phone mic |
| Headset | Computer playback | Phone voice on a separate virtual mic |

| Desktop | Input for calls and games | Before connecting |
| --- | --- | --- |
| Windows | `CABLE Output` | Install [VB-CABLE](VB-CABLE.md) if prompted. Restart if necessary and refresh devices. AudioRelaySharp prefers `CABLE In 16ch` and also accepts `CABLE Input`. |
| Linux | AudioRelaySharp virtual mic for the connected device | Use PipeWire or PulseAudio. Open your call's input list after connecting. |
| macOS | `BlackHole 2ch` | Follow the [macOS setup](macos.md) to install the cable and allow system audio capture. Keep your usual playback device. |

The [Android connection screenshot](images/duplex-android.png) shows Headset at 128 kbps down and 32 kbps up with a 10 ms buffer. The address `127.0.0.1` is for ADB forwarding. Over Wi-Fi, use your computer's LAN address.

<a id="web"></a>

## Connect in a browser

1. Apply the mode on your computer first. Open **Web player**, enable access and choose a network address the phone can reach. Scan the QR code.
2. Open the HTTPS site in the system browser. For a self-signed certificate, compare the full SHA-256 fingerprint with the one on the computer. Use the native app if you cannot verify it.
3. Choose **Listen**, **Mic** or **Duplex**. Set the quality and playback buffer, connect, allow mic access if needed and approve the session on the computer.
4. Mute your mic from the web page. To reduce noise from the phone, send it to the virtual mic in the table and use **Mic** on the computer. Mobile browsers may suspend audio when you change apps or lock the screen.

<a id="headset"></a>

## Stop hearing your own voice

If the computer plays your voice to the same speakers it captures, your mic comes back through the phone. Open the phone's connection card on the **computer**. Select **Fix sidetone → Headset**. Review the two paths, then choose **Apply and reconnect**. You can also **Ask host to fix sidetone** on the phone or web page. The computer user approves the change.

- **To the phone**, capture computer playback. Use the same speakers or headphones for game and call output.
- **From the phone**, send speech to the virtual cable. Select the corresponding microphone as the input in your call.
- Saved routes override defaults. To change a specific native device, apply the mode on its card. Browser sessions use the host defaults and require you to reconnect in the browser. If a native session does not resume, reconnect manually. Confirm pairing again if the new endpoints require it.

If the echo persists, disable mic monitoring in your meeting app, OBS or sound card controls. On Windows, clear **CABLE Output → Properties → Listen → Listen to this device**. If you can still hear yourself after disconnecting, check headset sidetone and transparency settings. Quick setup keeps your OS defaults and other applications' settings intact.

<a id="voice"></a>

## Compare the same recording with and without effects

1. Open **Studio → Mic** and try **Call**. Try **Noisy** for a loud fan. **Flat** and **Podcast** are also available. In **Equalizer and voice processing** you can adjust ten EQ bands, low cut, auto gain, the noise gate and tail processing.
2. Open **4-second mic test**, pick a source and headphones. On a computer, you can select a live phone feeding the virtual mic. Choose **Record 4 seconds**, say a phrase and leave one second of room noise. Play **Original** and **Processed**. The sample stays in memory and is discarded when you leave the test.
3. If there is still noise, open **AI noise removal** on one end. Choose the computer to save phone power. Select **Download and use**. Record another test and listen for both clarity and background noise. **Turn off AI noise removal** keeps the other effects. **Restore original** resets voice processing.

| Priority | Model and original upstream file | Processing rate | Algorithmic delay |
| --- | --- | --- | --- |
| Smaller file, lighter processing | [GTCRN · 344 KiB](https://raw.githubusercontent.com/Xiaobin-Rong/gtcrn/502ebfab64da7c4a9af78dcb9c6ceef1ebb01c73/stream/onnx_models/gtcrn.onnx) | 16 kHz | Around 34 ms |
| Retain high frequencies | [DeepFilterNet 3 · 7.61 MiB](https://raw.githubusercontent.com/Rikorose/DeepFilterNet/7b14b895fe7fc42cab72b4a4c1e49c982bd6404b/models/DeepFilterNet3_onnx.tar.gz) | 48 kHz | 40 ms |
| Compare another full-band model | [DeepFilterNet 2 · 8.23 MiB](https://raw.githubusercontent.com/Rikorose/DeepFilterNet/7b14b895fe7fc42cab72b4a4c1e49c982bd6404b/models/DeepFilterNet2_onnx.tar.gz) | 48 kHz | 40 ms |

[Android mic controls](images/voice-android.png) show the Call preset and GTCRN. Models are optional and run locally. The delays above add to capture, encoding, transport and playback time. Results depend on your microphone and room. If your call app also suppresses noise, compare with one stage turned off.

**Offline import**. Use **Copy download link** or download the original file above on another device. Keep the file name and leave archives compressed. Transfer the file and use **AI noise removal → Import voice model**. On desktop, use **Copy model directory** or `AudioRelaySharp models` to locate the folder. The app checks each file against the supported [length and SHA-256 digest](../src/Core/Voice/VoiceModels.cs).

<a id="mute"></a>

## Mute without leaving a game

- **Android** offers a notification control during a session. Edit system Quick Settings to add the mic tile. For a draggable button, enable **Floating mic** and allow display over other apps. Send microphone audio and switch to another app.
- **Desktop** offers an optional global `Ctrl+Alt+M` shortcut, `⌃⌥M` on macOS. If registration fails, check for conflicts or use the button in the app. On Wayland, use the in-window button for push to talk.
- **Push to talk** starts muted. Hold to speak, release to mute. A regular mute toggle cannot leave the mic open in this mode. Mic mute affects the voice path. Pausing the session affects all audio.

<a id="transport"></a>

## Choose quality and handle dropouts

When the phone connects, **Audio quality** controls what it hears. **Send quality** controls its duplex return stream and initially follows the receive setting. Try 128 / 32 kbps for calls. Use the main quality setting for a single direction. Older native peers use a single codec in both directions. Reconnect to change quality.

Each receiver controls its own **Buffer**. Try 10 ms on a stable connection, Auto or 25 ms for dropouts. On native UDP, **UDP loss recovery** defaults to Auto. It adds repair packets as needed, using additional bandwidth. Check lost, recovered and missing frames in the connection statistics. Recovery backs off under congestion. Long bursts and packets that miss playout can still cause gaps. Reconnect to apply a change. TCP, browser sessions and older releases do not use this native recovery.

Discovery uses IPv4. Manual examples include `192.168.1.12` and `[fd00::12]:24832`. Enable sharing on trusted networks only.

<a id="usb"></a>

## Use USB

- **USB tethering**. Enable Android USB tethering and wait for the computer to obtain an address. Connect as on a LAN. Enter the address of the computer's USB interface if necessary. This works with USB debugging off.
- **Direct USB via ADB**. Install [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) on the computer and put `adb` on PATH. Connect a data cable and approve USB debugging only for a trusted computer. Start sharing. Open **Settings → USB → Direct USB · ADB** on the computer, then **Forward via USB**. On Android, select **USB → Connect via USB** in Studio. This uses TCP on a forwarded local port. Still compare the pairing codes. Use the [CLI](cli.md) to select a serial if multiple phones are attached. Remove the forwarding rule afterwards and turn off debugging when no longer needed.
