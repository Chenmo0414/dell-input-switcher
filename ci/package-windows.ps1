$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$out = Join-Path $PWD 'windows/dist'
$stage = Join-Path $out 'Input-Tandem'
New-Item -Type Directory -Path $stage -Force | Out-Null
Copy-Item "$out/DellInputSwitcher.exe", 'README.md', 'README.zh-CN.md', 'LICENSE', 'THIRD_PARTY.md' -Destination $stage
Copy-Item -Recurse -Force shared-config -Destination $stage
$archive = Join-Path $out 'Input-Tandem-Windows-preview.zip'
Compress-Archive -Path $stage -DestinationPath $archive -Force
$verify = Join-Path $out ([Guid]::NewGuid().ToString())
Expand-Archive $archive -DestinationPath $verify
$exe = Join-Path $verify 'Input-Tandem/DellInputSwitcher.exe'
$check = Start-Process $exe -ArgumentList '--self-test' -Wait -PassThru
if ($check.ExitCode -ne 0) { throw "Offline self-test failed ($($check.ExitCode))" }
python ci/config_contract.py $exe
if ($LASTEXITCODE -ne 0) { throw 'Configuration validation failed.' }
$hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $archive -Leaf)" | Set-Content -Encoding ascii (Join-Path $out 'SHA256SUMS')
