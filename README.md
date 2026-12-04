# AudioFusion

AudioFusion bridges phone audio to a Windows PC over Bluetooth or local Wi-Fi. The Windows mixer lets you route Wi-Fi streams to your speakers or Bluetooth headphones.

- [Windows x64 installer](AudioFusion/release/AudioFusion-Setup-x64.exe)
- [Android companion APK for Wi-Fi streaming](AudioFusion/release/AudioFusion-Companion.apk)
- [Setup, usage, and build guide](AudioFusion/README.md)
- [Bluetooth diagnostics and compatibility](AudioFusion/release/Bluetooth-quality-report.md)
# AudioFusion engineering preview

AudioFusion is a native Windows x64 audio receiver. Install AudioFusion-Setup-x64.exe for your Windows account, then open **AudioFusion** from Start. To remove it, use Installed apps in Windows Settings.

## Desktop controls

- **Bluetooth** — Find discoverable devices, pair a phone, then select its audio source and connect or disconnect. Put the phone into pairing mode first. Windows and the phone may require confirmation.
- **Wi-Fi** — Select a private network address and create an invitation for each Android sender. Transfer the invitation privately by QR or text. Select a source from the list to see its status or stop it. Use AudioFusion Companion on the phone to grant capture permission.
- **Mixer** — Select the output and buffering profile for the next Wi-Fi invitation. Adjust the selected source's gain or mute, or control the chosen endpoint and its Windows application sessions. The output meter reads the Windows endpoint. Windows controls the system-wide default output used by Bluetooth.
- **Diagnostics** — Inspect connection count, received frame count, buffer resets, endpoint format and process memory. Refresh readings on demand.
- **Settings** — Choose System, Light or Dark. The Windows backdrop follows platform transparency settings.

## Build a local installer

On Windows, install the .NET 10 SDK and Inno Setup 6. From the repository root run:

```powershell
./AudioFusion/installer/Build.ps1
```

The script publishes self-contained x64 binaries, compiles the per-user setup wizard into AudioFusion/release and prints the SHA-256 digest. Installations include a Start menu entry and an uninstaller.
 
## Run the Bluetooth hardware check

Pair a phone using Windows Settings, choose the headphones as the Windows output, and run the following from the repository root in Windows PowerShell 5.1.

```powershell
powershell.exe -NoProfile -File AudioFusion/tools/Receive-Bluetooth.ps1
```

Select the phone and start media on it. Press Enter to release the receiver. Windows manages incoming Bluetooth audio, output routing and codec negotiation.

## Build

On Windows x64 with .NET 10 SDK, Windows SDK and Visual Studio Windows application build tools, publish the desktop project. Keep the entire publish directory together when launching AudioFusion.Desktop.exe.

```powershell
dotnet publish AudioFusion/src/AudioFusion.Desktop -c Release -o out/windows
```

With Gradle 8.9, JDK 17 and Android SDK 35, build the debug companion. Install the result on an Android 10 or newer test phone.

```powershell
gradle -p AudioFusion/mobile/android assembleDebug
adb install -r AudioFusion/mobile/android/app/build/outputs/apk/debug/app-debug.apk
```

## Stream locally

Join the same private network on both devices. Select the PC's LAN address and create an invitation. Transfer the invitation privately to the companion, press **Share playback**, approve audio access and the capture prompt, then play eligible media. Stop the receiver to revoke the invitation. After a disconnect, stop the receiver before creating another invitation. If Windows asks for firewall access, restrict it to the intended private network.

Each invitation uses an ephemeral TLS identity, a pinned certificate fingerprint and a random 256-bit bearer secret. Anyone who obtains an unused invitation can connect. The listener binds to the selected private IPv4 address. Media stays in memory. The desktop saves appearance, buffering profile and background-mode preference in the current user's LocalAppData/AudioFusion/appearance.json. Remove this file with the app closed to reset it.

Protocol AF01 carries stereo little-endian 48 kHz PCM16. After TLS, the client sends four ASCII version bytes followed by 32 raw ticket bytes. The receiver sends a one-byte acknowledgement, then accepts 10 ms frames with a four-byte big-endian sequence counter. Windows renders via shared-mode WASAPI. Each receiver has a 300 ms buffer. The selected profile starts playback after 30, 60 or 150 ms. Windows mixes the independent shared-mode render sessions. A full buffer is cleared to bound delay. This can cause an audible discontinuity. The final wireless headphone hop can introduce codec loss.

## Verification and outstanding work

- **Passed** — Windows PowerShell invoked the native audio-source selector and returned the empty-device guidance on this host.
- **Blocked by hardware or environment** — no compatible paired source was returned. Phone playback, simultaneous audio, endpoint changes, headset profile changes, sleep/wake and eight-hour stability have no verified results.
- **Passed** — self-contained Windows x64 publish, per-user setup, installed application launch, and interactive selection of all five tabs on this PC.
- **Passed** — a local test sender verified the PC certificate, authenticated with the invitation and sent 20 silent stereo PCM frames. The installed app reported exactly 20 received frames. Run tests/Test-Desktop.ps1 with -Executable and -TestAudio to repeat on a host with a private IPv4 address and an active audio endpoint.
- **Not tested** — playback from physical phones, audible fidelity, simultaneous device playback, Android compilation, clean-machine compatibility, uninstall, upgrade and long-duration performance. 
- **Outstanding functionality** — mDNS discovery, persistent trust and reconnect, adaptive timing and drift handling, additional PCM formats, EQ, automatic switching and ducking, stereo protection, advanced tray shortcuts, startup integration and release signing.
- **Outstanding deliverables** — automated audio and protocol test suites, measured quality and hardware reports, future browser integration specification, Android APK and signed production release.

This preview is unsuitable for production distribution.
