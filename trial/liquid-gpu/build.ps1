# LiquidTrial build: in-box C# 5 compiler (.NET Framework 4.8), no NuGet, no downloads.
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $root 'LiquidTrial.exe'

# Inter (same files Octo ships) next to the exe
$fonts = Join-Path $root 'fonts'
if (-not (Test-Path $fonts)) { New-Item -ItemType Directory $fonts | Out-Null }
foreach ($f in 'Inter-Medium.ttf', 'Inter-SemiBold.ttf', 'Inter-Regular.ttf', 'InterDisplay-Medium.ttf', 'InterDisplay-Regular.ttf', 'InterDisplay-SemiBold.ttf', 'Inter-LICENSE.txt') {
    $from = Join-Path (Join-Path (Split-Path (Split-Path $root)) 'fonts') $f
    $to = Join-Path $fonts $f
    if ((Test-Path $from) -and -not (Test-Path $to)) { Copy-Item $from $to }
}

$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }
$hlsl = Join-Path $src 'glass.hlsl'
& $csc /nologo /target:winexe /platform:x64 /unsafe /optimize+ /langversion:5 `
    /r:System.Drawing.dll "/resource:$hlsl,glass.hlsl" "/out:$out" $files
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
Write-Host "built $out"
