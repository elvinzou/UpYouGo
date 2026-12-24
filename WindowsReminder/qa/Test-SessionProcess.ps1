param([Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testRoot = Join-Path $env:TEMP ('UpYouGo-session-process-' + [guid]::NewGuid().ToString('N'))
$data = Join-Path $testRoot 'data\LumbarReminder'
New-Item -ItemType Directory -Path $data -Force | Out-Null
Expand-Archive -LiteralPath $Package -DestinationPath $testRoot
$native = Get-Content -LiteralPath "$source\LumbarReminderNative.cs" -Raw
$native = $native.Replace('Local\LumbarReminder.Native.SingleInstance', ('Local\UpYouGo.SessionQA.' + [guid]::NewGuid().ToString('N')))
$native = $native.Replace('Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)', ('@"' + "$testRoot\data" + '"'))
$native = $native.Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)', ('@"' + "$testRoot\web" + '"'))
[IO.File]::WriteAllText("$testRoot\Native.cs", $native, [Text.UTF8Encoding]::new($true))
@('language=en','autoStartTimer=1','chinaCalendarEnabled=0','lunchEnabled=0','workStartMinutes=0','workEndMinutes=1440','workDayMask=127','companionUserHidden=1') | Set-Content -LiteralPath "$data\settings.ini" -Encoding UTF8
$sources = @('AppRelease.cs','Localization.cs','DesktopUpdates.cs','ReleaseUpdates.cs','ReminderBubble.cs','SessionAvailability.cs','WindowsSessionAvailability.cs','FullscreenQuiet.cs','WindowsFullscreenSource.cs','BehaviorInsights.cs','PixelCatAnimation.cs','PetCharacters.cs','ActivityStatistics.cs','ChinaWorkCalendar.cs','UserDataBackup.cs','SessionPersistence.cs','SessionRecoveryContext.cs','InstallCore.cs','InstallRuntime.cs') | ForEach-Object { Join-Path $source $_ }
$refs = @('/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:System.Windows.Forms.DataVisualization.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',"/reference:$source\Microsoft.Web.WebView2.Core.dll","/reference:$source\Microsoft.Web.WebView2.WinForms.dll")
$probe = "$testRoot\UpYouGo\SessionProcessTest.exe"
& $compiler /nologo /target:exe /platform:x64 /main:SessionProcessTest "/out:$probe" "$testRoot\Native.cs" "$PSScriptRoot\SessionProcessTest.cs" @sources @refs
if ($LASTEXITCODE -ne 0) { throw 'Session process probe compilation failed' }
& $probe --suite
if ($LASTEXITCODE -ne 0) { throw "Session process checks failed; evidence at $testRoot" }
