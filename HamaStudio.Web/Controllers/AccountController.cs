using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Models;
using HamaStudio.Helpers;
using MongoDB.Driver;
using Newtonsoft.Json.Linq;

namespace HamaStudio.Controllers
{
    public class AccountController : AppController
    {
        private readonly MongoDBContext _db = new MongoDBContext();

        [HttpGet]
        [BlockAdmin]
        public ActionResult Login() => View();

        [HttpPost]
        [BlockAdmin]
        [ValidateAntiForgeryToken]
        public ActionResult Login(string TenDangNhap, string MatKhau)
        {
            if (ModelState.IsValid)
            {
                // Kiểm tra Admin trước
                var admin = _db.QuanTriViens.Find(a => a.TenDangNhap == TenDangNhap && a.MatKhau == MatKhau).FirstOrDefault();
                if (admin != null)
                {
                    Session["UserId"] = admin.MaAdmin;
                    Session["Username"] = admin.TenDangNhap;
                    Session["FullName"] = admin.HoTen;
                    Session["IsAdmin"] = true;
                    return RedirectToAction("Index", "Admin");
                }

                var user = _db.KhachHangs.Find(u => u.TenDangNhap == TenDangNhap && u.MatKhau == MatKhau).FirstOrDefault();
                if (user != null)
                {
                    if (!string.IsNullOrEmpty(user.TrangThai) &&
                        user.TrangThai.Trim().Equals("Khóa", StringComparison.OrdinalIgnoreCase))
                    {
                        ViewBag.Error = "Tài khoản của bạn đã bị khóa. Vui lòng liên hệ Hama Studio để được hỗ trợ.";
                        return View();
                    }

                    Session["UserId"] = user.MaKhachHang;
                    Session["Username"] = user.TenDangNhap;
                    Session["FullName"] = user.HoTen;
                    Session["IsAdmin"] = false;
                    return RedirectAfterCustomerLogin();
                }
                ViewBag.Error = "Tên đăng nhập hoặc mật khẩu không đúng.";
            }
            return View();
        }

