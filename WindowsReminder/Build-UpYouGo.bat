@echo off
set SCRIPT_DIR=%~dp0
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /platform:x64 /win32icon:"%SCRIPT_DIR%Assets\app.ico" /out:"%SCRIPT_DIR%UpYouGo.exe" "%SCRIPT_DIR%LumbarReminderNative.cs" "%SCRIPT_DIR%AppRelease.cs" "%SCRIPT_DIR%Localization.cs" "%SCRIPT_DIR%DesktopUpdates.cs" "%SCRIPT_DIR%ReleaseUpdates.cs" "%SCRIPT_DIR%ReminderBubble.cs" "%SCRIPT_DIR%SessionAvailability.cs" "%SCRIPT_DIR%FullscreenQuiet.cs" "%SCRIPT_DIR%BehaviorInsights.cs" "%SCRIPT_DIR%WindowsSessionAvailability.cs" "%SCRIPT_DIR%WindowsFullscreenSource.cs" "%SCRIPT_DIR%PixelCatAnimation.cs" "%SCRIPT_DIR%PetCharacters.cs" "%SCRIPT_DIR%ActivityStatistics.cs" "%SCRIPT_DIR%ChinaWorkCalendar.cs" "%SCRIPT_DIR%UserDataBackup.cs" "%SCRIPT_DIR%SessionPersistence.cs" "%SCRIPT_DIR%SessionRecoveryContext.cs" /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.DataVisualization.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:"%SCRIPT_DIR%Microsoft.Web.WebView2.Core.dll" /reference:"%SCRIPT_DIR%Microsoft.Web.WebView2.WinForms.dll"
if errorlevel 1 (
  pause
  exit /b 1
)
echo Build OK: %SCRIPT_DIR%UpYouGo.exe
pause
