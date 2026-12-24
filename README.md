<p align="center">
  <img src="assets/brand-cover-en.svg" width="100%" alt="UpYouGo: Stay focused. Remember to move.">
</p>

<h1 align="center">UpYouGo · 起身啦</h1>

<p align="center">
  <strong>A gentle Windows sit–stand reminder paired with a responsive desktop companion.</strong><br>
  No account · No ads · Local-first · Four built-in companions · Import your own pet
</p>

<p align="center">
  <a href="https://github.com/elvinzou/UpYouGo/releases/latest"><img src="https://img.shields.io/github/v/release/elvinzou/UpYouGo?style=flat-square&color=1f6f5f&label=Release" alt="Latest Release"></a>
  <a href="https://github.com/elvinzou/UpYouGo/actions/workflows/windows.yml"><img src="https://img.shields.io/github/actions/workflow/status/elvinzou/UpYouGo/windows.yml?branch=main&style=flat-square&label=Build" alt="Windows Build"></a>
  <a href="https://github.com/elvinzou/UpYouGo/releases"><img src="https://img.shields.io/github/downloads/elvinzou/UpYouGo/total?style=flat-square&color=2d8a76&label=Downloads" alt="Total Downloads"></a>
  <a href="https://github.com/elvinzou/UpYouGo/stargazers"><img src="https://img.shields.io/github/stars/elvinzou/UpYouGo?style=flat-square&color=e6a23c&label=Stars" alt="GitHub Stars"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache--2.0-blue?style=flat-square" alt="Apache-2.0 License"></a>
  <img src="https://img.shields.io/badge/Windows-10%2F11%20x64-0078D6?style=flat-square&logo=windows&logoColor=white" alt="Windows 10/11 x64">
  <img src="https://img.shields.io/badge/UI-English%20%7C%20%E7%AE%80%E4%B8%AD-4b5563?style=flat-square" alt="English and Simplified Chinese UI">
</p>

<p align="center">
  <a href="https://github.com/elvinzou/UpYouGo/releases/latest"><strong>Download Latest</strong></a>
  · <a href="#meet-your-desktop-companions">Companions</a>
  · <a href="USER_GUIDE.md">User Guide</a>
  · <a href="docs/CHARACTER-PACKS.md">Character Packs</a>
  · <a href="CHANGELOG.md">Changelog</a>
  · <a href="https://github.com/elvinzou/UpYouGo/discussions">Discussions</a>
  · <a href="https://github.com/elvinzou/UpYouGo/issues">Issues</a>
</p>

<p align="center">
  <strong>English</strong> · <a href="i18n/zh-CN/README.md">简体中文</a> · <a href="i18n/zh-Hant/README.md">繁體中文</a> · <a href="i18n/ja/README.md">日本語</a> · <a href="i18n/ko/README.md">한국어</a>
</p>

<p align="center">
  <img src="assets/hero-demo.gif" width="96%" alt="UpYouGo live desktop demo: Jiu Qian Sui resting beside a code editor, reacting to petting, showing a non-focus-stealing stand-up reminder bubble, confirming posture, and docking to the screen edge">
</p>
<p align="center"><sub>Rendered with the actual UpYouGo WinForms bubble controls and companion renderer over a simulated dark editor desktop.</sub></p>

---

## Why UpYouGo?

When you are deep in code, design, or spreadsheets, hours disappear before you notice your back stiffening. Most break timers either interrupt you with harsh system pop-ups or lock your screen mid-sentence—while most desktop pets just look cute without helping your workday rhythm.

UpYouGo combines both: **quiet when you need focus, warm when it is time to move.**

| | Typical break timer | Standalone desktop pet | **UpYouGo** |
| --- | :---: | :---: | :---: |
| Reminder style | System toast / forced lock | No sit–stand rhythm | **Rounded speech bubble beside your pet, never steals focus** |
| Work schedule | Basic hours | None | **Weekdays, lunch break, Chinese holidays & make-up workdays** |
| Fullscreen & sleep | Often interrupts | Not aware | **Fullscreen auto-quiet, lock/sleep freeze, restart recovery** |
| Companionship | None | Yes | **4 built-in companions + pet / snack / ball play + edge docking** |
| Custom characters | N/A | Some | **Folder / ZIP local `JSON + PNG` character packs** |
| Account / ads | Often required or ad-supported | Varies | **No account · No ads · Records stay on your PC** |

---

## Meet your desktop companions

<p align="center">
  <img src="assets/desktop-companions-en.png" width="100%" alt="Four built-in desktop companions: Pixel Cat, Jiu Qian Sui, Capybara, and Chibi Companion">
</p>