        [HttpGet]
        [BlockAdmin]
        public ActionResult GoogleLogin()
        {
            string clientId = EnvConfig.Get("GOOGLE_CLIENT_ID", "GoogleClientId");
            string clientSecret = EnvConfig.Get("GOOGLE_CLIENT_SECRET", "GoogleClientSecret");

            if (string.IsNullOrWhiteSpace(clientId) ||
                clientId.Equals("YOUR_GOOGLE_CLIENT_ID", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(clientSecret) ||
                clientSecret.Equals("YOUR_GOOGLE_CLIENT_SECRET", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Chưa cấu hình GOOGLE_CLIENT_ID / GOOGLE_CLIENT_SECRET trong file .env.";
                return RedirectToAction("Login");
            }

            string state = Guid.NewGuid().ToString("N");
            Session["GoogleOAuthState"] = state;

            string redirectUri = GetGoogleRedirectUri();
            string authUrl = "https://accounts.google.com/o/oauth2/v2/auth"
                + "?client_id=" + Uri.EscapeDataString(clientId)
                + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
                + "&response_type=code"
                + "&scope=" + Uri.EscapeDataString("openid email profile")
                + "&state=" + Uri.EscapeDataString(state)
                + "&prompt=select_account";

            return Redirect(authUrl);
        }

        [HttpGet]
        public async Task<ActionResult> GoogleCallback(string code, string state, string error)
        {
            if (!string.IsNullOrEmpty(error))
            {
                TempData["Error"] = error == "access_denied"
                    ? "Bạn đã hủy đăng nhập bằng Google."
                    : ("Đăng nhập Google thất bại: " + error);
                return RedirectToAction("Login");
            }

            string expectedState = Session["GoogleOAuthState"] as string;
            Session.Remove("GoogleOAuthState");

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(expectedState) || state != expectedState)
            {
                TempData["Error"] = "Phiên xác thực Google không hợp lệ hoặc đã hết hạn. Vui lòng thử lại.";
                return RedirectToAction("Login");
            }

            string clientId = EnvConfig.Get("GOOGLE_CLIENT_ID", "GoogleClientId");
            string clientSecret = EnvConfig.Get("GOOGLE_CLIENT_SECRET", "GoogleClientSecret");
            string redirectUri = GetGoogleRedirectUri();

            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    // Bước 1: Đổi authorization code lấy access_token
                    var tokenForm = new FormUrlEncodedContent(new[]
                    {
                        new KeyValuePair<string, string>("code", code),
                        new KeyValuePair<string, string>("client_id", clientId),
                        new KeyValuePair<string, string>("client_secret", clientSecret),
                        new KeyValuePair<string, string>("redirect_uri", redirectUri),
                        new KeyValuePair<string, string>("grant_type", "authorization_code")
                    });

                    var tokenResp = await http.PostAsync("https://oauth2.googleapis.com/token", tokenForm);
                    string tokenBody = await tokenResp.Content.ReadAsStringAsync();

                    if (!tokenResp.IsSuccessStatusCode)
                    {
                        TempData["Error"] = "Không thể xác thực mã đăng nhập từ Google. Hãy kiểm tra lại GoogleClientSecret và Redirect URI trong Google Cloud Console.";
                        return RedirectToAction("Login");
                    }

                    var tokenJson = JObject.Parse(tokenBody);
                    string accessToken = tokenJson["access_token"]?.ToString();
                    if (string.IsNullOrEmpty(accessToken))
                    {
                        TempData["Error"] = "Google không trả về access token hợp lệ.";
                        return RedirectToAction("Login");
                    }

                    // Bước 2: Lấy thông tin người dùng từ Google UserInfo API
                    var userReq = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
                    userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    var userResp = await http.SendAsync(userReq);
                    string userBody = await userResp.Content.ReadAsStringAsync();

                    if (!userResp.IsSuccessStatusCode)
                    {
                        TempData["Error"] = "Không thể lấy thông tin tài khoản từ Google.";
                        return RedirectToAction("Login");
                    }

                    var userJson = JObject.Parse(userBody);
                    string googleEmail = (userJson["email"]?.ToString() ?? "").Trim();
                    string googleName = (userJson["name"]?.ToString() ?? "").Trim();

                    if (string.IsNullOrEmpty(googleEmail))
                    {
                        TempData["Error"] = "Tài khoản Google không cung cấp địa chỉ Email.";
                        return RedirectToAction("Login");
                    }

                    if (string.IsNullOrEmpty(googleName))
                    {
                        googleName = googleEmail.Split('@')[0];
                    }

                    // Bước 3: Tìm khách hàng theo Email (không phân biệt hoa/thường) hoặc tự tạo mới
                    var allUsers = _db.KhachHangs.Find(_ => true).ToList();
                    var existingUser = allUsers.FirstOrDefault(u =>
                        !string.IsNullOrEmpty(u.Email) &&
                        u.Email.Trim().Equals(googleEmail, StringComparison.OrdinalIgnoreCase));

                    if (existingUser != null)
                    {
                        if (!string.IsNullOrEmpty(existingUser.TrangThai) &&
                            existingUser.TrangThai.Trim().Equals("Khóa", StringComparison.OrdinalIgnoreCase))
                        {
                            TempData["Error"] = "Tài khoản của bạn đã bị khóa. Vui lòng liên hệ Hama Studio để được hỗ trợ.";
                            return RedirectToAction("Login");
                        }

                        Session["UserId"] = existingUser.MaKhachHang;
                        Session["Username"] = existingUser.TenDangNhap;
                        Session["FullName"] = existingUser.HoTen;
                        Session["IsAdmin"] = false;
                        return RedirectAfterCustomerLogin();
                    }

                    // Tạo tài khoản mới cho khách hàng đăng nhập lần đầu bằng Google
                    var lastKh = _db.KhachHangs.Find(_ => true).SortByDescending(k => k.MaKhachHang).Limit(1).FirstOrDefault();
                    int nextId = (lastKh != null ? lastKh.MaKhachHang : 0) + 1;

                    string baseUsername = Regex.Replace(googleEmail.Split('@')[0].ToLowerInvariant(), @"[^a-z0-9_]", "");
                    if (string.IsNullOrEmpty(baseUsername)) baseUsername = "googleuser";
                    if (baseUsername.Length > 35) baseUsername = baseUsername.Substring(0, 35);

                    string uniqueUsername = baseUsername;
                    int suffix = 1;
                    while (allUsers.Any(u => !string.IsNullOrEmpty(u.TenDangNhap) &&
                                             u.TenDangNhap.Equals(uniqueUsername, StringComparison.OrdinalIgnoreCase)))
                    {
                        uniqueUsername = baseUsername + "_" + suffix++;
                    }

                    var newUser = new KhachHang
                    {
                        MaKhachHang = nextId,
                        TenDangNhap = uniqueUsername,
                        MatKhau = "GOOGLE_" + Guid.NewGuid().ToString("N").Substring(0, 16),
                        HoTen = googleName,
                        Email = googleEmail,
                        TrangThai = "Hoạt động",
                        NgayDangKy = DateTime.Now
                    };

                    _db.KhachHangs.InsertOne(newUser);

                    Session["UserId"] = newUser.MaKhachHang;
                    Session["Username"] = newUser.TenDangNhap;
                    Session["FullName"] = newUser.HoTen;
                    Session["IsAdmin"] = false;
                    return RedirectAfterCustomerLogin();
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Có lỗi khi kết nối Google OAuth: " + ex.Message;
                return RedirectToAction("Login");
            }
        }

