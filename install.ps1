# Builds LangFix, puts it in a permanent folder, turns on "start with Windows" and starts it.
# Run it again to update. No administrator rights and no downloads needed.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\LangFix'
$exe = Join-Path $target 'LangFix.exe'

Get-Process LangFix -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2 # the file stays locked for a moment

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1')
if ($LASTEXITCODE) { Write-Host 'Build failed, nothing was installed.'; exit 1 }

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'LangFix.exe') $exe -Force
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name LangFix -Value "`"$exe`""
Start-Process $exe
Write-Host "Installed and running: $exe"
