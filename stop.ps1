Write-Host "Đang dừng máy chủ IIS Express..." -ForegroundColor Yellow
$proc = Get-Process -Name iisexpress -ErrorAction SilentlyContinue
if ($proc) {
    Stop-Process -Name iisexpress -Force
    Write-Host "[OK] Đã dừng máy chủ web thành công!" -ForegroundColor Green
} else {
    Write-Host "[THÔNG BÁO] Máy chủ web hiện không chạy hoặc đã được dừng trước đó." -ForegroundColor Gray
}

