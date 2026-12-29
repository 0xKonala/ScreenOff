$ErrorActionPreference = "Stop"

function Test-ParsecVddReady {
    $adapters = Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "*Parsec Virtual Display*" -and $_.Status -eq "OK" }
    return ($null -ne $adapters)
}

Write-Host "=== 息屏小助手 - Parsec 虚拟显示器驱动安装器 ===" -ForegroundColor Cyan

if (Test-ParsecVddReady) {
    Write-Host "检测到 Parsec Virtual Display Adapter 已安装并正常运行，无需重复安装。" -ForegroundColor Green
    exit 0
}

$url = "https://builds.parsec.app/vdd/parsec-vdd-0.45.0.0.exe"
$installerPath = Join-Path $env:TEMP "parsec-vdd-0.45.0.0.exe"

try {
    Write-Host "正在下载微软 WHQL 认证的官方 Parsec 虚拟显示器驱动 (v0.45)..." -ForegroundColor Yellow
    & curl.exe -fsSL --retry 2 -o $installerPath $url
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $installerPath)) {
        throw "下载驱动安装包失败，请检查网络连接。"
    }

    Write-Host "正在校验官方数字签名..." -ForegroundColor Yellow
    $sig = Get-AuthenticodeSignature -FilePath $installerPath
    if ($sig.Status -ne "Valid") {
        throw ("驱动安装包数字签名校验未通过（状态: {0}），已中止安装。" -f $sig.Status)
    }
    Write-Host ("数字签名有效：{0}" -f $sig.SignerCertificate.Subject) -ForegroundColor Green

    Write-Host "正在请求管理员权限静默安装驱动，请在弹出的 UAC 窗口中点击“是”..." -ForegroundColor Yellow
    $proc = Start-Process -FilePath $installerPath -ArgumentList "/S" -Verb RunAs -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        throw ("驱动安装程序返回非零退出码: {0}" -f $proc.ExitCode)
    }

    Write-Host "正在等待虚拟显示适配器上线..." -ForegroundColor Yellow
    $ready = $false
    for ($i = 0; $i -lt 20; $i++) {
        if (Test-ParsecVddReady) {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 500
    }

    if (-not $ready) {
        throw "驱动已安装，但未在 10 秒内检测到 Parsec Virtual Display Adapter，请尝试重启电脑或打开设备管理器查看。"
    }

    Write-Host "Parsec 虚拟显示器驱动安装成功并已就绪！" -ForegroundColor Green
    exit 0
}
catch {
    Write-Host ("安装失败：{0}" -f $_.Exception.Message) -ForegroundColor Red
    Read-Host "按回车键退出"
    exit 1
}
finally {
    if (Test-Path $installerPath) {
        Remove-Item -Path $installerPath -Force -ErrorAction SilentlyContinue
    }
}
