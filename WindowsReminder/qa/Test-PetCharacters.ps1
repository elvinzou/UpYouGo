param([switch]$UnfixedRender)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources = @('AppRelease.cs', 'Localization.cs', 'DesktopUpdates.cs', 'ReleaseUpdates.cs', 'ReminderBubble.cs', 'SessionAvailability.cs', 'WindowsSessionAvailability.cs', 'FullscreenQuiet.cs', 'WindowsFullscreenSource.cs', 'BehaviorInsights.cs', 'PixelCatAnimation.cs', 'ActivityStatistics.cs', 'ChinaWorkCalendar.cs', 'UserDataBackup.cs', 'SessionPersistence.cs', 'SessionRecoveryContext.cs')
    $probeRoot = Join-Path $env:TEMP ('UpYouGo-render-QA-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path (Join-Path $probeRoot 'LumbarReminder') -Force | Out-Null
    $native = Get-Content LumbarReminderNative.cs -Raw
    if ($UnfixedRender) {
        $oldNative = (git show v1.4.0:WindowsReminder/LumbarReminderNative.cs) -join "`n"
        $pattern = '(?s)    private void RenderLayeredWindow\(\).*?(?=    private void UpdateLayeredBitmap\()'
        $oldRender = [regex]::Match($oldNative, $pattern).Value
        if (!$oldRender) { throw 'Cannot locate baseline renderer' }
        $native = [regex]::Replace($native, $pattern, [System.Text.RegularExpressions.MatchEvaluator]{ param($m) $oldRender })
    }
    $native = $native.Replace('Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)', ('@"' + $probeRoot + '"'))
    [IO.File]::WriteAllText((Join-Path $probeRoot 'Native.cs'), $native, [Text.UTF8Encoding]::new($true))
    $pets = Get-Content PetCharacters.cs -Raw
    $marker = 'private void DrawFrame(Graphics g, Rectangle bounds, PetFrame frame, float opacity)'
    $pattern = [regex]::Escape($marker) + '\s*\{'
    if ([regex]::Matches($pets, $pattern).Count -ne 1) { throw 'Cannot locate DrawFrame fault injection boundary' }
    $pets = [regex]::Replace($pets, $pattern, ($marker + "`n    {`n        PetCharactersTest.RenderAttempts++; if (PetCharactersTest.RenderFailure != null) throw PetCharactersTest.RenderFailure;"))
    [IO.File]::WriteAllText((Join-Path $probeRoot 'Pets.cs'), $pets, [Text.UTF8Encoding]::new($true))
    $sources += (Join-Path $probeRoot 'Native.cs'), (Join-Path $probeRoot 'Pets.cs')
    $refs = @('/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll', '/reference:System.Windows.Forms.DataVisualization.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:Microsoft.Web.WebView2.Core.dll', '/reference:Microsoft.Web.WebView2.WinForms.dll')
    & $compiler /nologo /target:exe /platform:x64 /main:PetCharactersTest /out:PetCharactersTest.exe qa\PetCharactersTest.cs @sources @refs
    if ($LASTEXITCODE -ne 0) { throw 'Pet character test compilation failed' }
    & .\PetCharactersTest.exe
    if ($LASTEXITCODE -ne 0) { throw 'Pet character tests failed' }
} finally { Pop-Location }
