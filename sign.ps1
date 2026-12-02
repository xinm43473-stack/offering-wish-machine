<#
  给 上贡许愿机.exe 做 Authenticode 代码签名。

  平时不用单独跑：build.ps1 编译完会自动调用本脚本。单独跑也可以：

    .\sign.ps1                     # 给 上贡许愿机.exe 签名（首次会自动生成证书）
    .\sign.ps1 -Exe _test.exe      # 给别的产物签名
    .\sign.ps1 -NewCert            # 重新生成证书（之前的签名全部失效，要重新签）
    .\sign.ps1 -NoTimestamp        # 不打时间戳（离线环境用）
    .\sign.ps1 -TrustLocal         # 把证书导入当前用户的信任存储（会弹 Windows 确认框）

  生成的文件（都在 sign\ 下）：
    OfferingWishMachine.pfx        证书 + 私钥，密码在 pfx.password.txt —— 这两个不能外传
    OfferingWishMachine.cer        公钥证书，可以发给别人导入

  自签名证书的边界：
    只有主动信任了这张证书的电脑才会显示「发布者：上贡许愿机」。
    别人电脑上仍然是「未知发布者」，因为他们的系统里没有这张证书的根。
    要彻底消除 SmartScreen / 未知发布者提示，只能买商业代码签名证书（OV 或 EV）。
    买到之后用 -Pfx 和 -PfxPassword 指向商业证书即可，下面的签名流程不用改。
#>
[CmdletBinding()]
param(
    [string]$Exe = '上贡许愿机.exe',
    [string]$Pfx = '',
    [string]$PfxPassword = '',
    [string]$Subject = 'CN=上贡许愿机, O=Offering Wish Machine, OU=Self-Signed',
    [switch]$NewCert,
    [switch]$NoTimestamp,
    [string]$TimestampServer = 'http://timestamp.digicert.com',
    [switch]$TrustLocal,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$signDir = Join-Path $root 'sign'
$defaultPfx = Join-Path $signDir 'OfferingWishMachine.pfx'
$defaultCer = Join-Path $signDir 'OfferingWishMachine.cer'
$passwordFile = Join-Path $signDir 'pfx.password.txt'

$exePath = if ([System.IO.Path]::IsPathRooted($Exe)) { $Exe } else { Join-Path $root $Exe }
$pfxPath = if ($Pfx) { if ([System.IO.Path]::IsPathRooted($Pfx)) { $Pfx } else { Join-Path $root $Pfx } } else { $defaultPfx }
$cerPath = if ($Pfx) { [System.IO.Path]::ChangeExtension($pfxPath, '.cer') } else { $defaultCer }

function Write-Step([string]$Message) {
    if (-not $Quiet) { Write-Host $Message }
}

function New-RandomPassword {
    $bytes = New-Object byte[] 24
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes)
}

function New-SelfSignedCodeSigningCertificate {
    param([string]$SubjectName, [string]$PfxFile, [string]$CerFile, [string]$Password)

    Write-Step '  · 生成自签名代码签名证书（RSA 3072 / SHA256 / 有效期 10 年）'

    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        $SubjectName,
        $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)

    # 不是 CA，只用来签代码
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
            [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true))

    # 1.3.6.1.5.5.7.3.3 = Code Signing
    $eku = New-Object System.Security.Cryptography.OidCollection
    $eku.Add((New-Object System.Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3')) | Out-Null
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($eku, $false))
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension]::new($request.PublicKey, $false))

    $notBefore = (Get-Date).AddDays(-1)
    $notAfter = (Get-Date).AddYears(10)
    $cert = $request.CreateSelfSigned($notBefore, $notAfter)

    [System.IO.File]::WriteAllBytes($PfxFile, $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password))
    [System.IO.File]::WriteAllBytes($CerFile, $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

    $cert.Dispose()
    $rsa.Dispose()
}

function Import-SigningCertificate {
    param([string]$PfxFile, [string]$Password)

    $bytes = [System.IO.File]::ReadAllBytes($PfxFile)
    foreach ($flagName in @('EphemeralKeySet', 'Exportable, UserKeySet')) {
        try {
            $flags = [System.Enum]::Parse([System.Security.Cryptography.X509Certificates.X509KeyStorageFlags], $flagName)
            $candidate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($bytes, $Password, $flags)
            if ($candidate.HasPrivateKey) { return $candidate }
        }
        catch { }
    }
    throw "无法从 $PfxFile 读出带私钥的证书（密码不对，或文件不是 pfx）。"
}

# ---------- 1. 准备文件 ----------
if (-not (Test-Path $exePath)) { throw "找不到要签名的文件：$exePath" }

