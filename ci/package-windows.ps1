$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
python ci/archive.py windows
if ($LASTEXITCODE -ne 0) { throw 'Windows preview verification failed.' }
