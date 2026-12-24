$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $env:TEMP ('UpYouGo-backup-test-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
    & $compiler /nologo /target:exe "/out:$output" (Join-Path $PSScriptRoot 'UserDataBackupTest.cs') (Join-Path $root 'UserDataBackup.cs') /reference:System.IO.Compression.dll
    if ($LASTEXITCODE -ne 0) { throw 'Backup test compilation failed' }
    & $output
    if ($LASTEXITCODE -ne 0) { throw 'Backup test failed' }
} finally {
    Remove-Item -LiteralPath $output -Force -ErrorAction SilentlyContinue
}
