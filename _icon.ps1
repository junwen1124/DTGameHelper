$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

& $csc /nologo /target:exe "/out:$root\tools\MakeIcon.exe" `
    /r:System.dll /r:System.Drawing.dll `
    "$root\tools\MakeIcon.cs" "$root\src\Logo.cs"
if ($LASTEXITCODE -ne 0) { "ICON TOOL BUILD FAILED"; exit 1 }

& "$root\tools\MakeIcon.exe" "$root\src\app.ico" "$root\tools\_icon.png"
