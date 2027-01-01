# A2DP Sink Router

English | [简体中文](README.zh-CN.md)

Stream Bluetooth audio from your phone to Windows and play it through any headset, speaker, or USB DAC.

It bypasses Windows' built-in **Listen to this device** and runs a direct WASAPI route instead, cutting down local forwarding latency without needing virtual audio cables or extra tools.

**[Microsoft Store](https://apps.microsoft.com/detail/9nh7kcmvkcv3)** · **[Portable ZIP (GitHub Releases)](https://github.com/swahex/A2dpSinkRouter/releases/latest)**

> Portable releases use `0.x` versions and Microsoft Store releases use `1.x`. Both come from the same codebase and only differ in packaging and how updates are delivered.

![A2DP Sink Router](images/main-window.png)

## What it does

- **One-button connect & route**: connects to your paired phone (retrying up to 4 times on transient Bluetooth errors or timeouts), matches its A2DP input, and starts routing automatically. Manual connect/reconnect, disconnect, and device selectors stay available when Bluetooth needs a nudge.
- **Direct output selection**: route audio straight to a specific headset, speaker, or DAC without touching the Windows default playback device. Routes are remembered per phone.
- **Tunable low-latency buffer**: adjustable 5–100 ms prebuffer (25 ms default), clock-drift compensation, and optional WASAPI exclusive mode.
- **Clean pause handling**: detects when your phone pauses playback and resets the buffer cleanly instead of counting pauses as underruns.
- **Everyday basics**: per-route volume & mute, activity log, light/dark themes, Chinese/English UI, system tray support, and optional update checks.

## Why not just use "Listen to this device"?

Windows' built-in **Listen to this device** manages its monitoring buffer automatically and exposes no latency or buffer controls, which often results in noticeable audio delay. A2DP Sink Router captures the A2DP input and renders directly to your chosen playback device over WASAPI with a tunable buffer, clock-drift compensation, and per-phone routing—all in one window.

## Requirements

- Windows 10 2004 (build 19041) or later, x64
- Working PC Bluetooth with your phone already paired in Windows settings
- [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) — only needed for the framework-dependent ZIP (the Store edition and self-contained ZIP bundle it)

## Quick start

1. Install from Microsoft Store, or extract a portable ZIP into a folder.
2. Pick your phone and target output device.
3. Click **Connect & route** (or **Start routing** if already connected), then play audio on your phone.
4. Click the same button again to cancel or stop. Stopping keeps Bluetooth connected; exiting from the tray releases everything.

### Tips

- **Crackling or dropouts?** Stop routing, raise the prebuffer (try `40 ms` first), and start again. Lower values cut local buffering time but leave less headroom for Bluetooth jitter.
- **Echo / doubled audio?** Turn off Windows **Listen to this device** on your phone's recording input (the app will also warn you if it detects it).
- **Settings & logs**: open **Preferences → Open data folder** (`%LOCALAPPDATA%\A2dpSinkRouter` for portable, or the package `LocalCache` folder for Store). Both editions share a single-instance lock—exit one from the tray before launching the other.
- **Updates & privacy**: automatic update checks can be toggled under **Preferences → Check for updates on launch**. See [PRIVACY.md](PRIVACY.md) for details.

## Build from source

Requires Windows and the .NET 10 SDK:

```powershell
.\tools\Build.ps1                  # framework-dependent build -> artifacts/win-x64/
.\tools\Build.ps1 -SelfContained   # self-contained build
.\tools\Build.ps1 -CheckAudioCore  # run offline audio, Bluetooth & policy checks
.\tools\Package.ps1                # build, check, and zip both portable variants
```


## Feedback & License

Bug reports and questions go to [GitHub Issues](https://github.com/swahex/A2dpSinkRouter/issues) (remember to strip device names or IDs from logs before posting publicly). For security issues, see [SECURITY.md](SECURITY.md).

Licensed under [MIT](LICENSE). See [CHANGELOG.md](CHANGELOG.md), [PRIVACY.md](PRIVACY.md), and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
