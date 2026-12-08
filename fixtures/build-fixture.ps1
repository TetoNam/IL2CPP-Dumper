# Builds the Unity IL2CPP fixture (Windows x64) into <repo>/samples/fixture-v108 and writes sample.json.
param(
    [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe"
)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot "UnityTestProject"
$sampleDir = Join-Path $repo "samples\fixture-v108"
$buildDir = Join-Path $sampleDir "build"
$log = Join-Path $sampleDir "unity.log"

New-Item -ItemType Directory -Force $sampleDir | Out-Null
# Build into a fresh folder and replace the old build only on success, so a failed build (for example no Unity license)
# leaves the previous fixture usable.
$newDir = Join-Path $sampleDir "build.new"
if (Test-Path $newDir) { Remove-Item -Recurse -Force $newDir }

$p = Start-Process -FilePath $UnityExe -Wait -PassThru -NoNewWindow -ArgumentList @(
    "-batchmode", "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "FixtureBuilder.Build",
    "-fixtureOut", "`"$newDir`"",
    "-logFile", "`"$log`""
)
if ($p.ExitCode -ne 0 -or -not (Test-Path (Join-Path $newDir "GameAssembly.dll"))) {
    Write-Host "Unity build failed (exit $($p.ExitCode)). The previous build was kept. Last log lines:"
    if (Test-Path $log) { Get-Content $log -Tail 40 }
    if (Test-Path $newDir) { Remove-Item -Recurse -Force $newDir }
    exit 1
}
if (Test-Path $buildDir) { Remove-Item -Recurse -Force $buildDir }
Move-Item $newDir $buildDir

$binary = Join-Path $buildDir "GameAssembly.dll"
$metadata = Join-Path $buildDir "Fixture_Data\il2cpp_data\Metadata\global-metadata.dat"
$pdb = Get-ChildItem -Path $buildDir -Recurse -Filter "GameAssembly.pdb" | Select-Object -First 1
foreach ($f in @($binary, $metadata)) { if (-not (Test-Path $f)) { Write-Host "Missing: $f"; exit 1 } }
if (-not $pdb) { Write-Host "Missing: GameAssembly.pdb"; exit 1 }

$json = [ordered]@{ binary = $binary; metadata = $metadata; pdb = $pdb.FullName; expect = "ok" } | ConvertTo-Json
[System.IO.File]::WriteAllText((Join-Path $sampleDir "sample.json"), $json, (New-Object System.Text.UTF8Encoding $false))
$bytes = [System.IO.File]::ReadAllBytes($metadata)
Write-Host ("Fixture built. metadata version: {0}" -f [BitConverter]::ToInt32($bytes, 4))
