param([Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$testRoot = Join-Path $env:TEMP ('UpYouGo-test-bin-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
Push-Location $root
try {
    & $compiler /nologo /target:exe /platform:x64 "/out:$testRoot\UpdateChild.exe" qa\UpdateChild.cs
    if ($LASTEXITCODE -ne 0) { throw 'Child build failed' }
    & $compiler /nologo /target:exe /platform:x64 /main:InstallerTest "/out:$testRoot\InstallerTest.exe" qa\InstallerTest.cs InstallCore.cs InstallRuntime.cs /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll
    if ($LASTEXITCODE -ne 0) { throw 'Installer test build failed' }
    & "$testRoot\InstallerTest.exe" $Package "$testRoot\UpdateChild.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Installer tests failed' }
    $launcher = Join-Path (Split-Path $Package -Parent) 'Launcher.exe'
    & $compiler /nologo /target:exe /platform:x64 "/out:$testRoot\LauncherProbe.exe" qa\LauncherProbe.cs /reference:System.Web.Extensions.dll
    if ($LASTEXITCODE -ne 0) { throw 'Launcher probe build failed' }
    & $compiler /nologo /target:exe /platform:x64 "/out:$testRoot\LauncherTest.exe" qa\LauncherTest.cs InstallCore.cs /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
    if ($LASTEXITCODE -ne 0) { throw 'Launcher test build failed' }
    & "$testRoot\LauncherTest.exe" $launcher "$testRoot\LauncherProbe.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Launcher tests failed' }

} finally { Pop-Location }
