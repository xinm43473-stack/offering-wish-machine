<#
  回归脚本（四）：验证 GIF 动图支持——受供者头像 / 贡品位 / 背景三处动画、
  每帧延时、坏图回退、重绘刷新、关闭释放与拖入导入。

  用法：
    .\verify_gif.ps1

  说明：gif_test.cs 与 Form1.cs 一起编译（需要 /main 指定入口）。
  测试用 GIF 在运行时现场生成，资源目录是临时的，不会污染仓库里的 Assets\logs 与 Assets\ui.ini。
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$candidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw '找不到 .NET Framework 4.x 的 csc.exe。' }

$exe = Join-Path $root '_verify_gif.exe'
Push-Location $root
try {
    & $csc /nologo /target:exe /main:GifTest "/out:$exe" `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        gif_test.cs Form1.cs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

    & $exe
    $code = $LASTEXITCODE
    Write-Host "GIF 验证退出码: $code"
    if ($code -ne 0) { throw "GIF 验证失败（exit $code）" }
}
finally {
    Pop-Location
    Remove-Item $exe -ErrorAction SilentlyContinue
}
