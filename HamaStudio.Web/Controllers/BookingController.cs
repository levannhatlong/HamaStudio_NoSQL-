using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Models;
using HamaStudio.Helpers;
using MongoDB.Driver;

namespace HamaStudio.Controllers
{
    [BlockAdmin]
    public class BookingController : AppController
    {
        private readonly MongoDBContext _db = new MongoDBContext();

        [HttpGet]
        public ActionResult Index(int? serviceId, string date, string slot, string address)
        {
            if (Session["UserId"] == null)
            {
                if (Request != null)
                {
                    string rawUrl = Request.Path + Request.QueryString;
                    if (!string.IsNullOrEmpty(rawUrl))
                    {
                        Session["PendingBookingReturnUrl"] = rawUrl;
                    }
                }
                return RedirectToAction("Login", "Account");
            }

            var services = _db.DichVus.Find(_ => true).ToList();
            var dvbsList = _db.DichVuBoSungs.Find(_ => true).ToList();
            foreach (var s in services)
            {
                s.DichVuBoSungs = dvbsList.Where(b => b.MaDichVu == s.MaDichVu).ToList();
            }

            string prefillPhone = "";
            if (!(Session["IsAdmin"] != null && (bool)Session["IsAdmin"]))
            {
                int userId = (int)Session["UserId"];
                var kh = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
                if (kh != null && PhoneValidator.NormalizeAndValidate(kh.SoDienThoai, true, out string validPrefillPhone, out _))
                {
                    prefillPhone = validPrefillPhone;
                }
            }

            ViewBag.Services = services;
            ViewBag.SelectedServiceId = serviceId;
            ViewBag.PrefillDate = (date ?? "").Trim();
            ViewBag.PrefillSlot = (slot ?? "").Trim();
            ViewBag.PrefillAddress = (address ?? "").Trim();
            ViewBag.PrefillPhone = prefillPhone;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(int MaDichVu, DateTime NgayChup, string KhungGio, string DiaDiem, string GhiChu, string HinhThucThanhToan, string PhuongThucThanhToan, decimal SoTienThanhToan, decimal TongTienThucTe, string SoDienThoai, bool ChuaChotPhiDiChuyen = false, int? KhoangCachKm = null, decimal PhiDiChuyen = 0, bool DaXacNhanPhiDiChuyen = false, decimal PhiDiChuyenDaXacNhan = 0, int? QuangDuongKm = null, bool DaDoKhoangCach = false, bool ChupTaiStudio = false)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            try
            {
                int userId = (int)Session["UserId"];
                var dichVu = _db.DichVus.Find(d => d.MaDichVu == MaDichVu).FirstOrDefault();
                if (dichVu == null)
                {
                    ViewBag.Error = "Dịch vụ không tồn tại.";
                    var allServices = _db.DichVus.Find(_ => true).ToList();
                    var dvbsList = _db.DichVuBoSungs.Find(_ => true).ToList();
                    foreach (var s in allServices)
                    {
                        s.DichVuBoSungs = dvbsList.Where(b => b.MaDichVu == s.MaDichVu).ToList();
                    }
                    ViewBag.Services = allServices;
                    return View();
                }

                if (!PhoneValidator.NormalizeAndValidate(SoDienThoai, true, out string normalizedPhone, out string phoneError))
                {
                    ViewBag.Error = phoneError;
                    var allServices = _db.DichVus.Find(_ => true).ToList();
                    var dvbsList = _db.DichVuBoSungs.Find(_ => true).ToList();
                    foreach (var s in allServices)
                    {
                        s.DichVuBoSungs = dvbsList.Where(b => b.MaDichVu == s.MaDichVu).ToList();
                    }
                    ViewBag.Services = allServices;
                    ViewBag.SelectedServiceId = MaDichVu;
                    ViewBag.PrefillDate = NgayChup.ToString("yyyy-MM-dd");
                    ViewBag.PrefillSlot = KhungGio;
                    ViewBag.PrefillAddress = DiaDiem;
                    return View();
                }

                bool isStudioBooking = ChupTaiStudio ||
                    (DiaDiem ?? "").Trim().StartsWith("Chụp tại Hama Studio", StringComparison.OrdinalIgnoreCase);
                int? effectiveDistanceKm = isStudioBooking ? 0 : (KhoangCachKm ?? QuangDuongKm);
                if (effectiveDistanceKm.HasValue && effectiveDistanceKm.Value < 0)
                {
                    return BadRequest("Khoảng cách di chuyển không hợp lệ.");
                }

                int travelDistanceKm = effectiveDistanceKm.GetValueOrDefault();
                bool isTravelFeePending = !isStudioBooking &&
                    (ChuaChotPhiDiChuyen || (effectiveDistanceKm.HasValue && effectiveDistanceKm.Value > TravelFeePolicy.AutoQuoteMaxKm));
                bool requiresSeparateAgreement = isTravelFeePending ||
                    (!isStudioBooking && effectiveDistanceKm.HasValue && TravelFeeConfirmation.RequiresSeparateAgreement(travelDistanceKm));

                decimal travelFee = isStudioBooking || requiresSeparateAgreement
                    ? 0m
                    : (PhiDiChuyen > 0
                        ? Math.Round(PhiDiChuyen)
                        : (effectiveDistanceKm.HasValue ? TravelFeePolicy.Calculate(effectiveDistanceKm.Value).Fee : 0m));

                if (DaDoKhoangCach && !TravelFeeConfirmation.IsAcknowledged(travelFee, DaXacNhanPhiDiChuyen, PhiDiChuyenDaXacNhan))
                {
                    return BadRequest("Vui lòng xác nhận khoản phí di chuyển trước khi đặt lịch.");
                }

                // Cập nhật SĐT chuẩn hóa cho khách hàng
                _db.KhachHangs.UpdateOne(
                    k => k.MaKhachHang == userId,
                    Builders<KhachHang>.Update.Set(k => k.SoDienThoai, normalizedPhone)
                );

                // Tự tăng MaDatLich trong MongoDB
                var lastBooking = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
                int nextMaDatLich = (lastBooking != null ? lastBooking.MaDatLich : 0) + 1;

                decimal soTienCocChuan = HinhThucThanhToan == "DatCoc"
                    ? Math.Round(TongTienThucTe * 0.3m)
                    : TongTienThucTe;

                string finalGhiChu = (GhiChu ?? "").Trim();
                if (isTravelFeePending && finalGhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    finalGhiChu = string.IsNullOrEmpty(finalGhiChu)
                        ? "[" + TravelFeePolicy.UnconfirmedNoteText + "]"
                        : finalGhiChu + "\n[" + TravelFeePolicy.UnconfirmedNoteText + "]";
                }

                DatLich datLich = new DatLich
                {
                    MaDatLich = nextMaDatLich,
                    MaKhachHang = userId,
                    MaDichVu = MaDichVu,
                    NgayChup = NgayChup,
                    KhungGio = KhungGio,
                    DiaDiem = DiaDiem,
                    GhiChu = finalGhiChu,
                    TrangThai = "Chờ xác nhận",
                    TongTien = TongTienThucTe,
                    PhiDiChuyen = travelFee,
                    QuangDuongKm = travelDistanceKm,
                    CanThoaThuanPhiDiChuyenRieng = requiresSeparateAgreement,
                    DaXacNhanPhiDiChuyen = travelFee > TravelFeeConfirmation.Threshold && DaXacNhanPhiDiChuyen,
                    PhiDiChuyenDaXacNhan = travelFee > TravelFeeConfirmation.Threshold ? travelFee : (decimal?)null,
                    NgayXacNhanPhiDiChuyen = travelFee > TravelFeeConfirmation.Threshold ? DateTime.Now : (DateTime?)null,
                    SoTienDaCoc = soTienCocChuan,
                    ChuaChotPhiDiChuyen = isTravelFeePending,
                    KhoangCachKm = KhoangCachKm,
                    NgayHeThongGhiNhan = DateTime.Now
                };

                _db.DatLiches.InsertOne(datLich);

                if (isTravelFeePending)
                {
                    TempData["TravelFeeWarning"] = $"Liên hệ Studio ngay — Đơn #LD{datLich.MaDatLich:D4} hiện chưa chốt phí phụ thu di chuyển. Vui lòng nhắn tin cho Admin hoặc gọi Hotline để chốt phí phụ thu cho buổi chụp của bạn.";
                }

                // Tự tăng MaThanhToan trong MongoDB
                var lastPayment = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
                int nextMaThanhToan = (lastPayment != null ? lastPayment.MaThanhToan : 0) + 1;

                ThanhToan thanhToan = new ThanhToan
                {
                    MaThanhToan = nextMaThanhToan,
                    MaDatLich = datLich.MaDatLich,
                    SoTienThanhToan = soTienCocChuan,
                    PhuongThuc = PhuongThucThanhToan + " (" + (HinhThucThanhToan == "DatCoc" ? "Cọc trước 30%" : "Thanh toán 100%") + ")",
                    NoiDungThanhToan = "HAMA LD" + datLich.MaDatLich.ToString("D4") + " " + (HinhThucThanhToan == "DatCoc" ? "COC 30%" : "FULL 100%"),
                    NgayGiaoDich = DateTime.Now
                };

                _db.ThanhToans.InsertOne(thanhToan);

                // Gửi email xác nhận đặt lịch (không làm gián đoạn luồng nếu chưa cấu hình SMTP)
                try
                {
                    var kh = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
                    if (kh != null && !string.IsNullOrEmpty(kh.Email) && EmailHelper.IsSmtpConfigured())
                    {
                        string mailErr;
                        EmailHelper.SendBookingConfirmationEmail(
                            kh.Email,
                            kh.HoTen,
                            datLich.MaDatLich,
                            dichVu.TenDichVu,
                            datLich.NgayChup.ToString("dd/MM/yyyy"),
                            datLich.KhungGio,
                            datLich.DiaDiem,
                            TongTienThucTe,
                            soTienCocChuan,
                            out mailErr);
                    }
                }
                catch { }

                return RedirectToAction("MyBookings");
            }
            catch (Exception ex)
            {
                ViewBag.Error = "Lỗi khi đặt lịch: " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message);
                ViewBag.Services = _db.DichVus.Find(_ => true).ToList();
                ViewBag.SelectedServiceId = MaDichVu;
                return View();
            }
        }

