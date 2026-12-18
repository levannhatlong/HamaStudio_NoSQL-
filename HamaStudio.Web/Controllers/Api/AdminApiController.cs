using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HamaStudio.Helpers;
using HamaStudio.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Quản trị toàn hệ thống: thống kê, lịch đặt, nhập lịch thủ công, khách hàng, dịch vụ, portfolio, liên hệ &amp; Chat box.</summary>
    [Route("api/admin")]
    [Authorize(Roles = "Admin")]
    [Tags("5. Quản trị (Admin)")]
    public class AdminApiController : ApiBaseController
    {
        private readonly IWebHostEnvironment _env;

        public AdminApiController(IWebHostEnvironment env)
        {
            _env = env;
        }

        public class UpdateBookingStatusRequest
        {
            [Required] public string TrangThai { get; set; }
            public string LinkAnhBanGiao { get; set; }
        }

        public class ManualBookingRequest
        {
            [Required] public string TenKhachHang { get; set; }
            [Required] public string SoDienThoai { get; set; }
            public string Email { get; set; }
            [Required] public int MaDichVu { get; set; }
            /// <summary>yyyy-MM-dd</summary>
            [Required] public string NgayChup { get; set; }
            /// <summary>08:00, 10:00, 14:00, 16:00, 19:00</summary>
            [Required] public string KhungGio { get; set; }
            [Required] public string DiaDiem { get; set; }
            public string GhiChu { get; set; }
            public List<int> AddonIds { get; set; }
            public decimal PhiDiChuyen { get; set; } = 0;
            /// <summary>DatCoc | ThanhToanHet | ChuaThanhToan</summary>
            public string HinhThucThanhToan { get; set; } = "DatCoc";
            public string PhuongThucThanhToan { get; set; } = "Tiền mặt tại studio";
            /// <summary>Đã xác nhận | Đã đặt cọc | Chờ xác nhận</summary>
            public string TrangThai { get; set; } = "Đã xác nhận";
            public bool GuiEmailXacNhan { get; set; } = false;
        }

        public class UpdateStatusRequest
        {
            [Required] public string TrangThai { get; set; }
        }

        public class ServiceUpsertRequest
        {
            [Required] public string TenDichVu { get; set; }
            [Range(0, double.MaxValue)] public decimal GiaTien { get; set; }
            [Range(1, 100)] public int GioiHanTho { get; set; } = 1;
            public string MoTa { get; set; }
            public string LinkAnhDaiDien { get; set; }
            public int MaDanhMuc { get; set; }
        }

        public class AddonUpsertRequest
        {
            [Required] public string TenDVBS { get; set; }
            public string MoTa { get; set; }
            [Range(0, double.MaxValue)] public decimal GiaTien { get; set; }
            [Required] public int MaDichVu { get; set; }
        }

        public class TakeoverRequest
        {
            public bool Takeover { get; set; }
        }

        public class AdminReplyRequest
        {
            [Required] public string Message { get; set; }
        }

        // ───────── THỐNG KÊ TỔNG QUAN ─────────
        /// <summary>Thống kê tổng quan &amp; doanh thu theo năm / tháng / khoảng ngày.</summary>
        [HttpGet("dashboard")]
        public IActionResult GetDashboard([FromQuery] int? year = null, [FromQuery] int? month = null, [FromQuery] string from = null, [FromQuery] string to = null)
        {
            int y = year ?? DateTime.Now.Year;
            var allPayments = _db.ThanhToans.Find(_ => true).ToList();
            var allBookings = _db.DatLiches.Find(_ => true).ToList();
            var allReviews = _db.DanhGias.Find(_ => true).ToList();
            var dvMap = _db.DichVus.Find(_ => true).ToList().ToDictionary(d => d.MaDichVu, d => d.TenDichVu);

            DateTime? df = DateTime.TryParse(from, out var d1) ? d1.Date : (DateTime?)null;
            DateTime? dt = DateTime.TryParse(to, out var d2) ? d2.Date.AddDays(1).AddSeconds(-1) : (DateTime?)null;

            IEnumerable<ThanhToan> filteredPay = allPayments.Where(t => t.NgayGiaoDich.HasValue);
            IEnumerable<DatLich> filteredBookings = allBookings.Where(b => b.NgayHeThongGhiNhan.HasValue);

            if (df.HasValue && dt.HasValue)
            {
                filteredPay = filteredPay.Where(t => t.NgayGiaoDich.Value >= df.Value && t.NgayGiaoDich.Value <= dt.Value);
                filteredBookings = filteredBookings.Where(b => b.NgayHeThongGhiNhan.Value >= df.Value && b.NgayHeThongGhiNhan.Value <= dt.Value);
            }
            else if (month.HasValue)
            {
                filteredPay = filteredPay.Where(t => t.NgayGiaoDich.Value.Year == y && t.NgayGiaoDich.Value.Month == month.Value);
                filteredBookings = filteredBookings.Where(b => b.NgayHeThongGhiNhan.Value.Year == y && b.NgayHeThongGhiNhan.Value.Month == month.Value);
            }
            else
            {
                filteredPay = filteredPay.Where(t => t.NgayGiaoDich.Value.Year == y);
                filteredBookings = filteredBookings.Where(b => b.NgayHeThongGhiNhan.Value.Year == y);
            }

            var payList = filteredPay.ToList();
            var bookList = filteredBookings.ToList();

            var monthly = Enumerable.Range(1, 12).Select(m => new
            {
                thang = m,
                doanhThu = allPayments.Where(t => t.NgayGiaoDich.HasValue && t.NgayGiaoDich.Value.Year == y && t.NgayGiaoDich.Value.Month == m).Sum(t => t.SoTienThanhToan)
            }).ToList();

            var byService = bookList
                .Where(b => b.TrangThai != "Đã hủy" && b.MaDichVu.HasValue)
                .GroupBy(b => b.MaDichVu.Value)
                .Select(g => new
                {
                    maDichVu = g.Key,
                    tenDichVu = dvMap.TryGetValue(g.Key, out var n) ? n : "N/A",
                    soDon = g.Count(),
                    tongTien = g.Sum(x => x.TongTien ?? 0)
                })
                .OrderByDescending(x => x.tongTien)
                .ToList();

            return Ok(new
            {
                success = true,
                tongKhachHang = (int)_db.KhachHangs.CountDocuments(_ => true),
                tongDatLichToanHeThong = allBookings.Count,
                choXacNhan = allBookings.Count(b => b.TrangThai == "Chờ xác nhận"),
                doanhThuKyLoc = payList.Sum(p => p.SoTienThanhToan),
                soDonKyLoc = bookList.Count,
                soDonHuyKyLoc = bookList.Count(b => b.TrangThai == "Đã hủy"),
                danhGiaTrungBinh = allReviews.Any() ? Math.Round(allReviews.Average(r => (double)(r.SoSao ?? 0)), 2) : 0,
                doanhThuTheoThang = monthly,
                doanhThuTheoDichVu = byService
            });
        }

        // ───────── QUẢN LÝ LỊCH ĐẶT ─────────
        /// <summary>Danh sách lịch đặt (status: chua_xac_nhan | da_xac_nhan | hoan_thanh | bỏ trống = tất cả).</summary>
        [HttpGet("bookings")]
        public IActionResult GetBookings([FromQuery] string status = null)
        {
            var fb = Builders<DatLich>.Filter;
            var filter = fb.Empty;
            if (status == "chua_xac_nhan") filter = fb.Eq(d => d.TrangThai, "Chờ xác nhận");
            else if (status == "da_xac_nhan") filter = fb.In(d => d.TrangThai, new[] { "Đã xác nhận", "Đã đặt cọc" });
            else if (status == "hoan_thanh") filter = fb.Eq(d => d.TrangThai, "Hoàn thành");

            var bookings = _db.DatLiches.Find(filter).SortByDescending(d => d.NgayHeThongGhiNhan).ToList();
            var khIds = bookings.Where(d => d.MaKhachHang.HasValue).Select(d => d.MaKhachHang.Value).Distinct().ToList();
            var khDict = khIds.Any() ? _db.KhachHangs.Find(k => khIds.Contains(k.MaKhachHang)).ToList().ToDictionary(k => k.MaKhachHang) : new Dictionary<int, KhachHang>();
            var dvIds = bookings.Where(d => d.MaDichVu.HasValue).Select(d => d.MaDichVu.Value).Distinct().ToList();
            var dvDict = dvIds.Any() ? _db.DichVus.Find(d => dvIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu) : new Dictionary<int, DichVu>();

            var data = bookings.Select(d =>
            {
                KhachHang kh = null;
                if (d.MaKhachHang.HasValue) khDict.TryGetValue(d.MaKhachHang.Value, out kh);
                bool isExternal = d.LaKhachNgoai || (!d.MaKhachHang.HasValue && !string.IsNullOrWhiteSpace(d.TenKhachNgoai));
                bool chuaChotPhi = d.ChuaChotPhiDiChuyen ||
                    (!string.IsNullOrEmpty(d.GhiChu) && d.GhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) >= 0);
                return new
                {
                    d.MaDatLich,
                    KhachHang = kh != null ? kh.HoTen : (!string.IsNullOrWhiteSpace(d.TenKhachNgoai) ? d.TenKhachNgoai : "N/A"),
                    SoDienThoai = kh != null ? kh.SoDienThoai : (d.SoDienThoaiKhachNgoai ?? ""),
                    LaKhachNgoai = isExternal,
                    ChuaChotPhiDiChuyen = chuaChotPhi,
                    d.KhoangCachKm,
                    GhiChuPhiDiChuyen = chuaChotPhi ? TravelFeePolicy.UnconfirmedNoteText : null,
                    d.MaDichVu,
                    DichVu = (d.MaDichVu.HasValue && dvDict.TryGetValue(d.MaDichVu.Value, out var dv)) ? dv.TenDichVu : "N/A",
                    NgayChup = d.NgayChup.ToString("yyyy-MM-dd"),
                    d.KhungGio,
                    d.DiaDiem,
                    TongTien = d.TongTien ?? 0,
                    SoTienDaCoc = d.SoTienDaCoc ?? 0,
                    d.TrangThai,
                    d.GhiChu,
                    d.LinkAnhBanGiao,
                    d.NgayHeThongGhiNhan
                };
            });

            return Ok(new { success = true, data });
        }

        /// <summary>Nhập lịch thủ công cho khách hàng ngoài hệ thống.</summary>
        [HttpPost("bookings/manual")]
        public IActionResult CreateManualBooking([FromBody] ManualBookingRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.TenKhachHang) || req.TenKhachHang.Trim().Length < 2)
                return BadRequest(new { success = false, message = "Vui lòng nhập họ tên khách hàng (tối thiểu 2 ký tự)." });

            if (!PhoneValidator.NormalizeAndValidate(req.SoDienThoai, true, out string cleanPhone, out string phoneErr))
                return BadRequest(new { success = false, message = phoneErr });

            var dv = _db.DichVus.Find(d => d.MaDichVu == req.MaDichVu).FirstOrDefault();
            if (dv == null) return NotFound(new { success = false, message = "Gói chụp không tồn tại." });

            if (!DateTime.TryParseExact((req.NgayChup ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
                return BadRequest(new { success = false, message = "Ngày chụp phải theo định dạng yyyy-MM-dd." });

            var allowedSlots = new[] { "08:00", "10:00", "14:00", "16:00", "19:00" };
            string slot = (req.KhungGio ?? "").Trim();
            if (!allowedSlots.Contains(slot))
                return BadRequest(new { success = false, message = "Khung giờ không hợp lệ." });

            if (string.IsNullOrWhiteSpace(req.DiaDiem))
                return BadRequest(new { success = false, message = "Vui lòng nhập địa điểm chụp." });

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

            decimal travelFee = req.PhiDiChuyen > 0 ? Math.Round(req.PhiDiChuyen) : 0m;
            decimal tongTien = dv.GiaTien + addons.Sum(a => a.GiaTien) + travelFee;

            string payMode = (req.HinhThucThanhToan ?? "DatCoc").Trim();
            decimal soTienCoc = payMode == "ThanhToanHet" ? tongTien : (payMode == "ChuaThanhToan" ? 0m : Math.Round(tongTien * 0.3m));
            var allowedStatuses = new[] { "Chờ xác nhận", "Đã xác nhận", "Đã đặt cọc" };
            string status = allowedStatuses.Contains((req.TrangThai ?? "").Trim()) ? req.TrangThai.Trim() : "Đã xác nhận";

            var lastB = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
            int nextBId = (lastB != null ? lastB.MaDatLich : 0) + 1;

            var dl = new DatLich
            {
                MaDatLich = nextBId,
                MaKhachHang = null,
                LaKhachNgoai = true,
                TenKhachNgoai = req.TenKhachHang.Trim(),
                SoDienThoaiKhachNgoai = cleanPhone,
                EmailKhachNgoai = (req.Email ?? "").Trim(),
                MaDichVu = req.MaDichVu,
                NgayChup = parsedDate,
                KhungGio = slot,
                DiaDiem = req.DiaDiem.Trim(),
                GhiChu = (req.GhiChu ?? "").Trim(),
                TrangThai = status,
                TongTien = tongTien,
                SoTienDaCoc = soTienCoc,
                NgayHeThongGhiNhan = DateTime.Now
            };
            _db.DatLiches.InsertOne(dl);

            if (soTienCoc > 0)
            {
                var lastP = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
                int nextPId = (lastP != null ? lastP.MaThanhToan : 0) + 1;
                string method = string.IsNullOrWhiteSpace(req.PhuongThucThanhToan) ? "Tiền mặt tại studio" : req.PhuongThucThanhToan.Trim();
                _db.ThanhToans.InsertOne(new ThanhToan
                {
                    MaThanhToan = nextPId,
                    MaDatLich = nextBId,
                    SoTienThanhToan = soTienCoc,
                    PhuongThuc = method + " (Admin ghi nhận)",
                    NoiDungThanhToan = "HAMA LD" + nextBId.ToString("D4"),
                    NgayGiaoDich = DateTime.Now
                });
            }

            return StatusCode(201, new { success = true, maDatLich = nextBId, maCode = "LD" + nextBId.ToString("D4"), tongTien, soTienDaCoc = soTienCoc, trangThai = status });
        }

        /// <summary>Cập nhật trạng thái đơn đặt lịch và/hoặc gắn link ảnh bàn giao.</summary>
        [HttpPatch("bookings/{id:int}/status")]
        public IActionResult UpdateBookingStatus(int id, [FromBody] UpdateBookingStatusRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.TrangThai))
                return BadRequest(new { success = false, message = "Thiếu trạng thái mới." });

            var update = Builders<DatLich>.Update.Set(d => d.TrangThai, req.TrangThai.Trim());
            if (req.LinkAnhBanGiao != null)
                update = update.Set(d => d.LinkAnhBanGiao, req.LinkAnhBanGiao.Trim());

            var res = _db.DatLiches.UpdateOne(d => d.MaDatLich == id, update);
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy đơn đặt lịch." });
            return Ok(new { success = true });
        }

        /// <summary>Gửi email nhắc lịch chụp cho khách hàng (hỗ trợ cả khách có tài khoản và khách ngoài hệ thống).</summary>
        [HttpPost("bookings/{id:int}/remind")]
        public IActionResult SendReminder(int id)
        {
            var booking = _db.DatLiches.Find(b => b.MaDatLich == id).FirstOrDefault();
            if (booking == null) return NotFound(new { success = false, message = "Không tìm thấy đơn đặt lịch." });

            var kh = booking.MaKhachHang.HasValue ? _db.KhachHangs.Find(k => k.MaKhachHang == booking.MaKhachHang.Value).FirstOrDefault() : null;
            string email = !string.IsNullOrWhiteSpace(kh?.Email) ? kh.Email : (booking.EmailKhachNgoai ?? "").Trim();
            string name = !string.IsNullOrWhiteSpace(kh?.HoTen) ? kh.HoTen : (!string.IsNullOrWhiteSpace(booking.TenKhachNgoai) ? booking.TenKhachNgoai : "Quý khách");
            if (string.IsNullOrWhiteSpace(email))
                return BadRequest(new { success = false, message = "Khách hàng chưa cập nhật địa chỉ Email." });

            var dv = booking.MaDichVu.HasValue ? _db.DichVus.Find(d => d.MaDichVu == booking.MaDichVu.Value).FirstOrDefault() : null;
            bool sent = EmailHelper.SendReminderEmail(email, name, dv?.TenDichVu ?? ("Gói #" + booking.MaDichVu), booking.NgayChup.ToString("dd/MM/yyyy"), booking.KhungGio, booking.DiaDiem, out string err);
            return sent ? Ok(new { success = true, message = "Đã gửi email nhắc lịch đến " + email }) : StatusCode(500, new { success = false, message = err });
        }

        // ───────── KHÁCH HÀNG ─────────
        /// <summary>Danh sách khách hàng kèm số lịch đặt.</summary>
        [HttpGet("customers")]
        public IActionResult GetCustomers()
        {
            var list = _db.KhachHangs.Find(_ => true).ToList();
            var counts = _db.DatLiches.Find(_ => true).ToList()
                .Where(d => d.MaKhachHang.HasValue)
                .GroupBy(d => d.MaKhachHang.Value)
                .ToDictionary(g => g.Key, g => g.Count());

            return Ok(new
            {
                success = true,
                data = list.Select(k => new
                {
                    k.MaKhachHang,
                    k.HoTen,
                    k.TenDangNhap,
                    k.Email,
                    k.SoDienThoai,
                    k.GioiTinh,
                    k.DiaChi,
                    k.TrangThai,
                    k.NgayDangKy,
                    SoLichDat = counts.TryGetValue(k.MaKhachHang, out int c) ? c : 0
                })
            });
        }

        /// <summary>Khóa hoặc mở khóa tài khoản khách hàng ("Hoạt động" | "Khóa").</summary>
        [HttpPatch("customers/{id:int}/status")]
        public IActionResult UpdateCustomerStatus(int id, [FromBody] UpdateStatusRequest req)
        {
            var res = _db.KhachHangs.UpdateOne(k => k.MaKhachHang == id, Builders<KhachHang>.Update.Set(k => k.TrangThai, req?.TrangThai ?? "Hoạt động"));
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy khách hàng." });
            return Ok(new { success = true });
        }

        // ───────── DỊCH VỤ & DỊCH VỤ BỔ SUNG ─────────
        /// <summary>Thêm gói dịch vụ mới.</summary>
        [HttpPost("services")]
        public IActionResult CreateService([FromBody] ServiceUpsertRequest req)
        {
            var last = _db.DichVus.Find(_ => true).SortByDescending(d => d.MaDichVu).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaDichVu : 0) + 1;
            var dv = new DichVu
            {
                MaDichVu = nextId,
                TenDichVu = req.TenDichVu.Trim(),
                GiaTien = req.GiaTien,
                GioiHanTho = req.GioiHanTho,
                MoTa = req.MoTa,
                LinkAnhDaiDien = req.LinkAnhDaiDien,
                MaDanhMuc = req.MaDanhMuc
            };
            _db.DichVus.InsertOne(dv);
            return StatusCode(201, new { success = true, id = nextId, data = dv });
        }

        /// <summary>Cập nhật gói dịch vụ.</summary>
        [HttpPut("services/{id:int}")]
        public IActionResult UpdateService(int id, [FromBody] ServiceUpsertRequest req)
        {
            var update = Builders<DichVu>.Update
                .Set(d => d.TenDichVu, req.TenDichVu.Trim())
                .Set(d => d.GiaTien, req.GiaTien)
                .Set(d => d.GioiHanTho, req.GioiHanTho)
                .Set(d => d.MoTa, req.MoTa)
                .Set(d => d.LinkAnhDaiDien, req.LinkAnhDaiDien)
                .Set(d => d.MaDanhMuc, req.MaDanhMuc);

            var res = _db.DichVus.UpdateOne(d => d.MaDichVu == id, update);
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy dịch vụ." });
            return Ok(new { success = true });
        }

        /// <summary>Xóa gói dịch vụ.</summary>
        [HttpDelete("services/{id:int}")]
        public IActionResult DeleteService(int id)
        {
            var res = _db.DichVus.DeleteOne(d => d.MaDichVu == id);
            if (res.DeletedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy dịch vụ." });
            return Ok(new { success = true });
        }

        /// <summary>Thêm dịch vụ bổ sung mới.</summary>
        [HttpPost("addons")]
        public IActionResult CreateAddon([FromBody] AddonUpsertRequest req)
        {
            var last = _db.DichVuBoSungs.Find(_ => true).SortByDescending(a => a.MaDVBS).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaDVBS : 0) + 1;
            var item = new DichVuBoSung
            {
                MaDVBS = nextId,
                TenDVBS = req.TenDVBS.Trim(),
                MoTa = req.MoTa,
                GiaTien = req.GiaTien,
                MaDichVu = req.MaDichVu
            };
            _db.DichVuBoSungs.InsertOne(item);
            return StatusCode(201, new { success = true, id = nextId, data = item });
        }

        /// <summary>Cập nhật dịch vụ bổ sung.</summary>
        [HttpPut("addons/{id:int}")]
        public IActionResult UpdateAddon(int id, [FromBody] AddonUpsertRequest req)
        {
            var update = Builders<DichVuBoSung>.Update
                .Set(a => a.TenDVBS, req.TenDVBS.Trim())
                .Set(a => a.MoTa, req.MoTa)
                .Set(a => a.GiaTien, req.GiaTien)
                .Set(a => a.MaDichVu, req.MaDichVu);
            var res = _db.DichVuBoSungs.UpdateOne(a => a.MaDVBS == id, update);
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy dịch vụ bổ sung." });
            return Ok(new { success = true });
        }

        /// <summary>Xóa dịch vụ bổ sung.</summary>
        [HttpDelete("addons/{id:int}")]
        public IActionResult DeleteAddon(int id)
        {
            var res = _db.DichVuBoSungs.DeleteOne(a => a.MaDVBS == id);
            if (res.DeletedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy dịch vụ bổ sung." });
            return Ok(new { success = true });
        }

        // ───────── PORTFOLIO ─────────
        /// <summary>Thêm ảnh vào Portfolio (tải file ảnh lên hoặc nhập URL ảnh).</summary>
        [HttpPost("portfolio")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> CreatePortfolio([FromForm] string tieuDe, [FromForm] int? maDichVu, [FromForm] string imageUrl, IFormFile fileAnh)
        {
            string link = (imageUrl ?? "").Trim();
            if (fileAnh != null && fileAnh.Length > 0)
            {
                string webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
                string folder = Path.Combine(webRoot, "Content", "Uploads", "Portfolio");
                Directory.CreateDirectory(folder);
                string fileName = DateTime.Now.Ticks + Path.GetExtension(fileAnh.FileName);
                using (var fs = System.IO.File.Create(Path.Combine(folder, fileName)))
                {
                    await fileAnh.CopyToAsync(fs);
                }
                link = "/Content/Uploads/Portfolio/" + fileName;
            }

            var last = _db.Portfolios.Find(_ => true).SortByDescending(p => p.MaAnh).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaAnh : 0) + 1;
            var p = new Portfolio { MaAnh = nextId, TieuDe = (tieuDe ?? "").Trim(), LinkFileAnh = link, MaDichVu = maDichVu ?? 0 };
            _db.Portfolios.InsertOne(p);
            return StatusCode(201, new { success = true, id = nextId, data = p });
        }

        /// <summary>Xóa ảnh khỏi Portfolio.</summary>
        [HttpDelete("portfolio/{id:int}")]
        public IActionResult DeletePortfolio(int id)
        {
            var res = _db.Portfolios.DeleteOne(p => p.MaAnh == id);
            if (res.DeletedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy ảnh Portfolio." });
            return Ok(new { success = true });
        }

        // ───────── LIÊN HỆ ─────────
        /// <summary>Danh sách hộp thư liên hệ của khách hàng.</summary>
        [HttpGet("contacts")]
        public IActionResult GetContacts()
        {
            var list = _db.LienHes.Find(_ => true).SortByDescending(l => l.NgayGui).ToList();
            return Ok(new { success = true, data = list });
        }

        /// <summary>Cập nhật trạng thái xử lý yêu cầu liên hệ.</summary>
        [HttpPatch("contacts/{id:int}/status")]
        public IActionResult UpdateContactStatus(int id, [FromBody] UpdateStatusRequest req)
        {
            var res = _db.LienHes.UpdateOne(l => l.MaLienHe == id, Builders<LienHe>.Update.Set(l => l.TrangThai, req?.TrangThai ?? "Đã phản hồi"));
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy yêu cầu liên hệ." });
            return Ok(new { success = true });
        }

        /// <summary>Xóa yêu cầu liên hệ.</summary>
        [HttpDelete("contacts/{id:int}")]
        public IActionResult DeleteContact(int id)
        {
            var res = _db.LienHes.DeleteOne(l => l.MaLienHe == id);
            if (res.DeletedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy yêu cầu liên hệ." });
            return Ok(new { success = true });
        }

        // ───────── CHAT BOX ─────────
        /// <summary>Danh sách tất cả cuộc trò chuyện trong Chat box (từ MongoDB ChatHistory).</summary>
        [HttpGet("chats")]
        public IActionResult GetChatSessions()
        {
            return Ok(new { success = true, sessions = ChatSessionStore.GetAllSummariesForAdmin() });
        }

        /// <summary>Xem chi tiết tin nhắn của một cuộc trò chuyện.</summary>
        [HttpGet("chats/{conversationId}")]
        public IActionResult GetChatDetail(string conversationId)
        {
            var detail = ChatSessionStore.GetConversationDetailForAdmin(conversationId);
            if (detail == null) return NotFound(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            return Ok(new { success = true, conversation = detail });
        }

        /// <summary>Bật/tắt chế độ Admin can thiệp thủ công (tạm dừng AI tự động).</summary>
        [HttpPost("chats/{conversationId}/takeover")]
        public IActionResult ToggleTakeover(string conversationId, [FromBody] TakeoverRequest req)
        {
            bool ok = ChatSessionStore.SetAdminTakeover(conversationId, req?.Takeover ?? true, CurrentFullName);
            if (!ok) return NotFound(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            return Ok(new { success = true, isAdminTakeover = req?.Takeover ?? true });
        }

        /// <summary>Admin gửi tin nhắn trả lời trực tiếp cho khách hàng (tự động bật chế độ can thiệp thủ công).</summary>
        [HttpPost("chats/{conversationId}/reply")]
        public IActionResult ReplyChat(string conversationId, [FromBody] AdminReplyRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Message))
                return BadRequest(new { success = false, message = "Vui lòng nhập nội dung tin nhắn." });

            var saved = ChatSessionStore.SendAdminReply(conversationId, CurrentFullName, req.Message.Trim());
            if (saved == null) return NotFound(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            return Ok(new { success = true, message = saved });
        }

        /// <summary>Xóa lịch sử cuộc trò chuyện ở phía Admin (không ảnh hưởng lịch sử phía khách hàng).</summary>
        [HttpDelete("chats/{conversationId}")]
        public IActionResult DeleteChat(string conversationId)
        {
            bool ok = ChatSessionStore.ClearForAdmin(conversationId);
            if (!ok) return NotFound(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            return Ok(new { success = true });
        }
    }
}
