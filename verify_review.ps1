<#
  回归脚本（六）：验证代码审查后新增的边界修复——
  FlatTextBox Esc 后继续输入、GIF 计时溢出、贡品图丢失清空槽位、贡品改名迁移所有受供者槽位、
  飘字编辑器保存失败保留编辑、抠图同名目录/假扩展名 GIF/同名多扩展选中索引、
  内嵌素材部分失败不写完成标记、不可写目录启动失败提示。

  用法：
    .\verify_review.ps1

  说明：review_test.cs 与 Form1.cs 一起编译；前两个资源文件只为 A6 临时嵌入测试 exe。
  程序副本 _review_app.exe 为 A3 启动失败提示测试单独编译（不带测试入口与资源）。
  所有临时目录都在运行时创建并在结束后清理，不触碰仓库里的 Assets。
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

$exe = Join-Path $root '_verify_review.exe'
$appExe = Join-Path $root '_review_app.exe'
$resGood = Join-Path $root '_review_res_good.bin'
$resBlocked = Join-Path $root '_review_res_blocked.bin'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
Push-Location $root
try {
    [System.IO.File]::WriteAllText($resGood, 'GOOD-RESOURCE-CONTENT', $utf8NoBom)
    [System.IO.File]::WriteAllText($resBlocked, 'BLOCKED-RESOURCE-CONTENT', $utf8NoBom)

    # A3 用的纯程序副本（默认入口 Program.Main）
    & $csc /nologo /target:winexe "/out:$appExe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Form1.cs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "程序副本编译失败（exit $LASTEXITCODE）" }

    & $csc /nologo /target:exe /main:ReviewTest "/out:$exe" "/resource:$resGood,init/good.bin" "/resource:$resBlocked,init/blocked.bin" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll review_test.cs Form1.cs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

    & $exe $appExe
    $code = $LASTEXITCODE
    Write-Host "审查修复验证退出码: $code"
    if ($code -ne 0) { throw "审查修复验证失败（exit $code）" }
}
finally {
    Pop-Location
    Remove-Item $exe, $appExe, $resGood, $resBlocked -ErrorAction SilentlyContinue
}