        public ActionResult MyBookings()
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            int userId = (int)Session["UserId"];
            var bookings = _db.DatLiches.Find(b => b.MaKhachHang == userId)
                                       .SortByDescending(b => b.NgayHeThongGhiNhan)
                                       .ToList();

            if (bookings.Any())
            {
                var dichVuIds = bookings.Where(b => b.MaDichVu.HasValue).Select(b => b.MaDichVu.Value).Distinct().ToList();
                var dichVuDict = _db.DichVus.Find(d => dichVuIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu);

                var bookingIds = bookings.Select(b => (int?)b.MaDatLich).ToList();
                var thanhToans = _db.ThanhToans.Find(t => bookingIds.Contains(t.MaDatLich)).ToList();
                var danhGias = _db.DanhGias.Find(d => bookingIds.Contains(d.MaDatLich)).ToList();

                foreach (var b in bookings)
                {
                    if (b.MaDichVu.HasValue && dichVuDict.TryGetValue(b.MaDichVu.Value, out var dv))
                    {
                        b.DichVu = dv;
                    }
                    b.ThanhToans = thanhToans.Where(t => t.MaDatLich == b.MaDatLich).ToList();
                    b.DanhGias = danhGias.Where(d => d.MaDatLich == b.MaDatLich).ToList();
                }
            }

