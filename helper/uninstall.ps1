# 卸载桌面剪贴板助手（不会动扩展，也不会动浏览器配置）
$ErrorActionPreference = 'SilentlyContinue'
$installDir = Join-Path $env:LOCALAPPDATA 'EdgeUrlFormatHelper'
$startupDir = [Environment]::GetFolderPath('Startup')
$shortcut = Join-Path $startupDir 'EdgeUrlFormatHelper.lnk'

Get-Process -Name 'EdgeUrlFormatHelper' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

if (Test-Path $shortcut) { Remove-Item -LiteralPath $shortcut -Force }
if (Test-Path $installDir) { Remove-Item -LiteralPath $installDir -Recurse -Force }

Write-Host '桌面剪贴板助手已卸载（扩展本身保留，可继续用工具栏弹窗、快捷键、右键菜单复制）。'