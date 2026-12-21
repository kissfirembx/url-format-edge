# 安装桌面剪贴板助手到当前用户（不需要管理员权限）
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$builtExe = Join-Path $here 'bin\EdgeUrlFormatHelper.exe'
$installDir = Join-Path $env:LOCALAPPDATA 'EdgeUrlFormatHelper'
$targetExe = Join-Path $installDir 'EdgeUrlFormatHelper.exe'
$startupDir = [Environment]::GetFolderPath('Startup')
$shortcut = Join-Path $startupDir 'EdgeUrlFormatHelper.lnk'

if (-not (Test-Path $builtExe)) {
    Write-Host '尚未编译，先执行 build.ps1 ...'
    & (Join-Path $here 'build.ps1')
}

Get-Process -Name 'EdgeUrlFormatHelper' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $builtExe -Destination $targetExe -Force

$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($shortcut)
$lnk.TargetPath = $targetExe
$lnk.WorkingDirectory = $installDir
$lnk.Description = 'URL 格式设置 · 桌面剪贴板助手'
$lnk.WindowStyle = 7
$lnk.Save()

Start-Process -FilePath $targetExe

Write-Host '桌面剪贴板助手已安装并启动：'
Write-Host "  程序：$targetExe"
Write-Host "  开机启动：$shortcut"
Write-Host '  配置目录：' (Join-Path $env:LOCALAPPDATA 'EdgeUrlFormatHelper')
Write-Host '  托盘图标：任务栏右下角（可能在折叠区）'
Write-Host '如果系统弹出防火墙提示，只需允许“专用网络”或取消（本地桥接仅监听 127.0.0.1）。'