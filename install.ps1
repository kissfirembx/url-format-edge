#Requires -Version 5.1
<#
.SYNOPSIS
  一键安装「URL 格式设置（Edge 风格）」的桌面小助手，并输出扩展目录。
.DESCRIPTION
  适用于 Windows 10/11。脚本会：
  1. 把桌面小助手安装到 %LOCALAPPDATA%\EdgeUrlFormatHelper
  2. 设置当前用户开机启动
  3. 启动小助手并检查 http://127.0.0.1:47653/status
  安装完成后，还需要在 EGO / Chrome / Edge 中加载本仓库的 extension 文件夹。
  详细说明见 INSTALL.md；给 Agent 的步骤见 AGENTS.md。
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$extensionDir = Join-Path $root 'extension'
$manifestPath = Join-Path $extensionDir 'manifest.json'
$helperInstall = Join-Path $root 'helper\install.ps1'

if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "找不到扩展清单：$manifestPath。请在完整的项目根目录运行本脚本。"
}
if (-not (Test-Path -LiteralPath $helperInstall)) {
    throw "找不到助手安装脚本：$helperInstall"
}

Write-Host '正在安装桌面小助手...'
& $helperInstall

$status = $null
for ($i = 0; $i -lt 25; $i++) {
    try {
        $status = Invoke-RestMethod -Uri 'http://127.0.0.1:47653/status' -TimeoutSec 2
        if ($status -and $status.running) { break }
    } catch { }
    Start-Sleep -Milliseconds 300
}

if (-not $status -or -not $status.running) {
    throw '桌面小助手没有响应。请查看日志：' + (Join-Path $env:LOCALAPPDATA 'EdgeUrlFormatHelper\helper.log')
}

Write-Host ''
Write-Host '桌面小助手已运行：'
Write-Host ("  PID：{0}，版本：{1}，模式：{2}" -f $status.pid, $status.version, $status.mode)
Write-Host ("  扩展目录：{0}" -f $extensionDir)
Write-Host ''
Write-Host '还差最后一步（需要手动操作或在浏览器界面中由 Agent 操作）：'
Write-Host '  1. 在 EGO / Chrome / Edge 地址栏打开 chrome://extensions'
Write-Host '  2. 打开右上角「开发者模式」'
Write-Host '  3. 点击「加载已解压的扩展程序」，选择上面的扩展目录'
Write-Host ''
Write-Host '验证：打开任意网页，等页面加载完成，在地址栏按 Ctrl+C，再到文档里按 Ctrl+V。'
Write-Host '详细步骤：INSTALL.md'