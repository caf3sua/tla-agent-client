# Run as Administrator to install directly from publish\win-x64 without Inno Setup
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$SourceDir = Join-Path $RepoRoot "publish\win-x64"
$InstallDir = "$env:ProgramFiles\TlaMonitorAgent"

if (-not (Test-Path "$SourceDir\MonitorAgent.Service.exe")) {
    throw "Chua co ban publish tai $SourceDir. Vui long chay scripts\build-installer.ps1 truoc."
}

sc.exe stop TlaMonitorService | Out-Null
taskkill /F /IM MonitorAgent.UI.exe 2>$null | Out-Null
Start-Sleep -Seconds 1

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item -Path "$SourceDir\*" -Destination $InstallDir -Recurse -Force

sc.exe create TlaMonitorService binPath= "`"$InstallDir\MonitorAgent.Service.exe`"" start= auto DisplayName= "TLA Parent Guard Service" | Out-Null
sc.exe failure TlaMonitorService reset= 60 actions= restart/5000/restart/5000/restart/5000 | Out-Null
sc.exe start TlaMonitorService | Out-Null

Set-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" `
    -Name "TlaMonitorAgentUI" `
    -Value "`"$InstallDir\MonitorAgent.UI.exe`" --stealth"

Start-Process -FilePath "$InstallDir\MonitorAgent.UI.exe" -ArgumentList "--pair"
Write-Host "Da cai dat & khoi dong TlaMonitorService thanh cong!" -ForegroundColor Green