# 文件被占用时签名会写失败，先给出明确的提示
try {
    $probe = [System.IO.File]::Open($exePath, 'Open', 'ReadWrite', 'None')
    $probe.Close()
}
catch {
    throw "文件正被占用，请先关掉正在运行的程序再签名：$exePath"
}

# ---------- 2. 准备证书 ----------
$password = ''
if ($Pfx) {
    if (-not (Test-Path $pfxPath)) { throw "找不到证书文件：$pfxPath" }
    if (-not $PfxPassword) { throw '使用外部证书时需要用 -PfxPassword 提供私钥密码。' }
    $password = $PfxPassword
    Write-Step "使用外部证书：$pfxPath"
}
else {
    if (-not (Test-Path $signDir)) { New-Item -ItemType Directory -Path $signDir | Out-Null }

    if (-not $NewCert -and (Test-Path $pfxPath) -and (Test-Path $passwordFile)) {
        $password = (Get-Content -Path $passwordFile -Raw).Trim()
        Write-Step "使用已有证书：$pfxPath"
    }
    else {
        if ($NewCert -and (Test-Path $pfxPath)) {
            Write-Step '  · 已按 -NewCert 要求重建证书，之前的签名都会失效'
        }
        $password = New-RandomPassword
        [System.IO.File]::WriteAllText($passwordFile, $password, (New-Object System.Text.UTF8Encoding($false)))
        New-SelfSignedCodeSigningCertificate -SubjectName $Subject -PfxFile $pfxPath -CerFile $cerPath -Password $password
        Write-Step "  · 私钥密码写入：$passwordFile"
        Write-Step "  · 公钥证书：$cerPath"
    }
}

$cert = Import-SigningCertificate -PfxFile $pfxPath -Password $password

# ---------- 3. 签名 ----------
$signArgs = @{
    FilePath      = $exePath
    Certificate   = $cert
    HashAlgorithm = 'SHA256'
}

$timestamped = $false
if ($NoTimestamp) {
    Write-Step '签名中（不打时间戳）...'
    $null = Set-AuthenticodeSignature @signArgs
}
else {
    Write-Step "签名中（时间戳：$TimestampServer）..."
    try {
        $signArgs['TimestampServer'] = $TimestampServer
        $null = Set-AuthenticodeSignature @signArgs
        $timestamped = $true
    }
    catch {
        Write-Host "  ! 时间戳失败：$($_.Exception.Message)"
        Write-Host '  ! 改为不打时间戳重新签名'
        $signArgs.Remove('TimestampServer')
        $null = Set-AuthenticodeSignature @signArgs
    }
}

# ---------- 4. 校验并汇报 ----------
$result = Get-AuthenticodeSignature -FilePath $exePath
$fileInfo = Get-Item -Path $exePath
$hash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash

if (-not $result.SignerCertificate) {
    throw "签名没有落到文件上：$exePath"
}

Write-Host ''
Write-Host ("签名完成：{0}  ({1:N0} 字节)" -f $fileInfo.Name, $fileInfo.Length)
Write-Host ("  证书：{0}" -f $result.SignerCertificate.Subject)
Write-Host ("  指纹：{0}" -f $result.SignerCertificate.Thumbprint)
Write-Host ("  有效期：{0:yyyy-MM-dd} → {1:yyyy-MM-dd}" -f $result.SignerCertificate.NotBefore, $result.SignerCertificate.NotAfter)
Write-Host ("  时间戳：{0}" -f $(if ($timestamped) { '已加' } else { '未加' }))
Write-Host ("  SHA256：{0}" -f $hash)

# 自签名证书默认不被信任，Status 往往是 UnknownError；只要签名本身在，就是签成功了
if ($result.Status -eq 'Valid') {
    Write-Host '  状态：Valid（本机信任这张证书）'
}
else {
    Write-Host ("  状态：{0}（自签名证书未被信任，属正常；本机想显示发布者请用 -TrustLocal 或手动导入 sign\OfferingWishMachine.cer）" -f $result.Status)
}

# ---------- 5. 可选：导入本机信任 ----------
if ($TrustLocal) {
    Write-Host ''
    Write-Host '把证书导入当前用户的「受信任的根证书颁发机构」和「受信任的发布者」...'
    Write-Host 'Windows 会弹安全确认框，请点「是」。'
    foreach ($storeName in @('Root', 'TrustedPublisher')) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($storeName, 'CurrentUser')
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        try { $store.Add($cert) } finally { $store.Close() }
    }
    Write-Host '已完成。之后双击 exe 在属性 → 数字签名里会看到这张证书。'
}

$cert.Dispose()
