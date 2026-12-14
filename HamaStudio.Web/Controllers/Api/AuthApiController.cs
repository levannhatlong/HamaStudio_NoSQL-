using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using HamaStudio.Helpers;
using HamaStudio.Models;
using HamaStudio.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Xác thực JWT, đăng ký và quản lý hồ sơ tài khoản.</summary>
    [Route("api/auth")]
    [Tags("1. Auth & Tài khoản")]
    public class AuthApiController : ApiBaseController
    {
        public class LoginRequest
        {
            /// <summary>Tên đăng nhập (khách hàng hoặc quản trị viên).</summary>
            [Required] public string Username { get; set; }
            /// <summary>Mật khẩu.</summary>
            [Required] public string Password { get; set; }
        }

        public class RegisterRequest
        {
            [Required] public string Username { get; set; }
            [Required, MinLength(6)] public string Password { get; set; }
            [Required] public string FullName { get; set; }
            public string Email { get; set; }
            public string Phone { get; set; }
            public string Gender { get; set; }
            public string Address { get; set; }
        }

        public class UpdateProfileRequest
        {
            [Required] public string FullName { get; set; }
            public string Email { get; set; }
            public string Phone { get; set; }
            public string Gender { get; set; }
            public DateTime? BirthDate { get; set; }
            public string Address { get; set; }
        }

        public class ChangePasswordRequest
        {
            [Required] public string CurrentPassword { get; set; }
            [Required, MinLength(6)] public string NewPassword { get; set; }
            [Required] public string ConfirmPassword { get; set; }
        }

        /// <summary>Đăng nhập để lấy JWT Bearer token (hỗ trợ cả tài khoản Khách hàng và Admin).</summary>
        [HttpPost("login")]
        [AllowAnonymous]
        public IActionResult Login([FromBody] LoginRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Password))
                return BadRequest(new { success = false, message = "Vui lòng nhập đầy đủ tên đăng nhập và mật khẩu." });

            string u = req.Username.Trim();
            string p = req.Password;

            var admin = _db.QuanTriViens.Find(a => a.TenDangNhap == u && a.MatKhau == p).FirstOrDefault();
            if (admin != null)
            {
                var (token, exp) = JwtTokenService.Create(admin.MaAdmin, admin.TenDangNhap, admin.HoTen, "Admin");
                return Ok(new
                {
                    success = true,
                    token,
                    expiresAtUtc = exp,
                    role = "Admin",
                    user = new { id = admin.MaAdmin, username = admin.TenDangNhap, fullName = admin.HoTen, email = admin.Email }
                });
            }

            var customer = _db.KhachHangs.Find(k => k.TenDangNhap == u && k.MatKhau == p).FirstOrDefault();
            if (customer != null)
            {
                if (!string.IsNullOrEmpty(customer.TrangThai) &&
                    customer.TrangThai.Trim().Equals("Khóa", StringComparison.OrdinalIgnoreCase))
                {
                    return StatusCode(403, new { success = false, message = "Tài khoản của bạn đã bị khóa." });
                }

                var (token, exp) = JwtTokenService.Create(customer.MaKhachHang, customer.TenDangNhap, customer.HoTen, "Customer");
                return Ok(new
                {
                    success = true,
                    token,
                    expiresAtUtc = exp,
                    role = "Customer",
                    user = new
                    {
                        id = customer.MaKhachHang,
                        username = customer.TenDangNhap,
                        fullName = customer.HoTen,
                        email = customer.Email,
                        phone = customer.SoDienThoai
                    }
                });
            }

            return Unauthorized(new { success = false, message = "Tên đăng nhập hoặc mật khẩu không đúng." });
        }

        /// <summary>Đăng ký tài khoản khách hàng mới và nhận ngay JWT token.</summary>
        [HttpPost("register")]
        [AllowAnonymous]
        public IActionResult Register([FromBody] RegisterRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Password) || string.IsNullOrWhiteSpace(req.FullName))
                return BadRequest(new { success = false, message = "Vui lòng nhập đầy đủ Username, Password và FullName." });

            string username = req.Username.Trim();
            string email = (req.Email ?? "").Trim();

            if (_db.KhachHangs.Find(k => k.TenDangNhap == username).Any() || _db.QuanTriViens.Find(a => a.TenDangNhap == username).Any())
                return Conflict(new { success = false, message = "Tên đăng nhập đã tồn tại." });

            if (!string.IsNullOrEmpty(email) && _db.KhachHangs.Find(k => k.Email == email).Any())
                return Conflict(new { success = false, message = "Email đã được sử dụng." });

            if (!PhoneValidator.NormalizeAndValidate(req.Phone, false, out string cleanPhone, out string phoneErr))
                return BadRequest(new { success = false, message = phoneErr });

            var last = _db.KhachHangs.Find(_ => true).SortByDescending(k => k.MaKhachHang).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaKhachHang : 0) + 1;

            var kh = new KhachHang
            {
                MaKhachHang = nextId,
                TenDangNhap = username,
                MatKhau = req.Password,
                HoTen = req.FullName.Trim(),
                Email = email,
                SoDienThoai = cleanPhone,
                GioiTinh = (req.Gender ?? "").Trim(),
                DiaChi = (req.Address ?? "").Trim(),
                TrangThai = "Hoạt động",
                NgayDangKy = DateTime.Now
            };
            _db.KhachHangs.InsertOne(kh);

            var (token, exp) = JwtTokenService.Create(kh.MaKhachHang, kh.TenDangNhap, kh.HoTen, "Customer");
            return StatusCode(201, new
            {
                success = true,
                token,
                expiresAtUtc = exp,
                role = "Customer",
                user = new { id = kh.MaKhachHang, username = kh.TenDangNhap, fullName = kh.HoTen, email = kh.Email, phone = kh.SoDienThoai }
            });
        }

        /// <summary>Lấy thông tin tài khoản hiện tại từ JWT token.</summary>
        [HttpGet("me")]
        [Authorize]
        public IActionResult Me()
        {
            if (IsAdminUser)
            {
                var admin = _db.QuanTriViens.Find(a => a.MaAdmin == CurrentUserId).FirstOrDefault();
                if (admin == null) return NotFound(new { success = false, message = "Không tìm thấy quản trị viên." });
                return Ok(new
                {
                    success = true,
                    role = "Admin",
                    user = new { id = admin.MaAdmin, username = admin.TenDangNhap, fullName = admin.HoTen, email = admin.Email }
                });
            }

            var kh = _db.KhachHangs.Find(k => k.MaKhachHang == CurrentUserId).FirstOrDefault();
            if (kh == null) return NotFound(new { success = false, message = "Không tìm thấy khách hàng." });

            return Ok(new
            {
                success = true,
                role = "Customer",
                user = new
                {
                    id = kh.MaKhachHang,
                    username = kh.TenDangNhap,
                    fullName = kh.HoTen,
                    email = kh.Email,
                    phone = kh.SoDienThoai,
                    gender = kh.GioiTinh,
                    birthDate = kh.NgaySinh?.ToString("yyyy-MM-dd"),
                    address = kh.DiaChi,
                    status = kh.TrangThai
                }
            });
        }

        /// <summary>Cập nhật hồ sơ cá nhân của khách hàng đang đăng nhập.</summary>
        [HttpPut("profile")]
        [Authorize(Roles = "Customer")]
        public IActionResult UpdateProfile([FromBody] UpdateProfileRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.FullName))
                return BadRequest(new { success = false, message = "Họ và tên không được để trống." });

            if (!PhoneValidator.NormalizeAndValidate(req.Phone, false, out string cleanPhone, out string phoneErr))
                return BadRequest(new { success = false, message = phoneErr });

            string cleanEmail = (req.Email ?? "").Trim();
            if (!string.IsNullOrEmpty(cleanEmail) &&
                _db.KhachHangs.Find(k => k.MaKhachHang != CurrentUserId && k.Email == cleanEmail).Any())
            {
                return Conflict(new { success = false, message = "Email đã được tài khoản khác sử dụng." });
            }

            var update = Builders<KhachHang>.Update
                .Set(k => k.HoTen, req.FullName.Trim())
                .Set(k => k.Email, cleanEmail)
                .Set(k => k.SoDienThoai, cleanPhone)
                .Set(k => k.GioiTinh, (req.Gender ?? "").Trim())
                .Set(k => k.NgaySinh, req.BirthDate)
                .Set(k => k.DiaChi, (req.Address ?? "").Trim());

            var res = _db.KhachHangs.UpdateOne(k => k.MaKhachHang == CurrentUserId, update);
            if (res.MatchedCount == 0) return NotFound(new { success = false, message = "Không tìm thấy khách hàng." });
            return Ok(new { success = true, message = "Cập nhật hồ sơ thành công." });
        }

        /// <summary>Đổi mật khẩu khách hàng.</summary>
        [HttpPost("change-password")]
        [Authorize(Roles = "Customer")]
        public IActionResult ChangePassword([FromBody] ChangePasswordRequest req)
        {
            if (req == null || string.IsNullOrEmpty(req.CurrentPassword) || string.IsNullOrEmpty(req.NewPassword))
                return BadRequest(new { success = false, message = "Vui lòng nhập đầy đủ mật khẩu hiện tại và mật khẩu mới." });
            if (req.NewPassword.Length < 6)
                return BadRequest(new { success = false, message = "Mật khẩu mới phải có ít nhất 6 ký tự." });
            if (req.NewPassword != req.ConfirmPassword)
                return BadRequest(new { success = false, message = "Mật khẩu xác nhận không khớp." });

            var kh = _db.KhachHangs.Find(k => k.MaKhachHang == CurrentUserId).FirstOrDefault();
            if (kh == null) return NotFound(new { success = false, message = "Không tìm thấy tài khoản." });
            if (kh.MatKhau != req.CurrentPassword)
                return BadRequest(new { success = false, message = "Mật khẩu hiện tại không chính xác." });

            _db.KhachHangs.UpdateOne(k => k.MaKhachHang == CurrentUserId, Builders<KhachHang>.Update.Set(k => k.MatKhau, req.NewPassword));
            return Ok(new { success = true, message = "Đổi mật khẩu thành công." });
        }
    }
}
