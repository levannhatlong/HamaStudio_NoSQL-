using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using HamaStudio.Helpers;
using HamaStudio.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Kiểm tra khung giờ trống, đặt lịch, thanh toán phần còn lại, hủy đơn và đánh giá.</summary>
    [Route("api/bookings")]
    [Tags("3. Đặt lịch & Thanh toán (Khách hàng)")]
    public class BookingsApiController : ApiBaseController
    {
        private static readonly string[] AllowedSlots = { "08:00", "10:00", "14:00", "16:00", "19:00" };

        public class CreateBookingRequest
        {
            /// <summary>Mã dịch vụ (gói chụp).</summary>
            [Required] public int MaDichVu { get; set; }
            /// <summary>Ngày chụp theo định dạng yyyy-MM-dd.</summary>
            [Required] public string NgayChup { get; set; }
            /// <summary>Khung giờ: 08:00, 10:00, 14:00, 16:00, 19:00.</summary>
            [Required] public string KhungGio { get; set; }
            /// <summary>Địa điểm chụp (hoặc "Chụp tại Hama Studio...").</summary>
            [Required] public string DiaDiem { get; set; }
            /// <summary>Số điện thoại liên hệ hợp lệ của Việt Nam.</summary>
            [Required] public string SoDienThoai { get; set; }
            public string GhiChu { get; set; }
            /// <summary>Danh sách mã dịch vụ bổ sung (tùy chọn).</summary>
            public List<int> AddonIds { get; set; }
            /// <summary>Khoảng cách di chuyển (km) tính từ Hama Studio Đà Nẵng (tùy chọn).</summary>
            public int? KhoangCachKm { get; set; }
            /// <summary>Đánh dấu chưa chốt phí phụ thu di chuyển (tự động bật nếu KhoangCachKm &gt; 200).</summary>
            public bool ChuaChotPhiDiChuyen { get; set; } = false;
            /// <summary>Phí di chuyển (VNĐ; tự tính theo pol_travel_200km_v5 nếu truyền KhoangCachKm).</summary>
            public decimal PhiDiChuyen { get; set; } = 0;
            /// <summary>Khoảng cách một chiều đã đo (km); bắt buộc với địa điểm ngoài studio.</summary>
            public int? QuangDuongKm { get; set; }
            /// <summary>Đặt lịch chụp tại Hama Studio.</summary>
            public bool ChupTaiStudio { get; set; }
            /// <summary>Khách đã xác nhận khoản phí di chuyển.</summary>
            public bool DaXacNhanPhiDiChuyen { get; set; }
            /// <summary>Mức phí di chuyển mà khách đã xác nhận.</summary>
            public decimal PhiDiChuyenDaXacNhan { get; set; }
            /// <summary>DatCoc (30%) hoặc ThanhToanHet (100%).</summary>
            public string HinhThucThanhToan { get; set; } = "DatCoc";
            public string PhuongThucThanhToan { get; set; } = "Chuyển khoản QR";
        }

        public class PayRemainingRequest
        {
            public string PhuongThucThanhToan { get; set; } = "Chuyển khoản QR";
        }

        public class ReviewRequest
        {
            [Range(1, 5)] public int Rating { get; set; }
            public string Comment { get; set; }
        }

        /// <summary>Tính khoảng cách lái xe ô tô (Định tuyến đường bộ đa máy chủ OSM + Gemini AI chuẩn hóa địa chỉ) và báo giá phí di chuyển pol_travel_200km_v5.</summary>
        [HttpGet("travel-distance")]
        [AllowAnonymous]
        public async System.Threading.Tasks.Task<IActionResult> CalculateTravelDistance([FromQuery] double? lat, [FromQuery] double? lon, [FromQuery] string address = null)
        {
            var result = await GoogleMapsDistanceService.CalculateAsync(lat, lon, address);
            if (!result.Success)
                return Ok(new { success = false, message = result.ErrorMessage, provider = result.Provider, destLat = result.DestLat, destLon = result.DestLon });

            return Ok(new
            {
                success = true,
                distanceKm = result.DistanceKm,
                distanceMeters = result.DistanceMeters,
                distanceText = result.DistanceText,
                durationText = result.DurationText,
                destLat = result.DestLat,
                destLon = result.DestLon,
                resolvedAddress = result.ResolvedAddress,
                provider = result.Provider,
                usedGeminiAi = result.UsedGeminiAi,
                warning = result.Warning,
                quote = result.Quote
            });
        }

        /// <summary>Kiểm tra các khung giờ còn trống / đã kín của một gói chụp theo ngày.</summary>
        [HttpGet("slots")]
        [AllowAnonymous]
        public IActionResult GetBookedSlots([FromQuery] string date, [FromQuery] int serviceId)
        {
            if (string.IsNullOrWhiteSpace(date) || !DateTime.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
                return BadRequest(new { success = false, message = "Tham số date phải theo định dạng yyyy-MM-dd." });

            var dv = _db.DichVus.Find(d => d.MaDichVu == serviceId).FirstOrDefault();
            if (dv == null) return NotFound(new { success = false, message = "Không tìm thấy gói dịch vụ." });

            int maxSlots = dv.GioiHanTho > 0 ? dv.GioiHanTho : 1;
            var rangeStart = parsedDate.Date.AddDays(-1);
            var rangeEnd = parsedDate.Date.AddDays(2);

            var bookings = _db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == serviceId)
                .ToList()
                .Where(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date)
                .ToList();

            var bookedSlots = bookings.GroupBy(b => b.KhungGio).Select(g => new { khungGio = g.Key, count = g.Count() }).ToList();
            var fullyBooked = bookedSlots.Where(s => s.count >= maxSlots).Select(s => s.khungGio).ToList();
            var available = AllowedSlots.Where(s => !fullyBooked.Contains(s)).ToList();

            return Ok(new { success = true, date = parsedDate.ToString("yyyy-MM-dd"), serviceId, maxSlots, bookedSlots, fullyBookedSlots = fullyBooked, availableSlots = available });
        }

        /// <summary>Lấy danh sách lịch đã đặt của khách hàng đang đăng nhập.</summary>
        [HttpGet("my")]
        [Authorize(Roles = "Customer")]
        public IActionResult GetMyBookings()
        {
            int userId = CurrentUserId;
            var bookings = _db.DatLiches.Find(b => b.MaKhachHang == userId).SortByDescending(b => b.NgayHeThongGhiNhan).ToList();
            var dvIds = bookings.Where(b => b.MaDichVu.HasValue).Select(b => b.MaDichVu.Value).Distinct().ToList();
            var dvDict = dvIds.Any() ? _db.DichVus.Find(d => dvIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu) : new Dictionary<int, DichVu>();
            var bIds = bookings.Select(b => (int?)b.MaDatLich).ToList();
            var payments = bIds.Any() ? _db.ThanhToans.Find(t => bIds.Contains(t.MaDatLich)).ToList() : new List<ThanhToan>();
            var reviews = bIds.Any() ? _db.DanhGias.Find(r => bIds.Contains(r.MaDatLich)).ToList() : new List<DanhGia>();

            var data = bookings.Select(b =>
            {
                var bPay = payments.Where(t => t.MaDatLich == b.MaDatLich).ToList();
                decimal paid = bPay.Sum(t => t.SoTienThanhToan);
                decimal total = b.TongTien ?? 0;
                return new
                {
                    b.MaDatLich,
                    b.MaDichVu,
                    TenDichVu = (b.MaDichVu.HasValue && dvDict.TryGetValue(b.MaDichVu.Value, out var dv)) ? dv.TenDichVu : null,
                    NgayChup = b.NgayChup.ToString("yyyy-MM-dd"),
                    b.KhungGio,
                    b.DiaDiem,
                    b.GhiChu,
                    b.TrangThai,
                    TongTien = total,
                    SoTienDaThanhToan = paid > 0 ? paid : (b.SoTienDaCoc ?? 0),
                    ConLai = Math.Max(0, total - (paid > 0 ? paid : (b.SoTienDaCoc ?? 0))),
                    ChuaChotPhiDiChuyen = b.ChuaChotPhiDiChuyen || (!string.IsNullOrEmpty(b.GhiChu) && b.GhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) >= 0),
                    b.KhoangCachKm,
                    CanhBao = (b.ChuaChotPhiDiChuyen || (!string.IsNullOrEmpty(b.GhiChu) && b.GhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) >= 0)) ? TravelFeePolicy.ContactStudioWarningText : null,
                    GhiChuPhiDiChuyen = (b.ChuaChotPhiDiChuyen || (!string.IsNullOrEmpty(b.GhiChu) && b.GhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) >= 0)) ? TravelFeePolicy.UnconfirmedNoteText : null,
                    b.LinkAnhBanGiao,
                    b.NgayHeThongGhiNhan,
                    DaDanhGia = reviews.Any(r => r.MaDatLich == b.MaDatLich)
                };
            });

            return Ok(new { success = true, data });
        }

        /// <summary>Tạo lịch đặt chụp mới cho khách hàng đang đăng nhập.</summary>
        [HttpPost]
        [Authorize(Roles = "Customer")]
        public IActionResult CreateBooking([FromBody] CreateBookingRequest req)
        {
            if (req == null) return BadRequest(new { success = false, message = "Dữ liệu đặt lịch không hợp lệ." });

            var dv = _db.DichVus.Find(d => d.MaDichVu == req.MaDichVu).FirstOrDefault();
            if (dv == null) return NotFound(new { success = false, message = "Dịch vụ không tồn tại." });

            if (!DateTime.TryParseExact((req.NgayChup ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
                return BadRequest(new { success = false, message = "Ngày chụp phải theo định dạng yyyy-MM-dd." });
            if (parsedDate.Date < DateTime.Today)
                return BadRequest(new { success = false, message = "Không thể đặt lịch cho ngày trong quá khứ." });

            string slot = (req.KhungGio ?? "").Trim();
            if (!AllowedSlots.Contains(slot))
                return BadRequest(new { success = false, message = "Khung giờ không hợp lệ (chỉ chấp nhận: 08:00, 10:00, 14:00, 16:00, 19:00)." });

            if (string.IsNullOrWhiteSpace(req.DiaDiem))
                return BadRequest(new { success = false, message = "Vui lòng nhập địa điểm chụp." });

            if (!PhoneValidator.NormalizeAndValidate(req.SoDienThoai, true, out string cleanPhone, out string phoneErr))
                return BadRequest(new { success = false, message = phoneErr });

            if (!req.ChupTaiStudio && !req.QuangDuongKm.HasValue)
                return BadRequest(new { success = false, message = "Vui lòng đo khoảng cách trước khi đặt lịch." });

            int travelDistanceKm = req.ChupTaiStudio ? 0 : req.QuangDuongKm.GetValueOrDefault();
            if (travelDistanceKm < 0)
                return BadRequest(new { success = false, message = "Khoảng cách di chuyển không hợp lệ." });
            bool requiresSeparateAgreement = !req.ChupTaiStudio &&
                TravelFeeConfirmation.RequiresSeparateAgreement(travelDistanceKm);

            int maxSlots = dv.GioiHanTho > 0 ? dv.GioiHanTho : 1;
            var rangeStart = parsedDate.Date.AddDays(-1);
            var rangeEnd = parsedDate.Date.AddDays(2);
            int existingCount = _db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == req.MaDichVu && b.KhungGio == slot)
                .ToList()
                .Count(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date);
            if (existingCount >= maxSlots)
                return Conflict(new { success = false, message = $"Khung giờ {slot} ngày {parsedDate:dd/MM/yyyy} đã kín lịch." });

            var addons = (req.AddonIds != null && req.AddonIds.Any())
                ? _db.DichVuBoSungs.Find(a => a.MaDichVu == req.MaDichVu && req.AddonIds.Contains(a.MaDVBS)).ToList()
                : new List<DichVuBoSung>();

            decimal travelFee;
            bool isTravelFeePending = req.ChuaChotPhiDiChuyen;
            if (req.KhoangCachKm.HasValue)
            {
                var quote = TravelFeePolicy.Calculate(req.KhoangCachKm.Value);
                travelFee = quote.Fee;
                if (quote.IsLockedOutOfRange) isTravelFeePending = true;
            }
            else
            {
                travelFee = isTravelFeePending ? 0m : (req.PhiDiChuyen > 0 ? Math.Round(req.PhiDiChuyen) : 0m);
            }

            string finalNote = (req.GhiChu ?? "").Trim();
            if (isTravelFeePending && finalNote.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) < 0)
            {
                finalNote = string.IsNullOrEmpty(finalNote)
                    ? "[" + TravelFeePolicy.UnconfirmedNoteText + "]"
                    : finalNote + "\n[" + TravelFeePolicy.UnconfirmedNoteText + "]";
            }

            decimal tongTien = dv.GiaTien + addons.Sum(a => a.GiaTien) + travelFee;
            bool isFull = string.Equals(req.HinhThucThanhToan, "ThanhToanHet", StringComparison.OrdinalIgnoreCase);
            decimal soTienCoc = isFull ? tongTien : Math.Round(tongTien * 0.3m);

            int userId = CurrentUserId;
            _db.KhachHangs.UpdateOne(k => k.MaKhachHang == userId, Builders<KhachHang>.Update.Set(k => k.SoDienThoai, cleanPhone));

            var lastB = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
            int nextBId = (lastB != null ? lastB.MaDatLich : 0) + 1;

            var datLich = new DatLich
            {
                MaDatLich = nextBId,
                MaKhachHang = userId,
                MaDichVu = req.MaDichVu,
                NgayChup = parsedDate,
                KhungGio = slot,
                DiaDiem = req.DiaDiem.Trim(),
                GhiChu = finalNote,
                TrangThai = "Chờ xác nhận",
                TongTien = tongTien,
                PhiDiChuyen = travelFee,
                QuangDuongKm = travelDistanceKm,
                CanThoaThuanPhiDiChuyenRieng = requiresSeparateAgreement,
                DaXacNhanPhiDiChuyen = travelFee > TravelFeeConfirmation.Threshold && req.DaXacNhanPhiDiChuyen,
                PhiDiChuyenDaXacNhan = travelFee > TravelFeeConfirmation.Threshold ? travelFee : (decimal?)null,
                NgayXacNhanPhiDiChuyen = travelFee > TravelFeeConfirmation.Threshold ? DateTime.Now : (DateTime?)null,
                SoTienDaCoc = soTienCoc,
                ChuaChotPhiDiChuyen = isTravelFeePending,
                KhoangCachKm = req.KhoangCachKm,
                NgayHeThongGhiNhan = DateTime.Now
            };
            _db.DatLiches.InsertOne(datLich);

            var lastP = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
            int nextPId = (lastP != null ? lastP.MaThanhToan : 0) + 1;
            string method = string.IsNullOrWhiteSpace(req.PhuongThucThanhToan) ? "Chuyển khoản QR" : req.PhuongThucThanhToan.Trim();
            _db.ThanhToans.InsertOne(new ThanhToan
            {
                MaThanhToan = nextPId,
                MaDatLich = nextBId,
                SoTienThanhToan = soTienCoc,
                PhuongThuc = method + " (" + (isFull ? "Thanh toán 100%" : "Cọc trước 30%") + ")",
                NoiDungThanhToan = "HAMA LD" + nextBId.ToString("D4") + " " + (isFull ? "FULL 100%" : "COC 30%"),
                NgayGiaoDich = DateTime.Now
            });

            return StatusCode(201, new
            {
                success = true,
                maDatLich = nextBId,
                maCode = "LD" + nextBId.ToString("D4"),
                tongTien,
                soTienDaCoc = soTienCoc,
                phiDiChuyen = travelFee,
                chuaChotPhiDiChuyen = isTravelFeePending,
                canhBao = isTravelFeePending ? TravelFeePolicy.ContactStudioWarningText : null,
                ghiChuPhiDiChuyen = isTravelFeePending ? TravelFeePolicy.UnconfirmedNoteText : null,
                trangThai = datLich.TrangThai
            });
        }

        /// <summary>Hủy một đơn đặt lịch của khách hàng đang đăng nhập.</summary>
        [HttpPost("{id:int}/cancel")]
        [Authorize(Roles = "Customer")]
        public IActionResult CancelBooking(int id)
        {
            var b = _db.DatLiches.Find(x => x.MaDatLich == id && x.MaKhachHang == CurrentUserId).FirstOrDefault();
            if (b == null) return NotFound(new { success = false, message = "Không tìm thấy đơn đặt lịch." });

            string st = (b.TrangThai ?? "").Trim();
            if (st != "Chờ xác nhận" && st != "Đã xác nhận" && st != "Đã đặt cọc")
                return BadRequest(new { success = false, message = "Đơn ở trạng thái '" + st + "' không thể hủy." });

            _db.DatLiches.UpdateOne(x => x.MaDatLich == id, Builders<DatLich>.Update.Set(x => x.TrangThai, "Đã hủy"));
            return Ok(new { success = true, message = "Đã hủy đơn đặt lịch #" + id + "." });
        }

        /// <summary>Thanh toán toàn bộ phần tiền còn lại của một đơn đặt lịch.</summary>
        [HttpPost("{id:int}/pay-remaining")]
        [Authorize(Roles = "Customer")]
        public IActionResult PayRemaining(int id, [FromBody] PayRemainingRequest req)
        {
            var b = _db.DatLiches.Find(x => x.MaDatLich == id && x.MaKhachHang == CurrentUserId).FirstOrDefault();
            if (b == null) return NotFound(new { success = false, message = "Không tìm thấy đơn đặt lịch." });

            var payments = _db.ThanhToans.Find(t => t.MaDatLich == id).ToList();
            decimal totalPaid = payments.Sum(t => t.SoTienThanhToan);
            decimal remaining = (b.TongTien ?? 0) - totalPaid;
            if (remaining <= 0)
                return BadRequest(new { success = false, message = "Đơn đặt lịch này đã được thanh toán đủ." });

            var lastP = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
            int nextPId = (lastP != null ? lastP.MaThanhToan : 0) + 1;
            string method = string.IsNullOrWhiteSpace(req?.PhuongThucThanhToan) ? "Chuyển khoản QR" : req.PhuongThucThanhToan.Trim();

            _db.ThanhToans.InsertOne(new ThanhToan
            {
                MaThanhToan = nextPId,
                MaDatLich = id,
                SoTienThanhToan = remaining,
                PhuongThuc = method + " (Thanh toán phần còn lại)",
                NoiDungThanhToan = "HAMA LD" + id.ToString("D4") + " NOT 70%",
                NgayGiaoDich = DateTime.Now
            });
            _db.DatLiches.UpdateOne(x => x.MaDatLich == id, Builders<DatLich>.Update.Set(x => x.SoTienDaCoc, totalPaid + remaining));

            return Ok(new { success = true, paidNow = remaining, totalPaid = totalPaid + remaining });
        }

        /// <summary>Gửi đánh giá (1–5 sao) cho đơn đặt lịch đã hoàn thành.</summary>
        [HttpPost("{id:int}/review")]
        [Authorize(Roles = "Customer")]
        public IActionResult AddReview(int id, [FromBody] ReviewRequest req)
        {
            if (req == null || req.Rating < 1 || req.Rating > 5)
                return BadRequest(new { success = false, message = "Số sao đánh giá phải từ 1 đến 5." });

            var b = _db.DatLiches.Find(x => x.MaDatLich == id && x.MaKhachHang == CurrentUserId).FirstOrDefault();
            if (b == null) return NotFound(new { success = false, message = "Không tìm thấy đơn đặt lịch." });
            if ((b.TrangThai ?? "").Trim() != "Hoàn thành")
                return BadRequest(new { success = false, message = "Chỉ có thể đánh giá đơn đã hoàn thành." });
            if (_db.DanhGias.Find(r => r.MaDatLich == id).Any())
                return Conflict(new { success = false, message = "Bạn đã đánh giá đơn đặt lịch này rồi." });

            var lastR = _db.DanhGias.Find(_ => true).SortByDescending(r => r.MaDanhGia).Limit(1).FirstOrDefault();
            int nextId = (lastR != null ? lastR.MaDanhGia : 0) + 1;

            _db.DanhGias.InsertOne(new DanhGia
            {
                MaDanhGia = nextId,
                MaDatLich = id,
                MaKhachHang = CurrentUserId,
                SoSao = req.Rating,
                NoiDungBinhLuan = (req.Comment ?? "").Trim(),
                NgayGui = DateTime.Now
            });

            return StatusCode(201, new { success = true, maDanhGia = nextId, message = "Cảm ơn bạn đã đánh giá!" });
        }
    }
}
