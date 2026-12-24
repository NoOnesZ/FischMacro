param(
    [string]$RoMultiExe,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$outDir = Join-Path $root "build"
[IO.Directory]::CreateDirectory($outDir) | Out-Null

if (-not $RoMultiExe) {
    $RoMultiExe = Join-Path (Split-Path -Parent $root) "Romulti\RoMulti\build\RoMulti.exe"
}

$framework = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $framework "csc.exe"
$wpf = Join-Path $framework "WPF"
$winMd = Join-Path $env:WINDIR "System32\WinMetadata"

$commonRefs = @(
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$framework\System.Xaml.dll",
    "/r:$framework\System.Drawing.dll",
    "/r:$framework\System.Core.dll",
    "/r:$framework\System.Web.Extensions.dll",
    "/r:$framework\System.Runtime.dll",
    "/r:$framework\System.Runtime.WindowsRuntime.dll",
    "/r:$framework\System.Threading.Tasks.dll",
    "/r:$winMd\Windows.Foundation.winmd",
    "/r:$winMd\Windows.Globalization.winmd",
    "/r:$winMd\Windows.Graphics.winmd",
    "/r:$winMd\Windows.Media.winmd",
    "/r:$winMd\Windows.Storage.winmd"
)

$coreSources = @(
    "NativeMethods",
    "GameIo",
    "RodCatalog",
    "RodCatalogData",
    "MacroConfig",
    "BarLocator",
    "CustomBarCheck",
    "FishingTracker",
    "RodGimmicks",
    "BoxAutoFinder",
    "BarImageAnalyzer",
    "RodOcrDetector",
    "MacroEngine",
    "MacroRun",
    "CastMeter",
    "HotbarWatch",
    "AreaOverlayWindow",
    "UiTheme",
    "FischMacroView"
) | ForEach-Object { Join-Path $root "src\$_.cs" }

# 1. Build Standalone FischMacro.exe
# Everything is made in a work folder first. The files in build\ are only replaced after the tests pass.
$workDir = Join-Path $outDir "_work"
if (Test-Path -LiteralPath $workDir) { Remove-Item -LiteralPath $workDir -Recurse -Force }
[IO.Directory]::CreateDirectory($workDir) | Out-Null
$standaloneExe = Join-Path $workDir "FischMacro.exe"
$standaloneSources = $coreSources + (Join-Path $root "src\Program.cs")
Write-Host "Building standalone $standaloneExe ..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ /debug- /warn:4 /warnaserror "/out:$standaloneExe" @commonRefs @standaloneSources
if ($LASTEXITCODE -ne 0) { throw "Standalone FischMacro.exe build failed." }
$exeInfo = Get-Item -LiteralPath $standaloneExe
Write-Host "  OK: $($exeInfo.FullName) ($([Math]::Round($exeInfo.Length / 1KB, 1)) KB)"

# 2. Run Unit Tests
if ($SkipTests) {
    Write-Warning "Tests skipped: this build is not checked."
}
else {
    $testExe = Join-Path $workDir "FischMacroTests.exe"
    $testSources = @("FischMacroTests", "PretendGame") | ForEach-Object { Join-Path $root "tests\$_.cs" }
    Write-Host "Compiling & running unit tests ..."
    & $csc /nologo /target:exe /platform:x64 /warn:4 /warnaserror "/out:$testExe" "/r:$standaloneExe" @commonRefs @testSources
    if ($LASTEXITCODE -ne 0) { throw "Unit test compile failed. Nothing in build\ was changed." }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed. Nothing in build\ was changed." }
}

# 3. Export shared rod catalog JSON (data\rod_catalog.json) for cross-platform / mobile builds
$catalogJsonPath = Join-Path $root "data\rod_catalog.json"
$exportCmd = "[void][Reflection.Assembly]::LoadFrom('$standaloneExe'); [void][FischMacro.RodCatalog]::ExportCatalogJson('$catalogJsonPath')"
& powershell -NoProfile -ExecutionPolicy Bypass -Command $exportCmd
if ($LASTEXITCODE -ne 0) { throw "Shared rod catalog JSON export failed." }
$catInfo = Get-Item -LiteralPath $catalogJsonPath
Write-Host "  OK: $($catInfo.FullName) ($([Math]::Round($catInfo.Length / 1KB, 1)) KB)"

# 4. Build RoMulti Extension FischMacro.dll + Zip package
if (Test-Path -LiteralPath $RoMultiExe -PathType Leaf) {
    $extDll = Join-Path $workDir "FischMacro.dll"
    $extSources = $coreSources + (Join-Path $root "src\FischExtension.cs")
    $extRefs = @("/r:$RoMultiExe") + $commonRefs
    Write-Host "Building RoMulti Extension $extDll ..."
    & $csc /nologo /target:library /platform:x64 /optimize+ /debug- /warn:4 /warnaserror /define:ROMULTI_EXTENSION "/out:$extDll" @extRefs @extSources
    if ($LASTEXITCODE -ne 0) { throw "RoMulti Extension FischMacro.dll build failed." }
    $dllInfo = Get-Item -LiteralPath $extDll
    Write-Host "  OK: $($dllInfo.FullName) ($([Math]::Round($dllInfo.Length / 1KB, 1)) KB)"

    # Package manual-install zip (manifest.json + FischMacro.dll)
    $version = (Get-Content -LiteralPath (Join-Path $root "manifest.json") -Raw | ConvertFrom-Json).version
    $zipPath = Join-Path $workDir "FischMacro-Extension-$version.zip"
    $stageDir = Join-Path $workDir "_pkg_stage"
    [IO.Directory]::CreateDirectory($stageDir) | Out-Null
    Copy-Item -LiteralPath (Join-Path $root "manifest.json") -Destination (Join-Path $stageDir "manifest.json")
    Copy-Item -LiteralPath $extDll -Destination (Join-Path $stageDir "FischMacro.dll")
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath)
    Remove-Item -LiteralPath $stageDir -Recurse -Force
    $zipInfo = Get-Item -LiteralPath $zipPath
    Write-Host "  OK: $($zipInfo.FullName) ($([Math]::Round($zipInfo.Length / 1KB, 1)) KB)"
}
else {
    Write-Warning "RoMulti.exe not found at $RoMultiExe — skipped RoMulti Extension DLL build."
}

# 5. Put the finished files in build\
Get-ChildItem -LiteralPath $workDir -File | Where-Object { $_.Name -ne "FischMacroTests.exe" } | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $outDir $_.Name) -Force
    Write-Host "Done: $(Join-Path $outDir $_.Name)"
}
Remove-Item -LiteralPath $workDir -Recurse -Force
