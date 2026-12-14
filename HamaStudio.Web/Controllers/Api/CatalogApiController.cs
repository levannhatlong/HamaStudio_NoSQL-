using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using HamaStudio.Helpers;
using HamaStudio.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Danh mục, gói dịch vụ chụp ảnh, bộ sưu tập Portfolio và gửi liên hệ.</summary>
    [Route("api")]
    [Tags("2. Dịch vụ, Portfolio & Liên hệ")]
    public class CatalogApiController : ApiBaseController
    {
        public class ContactRequest
        {
            [Required] public string FullName { get; set; }
            [Required, EmailAddress] public string Email { get; set; }
            public string Phone { get; set; }
            public string ServiceInterest { get; set; }
            public string Message { get; set; }
        }

        /// <summary>Lấy danh sách tất cả danh mục dịch vụ.</summary>
        [HttpGet("categories")]
        [AllowAnonymous]
        public IActionResult GetCategories()
        {
            var list = _db.DanhMucDichVus.Find(_ => true).ToList();
            return Ok(new { success = true, data = list });
        }

        /// <summary>Lấy danh sách gói dịch vụ (hỗ trợ tìm kiếm theo từ khóa và lọc theo danh mục).</summary>
        [HttpGet("services")]
        [AllowAnonymous]
        public IActionResult GetServices([FromQuery] string search = null, [FromQuery] int? categoryId = null)
        {
            var services = _db.DichVus.Find(_ => true).ToList();
            var categories = _db.DanhMucDichVus.Find(_ => true).ToList().ToDictionary(c => c.MaDanhMuc);
            var addons = _db.DichVuBoSungs.Find(_ => true).ToList();

            if (categoryId.HasValue)
                services = services.Where(s => s.MaDanhMuc == categoryId.Value).ToList();

            if (!string.IsNullOrWhiteSpace(search))
            {
                string kw = search.Trim().ToLowerInvariant();
                services = services.Where(s =>
                    (s.TenDichVu ?? "").ToLowerInvariant().Contains(kw) ||
                    (s.MoTa ?? "").ToLowerInvariant().Contains(kw)).ToList();
            }

            var result = services.Select(s => new
            {
                s.MaDichVu,
                s.TenDichVu,
                s.MoTa,
                s.GiaTien,
                s.GioiHanTho,
                s.LinkAnhDaiDien,
                s.MaDanhMuc,
                TenDanhMuc = (s.MaDanhMuc.HasValue && categories.TryGetValue(s.MaDanhMuc.Value, out var cat)) ? cat.TenDanhMuc : null,
                DichVuBoSungs = addons.Where(a => a.MaDichVu == s.MaDichVu).Select(a => new { a.MaDVBS, a.TenDVBS, a.MoTa, a.GiaTien }).ToList()
            });

            return Ok(new { success = true, data = result });
        }

        /// <summary>Xem chi tiết một gói dịch vụ kèm đặc quyền, dịch vụ bổ sung và đánh giá khách hàng.</summary>
        [HttpGet("services/{id:int}")]
        [AllowAnonymous]
        public IActionResult GetServiceDetail(int id)
        {
            var s = _db.DichVus.Find(d => d.MaDichVu == id).FirstOrDefault();
            if (s == null) return NotFound(new { success = false, message = "Không tìm thấy dịch vụ." });

            var cat = s.MaDanhMuc.HasValue ? _db.DanhMucDichVus.Find(c => c.MaDanhMuc == s.MaDanhMuc.Value).FirstOrDefault() : null;
            var privileges = _db.DacQuyens.Find(p => p.MaDichVu == id).ToList();
            var addons = _db.DichVuBoSungs.Find(a => a.MaDichVu == id).ToList();
            var bookingIds = _db.DatLiches.Find(b => b.MaDichVu == id).ToList().Select(b => (int?)b.MaDatLich).ToList();
            var reviews = bookingIds.Any() ? _db.DanhGias.Find(r => bookingIds.Contains(r.MaDatLich)).ToList() : new List<DanhGia>();
            var khIds = reviews.Where(r => r.MaKhachHang.HasValue).Select(r => r.MaKhachHang.Value).Distinct().ToList();
            var khDict = khIds.Any()
                ? _db.KhachHangs.Find(k => khIds.Contains(k.MaKhachHang)).ToList().ToDictionary(k => k.MaKhachHang, k => k.HoTen)
                : new Dictionary<int, string>();

            return Ok(new
            {
                success = true,
                data = new
                {
                    s.MaDichVu,
                    s.TenDichVu,
                    s.MoTa,
                    s.GiaTien,
                    s.GioiHanTho,
                    s.LinkAnhDaiDien,
                    s.MaDanhMuc,
                    TenDanhMuc = cat?.TenDanhMuc,
                    DacQuyens = privileges.Select(p => new { p.MaDacQuyen, p.Icon, p.TieuDe, p.NoiDung }),
                    DichVuBoSungs = addons.Select(a => new { a.MaDVBS, a.TenDVBS, a.MoTa, a.GiaTien }),
                    DanhGias = reviews.Select(r => new
                    {
                        r.MaDanhGia,
                        r.SoSao,
                        r.NoiDungBinhLuan,
                        r.NgayGui,
                        KhachHang = (r.MaKhachHang.HasValue && khDict.TryGetValue(r.MaKhachHang.Value, out var name)) ? name : "Khách hàng"
                    })
                }
            });
        }

        /// <summary>Lấy danh sách ảnh Portfolio / Gallery (có thể lọc theo mã dịch vụ).</summary>
        [HttpGet("portfolio")]
        [AllowAnonymous]
        public IActionResult GetPortfolio([FromQuery] int? serviceId = null)
        {
            var items = serviceId.HasValue
                ? _db.Portfolios.Find(p => p.MaDichVu == serviceId.Value).ToList()
                : _db.Portfolios.Find(_ => true).ToList();
            var services = _db.DichVus.Find(_ => true).ToList().ToDictionary(d => d.MaDichVu, d => d.TenDichVu);

            return Ok(new
            {
                success = true,
                data = items.Select(p => new
                {
                    p.MaAnh,
                    p.TieuDe,
                    p.LinkFileAnh,
                    p.MaDichVu,
                    TenDichVu = (p.MaDichVu.HasValue && services.TryGetValue(p.MaDichVu.Value, out var n)) ? n : null
                })
            });
        }

        /// <summary>Gửi yêu cầu liên hệ / tư vấn tới Hama Studio.</summary>
        [HttpPost("contacts")]
        [AllowAnonymous]
        public IActionResult SubmitContact([FromBody] ContactRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(req.Email))
                return BadRequest(new { success = false, message = "Vui lòng nhập đầy đủ Họ tên và Email." });

            if (!PhoneValidator.NormalizeAndValidate(req.Phone, false, out string cleanPhone, out string phoneErr))
                return BadRequest(new { success = false, message = phoneErr });

            var last = _db.LienHes.Find(_ => true).SortByDescending(l => l.MaLienHe).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaLienHe : 0) + 1;

            var lh = new LienHe
            {
                MaLienHe = nextId,
                HoTen = req.FullName.Trim(),
                Email = req.Email.Trim(),
                SoDienThoai = cleanPhone,
                DichVuQuanTam = string.IsNullOrWhiteSpace(req.ServiceInterest) ? "Tư vấn chung" : req.ServiceInterest.Trim(),
                NoiDung = (req.Message ?? "").Trim(),
                NgayGui = DateTime.Now,
                TrangThai = "Chưa xử lý"
            };
            _db.LienHes.InsertOne(lh);

            try
            {
                if (EmailHelper.IsSmtpConfigured())
                    EmailHelper.SendContactConfirmationEmail(lh.Email, lh.HoTen, lh.DichVuQuanTam, out _);
            }
            catch { }

            return StatusCode(201, new { success = true, maLienHe = nextId, message = "Đã gửi yêu cầu liên hệ thành công." });
        }
    }
}
