using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Models;
using HamaStudio.Helpers;
using MongoDB.Driver;
using MongoDB.Bson;

namespace HamaStudio.Controllers
{
    [BlockAdmin]
    public class HomeController : AppController
    {
        private readonly MongoDBContext _db = new MongoDBContext();

        public ActionResult Index()
        {
            // Lấy 3 dịch vụ nổi bật (giá cao nhất)
            var featuredServices = _db.DichVus.Find(_ => true)
                                              .SortByDescending(d => d.GiaTien)
                                              .Limit(3)
                                              .ToList();
            ViewBag.FeaturedServices = featuredServices;

            // Lấy portfolio mới nhất
            var latestPortfolios = _db.Portfolios.Find(_ => true)
                                                 .SortByDescending(p => p.MaAnh)
                                                 .Limit(6)
                                                 .ToList();
            ViewBag.LatestPortfolios = latestPortfolios;

            return View();
        }

        public ActionResult Portfolio()
        {
            var portfolios = _db.Portfolios.Find(_ => true).ToList();

            // Map thông tin DichVu cho từng portfolio
            var dichVuIds = portfolios.Where(p => p.MaDichVu.HasValue).Select(p => p.MaDichVu.Value).Distinct().ToList();
            if (dichVuIds.Any())
            {
                var dichVuDict = _db.DichVus.Find(d => dichVuIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu);
                foreach (var p in portfolios)
                {
                    if (p.MaDichVu.HasValue && dichVuDict.TryGetValue(p.MaDichVu.Value, out var dv))
                    {
                        p.DichVu = dv;
                    }
                }
            }

            return View(portfolios);
        }

        public ActionResult Gallery()
        {
            var portfolios = _db.Portfolios.Find(_ => true).ToList();
            var categories = _db.DanhMucDichVus.Find(_ => true).ToList();
            var catDict = categories.ToDictionary(c => c.MaDanhMuc);

            var dichVuIds = portfolios.Where(p => p.MaDichVu.HasValue).Select(p => p.MaDichVu.Value).Distinct().ToList();
            if (dichVuIds.Any())
            {
                var dichVuDict = _db.DichVus.Find(d => dichVuIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu);
                foreach (var dv in dichVuDict.Values)
                {
                    if (dv.MaDanhMuc.HasValue && catDict.TryGetValue(dv.MaDanhMuc.Value, out var cat))
                    {
                        dv.DanhMucDichVu = cat;
                    }
                }
                foreach (var p in portfolios)
                {
                    if (p.MaDichVu.HasValue && dichVuDict.TryGetValue(p.MaDichVu.Value, out var dv))
                    {
                        p.DichVu = dv;
                    }
                }
            }

            ViewBag.Categories = categories;
            return View(portfolios);
        }

        public ActionResult Services(string search, int? categoryId)
        {
            var filterBuilder = Builders<DichVu>.Filter;
            var filter = filterBuilder.Empty;

            if (!string.IsNullOrEmpty(search))
            {
                var searchPattern = new BsonRegularExpression(search.Trim(), "i");
                filter &= filterBuilder.Or(
                    filterBuilder.Regex(d => d.TenDichVu, searchPattern),
                    filterBuilder.Regex(d => d.MoTa, searchPattern)
                );
            }

            if (categoryId.HasValue)
            {
                filter &= filterBuilder.Eq(d => d.MaDanhMuc, categoryId.Value);
            }

            var services = _db.DichVus.Find(filter).ToList();

            var categories = _db.DanhMucDichVus.Find(_ => true).ToList();
            var catDict = categories.ToDictionary(c => c.MaDanhMuc);
            foreach (var s in services)
            {
                if (s.MaDanhMuc.HasValue && catDict.TryGetValue(s.MaDanhMuc.Value, out var cat))
                {
                    s.DanhMucDichVu = cat;
                }
            }

            ViewBag.Categories = categories;
            ViewBag.CurrentSearch = search;
            ViewBag.CurrentCategoryId = categoryId;

            return View(services);
        }

