param()
$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$releaseRoot = Join-Path $source ('dist\UpYouGo-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$package = Join-Path $releaseRoot 'UpYouGo'
New-Item -ItemType Directory -Path (Join-Path $package 'Assets\cat_pet') -Force | Out-Null
$compilerArgs = @('/nologo', '/target:winexe', '/platform:x64', ('/win32icon:' + (Join-Path $source 'Assets\app.ico')), ('/out:' + (Join-Path $package 'UpYouGo.exe')))
$compilerArgs += @('LumbarReminderNative.cs', 'AppRelease.cs', 'Localization.cs', 'DesktopUpdates.cs', 'ReleaseUpdates.cs', 'ReminderBubble.cs', 'SessionAvailability.cs', 'FullscreenQuiet.cs', 'BehaviorInsights.cs', 'WindowsSessionAvailability.cs', 'WindowsFullscreenSource.cs', 'PixelCatAnimation.cs', 'PetCharacters.cs', 'ActivityStatistics.cs', 'ChinaWorkCalendar.cs', 'UserDataBackup.cs', 'SessionPersistence.cs', 'SessionRecoveryContext.cs') | ForEach-Object { Join-Path $source $_ }
$compilerArgs += @('/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll', '/reference:System.Windows.Forms.DataVisualization.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll')
$compilerArgs += @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll') | ForEach-Object { '/reference:' + (Join-Path $source $_) }
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'UpYouGo build failed; package was not created.' }
foreach ($name in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll', 'Start-UpYouGo.bat')) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination $package
}
Copy-Item -LiteralPath (Join-Path $source 'Assets\app.ico') -Destination (Join-Path $package 'Assets')
foreach ($name in @('cat_rest.png','cat_blink.png','cat_ear.png','cat_tail.png','cat_paw.png','cat_touch.png','cat_stand_reminder.png','cat_sit_reminder.png')) {
    Copy-Item -LiteralPath (Join-Path $source ('Assets\cat_pet\' + $name)) -Destination (Join-Path $package 'Assets\cat_pet')
}
New-Item -ItemType Directory -Path (Join-Path $package 'Assets\cat_pixel') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'Assets\cat_pixel\cat-atlas.png') -Destination (Join-Path $package 'Assets\cat_pixel')
Copy-Item -LiteralPath (Join-Path $source 'Assets\cat_pixel\cat-expressions.png') -Destination (Join-Path $package 'Assets\cat_pixel')
New-Item -ItemType Directory -Path (Join-Path $package 'Assets\dog_reference') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'Assets\dog_reference\dog-atlas.png') -Destination (Join-Path $package 'Assets\dog_reference')
Copy-Item -LiteralPath (Join-Path $source 'Assets\characters') -Destination (Join-Path $package 'Assets\characters') -Recurse
Copy-Item -LiteralPath (Join-Path $source 'PORTABLE-README.txt') -Destination (Join-Path $package 'README.txt')
$versionSource = Get-Content -LiteralPath (Join-Path $source 'AppRelease.cs') -Raw
$version = [regex]::Match($versionSource, 'Version = "([0-9.]+)"').Groups[1].Value
$hashes = [ordered]@{}
Get-ChildItem -LiteralPath $package -File -Recurse | ForEach-Object {
    $relative = $_.FullName.Substring($package.Length + 1).Replace('\', '/')
    $hashes[$relative] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
@{ Product = 'UpYouGo'; Version = $version; Files = $hashes } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $package 'update-manifest.json') -Encoding UTF8
$zip = Join-Path $releaseRoot 'UpYouGo-Windows-x64.zip'
Compress-Archive -LiteralPath $package -DestinationPath $zip
Write-Output ('Package: ' + $zip)
Write-Output ('SHA256: ' + (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)

$shared = @((Join-Path $source 'InstallCore.cs'), (Join-Path $source 'InstallRuntime.cs'), '/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll', '/reference:System.Windows.Forms.dll')
$launcher = Join-Path $releaseRoot 'Launcher.exe'
& $compiler /nologo /target:winexe /platform:x64 /main:Launcher "/out:$launcher" "/win32icon:$source\Assets\app.ico" (Join-Path $source 'AppRelease.cs') @shared
if ($LASTEXITCODE -ne 0) { throw 'Launcher build failed.' }
$setup = Join-Path $releaseRoot 'UpYouGo-Setup.exe'
& $compiler /nologo /target:winexe /platform:x64 /main:SetupProgram "/out:$setup" "/win32icon:$source\Assets\app.ico" (Join-Path $source 'Setup.cs') (Join-Path $source 'ReleaseUpdates.cs') (Join-Path $source 'AppRelease.cs') @shared /reference:System.Drawing.dll "/resource:$zip,payload.zip" "/resource:$launcher,launcher.exe"
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
Write-Output ('Installer: ' + $setup)
Write-Output ('Installer SHA256: ' + (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash)

(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant() | Set-Content -LiteralPath ($zip + '.sha256') -Encoding ASCII
