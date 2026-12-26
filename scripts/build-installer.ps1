param(
    [switch]$InstallInnoIfMissing = $true
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

# 1. Locate .NET 8 SDK
$DotnetExe = "dotnet"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (& dotnet --list-sdks 2>$null)) {
    $LocalDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path $LocalDotnet) {
        $DotnetExe = $LocalDotnet
        $env:DOTNET_ROOT = Split-Path -Parent $LocalDotnet
        $env:PATH = "$($env:DOTNET_ROOT);$env:PATH"
    } else {
        throw "Khong tim thay .NET 8 SDK. Hay cai dat .NET 8 SDK hoac chay dotnet-install.ps1."
    }
}

Write-Host "==> [1/3] Publishing Self-Contained .NET 8 Windows Service & Stealth UI (win-x64)..." -ForegroundColor Cyan
$PublishOut = Join-Path $RepoRoot "publish\win-x64"
if (Test-Path $PublishOut) {
    Remove-Item -Recurse -Force $PublishOut
}

& $DotnetExe publish "src\MonitorAgent.Service\MonitorAgent.Service.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $PublishOut
if ($LASTEXITCODE -ne 0) { throw "Publish MonitorAgent.Service failed!" }

& $DotnetExe publish "src\MonitorAgent.UI\MonitorAgent.UI.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $PublishOut
if ($LASTEXITCODE -ne 0) { throw "Publish MonitorAgent.UI failed!" }

Write-Host "==> [2/3] Locating Inno Setup 6 Compiler (ISCC.exe)..." -ForegroundColor Cyan
$IsccCandidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

$IsccExe = $IsccCandidates | Select-Object -First 1

if (-not $IsccExe -and $InstallInnoIfMissing) {
    Write-Host "Inno Setup 6 chua co san. Dang tai Inno Setup 6 (User Scope) qua winget..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup -e --scope user --silent --accept-package-agreements --accept-source-agreements
    $UserIscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    if (Test-Path $UserIscc) {
        $IsccExe = $UserIscc
    }
}

if (-not $IsccExe) {
    Write-Warning "Chua tim thay ISCC.exe (Inno Setup 6). Bo chay Self-contained da san sang tai: $PublishOut"
    Write-Host "Sau khi cai Inno Setup 6 (https://jrsoftware.org/isdl.php), chay lai script nay de xuat dist\TlaAgentSetup.exe."
    exit 0
}

Write-Host "==> [3/3] Compiling Single-File Windows Installer (dist\TlaAgentSetup.exe)..." -ForegroundColor Cyan
$IssPath = Join-Path $RepoRoot "installer\TlaMonitorAgent.iss"
& $IsccExe $IssPath
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed!" }

$SetupFile = Join-Path $RepoRoot "dist\TlaAgentSetup.exe"
$SizeMb = [Math]::Round((Get-Item $SetupFile).Length / 1MB, 2)
Write-Host ""
Write-Host "HOAN TAT! File cai dat da duoc tao tai: $SetupFile ($SizeMb MB)" -ForegroundColor Green
