param(
    [Parameter(Mandatory)][string]$Baseline,
    [string]$Candidate = "$PSScriptRoot\..\build\FischMacro.exe",
    [string]$Config = "$PSScriptRoot\..\build\fischmacro-config.json",
    [int[]]$Seeds = @(101, 4321, 2718, 39117, 777),
    [int[]]$RenderHz = @(30, 60, 90),
    [switch]$VariableDelay,
    [switch]$RodSweep
)

# Pipe to Export-Csv to keep the full results. Both versions run the same simulation.
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$run = Join-Path ([IO.Path]::GetTempPath()) ("FischStress-" + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($run) | Out-Null
try {
    $probe = Join-Path $run 'TrackingStress.exe'
    $app = Join-Path $run 'FischMacro.exe'
    $settings = Join-Path $run 'settings.json'
    Copy-Item -LiteralPath $Config -Destination $settings
    Copy-Item -LiteralPath $Candidate -Destination $app
    $refs = @("/r:$app", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\PresentationCore.dll",
        "/r:$wpf\WindowsBase.dll", '/r:System.Drawing.dll', '/r:System.Xaml.dll', '/r:System.Web.Extensions.dll')
    & "$framework\csc.exe" /nologo /optimize+ /platform:x64 /main:TrackingStress "/out:$probe" @refs "$PSScriptRoot\FischMacroTests.cs" "$PSScriptRoot\TrackingStress.cs" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Stress probe compilation failed' }
    if ($VariableDelay -and $RodSweep) { throw 'Choose either -VariableDelay or -RodSweep' }
    $mode = if ($RodSweep) { 'rods' } elseif ($VariableDelay) { 'variable' } else { 'fixed' }
    $expectedLines = if ($VariableDelay) { 5 } else { 21 }
    foreach ($version in 'Baseline', 'Candidate') {
        $source = if ($version -eq 'Baseline') { $Baseline } else { $Candidate }
        Copy-Item -LiteralPath $source -Destination $app -Force
        foreach ($seed in $Seeds) {
            foreach ($hz in $RenderHz) {
                $lines = & $probe $settings $seed $hz $mode
                if ($LASTEXITCODE -ne 0 -or $lines.Count -ne $expectedLines) { throw "Incomplete run for $version, seed $seed, $hz Hz" }
                $lines | ConvertFrom-Csv | Select-Object @{Name='Version';Expression={$version}}, @{Name='Seed';Expression={$seed}}, *
            }
        }
    }
}
finally {
    foreach ($file in $probe, $app, $settings) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($run)
}
