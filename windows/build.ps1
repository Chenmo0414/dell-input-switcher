$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework C# compiler could not be found.'
}
$out = Join-Path $PSScriptRoot 'dist'
New-Item -Path $out -ItemType Directory -Force | Out-Null
$exe = Join-Path $out 'DellInputSwitcher.exe'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$icon = Join-Path $PSScriptRoot 'assets\tray.ico'
$status = Join-Path $PSScriptRoot 'assets\status.ico'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object { $_.FullName })
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /warnaserror+ /codepage:65001 "/out:$exe" "/win32manifest:$manifest" "/win32icon:$icon" "/resource:$icon,DellInputSwitcher.Tray.ico" "/resource:$status,DellInputSwitcher.Status.ico" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.Linq.dll @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Write-Output $exe
