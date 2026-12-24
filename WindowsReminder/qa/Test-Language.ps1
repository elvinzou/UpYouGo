$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testName = 'UpYouGoLanguageTest-' + [guid]::NewGuid().ToString('N')
$temp = Join-Path $env:TEMP $testName
New-Item -ItemType Directory -Path $temp | Out-Null
$native = Get-Content -LiteralPath "$root\LumbarReminderNative.cs" -Raw
$native = $native.Replace('"LumbarReminder"', ('"' + $testName + '"')).Replace('"WebView2Data"', ('"' + $testName + '"'))
$nativePath = Join-Path $temp 'Native.cs'
Set-Content -LiteralPath $nativePath -Value $native -Encoding UTF8
$settings = Join-Path $env:APPDATA $testName
New-Item -ItemType Directory -Path $settings | Out-Null
Set-Content -LiteralPath (Join-Path $settings 'settings.ini') -Value "chinaCalendarEnabled=0`nsittingSeconds=120`nstandingSeconds=120" -Encoding UTF8
Push-Location $root
try {
    $sources = @('Localization.cs', 'AppRelease.cs', 'DesktopUpdates.cs', 'ReleaseUpdates.cs', 'ReminderBubble.cs', 'SessionAvailability.cs', 'FullscreenQuiet.cs', 'BehaviorInsights.cs', 'WindowsSessionAvailability.cs', 'WindowsFullscreenSource.cs', 'PixelCatAnimation.cs', 'PetCharacters.cs', 'ActivityStatistics.cs', 'ChinaWorkCalendar.cs', 'UserDataBackup.cs', 'SessionPersistence.cs', 'SessionRecoveryContext.cs')
    $refs = @('/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll', '/reference:System.Windows.Forms.DataVisualization.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:Microsoft.Web.WebView2.Core.dll', '/reference:Microsoft.Web.WebView2.WinForms.dll')
    & $compiler /nologo /target:exe /platform:x64 /main:LanguageTest /out:LanguageTest.exe qa\LanguageTest.cs $nativePath @sources @refs
    if ($LASTEXITCODE -ne 0) { throw 'Language test compile failed' }
    & .\LanguageTest.exe
    if ($LASTEXITCODE -ne 0) { throw 'Language test failed' }
} finally { Pop-Location }
