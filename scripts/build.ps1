param(
  [switch]$SkipTests,
  [switch]$SkipTauri,
  [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$hostProject = Join-Path $root "src/Dmm.Host/Dmm.Host.csproj"
$testsProject = Join-Path $root "tests/Dmm.Core.Tests/Dmm.Core.Tests.csproj"

dotnet --info | Select-Object -First 6
dotnet restore (Join-Path $root "src/Dmm.Core/Dmm.Core.csproj")
if (-not $SkipTests) {
  dotnet test $testsProject -c $Configuration --nologo
  if ($LASTEXITCODE -ne 0) { throw "dotnet test failed" }
}

$publishDir = Join-Path $root "build/host"
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
dotnet publish $hostProject -c $Configuration -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$triple = "x86_64-pc-windows-msvc"
try {
  $rustc = Get-Command rustc -ErrorAction Stop
  $line = (& $rustc.Source -vV | Select-String '^host: ').Line
  if ($line) { $triple = $line.Split(' ', 2)[1].Trim() }
} catch { }
$binDir = Join-Path $root "src-tauri/binaries"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null
$hostExe = Join-Path $publishDir "mourningstar-host.exe"
if (-not (Test-Path $hostExe)) { throw "mourningstar-host.exe was not produced at $hostExe" }
Copy-Item $hostExe (Join-Path $binDir "mourningstar-host-$triple.exe") -Force
$hostSizeMb = [math]::Round((Get-Item $hostExe).Length / 1MB, 2)
Write-Host "C# host ready: $(Join-Path $binDir "mourningstar-host-$triple.exe") ($hostSizeMb MB)"

if (-not $SkipTauri) {
  Push-Location $root
  try {
    npx --yes "@tauri-apps/cli@^2" build
    if ($LASTEXITCODE -ne 0) { throw "tauri build failed" }
  } finally { Pop-Location }
}
