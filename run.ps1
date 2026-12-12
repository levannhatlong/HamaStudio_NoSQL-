$iisPaths = @(
    "C:\Users\Admin\.iisexpress\IIS Express\iisexpress.exe",
    "C:\Program Files\IIS Express\iisexpress.exe",
    "C:\Program Files (x86)\IIS Express\iisexpress.exe"
)

$iis = $iisPaths | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iis) {
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  HAMA STUDIO - KHỞI ĐỘNG MÁY CHỦ WEB (MONGODB)" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "Tìm thấy IIS Express tại: $iis"
    Write-Host "Đang khởi chạy web server tại: http://localhost:44345" -ForegroundColor Yellow
    Write-Host " - Trang chủ:    http://localhost:44345"
    Write-Host " - Test kết nối: http://localhost:44345/TestConnect"
    
    Start-Process "http://localhost:44345"
    & $iis /path:"$PSScriptRoot" /port:44345 /clr:v4.0
} else {
    Write-Host "============================================================" -ForegroundColor Red
    Write-Host "  CHƯA TÌM THẤY IIS EXPRESS TRÊN MÁY TÍNH" -ForegroundColor Yellow
    Write-Host "============================================================" -ForegroundColor Red
}

