# DT 游戏助手 - 一键编译（图标 + 主程序）
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ico = Join-Path $root 'src\app.ico'
$iconTool = Join-Path $root 'tools\MakeIcon.exe'
$exe = Join-Path $root 'DTGameHelper.exe'

Stop-Process -Name DTGameHelper -Force -ErrorAction SilentlyContinue
Stop-Process -Name GPXBG -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

# 1) 图标生成器（有 assets\logo.png 就用图，否则用矢量徽标）
New-Item -ItemType Directory -Force -Path (Join-Path $root 'tools') | Out-Null
& $csc /nologo /target:exe "/out:$iconTool" `
    /r:System.dll /r:System.Drawing.dll `
    "$root\tools\MakeIcon.cs" "$root\src\Logo.cs"
if ($LASTEXITCODE -ne 0) { "ICON TOOL BUILD FAILED ($LASTEXITCODE)"; exit 1 }

& $iconTool $ico (Join-Path $root 'tools\_icon.png')
if ($LASTEXITCODE -ne 0) { "ICON GENERATE FAILED ($LASTEXITCODE)"; exit 1 }

# 2) 主程序
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    "/win32manifest:$root\src\app.manifest" `
    "/win32icon:$ico" `
    "/resource:$ico,app.ico" `
    "/out:$exe" `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "$root\src\GPXBG.cs" "$root\src\Gui.cs" "$root\src\ReportForm.cs" "$root\src\Logo.cs" "$root\src\Splash.cs" "$root\src\Tweaks.cs" "$root\src\GpuMask.cs" "$root\src\NvDrs.cs" "$root\src\RiskForm.cs"

if ($LASTEXITCODE -ne 0) { "BUILD FAILED ($LASTEXITCODE)"; exit 1 }
"BUILD OK"

if (Test-Path (Join-Path $root 'GPXBG.exe')) { Remove-Item (Join-Path $root 'GPXBG.exe') -Force -ErrorAction SilentlyContinue }
Start-Process $exe
