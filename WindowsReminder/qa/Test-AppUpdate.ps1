param([Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testRoot = Join-Path $env:TEMP ('UpYouGo-app-update-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$testRoot\data\LumbarReminder" -Force | Out-Null
Expand-Archive -LiteralPath $Package -DestinationPath $testRoot
# Compile a disposable source copy: isolate the singleton, data and WebView profile only.
$native = Get-Content -LiteralPath "$root\LumbarReminderNative.cs" -Raw
$native = $native.Replace('Local\LumbarReminder.Native.SingleInstance', ('Local\UpYouGo.QA.' + [guid]::NewGuid().ToString('N')))
$native = $native.Replace('Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)', ('@"' + "$testRoot\data" + '"'))
$native = $native.Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)', ('@"' + "$testRoot\web" + '"'))
$native | Set-Content -LiteralPath "$testRoot\Native.cs" -Encoding UTF8
@('autoStartTimer=1','chinaCalendarEnabled=0','lunchEnabled=0','workStartMinutes=0','workEndMinutes=1439','workDayMask=127') | Set-Content -LiteralPath "$testRoot\data\LumbarReminder\settings.ini" -Encoding UTF8
$sources = @('AppRelease.cs','Localization.cs','DesktopUpdates.cs', 'ReleaseUpdates.cs','ReminderBubble.cs','SessionAvailability.cs','FullscreenQuiet.cs','BehaviorInsights.cs','WindowsSessionAvailability.cs','WindowsFullscreenSource.cs','PixelCatAnimation.cs', 'PetCharacters.cs','ActivityStatistics.cs','ChinaWorkCalendar.cs', 'UserDataBackup.cs', 'SessionPersistence.cs', 'SessionRecoveryContext.cs') | ForEach-Object { Join-Path $root $_ }
& $compiler /nologo /target:winexe /platform:x64 "/out:$testRoot\UpYouGo\UpYouGo.exe" "$testRoot\Native.cs" @sources /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.DataVisualization.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/reference:$root\Microsoft.Web.WebView2.Core.dll" "/reference:$root\Microsoft.Web.WebView2.WinForms.dll"
if ($LASTEXITCODE -ne 0) { throw 'Isolated app build failed' }
& $compiler /nologo /target:exe /platform:x64 "/out:$testRoot\AppUpdateSmoke.exe" "$PSScriptRoot\AppUpdateSmoke.cs"
if ($LASTEXITCODE -ne 0) { throw 'Smoke runner build failed' }
& "$testRoot\AppUpdateSmoke.exe" "$testRoot\UpYouGo\UpYouGo.exe" "$testRoot\data"
if ($LASTEXITCODE -ne 0) { throw 'App update smoke failed' }
