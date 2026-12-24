param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $env:TEMP ('UpYouGo-release-tests-' + [guid]::NewGuid().ToString('N') + '.exe')
& $compiler /nologo /target:exe /platform:x64 "/out:$output" "$PSScriptRoot\ReleaseUpdatesTest.cs" "$root\ReleaseUpdates.cs" /reference:System.Web.Extensions.dll
if ($LASTEXITCODE -ne 0) { throw 'Release update test compilation failed' }
& $output
if ($LASTEXITCODE -ne 0) { throw 'Release update tests failed' }
