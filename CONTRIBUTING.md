# Contributing to UpYouGo

Thank you for helping make **UpYouGo (起身啦)** better!

## Ways to contribute

- **Report bugs or suggest features**: Open an [Issue](https://github.com/elvinzou/upyougo-releases/issues) with your UpYouGo version, Windows version, display scaling, and steps to reproduce.
- **Improve code & fixes**: Fork this repository, create a feature branch from `main`, and open a Pull Request.
- **Translations**: Documentation lives in `i18n/`, and app UI strings live in `WindowsReminder/Localization.cs`.
- **Character packs**: Share ideas or format improvements for `JSON + PNG` companions (see [docs/CHARACTER-PACKS.md](docs/CHARACTER-PACKS.md)).

## Local build & verification (Windows x64)

Requirements:
- Windows 10/11 x64
- .NET Framework 4.8 (`csc.exe` at `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (for running the app and WebView2 tests)

```powershell
cd WindowsReminder
.\Package-UpYouGo.ps1
```

Build outputs are written to `WindowsReminder/dist/` (ignored by Git).

Run core automated checks:

```powershell
$package = (Get-ChildItem .\dist\*\UpYouGo-Windows-x64.zip | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
.\qa\Test-Installer.ps1 -Package $package
.\qa\Test-ReleaseUpdates.ps1
.\qa\Test-PetCharacters.ps1
```

## Privacy & licensing reminders

- Never commit personal settings, logs, `.upyougo` backups, medical data, raw personal photos, credentials, or local build outputs.
- Source code contributions are licensed under the [Apache License 2.0](LICENSE).
- Original character artwork bundled in `WindowsReminder/Assets/` and `/assets/` is **not** covered by Apache-2.0; see [WindowsReminder/Assets/LICENSE](WindowsReminder/Assets/LICENSE).
- When contributing your own character pack or artwork, make sure you have the rights to share it and include an explicit license field.
