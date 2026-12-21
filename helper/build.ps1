# 编译桌面剪贴板助手（使用 Windows 自带的 .NET Framework 4.x csc，无需安装 SDK）
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$extIcons = Join-Path $root 'extension\icons'
$binDir = Join-Path $here 'bin'
$outExe = Join-Path $binDir 'EdgeUrlFormatHelper.exe'
$src = Join-Path $here 'Program.cs'
$ico = Join-Path $here 'app.ico'

New-Item -ItemType Directory -Force -Path $binDir | Out-Null

# 1) 生成 app.ico（把扩展的 32/48 PNG 包装成 ICO）
function New-IcoFromPngs([string]$icoPath, [string[]]$pngPaths) {
    $images = @()
    foreach ($p in $pngPaths) {
        $bytes = [IO.File]::ReadAllBytes($p)
        $w = [BitConverter]::ToUInt32($bytes, 16)
        $h = [BitConverter]::ToUInt32($bytes, 20)
        $images += ,@([int]$w, [int]$h, $bytes)
    }
    $ms = New-Object IO.MemoryStream
    $bw = New-Object IO.BinaryWriter($ms)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $w = $img[0]; $h = $img[1]; $bytes = $img[2]
        $bw.Write([byte]($(if ($w -ge 256) { 0 } else { $w })))
        $bw.Write([byte]($(if ($h -ge 256) { 0 } else { $h })))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$bytes.Length); $bw.Write([uint32]$offset)
        $offset += $bytes.Length
    }
    foreach ($img in $images) { $bw.Write([byte[]]$img[2]) }
    $bw.Flush()
    [IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
    $bw.Close(); $ms.Close()
}
$png32 = Join-Path $extIcons 'icon32.png'
$png48 = Join-Path $extIcons 'icon48.png'
if ((Test-Path $png32) -and (Test-Path $png48)) {
    New-IcoFromPngs $ico @($png32, $png48)
    try {
        Add-Type -AssemblyName System.Drawing
        $testIcon = New-Object System.Drawing.Icon($ico)
        $testIcon.Dispose()
    } catch {
        Write-Warning "生成的 app.ico 无法加载，助手将退回系统默认图标：$($_.Exception.Message)"
    }
}

# 2) 定位 csc.exe
$csc = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw '未找到 .NET Framework 4.x 的 csc.exe' }

$fw = Split-Path -Parent $csc
$refs = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll',
    'System.Windows.Forms.dll', 'System.Web.Extensions.dll'
) | ForEach-Object { '/r:' + (Join-Path $fw $_) }

$args = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001', '/utf8output',
    "/out:$outExe") + $refs + @("/resource:$ico,app.ico", $src)
if (Test-Path $outExe) { Remove-Item -LiteralPath $outExe -Force }
& $csc @args
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }
if (-not (Test-Path $outExe)) { throw '编译未生成 exe' }
Write-Host "编译成功：$outExe"
Get-Item -LiteralPath $outExe | Select-Object FullName, Length, LastWriteTime | Format-List