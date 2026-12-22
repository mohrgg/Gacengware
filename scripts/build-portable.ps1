param(
    [ValidateSet("Lightweight", "Standalone")]
    [string]$Mode = "Lightweight"
)

$ErrorActionPreference = "Stop"
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } else { "$env:ProgramFiles\dotnet\dotnet.exe" }
$repoRoot = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $repoRoot "src\Gacengware\Gacengware.csproj"

if ($Mode -eq "Lightweight") {
    $outDir = Join-Path $repoRoot "publish"
    Write-Host "Publishing Lightweight (requires .NET 10 Desktop Runtime) -> $outDir" -ForegroundColor Cyan
    & $dotnet publish $proj -c Release -r win-x64 --self-contained false -o $outDir
}
else {
    $outDir = Join-Path $repoRoot "publish-standalone"
    Write-Host "Publishing Standalone Single-File (zero dependencies, Win10/Win11) -> $outDir" -ForegroundColor Cyan
    & $dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $outDir
}

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = Get-Item "$outDir\Gacengware.exe"
Write-Host ("Done: {0} ({1:N2} MB)" -f $exe.FullName, ($exe.Length / 1MB)) -ForegroundColor Green
