# 一键构建：编译应用/契约/示例插件，并把示例插件放进 exe 旁的 plugins 目录
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$Dotnet = "C:\Program Files\dotnet\dotnet.exe"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not (Test-Path $Dotnet)) {
    $dotnetOnPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $dotnetOnPath) {
        throw "未找到 dotnet.exe。请安装 .NET 8 SDK，或传入 -Dotnet <完整路径>。"
    }
    $Dotnet = $dotnetOnPath.Source
}

Write-Host "使用 dotnet：$Dotnet"
& $Dotnet build (Join-Path $root "ImageViewer.sln") -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "构建失败（exit $LASTEXITCODE）" }

$exeDir = Join-Path $root "src\ImageViewer\bin\$Configuration\net8.0-windows"
$pluginDll = Join-Path $root "src\plugins\PxvDecoder\bin\$Configuration\net8.0-windows\PxvDecoder.dll"
$pluginDir = Join-Path $exeDir "plugins"

if (Test-Path $pluginDll) {
    New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
    Copy-Item $pluginDll (Join-Path $pluginDir "PxvDecoder.dll") -Force
    Write-Host "示例插件已就位：$pluginDir\PxvDecoder.dll"
}

Write-Host ""
Write-Host "运行：& `"$Dotnet`" run --project `"$root\src\ImageViewer\ImageViewer.csproj`" -c $Configuration"
Write-Host "验证插件：先运行 tools\make-sample-pxv.ps1 生成样例，再拖进窗口"
