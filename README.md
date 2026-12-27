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

The small tab at the top of the screen pulls down the menu with the keyboard, a row of keys (Ctrl, Alt, Win, arrows, F1–F12, Ctrl+Alt+Del …), the mode, Landscape, the monitor, Fit to screen, Send a file and Disconnect. Sound, screen direction, picture quality and the privacy screen are in Settings on the first screen.

Text copied on the phone can be pasted on the PC, and the other way round (Settings › Share the clipboard).

**Sound** in Settings plays what the PC plays on the phone; the PC's speakers are turned down meanwhile and come back when it stops. **Send a file** puts files from the phone into Downloads on the PC. **Privacy screen** (in Settings on the phone, or in the PC app) covers the PC's monitors while you use it from the phone, with a clock like a lock screen or a message saying who is using it (chosen in the PC app's settings); the PC's own keyboard and mouse are off meanwhile (Ctrl+Alt+Del on the PC ends that).

## Lock screen and UAC

The installed version runs a small Windows service, so the phone can also see and use the lock screen, the sign-in screen, UAC prompts and programs running as administrator, and send Ctrl+Alt+Del. The portable version cannot: Windows keeps those away from normal programs.

## Security

Pairing uses a one-time code from the QR, good for 5 minutes. Each phone then gets its own key, kept on the phone and, protected for the Windows user, on the PC. Every message is encrypted with AES-256 and signed with HMAC-SHA256. A phone removed on the PC can no longer connect. While a phone is connected, a small sign at the top of the PC's screen says so (clicks go through it). Disconnect from the tray icon or the PocketDesk window.

## Limits

- The picture is sent as changed parts of the screen (JPEG): fine for work, less smooth for video.

## Build

Every push to `main` builds both apps on GitHub Actions, tests the PC app against the phone's connection code, and publishes a release for the version in `VERSION` (two parts: 1.0, 1.1 … 1.9, 2.0). Only the last 5 releases are kept.

To build the PC app yourself, run `pc\build.bat`. It uses the C# compiler that ships with Windows (.NET Framework 4.8), so no SDK is needed.

---

Developed by Mostakim Alam
