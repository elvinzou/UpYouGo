# Changelog

[Home](README.md) · [简体中文](i18n/zh-CN/CHANGELOG.md)

## 1.4.2 · Rendering stability and timer recovery — 2026-10-23

- Keep timer updates running when desktop-pet rendering fails with a GDI+ memory or native graphics error. Retain the last presented frame and retry after a delay.
- Reuse the render buffer and avoid unnecessary transparent-frame and opaque-frame allocations.
- Restore the saved phase, elapsed time, manual pause, and snooze state across restarts and updates. Short interruptions in the same work period resume automatically; longer gaps and schedule changes ask for confirmation.
- Save every 15 seconds, on key actions, and on normal exit. Time while closed is not added to activity or reminder response statistics.
- Keep settings, records, and custom pets. First upgrades from 1.4.0 or earlier have no previous session to recover. Restoring a personal backup clears the temporary session.
- See [docs/SESSION-RECOVERY.md](docs/SESSION-RECOVERY.md) for recovery details.

## 1.4.0 · Desktop companions — 2026-10-21

- Four built-in characters: Pixel Cat, Jiu Qian Sui, hand-drawn Capybara, and Chibi Companion.
- Pet settings with independent previews, custom names, 70%–150% sizing, and edge docking.
- Petting, feeding, ball play, and short responses; real reminders always take priority.
- JSON + PNG character packs imported from folders or ZIP, with validation and separate user storage.
- Jiu Qian Sui retains its reference appearance and uniform proportions, with continuous interaction and stand/sit body transitions.
- Rounded speech bubbles placed above/below the companion with screen-edge tail adjustment.
- Pet visibility separated from the fullscreen exit reminder grace, removing an extra 10-second hide, plus capture-tool overlay recognition.
- Retained backup/restore and updater fixes from 1.2.1–1.2.3.

Verification covers installer/update/backup, timing and schedules, real window rendering, characters/imports, animations, languages, and focus. Specific WeChat versions and physical mixed-DPI/multi-monitor setups still need environment-specific confirmation. Installer and maintenance UI remain in Chinese.

## 1.2.3 — 2026-09-28

- Fixed the maintenance executable inheriting the installer's download-origin mark by writing a clean copy and replacing the old file.

## 1.2.2 — 2026-09-28

- Handled Windows cancellation or blocking when opening the updater, displaying a manual download path instead of an unhandled exception.

## 1.2.1 — 2026-09-28

- Added tray-menu personal settings and records backup/restore (`.upyougo`) with manifest/SHA-256 verification and a pre-restore local copy.
- Removed the unexpected dashed focus rectangle on reminder confirmation buttons while keeping keyboard confirmation.

## 1.2.0 — 2026-09-23

- Added immediate **English / 简体中文** switching without resetting timer progress.

## 1.1.1 — 2026-09-22

- Moved public distribution to `elvinzou/upyougo-releases` with online/local updates and startup rollback.

## 1.1.0 — 2026-09-22 (local)

- Added GitHub Release checks, tray notifications, release notes, download verification, and custom install directories.

## 1.0.0 — 2026-09-22 (local)

- Initial fixed launcher, versioned directories, local ZIP updates, graceful save/exit, and rollback.
