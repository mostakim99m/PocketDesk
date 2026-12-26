# PocketDesk

Control your Windows PC from your Android phone: see its screen live, tap and drag, type, scroll and zoom. Works on the same Wi-Fi, and from anywhere with Tailscale. No account and no server in between.

<p align="center"><img src="docs/pc.png" alt="PocketDesk on the PC" width="380"></p>

## Download

Get the newest files from **[Releases](../../releases/latest)**:

- `PocketDesk-x.y.apk` for Android 8.0 or newer
- `PocketDesk-Setup-x.y.exe` for Windows 10 / 11, or `PocketDesk-Portable-x.y.zip` to unzip and run

## Connect

1. Install PocketDesk on the PC and start it. It runs in the tray and starts with Windows.
2. On the PC, click **Add a phone**. A QR code appears.
3. Install the APK on the phone, tap **Add a PC** and scan the code.
4. Tap the PC in the list to see and control it.

### Away from home

Install [Tailscale](https://tailscale.com) on the PC and on the phone, signed in to the same account. PocketDesk then reaches the PC from anywhere, with nothing else to set up.

## Using it

| | Touch mode | Touchpad mode |
|---|---|---|
| Click | Tap where you want | Tap |
| Right-click | Touch and hold, or two-finger tap | Two-finger tap |
| Drag | Touch, hold, then move | Tap, then touch again and move |
| Move the pointer | Slide one finger | Slide one finger |
| Scroll | Two fingers up or down | Two fingers up or down |
| Zoom | Pinch | Pinch |

The menu button at the top right opens the keyboard, a row of keys (Ctrl, Alt, Win, arrows, F1–F12 …), the mode, the picture quality and Disconnect.

## Security

Pairing uses a one-time code from the QR, good for 5 minutes. Each phone then gets its own key, kept on the phone and, protected for the Windows user, on the PC. Every message is encrypted with AES-256 and signed with HMAC-SHA256. A phone removed on the PC can no longer connect. While a phone is connected, a bar at the top of the PC's screen says so and has a Disconnect button.

## Limits in this version

- The lock screen, the sign-in screen and UAC prompts cannot be seen or used yet, and programs running as administrator do not take the phone's input. Windows blocks that for normal programs; this comes in a later version.
- Only the main monitor is shown. No sound.

## Build

Every push to `main` builds both apps on GitHub Actions, tests the PC app against the phone's connection code, and publishes a release for the version in `VERSION` (two parts: 1.0, 1.1 … 1.9, 2.0). Only the last 5 releases are kept.

To build the PC app yourself, run `pc\build.bat`. It uses the C# compiler that ships with Windows (.NET Framework 4.8), so no SDK is needed.

---

Developed by Mostakim Alam
