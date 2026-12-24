$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources = @('LumbarReminderNative.cs','AppRelease.cs','Localization.cs','DesktopUpdates.cs','ReleaseUpdates.cs','ReminderBubble.cs','SessionAvailability.cs','WindowsSessionAvailability.cs','FullscreenQuiet.cs','WindowsFullscreenSource.cs','BehaviorInsights.cs','PixelCatAnimation.cs','PetCharacters.cs','ActivityStatistics.cs','ChinaWorkCalendar.cs','UserDataBackup.cs','SessionPersistence.cs','SessionRecoveryContext.cs')
    $refs = @('/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:System.Windows.Forms.DataVisualization.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:Microsoft.Web.WebView2.Core.dll','/reference:Microsoft.Web.WebView2.WinForms.dll')
    & $compiler /nologo /target:exe /platform:x64 /main:SessionRecoveryTest /out:SessionRecoveryTest.exe qa\SessionRecoveryTest.cs @sources @refs
    if ($LASTEXITCODE -ne 0) { throw 'Session test compilation failed' }
    & .\SessionRecoveryTest.exe
    if ($LASTEXITCODE -ne 0) { throw 'Session recovery tests failed' }
} finally { Pop-Location }