            return View(bookings);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CancelBooking(int bookingId)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            int userId = (int)Session["UserId"];
            var booking = _db.DatLiches.Find(b => b.MaDatLich == bookingId && b.MaKhachHang == userId).FirstOrDefault();

            if (booking == null)
            {
                return NotFound();
            }

            if (booking.TrangThai != null && (booking.TrangThai.Trim() == "Chờ xác nhận" || booking.TrangThai.Trim() == "Đã xác nhận" || booking.TrangThai.Trim() == "Đã đặt cọc"))
            {
                _db.DatLiches.UpdateOne(
                    b => b.MaDatLich == bookingId,
                    Builders<DatLich>.Update.Set(b => b.TrangThai, "Đã hủy")
                );
            }

            return RedirectToAction("MyBookings");
        }

        [HttpGet]
        public ActionResult PayRemaining(int id)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            int userId = (int)Session["UserId"];
            var booking = _db.DatLiches.Find(b => b.MaDatLich == id && b.MaKhachHang == userId).FirstOrDefault();

            if (booking == null)
            {
                return NotFound();
            }

            if (booking.MaDichVu.HasValue)
            {
                booking.DichVu = _db.DichVus.Find(d => d.MaDichVu == booking.MaDichVu.Value).FirstOrDefault();
            }

            // Tính số tiền đã thanh toán từ bảng ThanhToan
            var payments = _db.ThanhToans.Find(t => t.MaDatLich == id).ToList();
            decimal totalPaid = payments.Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
            decimal remainingAmount = (booking.TongTien ?? 0) - totalPaid;

            if (remainingAmount <= 0)
            {
                return RedirectToAction("MyBookings");
            }

            ViewBag.Booking = booking;
            ViewBag.TotalPaid = totalPaid;
            ViewBag.RemainingAmount = remainingAmount;

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult PayRemaining(int id, string PhuongThucThanhToan, decimal SoTienThanhToan)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            int userId = (int)Session["UserId"];
            var booking = _db.DatLiches.Find(b => b.MaDatLich == id && b.MaKhachHang == userId).FirstOrDefault();

            if (booking == null)
            {
                return NotFound();
            }

            // Tính lại số tiền còn thiếu trực tiếp từ server để tránh sai lệch từ client
            var payments = _db.ThanhToans.Find(t => t.MaDatLich == id).ToList();
            decimal totalPaid = payments.Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
            decimal remainingAmount = (booking.TongTien ?? 0) - totalPaid;

            if (remainingAmount <= 0)
            {
                return RedirectToAction("MyBookings");
            }

            var lastPayment = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
            int nextMaThanhToan = (lastPayment != null ? lastPayment.MaThanhToan : 0) + 1;

            ThanhToan thanhToan = new ThanhToan
            {
                MaThanhToan = nextMaThanhToan,
                MaDatLich = id,
                SoTienThanhToan = remainingAmount,
                PhuongThuc = (string.IsNullOrWhiteSpace(PhuongThucThanhToan) ? "Chuyển khoản QR" : PhuongThucThanhToan) + " (Thanh toán phần còn lại)",
                NoiDungThanhToan = "HAMA LD" + id.ToString("D4") + " NOT 70%",
                NgayGiaoDich = DateTime.Now
            };

            _db.ThanhToans.InsertOne(thanhToan);

            // Đồng bộ tổng số tiền đã thanh toán lên bản ghi DatLich
            _db.DatLiches.UpdateOne(
                b => b.MaDatLich == id,
                Builders<DatLich>.Update.Set(b => b.SoTienDaCoc, totalPaid + remainingAmount)
            );

            return RedirectToAction("MyBookings");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult AddReview(int bookingId, int rating, string comment)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login", "Account");
            }

            int userId = (int)Session["UserId"];
            var booking = _db.DatLiches.Find(b => b.MaDatLich == bookingId && b.MaKhachHang == userId).FirstOrDefault();

            if (booking == null)
            {
                return NotFound();
            }

            if (booking.TrangThai != null && booking.TrangThai.Trim() == "Hoàn thành")
            {
                // Kiểm tra xem đã đánh giá chưa
                var existingReview = _db.DanhGias.Find(d => d.MaDatLich == bookingId).FirstOrDefault();
                if (existingReview == null)
                {
                    var lastReview = _db.DanhGias.Find(_ => true).SortByDescending(d => d.MaDanhGia).Limit(1).FirstOrDefault();
                    int nextMaDanhGia = (lastReview != null ? lastReview.MaDanhGia : 0) + 1;

                    var review = new DanhGia
                    {
                        MaDanhGia = nextMaDanhGia,
                        MaDatLich = bookingId,
                        MaKhachHang = userId,
                        SoSao = rating,
                        NoiDungBinhLuan = comment,
                        NgayGui = DateTime.Now
                    };
                    _db.DanhGias.InsertOne(review);
                }
            }

            return RedirectToAction("MyBookings");
        }

        [HttpGet]
        public ActionResult GetBookedSlots(string date, int? serviceId)
        {
            if (string.IsNullOrEmpty(date) || serviceId == null)
            {
                return Json(new { success = false, message = "Date and Service ID are required." });
            }

            try
            {
                DateTime parsedDate = DateTime.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                
                var dichVu = _db.DichVus.Find(d => d.MaDichVu == serviceId.Value).FirstOrDefault();
                if (dichVu == null) 
                {
                    return Json(new { success = false, message = "Service not found." });
                }
                
                int maxSlots = dichVu.GioiHanTho;

                // Đếm các lịch chụp đang hoạt động của RIÊNG dịch vụ này trong ngày được chọn
                // Lọc theo khoảng +-1 ngày để tránh lệch múi giờ UTC / Local trong MongoDB
                var rangeStart = parsedDate.Date.AddDays(-1);
                var rangeEnd = parsedDate.Date.AddDays(2);
                var candidateBookings = _db.DatLiches
                    .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == serviceId)
                    .ToList();

                var bookings = candidateBookings
                    .Where(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date)
                    .ToList();

                var bookedSlots = bookings.GroupBy(b => b.KhungGio)
                                         .Select(g => new { KhungGio = g.Key, Count = g.Count() })
                                         .ToList();

                // Lọc các khung giờ đã hết chỗ
                var fullyBookedSlots = bookedSlots.Where(s => s.Count >= maxSlots)
                                                  .Select(s => s.KhungGio)
                                                  .ToList();

                return Json(new { success = true, maxSlots = maxSlots, bookedSlots = bookedSlots, fullyBookedSlots = fullyBookedSlots });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpGet]
        public async System.Threading.Tasks.Task<ActionResult> CalculateTravelDistance(double? lat, double? lon, string address = null)
        {
            var result = await GoogleMapsDistanceService.CalculateAsync(lat, lon, address);
            if (!result.Success)
            {
                return Json(new
                {
                    success = false,
                    message = result.ErrorMessage,
                    provider = result.Provider,
                    destLat = result.DestLat,
                    destLon = result.DestLon
                });
            }

            return Json(new
            {
                success = true,
                distanceKm = result.DistanceKm,
                distanceMeters = result.DistanceMeters,
                distanceText = result.DistanceText,
                durationText = result.DurationText,
                destLat = result.DestLat,
                destLon = result.DestLon,
                resolvedAddress = result.ResolvedAddress,
                resolvedProvince = result.ResolvedProvince,
                resolvedDistrict = result.ResolvedDistrict,
                resolvedWard = result.ResolvedWard,
                resolvedStreet = result.ResolvedStreet,
                provider = result.Provider,
                usedGeminiAi = result.UsedGeminiAi,
                warning = result.Warning,
                quote = result.Quote == null ? null : new
                {
                    policyId = result.Quote.PolicyId,
                    fee = result.Quote.Fee,
                    locked = result.Quote.IsLockedOutOfRange,
                    ruleType = result.Quote.RuleType,
                    note = result.Quote.Note
                }
            });
        }
    }
}