> **Story behind Jiu Qian Sui**: The cream French bulldog is inspired by three real photos of a real dog. You can also bring your own cat, dog, or original character to the desktop using the [local character pack format](docs/CHARACTER-PACKS.md) (`JSON + PNG`)—stored separately so app updates never overwrite your artwork.

<p align="center">
  <img src="assets/cat-actions.gif" width="88%" alt="Pixel cat animated interactions: head tilt, kneading paws, and big yawn stretch">
</p>

<p align="center"><sub>Pixel cat interaction animations (labels inside this legacy clip are in Chinese).</sub></p>

<table>
  <tr>
    <td width="25%" align="center"><strong>Four styles, instant switch</strong><br><sub>Previews never touch your timer</sub></td>
    <td width="25%" align="center"><strong>Light, responsive play</strong><br><sub>Click to pet · right-click snack / ball</sub></td>
    <td width="25%" align="center"><strong>Edge docking</strong><br><sub>Tuck away, peek on hover or due</sub></td>
    <td width="25%" align="center"><strong>Custom name & size</strong><br><sub>Scale smoothly from 70% to 150%</sub></td>
  </tr>
</table>

<details>
<summary><strong>Preview Pet settings window</strong> (character cards, action preview, rename, scale, and import)</summary>
<br>
<p align="center">
  <img src="assets/pet-settings-en.png" width="760" alt="Pet settings window showing four companions, action preview, name, size slider, edge docking, and ZIP/folder import">
</p>
</details>

---

## Reminders that feel like a conversation

<p align="center">
  <img src="assets/companion-dialogs-en.png" width="100%" alt="Jiu Qian Sui showing an interaction response, stand-up reminder, and sit-down reminder in rounded speech bubbles">
</p>

<p align="center"><sub>Rendered with the actual WinForms bubble controls and character renderer; displayed durations are sample values.</sub></p>

| What you are doing | How UpYouGo responds |
| --- | --- |
| Typing code or writing | Bubbles appear above your companion (or below near the top edge) and **never steal keyboard focus** |
| Busy right now | **Snooze for 2 / 5 / 10 minutes**, or enable manual 30-minute Do Not Disturb |
| Watching video or presenting | Optional **fullscreen auto-quiet**, independent from manual Do Not Disturb |
| Locking, sleeping, or stepping away | Freezes automatically; short breaks resume, longer gaps ask whether to continue or restart |
| Prefer less motion | Respects the Windows **Reduced motion** accessibility setting |

---

## App interface

<table>
  <tr>
    <th width="50%">Sit–stand timer</th>
    <th width="50%">Schedule, lunch break &amp; holidays</th>
  </tr>
  <tr>
    <td align="center"><img src="assets/timer-panel-en.png" width="360" alt="UpYouGo English timer panel showing 44:59 sitting countdown"></td>
    <td align="center"><img src="assets/schedule-panel-en.png" width="360" alt="UpYouGo English reminder schedule modal showing holidays, work hours, lunch break, and weekdays"></td>
  </tr>
</table>

<p align="center"><sub>Switch instantly between <strong>English</strong> and <strong>简体中文</strong> in the top-right corner without resetting your timer.</sub></p>

### Everything included

- **Sit–stand timer**: Configurable sitting and standing durations, pause/resume, explicit posture confirmation (no camera or sensor tracking).
- **Workday scheduling**: Custom work hours, weekdays, optional lunch break, Chinese holidays and make-up workdays, plus today's override.
- **Local statistics & backup**: Day / week / month / year time statistics and reminder response feedback; export and restore validated `.upyougo` backups from the tray menu (keeps a pre-restore copy).
- **Safe updates & rollback**: Choose your own install folder, get release notifications, update online or from a local ZIP with SHA-256 verification, and automatically roll back on failed startup.
- **Session recovery (v1.4.2+)**: Restarts and updates preserve your phase, elapsed progress, pause, and snooze state.

---

## Quick Start

