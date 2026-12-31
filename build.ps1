$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
if ([string]::IsNullOrEmpty($root)) {
    $root = (Get-Location).Path
}
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = Join-Path $root 'bin'
$manifest = Join-Path $root 'app.manifest'

if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    Write-Error ('Required compiler was not found: ' + $csc)
    exit 2
}

if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
    Write-Error ('Manifest was not found: ' + $manifest)
    exit 2
}

New-Item -ItemType Directory -Path $bin -Force | Out-Null

$references = @(
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Management.dll',
    '/reference:System.Web.Extensions.dll'
)

$common = @(
    '/nologo',
    '/platform:x64',
    '/codepage:65001',
    '/langversion:5'
) + $references

$srcFiles = @(
    Get-ChildItem -LiteralPath (Join-Path $root 'src') -Recurse -File -Filter '*.cs' |
        Sort-Object FullName |
        ForEach-Object { $_.FullName }
)

if ($srcFiles.Count -eq 0) {
    Write-Error 'No C# source files were found under src.'
    exit 2
}

$appOutput = Join-Path $bin 'WhaleDiskWatch.exe'
$appArgs = @(
    '/target:winexe',
    ('/out:' + $appOutput),
    ('/win32manifest:' + $manifest)
) + $common + $srcFiles

& $csc @appArgs
$appExitCode = $LASTEXITCODE
if ($appExitCode -ne 0) {
    exit $appExitCode
}

$testFiles = @(
    Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Recurse -File -Filter '*.cs' |
        Sort-Object FullName |
        ForEach-Object { $_.FullName }
)

if ($testFiles.Count -eq 0) {
    Write-Error 'No C# test files were found under tests.'
    exit 2
}

$testOutput = Join-Path $bin 'WhaleDiskWatch.Tests.exe'
$testArgs = @(
    '/target:exe',
    '/main:WhaleDiskWatch.Tests.TestRunner',
    ('/out:' + $testOutput)
) + $common + $srcFiles + $testFiles

& $csc @testArgs
$testExitCode = $LASTEXITCODE
if ($testExitCode -ne 0) {
    exit $testExitCode
}

Write-Output ('Built ' + $appOutput)
Write-Output ('Built ' + $testOutput)
exit 0