        private ActionResult RedirectAfterCustomerLogin()
        {
            var pendingUrl = Session["PendingBookingReturnUrl"] as string;
            Session.Remove("PendingBookingReturnUrl");
            if (!string.IsNullOrEmpty(pendingUrl) && pendingUrl.StartsWith("/") && !pendingUrl.StartsWith("//"))
            {
                return Redirect(pendingUrl);
            }
            return RedirectToAction("Index", "Home");
        }

        private string GetGoogleRedirectUri()
        {
            string configured = EnvConfig.Get("GOOGLE_REDIRECT_URI", "GoogleRedirectUri");
            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }
            return $"{Request.Scheme}://{Request.Host}/Account/GoogleCallback";
        }

        [HttpGet]
        [BlockAdmin]
        public ActionResult Register() => View();

        [HttpPost]
        [BlockAdmin]
        [ValidateAntiForgeryToken]
        public ActionResult Register(KhachHang khachHang, string firstName, string lastName, string confirmPassword)
        {
            // HoTen được tính từ firstName + lastName, không gửi qua form → xóa lỗi ModelState để không bị block
            ModelState.Remove("HoTen");
            // SoDienThoai không còn bắt buộc ở form đăng ký
            ModelState.Remove("SoDienThoai");

            if (ModelState.IsValid)
            {
                // Validate password
                if (khachHang.MatKhau != confirmPassword)
                {
                    ViewBag.Error = "Mật khẩu xác nhận không khớp.";
                    return View(khachHang);
                }

                // Check if username exists
                if (_db.KhachHangs.Find(k => k.TenDangNhap == khachHang.TenDangNhap).Any())
                {
                    ViewBag.Error = "Tên đăng nhập đã tồn tại.";
                    return View(khachHang);
                }

                // Check if email exists
                if (!string.IsNullOrEmpty(khachHang.Email) && _db.KhachHangs.Find(k => k.Email == khachHang.Email).Any())
                {
                    ViewBag.Error = "Email đã được sử dụng.";
                    return View(khachHang);
                }

                khachHang.HoTen = lastName.Trim() + " " + firstName.Trim();
                khachHang.NgayDangKy = DateTime.Now;
                khachHang.TrangThai = "Hoạt động";

                // Tự tăng MaKhachHang cho document mới trong MongoDB
                var lastKh = _db.KhachHangs.Find(_ => true).SortByDescending(k => k.MaKhachHang).Limit(1).FirstOrDefault();
                khachHang.MaKhachHang = (lastKh != null ? lastKh.MaKhachHang : 0) + 1;

                _db.KhachHangs.InsertOne(khachHang);

                return RedirectToAction("Login");
            }

            // Hiển thị lỗi ModelState nếu vẫn invalid
            var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Where(m => !string.IsNullOrEmpty(m));
            ViewBag.Error = string.Join(" | ", errors);
            if (string.IsNullOrEmpty(ViewBag.Error))
            {
                ViewBag.Error = "Vui lòng kiểm tra lại thông tin đăng ký.";
            }
            return View(khachHang);
        }

