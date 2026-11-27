#requires -version 5.1
<#
    用系统自带的 csc.exe 编译 DesktopPill，不需要装 .NET SDK。
    产物：dist\DesktopPill.exe
#>
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $here 'src\DesktopPill.cs'
$outDir = Join-Path $here 'dist'
$exe  = Join-Path $outDir 'DesktopPill.exe'

$csc = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $csc) { throw '找不到 csc.exe（.NET Framework 4.x 应在 C:\Windows\Microsoft.NET\ 下）' }
if (-not (Test-Path $src)) { throw "找不到源码：$src" }

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

& $csc /nologo /target:winexe /optimize+ `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/out:$exe" $src

if (-not (Test-Path $exe)) { throw '编译失败' }

Write-Host ("OK  ->  {0}  ({1:N0} bytes)" -f $exe, (Get-Item $exe).Length)
