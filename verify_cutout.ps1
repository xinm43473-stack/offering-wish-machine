<#
  回归脚本（五）：验证右键图片自动抠图——白底/黑底识别与去除、羽化、
  头像与贡品三槽原地替换、备份、失败回滚、GIF/坏图/同名冲突保护与改名兼容。

  用法：
    .\verify_cutout.ps1

  说明：cutout_test.cs 与 Form1.cs 一起编译（需要 /main 指定入口）。
  测试图片在运行时现场生成，资源目录是临时的，不会污染仓库里的 Assets。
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

$exe = Join-Path $root '_verify_cutout.exe'
Push-Location $root
try {
    & $csc /nologo /target:exe /main:CutoutTest "/out:$exe" `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        cutout_test.cs Form1.cs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

    & $exe
    $code = $LASTEXITCODE
    Write-Host "自动抠图验证退出码: $code"
    if ($code -ne 0) { throw "自动抠图验证失败（exit $code）" }
}
finally {
    Pop-Location
    Remove-Item $exe -ErrorAction SilentlyContinue
}
