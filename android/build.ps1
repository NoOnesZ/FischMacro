$ErrorActionPreference = 'Stop'

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $ScriptDir
$OutBuildDir = Join-Path $RepoRoot 'build'
$OutApkPath = Join-Path $OutBuildDir 'FischMacro-Android-1.0.0.apk'

function Resolve-ToolPath {
    param([string[]]$Candidates, [string]$EnvVar, [string]$Label)
    if ($EnvVar -and (Test-Path env:$EnvVar)) {
        $val = (Get-Item env:$EnvVar).Value
        if ($val -and (Test-Path $val)) { return $val }
    }
    foreach ($c in $Candidates) {
        if ($c -and (Test-Path $c)) { return $c }
    }
    throw "Unable to locate $Label. Set $EnvVar or install it in a standard location."
}

$JavaHome = Resolve-ToolPath -EnvVar 'JAVA_HOME' -Label 'JDK 17/21' -Candidates @(
    'C:\Program Files\Java\jdk-21.0.12',
    'C:\Program Files\Java\jdk-21',
    'C:\Program Files\Java\jdk-17'
)
$AndroidHome = Resolve-ToolPath -EnvVar 'ANDROID_HOME' -Label 'Android SDK' -Candidates @(
    'C:\Users\ASUS\Documents\Codex\2026-11-22\d-romulti\work\android-toolchain\sdk',
    "$env:LOCALAPPDATA\Android\Sdk"
)
$GradleBat = Resolve-ToolPath -EnvVar 'GRADLE_BAT' -Label 'Gradle 8.11.1' -Candidates @(
    'C:\Users\ASUS\Documents\Codex\2026-11-22\d-romulti\work\android-toolchain\gradle-8.11.1\bin\gradle.bat'
)

$env:JAVA_HOME = $JavaHome
$env:ANDROID_HOME = $AndroidHome
$env:ANDROID_SDK_ROOT = $AndroidHome
$env:PATH = "$JavaHome\bin;$env:PATH"

Write-Host "=== 1/3 Running JVM Mobile Core Regression Suite (FischMobileChecks) ===" -ForegroundColor Cyan
Push-Location $ScriptDir
try {
    $checksDir = Join-Path $ScriptDir 'build\checks-classes'
    if (Test-Path $checksDir) { Remove-Item -Recurse -Force $checksDir }
    New-Item -ItemType Directory -Force -Path $checksDir | Out-Null

    $javac = Join-Path $JavaHome 'bin\javac.exe'
    $java = Join-Path $JavaHome 'bin\java.exe'
    $coreFiles = @(Get-ChildItem 'app\src\main\java\id\romulti\fisch\core\*.java' | ForEach-Object { $_.FullName })
    $allFiles = $coreFiles + @((Resolve-Path 'checks\FischMobileChecks.java').Path)

    & $javac --release 17 -Xlint:all -d $checksDir $allFiles
    if ($LASTEXITCODE -ne 0) { throw "javac failed with exit code $LASTEXITCODE" }

    & $java -cp $checksDir FischMobileChecks
    if ($LASTEXITCODE -ne 0) { throw "FischMobileChecks failed with exit code $LASTEXITCODE" }

    Write-Host ""
    Write-Host "=== 2/3 Building & Linting Android APK (Gradle :app:assembleDebug :app:lintDebug) ===" -ForegroundColor Cyan
    & $GradleBat --no-daemon ':app:assembleDebug' ':app:lintDebug'
    if ($LASTEXITCODE -ne 0) { throw "Gradle build/lint failed with exit code $LASTEXITCODE" }

    Write-Host ""
    Write-Host "=== 3/3 Exporting APK to build\FischMacro-Android-1.0.0.apk ===" -ForegroundColor Cyan
    $builtApk = Join-Path $ScriptDir 'app\build\outputs\apk\debug\app-debug.apk'
    if (-not (Test-Path $builtApk)) { throw "Expected APK not found at $builtApk" }
    New-Item -ItemType Directory -Force -Path $OutBuildDir | Out-Null
    Copy-Item -Force $builtApk $OutApkPath

    $sizeKb = [Math]::Round((Get-Item $OutApkPath).Length / 1KB, 1)
    Write-Host "SUCCESS: $OutApkPath ($sizeKb KB)" -ForegroundColor Green
} finally {
    Pop-Location
}