Download from **[GitHub Releases (latest)](https://github.com/elvinzou/UpYouGo/releases/latest)**:

| File | Recommended for | Notes |
| --- | --- | --- |
| **`UpYouGo-Setup.exe`** | **First install & upgrades** | Lets you choose any writable directory (e.g. `D:\Apps\UpYouGo`) and preserves personal data |
| `UpYouGo-Windows-x64.zip` | Portable use / offline updates | **Extract the entire archive** before running |
| `UpYouGo-Windows-x64.zip.sha256` | Integrity check | Used automatically by the built-in updater |

1. Download and run **`UpYouGo-Setup.exe`** (defaults to `%LOCALAPPDATA%\Programs\UpYouGo`, no admin elevation required).
2. Set your sitting/standing durations, working hours, and optional lunch break, then start the timer.
3. Click **Pet settings** at the bottom of the main panel to pick a companion, resize it, or import a character pack.

**System requirements**: Windows 10/11 x64 · .NET Framework 4.8 recommended · [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (not bundled in the installer). Closing the main panel keeps UpYouGo running in the system tray—right-click the tray icon to quit, back up data, or check for updates.

<details>
<summary><strong>Windows SmartScreen warning? / FAQ</strong></summary>

- **Why does Windows say "Windows protected your PC"?** The standalone GitHub installer is currently unsigned (no commercial Authenticode certificate yet). After confirming you downloaded it from [this repository's Releases page](https://github.com/elvinzou/UpYouGo/releases/latest), click **More info → Run anyway**. You can verify the ZIP against the matching `.sha256` file.
- **GitHub's "Source code" archive is raw source, not a ready-to-run installer.** Download `UpYouGo-Setup.exe` or `UpYouGo-Windows-x64.zip` from Releases, or build it yourself using the commands below.
- **Are imported character packs included in backups?** No—`.upyougo` backups include settings, statistics, and behavioral records. Keep your original character pack files separately when switching PCs.

</details>

---

## Privacy & local data

- **Stored locally**: Settings, statistics, and behavioral records live in `%APPDATA%\LumbarReminder` (retaining the original internal folder name for compatibility); custom packs live under `characters\`. No account is required and none of these records are uploaded.
- **Network requests**: Used only to check/download updates from GitHub Releases or synchronize Chinese workday calendar data when enabled. Core reminders work offline.
- Read the full [Data & Network Statement (ZH)](docs/PRIVACY.md) and [Session Recovery Guide (ZH)](docs/SESSION-RECOVERY.md).

<details>
<summary><strong>Current scope & known limits (v1.4.2)</strong></summary>

- Posture changes are confirmed manually—UpYouGo does not use a camera or sensors.
- Short interruptions within the same work period resume automatically; longer gaps or schedule changes ask whether to continue or restart. First upgrades from `1.4.0` or earlier have no saved session to recover.
- The app UI supports **English** and **Simplified Chinese**. The installer and maintenance tool remain in Chinese.
- Specific WeChat capture-overlay versions and physical multi-monitor / mixed-DPI setups still need environment-specific validation.
- A full uninstaller and automatic cleanup of old version folders are not yet included.
- Earlier internal development history and unrelated prototypes are kept private; this repository contains the clean, privacy-audited Windows desktop source code starting at v1.4.2.

</details>

---

## Build from source

Requires Windows 10/11 x64 and .NET Framework 4.8 (`csc.exe`). Running the main panel also requires [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

```powershell
git clone https://github.com/elvinzou/UpYouGo.git
cd UpYouGo/WindowsReminder
.\Package-UpYouGo.ps1
```

Outputs are generated under `WindowsReminder/dist/`. See [CONTRIBUTING.md](CONTRIBUTING.md) for running automated checks and submitting PRs.

---

## License & artwork

- **Source code**: licensed under the **[Apache License 2.0](LICENSE)** (see [NOTICE](NOTICE)).
- **Original character artwork, icons & promotional imagery** (`WindowsReminder/Assets/` and `/assets/`): **All rights reserved** — not covered by Apache-2.0. See [WindowsReminder/Assets/LICENSE](WindowsReminder/Assets/LICENSE) for terms.
- **Third-party binaries**: Microsoft Edge WebView2 SDK DLLs are documented in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## What's new in v1.4.2

- **Rendering stability**: Fixed rare GDI+ out-of-memory graphics failures interrupting timer refreshes; failed frames now retain the last frame and retry after a delay.
- **Session recovery**: Preserves sit–stand phase, elapsed time, manual pause, and snooze state across restarts and updates.
- See the full [CHANGELOG](CHANGELOG.md).

---

## Documentation

| Document | Contents |
| --- | --- |
| [User Guide](USER_GUIDE.md) | Installation, companions, character pack imports, backups, and troubleshooting |
| [Changelog](CHANGELOG.md) | Release notes for every version |
| [Requirements](i18n/en/REQUIREMENTS.md) | Current shipped feature scope |
| [Roadmap](i18n/en/ROADMAP.md) | Candidate improvements (uncommitted) |
| [Character Pack Format (ZH)](docs/CHARACTER-PACKS.md) | Full `JSON + PNG` schema, anchors, actions, and validation limits |
| [Privacy & Network (ZH)](docs/PRIVACY.md) | Exact local paths and network behavior |

---

## Feedback & support

Found a bug or have a companion idea? Open an [Issue](https://github.com/elvinzou/UpYouGo/issues) with your UpYouGo version, Windows version, display scaling, and reproduction steps.

<p align="center">
  If UpYouGo helped you stand up a little more often today, consider giving it a ⭐ <strong>Star</strong>.<br>
  <sub>A better rhythm for your workday.</sub>
</p>
