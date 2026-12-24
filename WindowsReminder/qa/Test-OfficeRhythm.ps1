$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $root
try {
    $sources = @('LumbarReminderNative.cs', 'AppRelease.cs', 'Localization.cs', 'DesktopUpdates.cs', 'ReleaseUpdates.cs', 'ReminderBubble.cs', 'SessionAvailability.cs', 'FullscreenQuiet.cs', 'BehaviorInsights.cs', 'WindowsSessionAvailability.cs', 'WindowsFullscreenSource.cs', 'PixelCatAnimation.cs', 'PetCharacters.cs', 'ActivityStatistics.cs', 'ChinaWorkCalendar.cs', 'UserDataBackup.cs', 'SessionPersistence.cs', 'SessionRecoveryContext.cs')
    $refs = @('/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll', '/reference:System.Windows.Forms.DataVisualization.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:Microsoft.Web.WebView2.Core.dll', '/reference:Microsoft.Web.WebView2.WinForms.dll')
    foreach ($name in @('RemainingFeaturesTest', 'BehaviorInsightsTest', 'FullscreenQuietTest', 'OfficeRhythmTest', 'ProductivityTest', 'ActivityStatisticsTest', 'CalendarRegressionTest', 'CalendarUiTest', 'OfficeRhythmUiTest', 'InteractionUiTest')) {
        & $compiler /nologo /target:exe /platform:x64 "/main:$name" "/out:$name.exe" "qa\$name.cs" @sources @refs
        if ($LASTEXITCODE -ne 0) { throw "$name compile failed" }
        & ".\$name.exe"
        if ($LASTEXITCODE -ne 0) { throw "$name failed" }
    }
    & $compiler /nologo /target:winexe /platform:x64 /win32icon:Assets\app.ico /out:UpYouGo-rhythm-next.exe @sources @refs
    if ($LASTEXITCODE -ne 0) { throw 'Candidate build failed' }
} finally { Pop-Location }
