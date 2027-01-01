# A2DP Sink Router {{VERSION}}

Stream Bluetooth audio from your phone to Windows and play it through any chosen output over WASAPI—no Windows **Listen to this device** or virtual audio cables needed.

## Requirements

Windows 10 2004 (build 19041) or later, x64. {{RUNTIME_REQUIREMENT}} Extract all files together and run `A2dpSinkRouter.exe`. Exit any older running copy from the tray before upgrading.

## Quick start

1. Pair your phone in Windows Bluetooth settings.
2. Pick your phone and target output device.
3. Click **Connect & route** (or **Start routing** if already connected), then play audio on your phone.
4. Click the main button again to cancel or stop. If Bluetooth needs manual intervention, use **Manual connect** / **Disconnect** or adjust the selectors directly.

## Notes

- **Prebuffer**: defaults to 25 ms (adjustable 5–100 ms). Stop routing before changing buffer size or exclusive mode. If playback breaks up, try increasing prebuffer to 40 ms.
- **Echo / doubled audio**: disable Windows **Listen to this device** on your phone's recording input.
- **Tray & menus**: switch languages in **Language**, themes and startup options in **Preferences**, and manual update checks or Store rating in **Help**. Closing the window minimizes to the tray by default; use **Exit** to release audio and Bluetooth.
- **Data & removal**: settings and logs live in `%LOCALAPPDATA%\A2dpSinkRouter\` (**Preferences → Open data folder**). Exit from the tray and delete the extracted folder to remove the app. Sanitize device names and IDs before sharing logs.

See [CHANGELOG.md](../../CHANGELOG.md), [LICENSE](../../LICENSE), and [THIRD_PARTY_NOTICES.md](../../THIRD_PARTY_NOTICES.md).
