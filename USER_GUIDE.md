# User Guide · UpYouGo 1.4.2

[Home](README.md) · [简体中文](i18n/zh-CN/USER_GUIDE.md) · [Character Pack Format (ZH)](docs/CHARACTER-PACKS.md)

## Installation and upgrades

1. Download the latest **`UpYouGo-Setup.exe`** from [GitHub Releases](https://github.com/elvinzou/upyougo-releases/releases/latest).
2. Choose a dedicated writable folder (for example `D:\Apps\UpYouGo`) and complete setup.
3. Configure your sitting/standing durations, work schedule, and optional lunch break, then start the timer.

The default install folder is `%LOCALAPPDATA%\Programs\UpYouGo`. Requires Windows 10/11 x64, .NET Framework (4.8 recommended), and [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). The installer does not bundle the full WebView2 Runtime.

Portable users must extract the **entire** `UpYouGo-Windows-x64.zip` before launching—do not copy only the executable or run inside the archive viewer.

If an older updater window fails to open, run the latest installer directly. Existing settings and records are preserved.

## Timers and reminders

Start the timer after setting your sitting and standing durations. When a reminder bubble arrives:

- **I am standing**: confirms you stood up and switches to the standing phase.
- **I am sitting**: confirms you sat back down and starts the next sitting phase.
- **Snooze**: postpones for 2, 5, or 10 minutes; or enable manual Do Not Disturb.

Only explicit confirmation advances the phase. UpYouGo does not use cameras or sensors to detect posture.

In **Reminder schedule**, configure weekdays, daily hours, optional lunch breaks, Chinese holidays/make-up workdays, and today's override. Lock and sleep events follow away-detection rules. Manual Do Not Disturb and fullscreen auto-quiet operate independently.

## Pet settings

Open **Pet settings** at the bottom of the main panel:

1. Pick **Pixel Cat**, **Jiu Qian Sui**, **Capybara**, or **Chibi Companion**.
2. Preview petting, snack, ball play, and stand/sit animations without affecting your real timer or stats.
3. Rename your companion, adjust display size (70%–150%), and toggle edge docking.
4. Click **Apply to desktop**.

| Action | Result |
| --- | --- |
| Single click | Pet the companion |
| Double click | Open the main panel |
| Hold and drag | Reposition the companion |
| Right-click → Give a snack / Play a bit | Play one short interaction |
| Drop near the left/right screen edge | Retract when edge docking is enabled |
| Pointer arrives / reminder is due | Expand automatically |
| Recover pet | Undo manual hiding or docking and move back into a visible work area |

Reminders take priority over casual interactions, and repeated clicks do not build an unbounded queue. Windows Reduced Motion disables autonomous loops while keeping essential static responses.

## Import a ZIP or folder character pack

Both buttons import the same format:

- **Import ZIP**: pick a compatible `.zip` character pack.
- **Import folder**: pick the folder directly containing `character.json`.
- After importing, select the new card and click **Apply to desktop**.

Minimal layout:

```text
my-pet/
  character.json
  idle.png
```

A ZIP may place `character.json` at the root or inside one enclosing folder. Packs require JSON configuration and transparent PNG artwork. Regular photo archives, GIFs, videos, or packs from other apps cannot be imported directly, and photos are not converted into animations automatically.

Imported packs are stored at `%APPDATA%\LumbarReminder\characters\<id>`, independent of the app folder, so updates never overwrite them. Duplicate IDs are rejected safely. See [docs/CHARACTER-PACKS.md](docs/CHARACTER-PACKS.md) for the full schema and validation limits.

## Recover a hidden pet

Use **Recover pet** in Pet settings or the tray menu:

- Restores visibility and moves the pet inside a visible screen work area.
- Keeps the current character, size, timer, and statistics without creating a duplicate window.
- During genuine fullscreen use, display is deferred until fullscreen exits. Version 1.4.0 removed the extra 10-second hide after temporary fullscreen windows close.

If a specific WeChat screenshot overlay version still behaves unexpectedly, please report the WeChat version, UpYouGo version, and whether you completed capture or pressed Esc.

## Backup and restore

Use the tray menu to export settings, time statistics, and behavioral records into a `.upyougo` file. Restoring validates the archive and saves a pre-restore copy under `%APPDATA%\LumbarReminder\backups`.

Backups do **not** include imported character artwork, calendar caches, WebView2 caches, or the Windows startup registry entry. Keep original character packs separately. Restoring a personal backup clears the old temporary session state.

## Updates, session recovery, and quitting

Installed builds check stable GitHub Releases at startup and every 6 hours (prereleases are ignored). Open **Version & updates** from the tray menu to review notes and update online, or select a complete local ZIP. Files are verified before exiting the running version; if startup verification fails, the app rolls back automatically without reverting personal data.

From **v1.4.2**, short interruptions within the same work period resume your saved phase and progress automatically. At the away threshold (5 minutes by default), across work periods, or after schedule changes, choose **Continue previous** or **Start over**. Manual pauses stay paused; time while closed is not counted. First upgrades from 1.4.0 or earlier have no prior saved session to recover.

Closing the main panel leaves UpYouGo running in the system tray. Use the tray menu to quit.

## Troubleshooting

| Issue | Fix |
| --- | --- |
| Main panel fails to initialize | Verify WebView2 Runtime is installed and the portable ZIP is fully extracted |
| Cannot find updates | Check connectivity to GitHub; the update source is `elvinzou/upyougo-releases` |
| Download fails | Your current version continues running; retry later or update from a local ZIP |
| Install folder permission error | Pick a writable directory owned by your user (the installer does not elevate) |
| Animations reduced or paused | Check Windows Reduced Motion, Do Not Disturb, and active reminder state |
| Character pack import rejected | Check JSON format, transparent PNG limits, and duplicate IDs |
| Prompted to continue/restart after relaunch | Expected for long gaps, cross-period restarts, or schedule changes; see [SESSION-RECOVERY.md](docs/SESSION-RECOVERY.md) |

[Changelog](CHANGELOG.md) · [Privacy & Network (ZH)](docs/PRIVACY.md) · [Issues](https://github.com/elvinzou/upyougo-releases/issues)