        [HttpGet]
        [BlockAdmin]
        public ActionResult Profile()
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login");
            }

            if (Session["IsAdmin"] != null && (bool)Session["IsAdmin"])
            {
                return RedirectToAction("Index", "Admin");
            }

            int userId = (int)Session["UserId"];
            var user = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
            if (user == null)
            {
                Session.Clear();
                return RedirectToAction("Login");
            }

            var allUserBookings = _db.DatLiches
                .Find(d => d.MaKhachHang == userId)
                .SortByDescending(d => d.NgayHeThongGhiNhan)
                .ToList();

            var dichVuMap = _db.DichVus.Find(_ => true).ToList()
                .ToDictionary(d => d.MaDichVu, d => d);

            foreach (var b in allUserBookings)
            {
                if (b.MaDichVu.HasValue && dichVuMap.ContainsKey(b.MaDichVu.Value))
                {
                    b.DichVu = dichVuMap[b.MaDichVu.Value];
                }
            }

            ViewBag.TotalBookings = allUserBookings.Count;
            ViewBag.RecentBookings = allUserBookings.Take(5).ToList();
            return View(user);
        }

        [HttpPost]
        [BlockAdmin]
        [ValidateAntiForgeryToken]
        public ActionResult Update(string HoTen, string Email, string SoDienThoai, string GioiTinh, DateTime? NgaySinh, string DiaChi)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login");
            }

            if (Session["IsAdmin"] != null && (bool)Session["IsAdmin"])
            {
                return RedirectToAction("Index", "Admin");
            }

            int userId = (int)Session["UserId"];
            var user = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
            if (user == null)
            {
                Session.Clear();
                return RedirectToAction("Login");
            }

            string cleanName = (HoTen ?? "").Trim();
            string cleanEmail = (Email ?? "").Trim();
            string cleanGender = (GioiTinh ?? "").Trim();
            string cleanAddress = (DiaChi ?? "").Trim();

            if (string.IsNullOrEmpty(cleanName))
            {
                TempData["ProfileError"] = "Họ và tên không được để trống.";
                return RedirectToAction("Profile");
            }

            if (!PhoneValidator.NormalizeAndValidate(SoDienThoai, false, out string cleanPhone, out string phoneErr))
            {
                TempData["ProfileError"] = phoneErr;
                return RedirectToAction("Profile");
            }

            if (!string.IsNullOrEmpty(cleanEmail))
            {
                bool emailTaken = _db.KhachHangs
                    .Find(k => k.MaKhachHang != userId && k.Email == cleanEmail)
                    .Any();
                if (emailTaken)
                {
                    TempData["ProfileError"] = "Địa chỉ Email này đã được tài khoản khác sử dụng.";
                    return RedirectToAction("Profile");
                }
            }

            var updateDef = Builders<KhachHang>.Update
                .Set(k => k.HoTen, cleanName)
                .Set(k => k.Email, cleanEmail)
                .Set(k => k.SoDienThoai, cleanPhone)
                .Set(k => k.GioiTinh, string.IsNullOrEmpty(cleanGender) ? null : cleanGender)
                .Set(k => k.NgaySinh, NgaySinh)
                .Set(k => k.DiaChi, cleanAddress);

            _db.KhachHangs.UpdateOne(k => k.MaKhachHang == userId, updateDef);
            Session["FullName"] = cleanName;
            TempData["ProfileSuccess"] = "Cập nhật thông tin cá nhân thành công!";

            return RedirectToAction("Profile");
        }

        [HttpPost]
        [BlockAdmin]
        [ValidateAntiForgeryToken]
        public ActionResult ChangePassword(string CurrentPassword, string NewPassword, string ConfirmNewPassword)
        {
            if (Session["UserId"] == null)
            {
                return RedirectToAction("Login");
            }

            if (Session["IsAdmin"] != null && (bool)Session["IsAdmin"])
            {
                return RedirectToAction("Index", "Admin");
            }

            TempData["ActiveTab"] = "security";
            int userId = (int)Session["UserId"];
            var user = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
            if (user == null)
            {
                Session.Clear();
                return RedirectToAction("Login");
            }

            if (string.IsNullOrEmpty(CurrentPassword) || user.MatKhau != CurrentPassword)
            {
                TempData["SecurityError"] = "Mật khẩu hiện tại không chính xác.";
                return RedirectToAction("Profile");
            }

            if (string.IsNullOrEmpty(NewPassword) || NewPassword.Length < 6)
            {
                TempData["SecurityError"] = "Mật khẩu mới phải có ít nhất 6 ký tự.";
                return RedirectToAction("Profile");
            }

            if (NewPassword != ConfirmNewPassword)
            {
                TempData["SecurityError"] = "Mật khẩu xác nhận không khớp.";
                return RedirectToAction("Profile");
            }

            var updateDef = Builders<KhachHang>.Update.Set(k => k.MatKhau, NewPassword);
            _db.KhachHangs.UpdateOne(k => k.MaKhachHang == userId, updateDef);

            TempData["SecuritySuccess"] = "Đổi mật khẩu thành công!";
            return RedirectToAction("Profile");
        }

        [HttpPost]
        public JsonResult SendResetOtp(string identifier)
        {
            string id = (identifier ?? "").Trim();
            if (string.IsNullOrEmpty(id))
            {
                return Json(new { success = false, message = "Vui lòng nhập tên đăng nhập hoặc địa chỉ email." });
            }

            var allUsers = _db.KhachHangs.Find(_ => true).ToList();
            var user = allUsers.FirstOrDefault(u =>
                (!string.IsNullOrEmpty(u.TenDangNhap) && u.TenDangNhap.Equals(id, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(u.Email) && u.Email.Equals(id, StringComparison.OrdinalIgnoreCase)));

            if (user == null)
            {
                return Json(new { success = false, message = "Không tìm thấy tài khoản khớp với thông tin đã nhập." });
            }

            if (!string.IsNullOrEmpty(user.TrangThai) &&
                user.TrangThai.Trim().Equals("Khóa", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new { success = false, message = "Tài khoản này đang bị khóa. Vui lòng liên hệ Hama Studio." });
            }

            if (string.IsNullOrWhiteSpace(user.Email))
            {
                return Json(new { success = false, message = "Tài khoản này chưa có địa chỉ Email để nhận mã xác thực." });
            }

            if (!EmailHelper.IsSmtpConfigured())
            {
                return Json(new
                {
                    success = false,
                    message = "Hệ thống chưa cấu hình SMTP_EMAIL và SMTP_PASSWORD (App Password Gmail) trong file .env để gửi mã về email thật."
                });
            }

            string otp = GenerateSecureOtp();
            string emailErr;
            bool sent = EmailHelper.SendPasswordResetEmail(user.Email, user.HoTen, otp, out emailErr);
            if (!sent)
            {
                return Json(new
                {
                    success = false,
                    message = "Không thể gửi email OTP: " + emailErr
                });
            }

            Session["ResetOtp"] = otp;
            Session["ResetUserId"] = user.MaKhachHang;
            Session["ResetOtpExpiry"] = DateTime.UtcNow.AddMinutes(10);

            return Json(new
            {
                success = true,
                sentByEmail = true,
                message = "Mã OTP 6 chữ số đã được gửi tới email " + MaskEmail(user.Email) + ". Vui lòng kiểm tra hộp thư (hoặc thư mục Spam). Mã có hiệu lực trong 10 phút."
            });
        }

        private string GenerateSecureOtp()
        {
            byte[] bytes = new byte[4];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            uint value = BitConverter.ToUInt32(bytes, 0) % 900000 + 100000;
            return value.ToString("D6");
        }

        [HttpPost]
        public JsonResult ResetPassword(string otp, string newPassword, string confirmPassword)
        {
            var savedOtp = Session["ResetOtp"] as string;
            var userIdObj = Session["ResetUserId"];
            var expiryObj = Session["ResetOtpExpiry"];

            if (string.IsNullOrEmpty(savedOtp) || userIdObj == null || expiryObj == null)
            {
                return Json(new { success = false, message = "Phiên đặt lại mật khẩu đã hết hạn. Vui lòng yêu cầu mã OTP mới." });
            }

            if (DateTime.UtcNow > (DateTime)expiryObj)
            {
                Session.Remove("ResetOtp");
                Session.Remove("ResetUserId");
                Session.Remove("ResetOtpExpiry");
                return Json(new { success = false, message = "Mã OTP đã hết hạn (quá 10 phút). Vui lòng lấy mã mới." });
            }

            if ((otp ?? "").Trim() != savedOtp)
            {
                return Json(new { success = false, message = "Mã OTP không chính xác." });
            }

            if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 6)
            {
                return Json(new { success = false, message = "Mật khẩu mới phải có ít nhất 6 ký tự." });
            }

            if (newPassword != confirmPassword)
            {
                return Json(new { success = false, message = "Mật khẩu xác nhận không khớp." });
            }

            int userId = (int)userIdObj;
            var updateDef = Builders<KhachHang>.Update.Set(k => k.MatKhau, newPassword);
            _db.KhachHangs.UpdateOne(k => k.MaKhachHang == userId, updateDef);

            Session.Remove("ResetOtp");
            Session.Remove("ResetUserId");
            Session.Remove("ResetOtpExpiry");

            return Json(new { success = true, message = "Đặt lại mật khẩu thành công! Bạn có thể đăng nhập ngay bây giờ." });
        }

        private string MaskEmail(string email)
        {
            if (string.IsNullOrEmpty(email) || !email.Contains("@")) return email;
            var parts = email.Split('@');
            var name = parts[0];
            var masked = name.Length <= 2 ? name[0] + "*" : name.Substring(0, 2) + new string('*', Math.Max(2, name.Length - 2));
            return masked + "@" + parts[1];
        }

        public ActionResult Logout()
        {
            // Lịch sử chat được lưu bền vững trong MongoDB (collection ChatHistory), không xóa khi đăng xuất
            Session.Clear();
            return RedirectToAction("Login");
        }
    }
}
