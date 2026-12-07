# Build Octo.exe with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 [-Out H9Control.new.exe] [-Badge [-Report <selftest.txt>]]
#   -Badge: after building, run "<Out> --selftest" and write its pass count into README.md's self-test
#           badge (only when 0 failed), so the number is never a hand edit. -Report takes the count from
#           an existing selftest.txt instead (e.g. the one port\settings-offline-tests.ps1 wrote).
param([string]$Out = 'Octo.exe', [switch]$Badge, [string]$Report = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Get-ChildItem (Join-Path $root 'src') -Recurse -Filter *.cs | ForEach-Object { $_.FullName }
# the GPU glass shaders travel inside the exe (compiled at run time, see src\Gpu\GpuDevice.cs)
$res = @(Get-ChildItem (Join-Path $root 'src\Gpu') -Filter *.hlsl | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" })
# the Grip logo at every icon size (rendered from brand\grip-logo-source.html, see src\Core\GripLogo.cs)
$res += Get-ChildItem (Join-Path $root 'brand') -Filter 'grip-*.png' | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
& $csc /nologo /langversion:5 /target:winexe /platform:x64 /optimize+ /warn:4 /unsafe @res `
    "/out:$(Join-Path $root $Out)" "/win32manifest:$(Join-Path $root 'app.manifest')" `
    "/win32icon:$(Join-Path $root 'brand\grip.ico')" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll @src
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
Copy-Item (Join-Path $root 'app.config') (Join-Path $root ($Out + '.config')) -Force
"built $Out"

if ($Badge) {
    if ($Report -eq '') {
        $p = Start-Process -FilePath (Join-Path $root $Out) -ArgumentList '--selftest' -WorkingDirectory $root -Wait -PassThru
        $Report = Join-Path $root 'selftest.txt'
    }
    $last = Get-Content $Report | Where-Object { $_ -match '^\d+ passed, \d+ failed$' } | Select-Object -Last 1
    if ($last -notmatch '^(\d+) passed, (\d+) failed$') { throw "no 'N passed, M failed' line in $Report" }
    $passed = [int]$Matches[1]; $failed = [int]$Matches[2]
    if ($failed -ne 0) { Write-Warning "self-test: $failed failed; badge left as it is"; exit 1 }
    $readme = Join-Path $root 'README.md'
    $text = [IO.File]::ReadAllText($readme)
    $new = [regex]::Replace($text, 'self--test-\d+%20passing', "self--test-$passed%20passing")
    if ($new -eq $text -and $text -notmatch "self--test-$passed%20passing") { throw 'README.md has no self-test badge to update' }
    if ($new -ne $text) { [IO.File]::WriteAllText($readme, $new, (New-Object System.Text.UTF8Encoding $false)) }
    "badge: self-test $passed passing"
}