        public ActionResult ServiceDetail(int? id)
        {
            if (id == null) return RedirectToAction("Services");

            var service = _db.DichVus.Find(d => d.MaDichVu == id.Value).FirstOrDefault();
            if (service == null) return NotFound();

            if (service.MaDanhMuc.HasValue)
            {
                service.DanhMucDichVu = _db.DanhMucDichVus.Find(c => c.MaDanhMuc == service.MaDanhMuc.Value).FirstOrDefault();
            }

            // Lấy các dữ liệu liên kết nếu có
            service.Portfolios = _db.Portfolios.Find(p => p.MaDichVu == service.MaDichVu).ToList();
            service.DacQuyens = _db.DacQuyens.Find(d => d.MaDichVu == service.MaDichVu).ToList();
            service.DichVuBoSungs = _db.DichVuBoSungs.Find(dv => dv.MaDichVu == service.MaDichVu).ToList();

            // Đánh giá thông qua DatLich + map thông tin KhachHang
            var datLiches = _db.DatLiches.Find(dl => dl.MaDichVu == service.MaDichVu).ToList();
            if (datLiches.Any())
            {
                var datLichIds = datLiches.Select(dl => (int?)dl.MaDatLich).ToList();
                var danhGias = _db.DanhGias.Find(dg => datLichIds.Contains(dg.MaDatLich)).ToList();

                var khIds = danhGias.Where(dg => dg.MaKhachHang.HasValue).Select(dg => dg.MaKhachHang.Value)
                    .Union(datLiches.Where(dl => dl.MaKhachHang.HasValue).Select(dl => dl.MaKhachHang.Value))
                    .Distinct()
                    .ToList();

                var khDict = khIds.Any()
                    ? _db.KhachHangs.Find(k => khIds.Contains(k.MaKhachHang)).ToList().ToDictionary(k => k.MaKhachHang)
                    : new Dictionary<int, KhachHang>();

                foreach (var dl in datLiches)
                {
                    var dlReviews = danhGias.Where(dg => dg.MaDatLich == dl.MaDatLich).ToList();
                    foreach (var rev in dlReviews)
                    {
                        int? reviewerId = rev.MaKhachHang ?? dl.MaKhachHang;
                        if (reviewerId.HasValue && khDict.TryGetValue(reviewerId.Value, out var kh))
                        {
                            rev.KhachHang = kh;
                        }
                    }
                    dl.DanhGias = dlReviews;
                }
            }
            service.DatLiches = datLiches;

            ViewBag.RelatedServices = _db.DichVus.Find(d => d.MaDanhMuc == service.MaDanhMuc && d.MaDichVu != service.MaDichVu)
                                                .SortByDescending(d => d.GiaTien)
                                                .Limit(3)
                                                .ToList();

            return View(service);
        }

        public ActionResult About()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Contact(string FullName, string Email, string Phone, string ServiceInterest, string Message)
        {
            string cleanName = (FullName ?? "").Trim();
            string cleanEmail = (Email ?? "").Trim();
            string cleanService = (ServiceInterest ?? "").Trim();
            string cleanMessage = (Message ?? "").Trim();

            if (string.IsNullOrEmpty(cleanName) || string.IsNullOrEmpty(cleanEmail))
            {
                TempData["ContactError"] = "Vui lòng nhập đầy đủ Họ tên và Địa chỉ Email.";
                return Redirect(Url.Action("About", "Home") + "#contact-section");
            }

            if (!PhoneValidator.NormalizeAndValidate(Phone, false, out string cleanPhone, out string phoneErr))
            {
                TempData["ContactError"] = phoneErr;
                return Redirect(Url.Action("About", "Home") + "#contact-section");
            }

            try
            {
                var lastContact = _db.LienHes.Find(_ => true).SortByDescending(l => l.MaLienHe).Limit(1).FirstOrDefault();
                int nextId = (lastContact != null ? lastContact.MaLienHe : 0) + 1;

                var lienHe = new LienHe
                {
                    MaLienHe = nextId,
                    HoTen = cleanName,
                    Email = cleanEmail,
                    SoDienThoai = cleanPhone,
                    DichVuQuanTam = string.IsNullOrEmpty(cleanService) ? "Tư vấn chung" : cleanService,
                    NoiDung = cleanMessage,
                    NgayGui = DateTime.Now,
                    TrangThai = "Chưa xử lý"
                };

                _db.LienHes.InsertOne(lienHe);

                // Gửi email xác nhận tự động nếu SMTP đã được cấu hình
                try
                {
                    if (EmailHelper.IsSmtpConfigured())
                    {
                        string mailErr;
                        EmailHelper.SendContactConfirmationEmail(cleanEmail, cleanName, lienHe.DichVuQuanTam, out mailErr);
                    }
                }
                catch { }

                TempData["ContactSuccess"] = "Cảm ơn bạn đã liên hệ! Yêu cầu #" + nextId + " đã được gửi thành công, đội ngũ Hama Studio sẽ phản hồi trong vòng 24 giờ.";
            }
            catch (Exception ex)
            {
                TempData["ContactError"] = "Có lỗi khi gửi yêu cầu liên hệ: " + ex.Message;
            }

            return Redirect(Url.Action("About", "Home") + "#contact-section");
        }
    }
}
