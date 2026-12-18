using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Models;
using HamaStudio.Helpers;
using MongoDB.Driver;

namespace HamaStudio.Controllers
{
    public class AdminController : AppController
    {
        private readonly MongoDBContext _db = new MongoDBContext();

        // ─────────────────────────────────────────────
        // CHECK SESSION ADMIN
        // ─────────────────────────────────────────────
        private bool IsAdmin()
        {
            return Session["IsAdmin"] != null && (bool)Session["IsAdmin"] == true;
        }

        // ─────────────────────────────────────────────
        // TRANG CHÍNH ADMIN
        // ─────────────────────────────────────────────
        public ActionResult Index()
        {
            if (!IsAdmin())
            {
                if (Session["UserId"] != null) return RedirectToAction("Index", "Home");
                return RedirectToAction("Login", "Account");
            }

            // Thống kê tổng quan từ MongoDB
            ViewBag.TongKhachHang = (int)_db.KhachHangs.CountDocuments(_ => true);
            ViewBag.TongDatLich = (int)_db.DatLiches.CountDocuments(_ => true);
            ViewBag.TongDoanhThu = _db.ThanhToans.Find(_ => true).ToList().Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
            ViewBag.LichChoXacNhan = (int)_db.DatLiches.CountDocuments(d => d.TrangThai == "Chờ xác nhận");

            return View();
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ LỊCH ĐẶT
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetDatLich(string loai)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var filterBuilder = Builders<DatLich>.Filter;
            var filter = filterBuilder.Empty;

            if (loai == "chua_xac_nhan")
                filter = filterBuilder.Eq(d => d.TrangThai, "Chờ xác nhận");
            else if (loai == "da_xac_nhan")
                filter = filterBuilder.In(d => d.TrangThai, new[] { "Đã xác nhận", "Đã đặt cọc" });
            else if (loai == "hoan_thanh")
                filter = filterBuilder.Eq(d => d.TrangThai, "Hoàn thành");

            var bookings = _db.DatLiches.Find(filter)
                                        .SortByDescending(d => d.NgayHeThongGhiNhan)
                                        .ToList();

            var khachHangIds = bookings.Where(d => d.MaKhachHang.HasValue).Select(d => d.MaKhachHang.Value).Distinct().ToList();
            var khachHangDict = _db.KhachHangs.Find(k => khachHangIds.Contains(k.MaKhachHang)).ToList().ToDictionary(k => k.MaKhachHang);

            var dichVuIds = bookings.Where(d => d.MaDichVu.HasValue).Select(d => d.MaDichVu.Value).Distinct().ToList();
            var dichVuDict = _db.DichVus.Find(d => dichVuIds.Contains(d.MaDichVu)).ToList().ToDictionary(d => d.MaDichVu);

            var list = bookings.Select(d =>
            {
                KhachHang kh = null;
                if (d.MaKhachHang.HasValue)
                {
                    khachHangDict.TryGetValue(d.MaKhachHang.Value, out kh);
                }

                bool isExternal = d.LaKhachNgoai || (!d.MaKhachHang.HasValue && !string.IsNullOrWhiteSpace(d.TenKhachNgoai));
                bool chuaChotPhi = d.ChuaChotPhiDiChuyen ||
                    (!string.IsNullOrEmpty(d.GhiChu) && d.GhiChu.IndexOf(TravelFeePolicy.UnconfirmedNoteText, StringComparison.OrdinalIgnoreCase) >= 0);
                string tenKhach = kh != null
                    ? kh.HoTen
                    : (!string.IsNullOrWhiteSpace(d.TenKhachNgoai) ? d.TenKhachNgoai : "N/A");
                string sdtKhach = kh != null
                    ? kh.SoDienThoai
                    : (d.SoDienThoaiKhachNgoai ?? "");

                return new
                {
                    d.MaDatLich,
                    KhachHang = tenKhach,
                    SoDienThoai = sdtKhach,
                    LaKhachNgoai = isExternal,
                    ChuaChotPhiDiChuyen = chuaChotPhi,
                    d.KhoangCachKm,
                    DichVu = (d.MaDichVu.HasValue && dichVuDict.TryGetValue(d.MaDichVu.Value, out var dv)) ? dv.TenDichVu : "N/A",
                    NgayChup = d.NgayChup.ToString("dd/MM/yyyy"),
                    d.KhungGio,
                    d.DiaDiem,
                    TongTien = d.TongTien ?? 0,
                    SoTienDaCoc = d.SoTienDaCoc ?? 0,
                    d.TrangThai,
                    d.GhiChu,
                    d.LinkAnhBanGiao,
                    NgayGhiNhan = d.NgayHeThongGhiNhan.HasValue ? d.NgayHeThongGhiNhan.Value.ToString("dd/MM/yyyy HH:mm") : ""
                };
            });

            return Json(list);
        }

        [HttpPost]
        public JsonResult CapNhatTrangThaiDatLich(int maDatLich, string trangThai, string linkAnh)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var updateBuilder = Builders<DatLich>.Update.Set(d => d.TrangThai, trangThai);
            if (linkAnh != null)
            {
                updateBuilder = updateBuilder.Set(d => d.LinkAnhBanGiao, linkAnh.Trim());
            }

            var res = _db.DatLiches.UpdateOne(d => d.MaDatLich == maDatLich, updateBuilder);
            if (res.MatchedCount == 0)
            {
                return Json(new { success = false, message = "Không tìm thấy lịch đặt" });
            }

            return Json(new { success = true });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ KHÁCH HÀNG
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetKhachHang()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var khachHangs = _db.KhachHangs.Find(_ => true).ToList();
            var allBookings = _db.DatLiches.Find(_ => true).ToList();
            var bookingCounts = allBookings.Where(d => d.MaKhachHang.HasValue)
                                          .GroupBy(d => d.MaKhachHang.Value)
                                          .ToDictionary(g => g.Key, g => g.Count());

            var list = khachHangs.Select(k => new
            {
                k.MaKhachHang,
                k.HoTen,
                k.TenDangNhap,
                k.Email,
                k.SoDienThoai,
                k.GioiTinh,
                NgaySinh = k.NgaySinh.HasValue ? k.NgaySinh.Value.ToString("dd/MM/yyyy") : "",
                k.DiaChi,
                k.TrangThai,
                NgayDangKy = k.NgayDangKy.HasValue ? k.NgayDangKy.Value.ToString("dd/MM/yyyy") : "",
                SoLichDat = bookingCounts.ContainsKey(k.MaKhachHang) ? bookingCounts[k.MaKhachHang] : 0
            });

            return Json(list);
        }

        [HttpPost]
        public JsonResult CapNhatTrangThaiKhachHang(int maKhachHang, string trangThai)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var res = _db.KhachHangs.UpdateOne(
                k => k.MaKhachHang == maKhachHang,
                Builders<KhachHang>.Update.Set(k => k.TrangThai, trangThai)
            );

            return Json(new { success = res.MatchedCount > 0 });
        }

        // ─────────────────────────────────────────────
        // THỐNG KÊ DOANH THU
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetThongKe(int? nam, int? thang, string ngayTu, string ngayDen)
        {
            if (!IsAdmin()) return Json(new { success = false });

            int year = nam ?? DateTime.Now.Year;

            // Xác định khoảng ngày lọc
            DateTime? dateFrom = null, dateTo = null;
            if (!string.IsNullOrEmpty(ngayTu) && DateTime.TryParse(ngayTu, out var df2)) dateFrom = df2;
            if (!string.IsNullOrEmpty(ngayDen) && DateTime.TryParse(ngayDen, out var dt2)) dateTo = dt2.AddDays(1).AddSeconds(-1);

            var allThanhToans = _db.ThanhToans.Find(_ => true).ToList();
            var allDatLiches = _db.DatLiches.Find(_ => true).ToList();
            var allDichVus = _db.DichVus.Find(_ => true).ToList().ToDictionary(d => d.MaDichVu);
            var allDanhGias = _db.DanhGias.Find(_ => true).ToList();

            var doanhThuTheoThang = new List<object>();

            if (dateFrom.HasValue && dateTo.HasValue)
            {
                // Lọc theo ngày: hiển thị từng ngày trong khoảng
                var current = dateFrom.Value.Date;
                var end = dateTo.Value.Date;
                int idx = 1;
                while (current <= end)
                {
                    var next = current.AddDays(1);
                    var tongNgay = allThanhToans
                        .Where(t => t.NgayGiaoDich.HasValue && t.NgayGiaoDich.Value >= current && t.NgayGiaoDich.Value < next)
                        .Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
                    doanhThuTheoThang.Add(new { thang = idx, doanhThu = tongNgay });
                    current = next; idx++;
                }
            }
            else if (thang.HasValue)
            {
                // Lọc theo tháng: hiển thị từng ngày trong tháng
                int days = DateTime.DaysInMonth(year, thang.Value);
                for (int d = 1; d <= days; d++)
                {
                    var date = new DateTime(year, thang.Value, d);
                    var next = date.AddDays(1);
                    var tongNgay = allThanhToans
                        .Where(t => t.NgayGiaoDich.HasValue && t.NgayGiaoDich.Value >= date && t.NgayGiaoDich.Value < next)
                        .Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
                    doanhThuTheoThang.Add(new { thang = d, doanhThu = tongNgay });
                }
            }
            else
            {
                // Mặc định: doanh thu theo tháng trong năm
                for (int i = 1; i <= 12; i++)
                {
                    var tongThang = allThanhToans
                        .Where(t => t.NgayGiaoDich.HasValue && t.NgayGiaoDich.Value.Year == year && t.NgayGiaoDich.Value.Month == i)
                        .Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;
                    doanhThuTheoThang.Add(new { thang = i, doanhThu = tongThang });
                }
            }

            // Doanh thu theo dịch vụ
            var filteredDatLiches = allDatLiches.Where(d => d.TrangThai != "Đã hủy");
            if (dateFrom.HasValue && dateTo.HasValue)
                filteredDatLiches = filteredDatLiches.Where(d => d.NgayChup >= dateFrom.Value && d.NgayChup <= dateTo.Value);
            else if (thang.HasValue)
                filteredDatLiches = filteredDatLiches.Where(d => d.NgayChup.Year == year && d.NgayChup.Month == thang.Value);
            else
                filteredDatLiches = filteredDatLiches.Where(d => d.NgayChup.Year == year);

            var doanhThuTheoDV = filteredDatLiches
                .GroupBy(d => d.MaDichVu.HasValue && allDichVus.ContainsKey(d.MaDichVu.Value) ? allDichVus[d.MaDichVu.Value].TenDichVu : "N/A")
                .Select(g => new { tenDichVu = g.Key, tongTien = g.Sum(d => d.TongTien ?? 0) })
                .OrderByDescending(x => x.tongTien)
                .Take(10)
                .ToList();

            // Tổng doanh thu
            var filteredThanhToans = allThanhToans.Where(t => t.NgayGiaoDich.HasValue);
            if (dateFrom.HasValue && dateTo.HasValue)
                filteredThanhToans = filteredThanhToans.Where(t => t.NgayGiaoDich.Value >= dateFrom.Value && t.NgayGiaoDich.Value <= dateTo.Value);
            else if (thang.HasValue)
                filteredThanhToans = filteredThanhToans.Where(t => t.NgayGiaoDich.Value.Year == year && t.NgayGiaoDich.Value.Month == thang.Value);
            else
                filteredThanhToans = filteredThanhToans.Where(t => t.NgayGiaoDich.Value.Year == year);

            var tongDoanhThu = filteredThanhToans.Sum(t => (decimal?)t.SoTienThanhToan) ?? 0;

            var dlQuery = allDatLiches.AsEnumerable();
            if (dateFrom.HasValue && dateTo.HasValue)
                dlQuery = dlQuery.Where(d => d.NgayChup >= dateFrom.Value && d.NgayChup <= dateTo.Value);
            else if (thang.HasValue)
                dlQuery = dlQuery.Where(d => d.NgayChup.Year == year && d.NgayChup.Month == thang.Value);
            else
                dlQuery = dlQuery.Where(d => d.NgayChup.Year == year);

            var tongDatLich = dlQuery.Count(d => d.TrangThai != "Đã hủy");
            var tongHuy = dlQuery.Count(d => d.TrangThai == "Đã hủy");
            var tbSao = allDanhGias.Any() ? allDanhGias.Average(d => (double)(d.SoSao ?? 5)) : 0;

            return Json(new
            {
                success = true,
                doanhThuTheoThang,
                doanhThuTheoDV,
                tongDoanhThu,
                tongDatLich,
                tongHuy,
                tbSao
            });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ DỊCH VỤ
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetDichVu()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var services = _db.DichVus.Find(_ => true).ToList();
            var categories = _db.DanhMucDichVus.Find(_ => true).ToList().ToDictionary(c => c.MaDanhMuc);

            var list = services.Select(d => new
            {
                d.MaDichVu,
                d.TenDichVu,
                d.GiaTien,
                d.GioiHanTho,
                d.MoTa,
                d.LinkAnhDaiDien,
                MaDanhMuc = d.MaDanhMuc ?? 0,
                TenDanhMuc = (d.MaDanhMuc.HasValue && categories.TryGetValue(d.MaDanhMuc.Value, out var cat)) ? cat.TenDanhMuc : "N/A"
            });

            return Json(list);
        }

        [HttpPost]
        public JsonResult ThemDichVu(string tenDichVu, decimal giaTien, int gioiHanTho, string moTa, string linkAnh, int maDanhMuc)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var lastDv = _db.DichVus.Find(_ => true).SortByDescending(d => d.MaDichVu).Limit(1).FirstOrDefault();
            int nextMaDichVu = (lastDv != null ? lastDv.MaDichVu : 0) + 1;

            var dv = new DichVu
            {
                MaDichVu = nextMaDichVu,
                TenDichVu = tenDichVu,
                GiaTien = giaTien,
                GioiHanTho = gioiHanTho,
                MoTa = moTa,
                LinkAnhDaiDien = linkAnh,
                MaDanhMuc = maDanhMuc
            };
            _db.DichVus.InsertOne(dv);
            return Json(new { success = true, id = dv.MaDichVu });
        }

        [HttpPost]
        public JsonResult SuaDichVu(int maDichVu, string tenDichVu, decimal giaTien, int gioiHanTho, string moTa, string linkAnh, int maDanhMuc)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var update = Builders<DichVu>.Update
                .Set(d => d.TenDichVu, tenDichVu)
                .Set(d => d.GiaTien, giaTien)
                .Set(d => d.GioiHanTho, gioiHanTho)
                .Set(d => d.MoTa, moTa)
                .Set(d => d.LinkAnhDaiDien, linkAnh)
                .Set(d => d.MaDanhMuc, maDanhMuc);

            var res = _db.DichVus.UpdateOne(d => d.MaDichVu == maDichVu, update);
            return Json(new { success = res.MatchedCount > 0 });
        }

        [HttpPost]
        public JsonResult XoaDichVu(int maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var res = _db.DichVus.DeleteOne(d => d.MaDichVu == maDichVu);
            return Json(new { success = res.DeletedCount > 0 });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ PORTFOLIO
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetPortfolio()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var portfolios = _db.Portfolios.Find(_ => true).ToList();
            var services = _db.DichVus.Find(_ => true).ToList().ToDictionary(d => d.MaDichVu);

            var list = portfolios.Select(p => new
            {
                p.MaAnh,
                p.TieuDe,
                p.LinkFileAnh,
                MaDichVu = p.MaDichVu ?? 0,
                TenDichVu = (p.MaDichVu.HasValue && services.TryGetValue(p.MaDichVu.Value, out var dv)) ? dv.TenDichVu : "N/A"
            });
            return Json(list);
        }

        [HttpPost]
        public JsonResult ThemPortfolio(string tieuDe, int? maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            string linkFileAnh = "";
            var fileAnh = Request.HasFormContentType ? Request.Form.Files["fileAnh"] : null;
            if (fileAnh != null && fileAnh.Length > 0)
            {
                try
                {
                    var env = HttpContext.RequestServices.GetService(typeof(Microsoft.AspNetCore.Hosting.IWebHostEnvironment)) as Microsoft.AspNetCore.Hosting.IWebHostEnvironment;
                    string webRoot = env?.WebRootPath ?? System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "wwwroot");
                    string folder = System.IO.Path.Combine(webRoot, "Content", "Uploads", "Portfolio");
                    if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
                    string ext = System.IO.Path.GetExtension(fileAnh.FileName);
                    string fileName = DateTime.Now.Ticks + ext;
                    using (var fs = System.IO.File.Create(System.IO.Path.Combine(folder, fileName)))
                    {
                        fileAnh.CopyTo(fs);
                    }
                    linkFileAnh = "/Content/Uploads/Portfolio/" + fileName;
                }
                catch (Exception ex)
                {
                    return Json(new { success = false, message = ex.Message });
                }
            }

            var lastP = _db.Portfolios.Find(_ => true).SortByDescending(item => item.MaAnh).Limit(1).FirstOrDefault();
            int nextMaAnh = (lastP != null ? lastP.MaAnh : 0) + 1;

            var p = new Portfolio
            {
                MaAnh = nextMaAnh,
                TieuDe = tieuDe,
                LinkFileAnh = linkFileAnh,
                MaDichVu = maDichVu ?? 0
            };
            _db.Portfolios.InsertOne(p);
            return Json(new { success = true, id = p.MaAnh });
        }

        [HttpPost]
        public JsonResult SuaPortfolio(int maAnh, string tieuDe, int? maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var updateBuilder = Builders<Portfolio>.Update
                .Set(x => x.TieuDe, tieuDe)
                .Set(x => x.MaDichVu, maDichVu ?? 0);

            var fileAnh = Request.HasFormContentType ? Request.Form.Files["fileAnh"] : null;
            if (fileAnh != null && fileAnh.Length > 0)
            {
                try
                {
                    var env = HttpContext.RequestServices.GetService(typeof(Microsoft.AspNetCore.Hosting.IWebHostEnvironment)) as Microsoft.AspNetCore.Hosting.IWebHostEnvironment;
                    string webRoot = env?.WebRootPath ?? System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "wwwroot");
                    string folder = System.IO.Path.Combine(webRoot, "Content", "Uploads", "Portfolio");
                    if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
                    string ext = System.IO.Path.GetExtension(fileAnh.FileName);
                    string fileName = DateTime.Now.Ticks + ext;
                    using (var fs = System.IO.File.Create(System.IO.Path.Combine(folder, fileName)))
                    {
                        fileAnh.CopyTo(fs);
                    }
                    updateBuilder = updateBuilder.Set(x => x.LinkFileAnh, "/Content/Uploads/Portfolio/" + fileName);
                }
                catch (Exception ex)
                {
                    return Json(new { success = false, message = ex.Message });
                }
            }

            var res = _db.Portfolios.UpdateOne(x => x.MaAnh == maAnh, updateBuilder);
            if (res.MatchedCount == 0) return Json(new { success = false, message = "Khong tim thay" });

            return Json(new { success = true });
        }

        [HttpPost]
        public JsonResult XoaPortfolio(int maAnh)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var res = _db.Portfolios.DeleteOne(x => x.MaAnh == maAnh);
            return Json(new { success = res.DeletedCount > 0 });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ DỊCH VỤ BỔ SUNG
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetDichVuBoSung()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var dvbsList = _db.DichVuBoSungs.Find(_ => true).ToList();
            var services = _db.DichVus.Find(_ => true).ToList().ToDictionary(d => d.MaDichVu);

            var list = dvbsList.Select(d => new
            {
                d.MaDVBS,
                d.TenDVBS,
                d.MoTa,
                d.GiaTien,
                MaDichVu = d.MaDichVu ?? 0,
                TenDichVu = (d.MaDichVu.HasValue && services.TryGetValue(d.MaDichVu.Value, out var dv)) ? dv.TenDichVu : "N/A"
            });
            return Json(list);
        }

        [HttpPost]
        public JsonResult ThemDichVuBoSung(string tenDVBS, string moTa, decimal giaTien, int maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var lastD = _db.DichVuBoSungs.Find(_ => true).SortByDescending(item => item.MaDVBS).Limit(1).FirstOrDefault();
            int nextMaDVBS = (lastD != null ? lastD.MaDVBS : 0) + 1;

            var dvbs = new DichVuBoSung
            {
                MaDVBS = nextMaDVBS,
                TenDVBS = tenDVBS,
                MoTa = moTa,
                GiaTien = giaTien,
                MaDichVu = maDichVu
            };
            _db.DichVuBoSungs.InsertOne(dvbs);
            return Json(new { success = true, id = dvbs.MaDVBS });
        }

        [HttpPost]
        public JsonResult SuaDichVuBoSung(int maDVBS, string tenDVBS, string moTa, decimal giaTien, int maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var update = Builders<DichVuBoSung>.Update
                .Set(d => d.TenDVBS, tenDVBS)
                .Set(d => d.MoTa, moTa)
                .Set(d => d.GiaTien, giaTien)
                .Set(d => d.MaDichVu, maDichVu);

            var res = _db.DichVuBoSungs.UpdateOne(d => d.MaDVBS == maDVBS, update);
            return Json(new { success = res.MatchedCount > 0 });
        }

        [HttpPost]
        public JsonResult XoaDichVuBoSung(int maDVBS)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var res = _db.DichVuBoSungs.DeleteOne(d => d.MaDVBS == maDVBS);
            return Json(new { success = res.DeletedCount > 0 });
        }

        // ─────────────────────────────────────────────
        // DANH MỤC DỊCH VỤ (for dropdowns)
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetDanhMuc()
        {
            if (!IsAdmin()) return Json(new { success = false });
            var list = _db.DanhMucDichVus.Find(_ => true).ToList().Select(d => new { d.MaDanhMuc, d.TenDanhMuc }).ToList();
            return Json(list);
        }

        // ─────────────────────────────────────────────
        // GỬI EMAIL NHẮC LỊCH CHỤP
        // ─────────────────────────────────────────────
        [HttpPost]
        public JsonResult GuiEmailNhacLich(int maDatLich)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            var booking = _db.DatLiches.Find(b => b.MaDatLich == maDatLich).FirstOrDefault();
            if (booking == null)
            {
                return Json(new { success = false, message = "Không tìm thấy đơn đặt lịch." });
            }

            var kh = booking.MaKhachHang.HasValue
                ? _db.KhachHangs.Find(k => k.MaKhachHang == booking.MaKhachHang.Value).FirstOrDefault()
                : null;

            string recipientEmail = kh != null && !string.IsNullOrWhiteSpace(kh.Email)
                ? kh.Email
                : (booking.EmailKhachNgoai ?? "").Trim();
            string recipientName = kh != null && !string.IsNullOrWhiteSpace(kh.HoTen)
                ? kh.HoTen
                : (!string.IsNullOrWhiteSpace(booking.TenKhachNgoai) ? booking.TenKhachNgoai : "Quý khách");

            if (string.IsNullOrWhiteSpace(recipientEmail))
            {
                return Json(new { success = false, message = "Khách hàng chưa cập nhật địa chỉ Email." });
            }

            var dv = booking.MaDichVu.HasValue
                ? _db.DichVus.Find(d => d.MaDichVu == booking.MaDichVu.Value).FirstOrDefault()
                : null;

            string serviceName = dv != null ? dv.TenDichVu : ("Gói chụp #" + booking.MaDichVu);
            string err;
            bool sent = EmailHelper.SendReminderEmail(
                recipientEmail,
                recipientName,
                serviceName,
                booking.NgayChup.ToString("dd/MM/yyyy"),
                booking.KhungGio,
                booking.DiaDiem,
                out err);

            if (sent)
            {
                return Json(new { success = true, message = "Đã gửi email nhắc lịch thành công đến " + recipientEmail });
            }

            return Json(new { success = false, message = err });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ YÊU CẦU LIÊN HỆ
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetLienHe()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var list = _db.LienHes.Find(_ => true)
                .SortByDescending(l => l.NgayGui)
                .ToList()
                .Select(l => new
                {
                    l.MaLienHe,
                    l.HoTen,
                    l.Email,
                    l.SoDienThoai,
                    l.DichVuQuanTam,
                    l.NoiDung,
                    NgayGui = l.NgayGui.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
                    TrangThai = string.IsNullOrEmpty(l.TrangThai) ? "Chưa xử lý" : l.TrangThai
                })
                .ToList();

            return Json(list);
        }

        [HttpPost]
        public JsonResult CapNhatTrangThaiLienHe(int maLienHe, string trangThai)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var update = Builders<LienHe>.Update.Set(l => l.TrangThai, trangThai);
            var res = _db.LienHes.UpdateOne(l => l.MaLienHe == maLienHe, update);
            return Json(new { success = res.MatchedCount > 0 });
        }

        [HttpPost]
        public JsonResult XoaLienHe(int maLienHe)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var res = _db.LienHes.DeleteOne(l => l.MaLienHe == maLienHe);
            return Json(new { success = res.DeletedCount > 0 });
        }

        // ─────────────────────────────────────────────
        // CHAT BOX — THEO DÕI & CAN THIỆP HỘI THOẠI KHÁCH HÀNG
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetChatSessions()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var sessions = ChatSessionStore.GetAllSummariesForAdmin();
            return Json(new { success = true, sessions = sessions });
        }

        [HttpGet]
        public JsonResult GetChatMessages(string conversationId)
        {
            if (!IsAdmin()) return Json(new { success = false });

            var detail = ChatSessionStore.GetConversationDetailForAdmin(conversationId);
            if (detail == null)
            {
                return Json(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            }

            return Json(new { success = true, conversation = detail });
        }

        [HttpPost]
        public JsonResult ToggleAdminTakeover(string conversationId, bool takeover)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            string adminName = (Session["FullName"] as string) ?? "Admin Hama Studio";
            bool ok = ChatSessionStore.SetAdminTakeover(conversationId, takeover, adminName);
            if (!ok)
            {
                return Json(new { success = false, message = "Cuộc trò chuyện không còn tồn tại." });
            }

            return Json(new
            {
                success = true,
                isAdminTakeover = takeover,
                assignedAdminName = takeover ? adminName : ""
            });
        }

        [HttpPost]
        public async Task<JsonResult> UploadChatImage(Microsoft.AspNetCore.Http.IFormFile file)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });
            if (file == null || file.Length == 0)
                return Json(new { success = false, message = "Vui lòng chọn hoặc dán hình ảnh." });
            if (file.Length > 10 * 1024 * 1024)
                return Json(new { success = false, message = "Ảnh vượt quá 10 MB." });

            string ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext))
            {
                string ct = (file.ContentType ?? "").ToLowerInvariant();
                ext = ct.Contains("png") ? ".png" : ct.Contains("webp") ? ".webp" : ct.Contains("gif") ? ".gif" : ".jpg";
            }
            var allowed = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            if (!allowed.Contains(ext))
                return Json(new { success = false, message = "Chỉ hỗ trợ ảnh JPG, PNG, GIF, WEBP." });

            string folder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "Content", "Uploads", "Chat");
            Directory.CreateDirectory(folder);
            string fileName = "admin_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ext;
            string fullPath = Path.Combine(folder, fileName);
            using (var stream = new FileStream(fullPath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            return Json(new { success = true, imageUrl = "/Content/Uploads/Chat/" + fileName });
        }

        [HttpPost]
        public async Task<JsonResult> SendAdminChatReply(string conversationId, string message, string imageUrl = null)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            string clean = (message ?? "").Trim();
            string cleanImg = (imageUrl ?? "").Trim();
            if (!string.IsNullOrEmpty(cleanImg) && !cleanImg.StartsWith("/Content/Uploads/Chat/", StringComparison.OrdinalIgnoreCase))
            {
                cleanImg = "";
            }
            if (string.IsNullOrEmpty(clean) && string.IsNullOrEmpty(cleanImg))
            {
                return Json(new { success = false, message = "Vui lòng nhập nội dung tin nhắn hoặc chọn ảnh." });
            }

            string adminName = (Session["FullName"] as string) ?? "Admin Hama Studio";
            var saved = ChatSessionStore.SendAdminReply(conversationId, adminName, clean, cleanImg);
            if (saved == null)
            {
                return Json(new { success = false, message = "Không tìm thấy cuộc trò chuyện." });
            }

            bool facebookSent = false;
            string facebookError = "";
            var conv = ChatSessionStore.GetById(conversationId);
            if (conv != null && string.Equals(conv.Channel, "facebook", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(clean))
            {
                var sendRes = await MetaFacebookService.SendMessengerTextAsync(_db, conv.ChannelAccountId, conv.ExternalUserId, clean);
                facebookSent = sendRes.Success;
                facebookError = sendRes.Success ? "" : (sendRes.Error ?? "Gửi Messenger thất bại.");
                lock (conv)
                {
                    conv.LastDeliveryError = facebookError;
                }
            }

            return Json(new
            {
                success = true,
                facebookSent = facebookSent,
                facebookError = facebookError,
                message = new
                {
                    saved.Id,
                    saved.Sender,
                    saved.SenderName,
                    saved.Text,
                    saved.ImageUrl,
                    saved.Timestamp
                }
            });
        }

        [HttpPost]
        public JsonResult DeleteChatSession(string conversationId)
        {
            if (!IsAdmin()) return Json(new { success = false });

            // Chỉ xóa cuộc trò chuyện ở phía Admin; lịch sử phía khách hàng vẫn giữ nguyên trong ChatHistory
            bool cleared = ChatSessionStore.ClearForAdmin(conversationId);
            return Json(new { success = cleared });
        }

        // ─────────────────────────────────────────────
        // ĐẶT LỊCH CHO KHÁCH HÀNG TẠI ADMIN
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetBookingFormCatalog()
        {
            if (!IsAdmin()) return Json(new { success = false });

            var services = _db.DichVus.Find(_ => true).ToList();
            var addons = _db.DichVuBoSungs.Find(_ => true).ToList();

            var data = services.Select(s => new
            {
                s.MaDichVu,
                s.TenDichVu,
                s.MoTa,
                s.GiaTien,
                s.GioiHanTho,
                s.LinkAnhDaiDien,
                DichVuBoSungs = addons
                    .Where(a => a.MaDichVu == s.MaDichVu)
                    .Select(a => new
                    {
                        a.MaDVBS,
                        a.TenDVBS,
                        a.MoTa,
                        a.GiaTien
                    })
                    .ToList()
            }).ToList();

            return Json(new { success = true, services = data });
        }

        [HttpGet]
        public JsonResult GetBookedSlots(string date, int? serviceId)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            if (string.IsNullOrWhiteSpace(date) || !serviceId.HasValue)
            {
                return Json(new { success = false, message = "Vui lòng chọn dịch vụ và ngày chụp." });
            }

            try
            {
                DateTime parsedDate = DateTime.ParseExact(date.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var dichVu = _db.DichVus.Find(d => d.MaDichVu == serviceId.Value).FirstOrDefault();
                if (dichVu == null)
                {
                    return Json(new { success = false, message = "Dịch vụ không tồn tại." });
                }

                int maxSlots = dichVu.GioiHanTho > 0 ? dichVu.GioiHanTho : 1;
                var rangeStart = parsedDate.Date.AddDays(-1);
                var rangeEnd = parsedDate.Date.AddDays(2);

                var candidateBookings = _db.DatLiches
                    .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == serviceId.Value)
                    .ToList();

                var bookings = candidateBookings
                    .Where(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date)
                    .ToList();

                var bookedSlots = bookings
                    .GroupBy(b => b.KhungGio)
                    .Select(g => new { KhungGio = g.Key, Count = g.Count() })
                    .ToList();

                var fullyBookedSlots = bookedSlots
                    .Where(s => s.Count >= maxSlots)
                    .Select(s => s.KhungGio)
                    .ToList();

                return Json(new
                {
                    success = true,
                    maxSlots = maxSlots,
                    bookedSlots = bookedSlots,
                    fullyBookedSlots = fullyBookedSlots
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult CreateManualBooking(
            string TenKhachHang,
            string SoDienThoai,
            string Email,
            int MaDichVu,
            string NgayChup,
            string KhungGio,
            string DiaDiem,
            string GhiChu,
            string AddonIds,
            decimal PhiDiChuyen = 0,
            string HinhThucThanhToan = "DatCoc",
            string PhuongThucThanhToan = "Tiền mặt tại studio",
            string TrangThai = "Đã xác nhận",
            bool GuiEmailXacNhan = false,
            bool DaXacNhanPhiDiChuyen = false,
            decimal PhiDiChuyenDaXacNhan = 0,
            bool ChupTaiStudio = false,
            int? QuangDuongKm = null)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            try
            {
                string cleanName = (TenKhachHang ?? "").Trim();
                if (cleanName.Length < 2)
                {
                    return Json(new { success = false, message = "Vui lòng nhập họ tên khách hàng (tối thiểu 2 ký tự)." });
                }

                if (!PhoneValidator.NormalizeAndValidate(SoDienThoai, true, out string normalizedPhone, out string phoneError))
                {
                    return Json(new { success = false, message = phoneError });
                }

                string cleanEmail = (Email ?? "").Trim();
                if (!string.IsNullOrEmpty(cleanEmail))
                {
                    try
                    {
                        var mailAddr = new System.Net.Mail.MailAddress(cleanEmail);
                        if (!mailAddr.Address.Equals(cleanEmail, StringComparison.OrdinalIgnoreCase))
                        {
                            return Json(new { success = false, message = "Địa chỉ Email không đúng định dạng." });
                        }
                    }
                    catch
                    {
                        return Json(new { success = false, message = "Địa chỉ Email không đúng định dạng." });
                    }
                }

                var dichVu = _db.DichVus.Find(d => d.MaDichVu == MaDichVu).FirstOrDefault();
                if (dichVu == null)
                {
                    return Json(new { success = false, message = "Vui lòng chọn gói chụp hợp lệ." });
                }

                if (string.IsNullOrWhiteSpace(NgayChup) || !DateTime.TryParseExact(NgayChup.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime parsedDate))
                {
                    return Json(new { success = false, message = "Vui lòng chọn ngày chụp hợp lệ." });
                }

                string cleanSlot = (KhungGio ?? "").Trim();
                var allowedSlots = new[] { "08:00", "10:00", "14:00", "16:00", "19:00" };
                if (string.IsNullOrEmpty(cleanSlot) || !allowedSlots.Contains(cleanSlot))
                {
                    return Json(new { success = false, message = "Vui lòng chọn khung giờ chụp hợp lệ (08:00, 10:00, 14:00, 16:00, 19:00)." });
                }

                string cleanAddress = (DiaDiem ?? "").Trim();
                if (string.IsNullOrEmpty(cleanAddress))
                {
                    return Json(new { success = false, message = "Vui lòng chọn chụp tại studio hoặc nhập địa điểm chụp." });
                }

                // Kiểm tra trùng lịch / hết slot cho gói chụp này trong ngày + khung giờ
                int maxSlots = dichVu.GioiHanTho > 0 ? dichVu.GioiHanTho : 1;
                var rangeStart = parsedDate.Date.AddDays(-1);
                var rangeEnd = parsedDate.Date.AddDays(2);
                var existingCount = _db.DatLiches
                    .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == MaDichVu && b.KhungGio == cleanSlot)
                    .ToList()
                    .Count(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date);

                if (existingCount >= maxSlots)
                {
                    return Json(new { success = false, message = $"Khung giờ {cleanSlot} ngày {parsedDate:dd/MM/yyyy} của gói \"{dichVu.TenDichVu}\" đã kín lịch ({existingCount}/{maxSlots} ekip). Vui lòng chọn khung giờ khác." });
                }

                // Tính tổng tiền dịch vụ bổ sung từ DB
                var selectedAddons = new List<DichVuBoSung>();
                if (!string.IsNullOrWhiteSpace(AddonIds))
                {
                    var idList = AddonIds
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => int.TryParse(s.Trim(), out int v) ? v : -1)
                        .Where(v => v > 0)
                        .Distinct()
                        .ToList();

                    if (idList.Any())
                    {
                        selectedAddons = _db.DichVuBoSungs
                            .Find(a => a.MaDichVu == MaDichVu && idList.Contains(a.MaDVBS))
                            .ToList();
                    }
                }

                decimal extraTotal = selectedAddons.Sum(a => a.GiaTien);
                int travelDistanceKm = ChupTaiStudio ? 0 : QuangDuongKm.GetValueOrDefault();
                bool requiresSeparateAgreement = !ChupTaiStudio &&
                    TravelFeeConfirmation.RequiresSeparateAgreement(travelDistanceKm);
                decimal travelFee = ChupTaiStudio ? 0m : (PhiDiChuyen > 0 ? Math.Round(PhiDiChuyen) : 0m);

                decimal tongTien = dichVu.GiaTien + extraTotal + travelFee;

                string payMode = (HinhThucThanhToan ?? "DatCoc").Trim();
                decimal soTienDaCoc;
                string payLabel;
                string payCode;
                if (payMode == "ThanhToanHet")
                {
                    soTienDaCoc = tongTien;
                    payLabel = "Thanh toán 100%";
                    payCode = "FULL 100%";
                }
                else if (payMode == "ChuaThanhToan")
                {
                    soTienDaCoc = 0m;
                    payLabel = "Chưa thanh toán";
                    payCode = "CHUA COC";
                }
                else
                {
                    payMode = "DatCoc";
                    soTienDaCoc = Math.Round(tongTien * 0.3m);
                    payLabel = "Cọc trước 30%";
                    payCode = "COC 30%";
                }

                string cleanMethod = string.IsNullOrWhiteSpace(PhuongThucThanhToan) ? "Tiền mặt tại studio" : PhuongThucThanhToan.Trim();
                var allowedStatuses = new[] { "Chờ xác nhận", "Đã xác nhận", "Đã đặt cọc" };
                string cleanStatus = allowedStatuses.Contains((TrangThai ?? "").Trim()) ? TrangThai.Trim() : "Đã xác nhận";

                // Tự động gộp ghi chú dịch vụ đi kèm + nhãn khách ngoài hệ thống
                string cleanNote = (GhiChu ?? "").Trim();
                var autoNotes = new List<string>();
                if (selectedAddons.Any())
                {
                    autoNotes.Add("Dịch vụ đi kèm: " + string.Join(", ", selectedAddons.Select(a => a.TenDVBS)));
                }
                if (requiresSeparateAgreement && travelFee > 0)
                {
                    autoNotes.Add("Phí di chuyển thỏa thuận riêng: " + travelFee.ToString("N0") + "đ (" + travelDistanceKm + " km)");
                }
                else if (travelFee > 0)
                {
                    autoNotes.Add("Phí di chuyển: " + travelFee.ToString("N0") + "đ");
                }
                autoNotes.Add("Admin đặt lịch");

                string finalNote = string.IsNullOrEmpty(cleanNote)
                    ? "[" + string.Join(" | ", autoNotes) + "]"
                    : cleanNote + "\n\n[" + string.Join(" | ", autoNotes) + "]";

                var lastBooking = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
                int nextMaDatLich = (lastBooking != null ? lastBooking.MaDatLich : 0) + 1;

                var datLich = new DatLich
                {
                    MaDatLich = nextMaDatLich,
                    MaKhachHang = null,
                    LaKhachNgoai = true,
                    TenKhachNgoai = cleanName,
                    SoDienThoaiKhachNgoai = normalizedPhone,
                    EmailKhachNgoai = cleanEmail,
                    MaDichVu = MaDichVu,
                    NgayChup = parsedDate,
                    KhungGio = cleanSlot,
                    DiaDiem = cleanAddress,
                    GhiChu = finalNote,
                    TrangThai = cleanStatus,
                    TongTien = tongTien,
                    PhiDiChuyen = travelFee,
                    QuangDuongKm = travelDistanceKm,
                    CanThoaThuanPhiDiChuyenRieng = requiresSeparateAgreement,
                    DaXacNhanPhiDiChuyen = false,
                    PhiDiChuyenDaXacNhan = null,
                    NgayXacNhanPhiDiChuyen = null,
                    SoTienDaCoc = soTienDaCoc,
                    NgayHeThongGhiNhan = DateTime.Now
                };

                _db.DatLiches.InsertOne(datLich);

                if (soTienDaCoc > 0)
                {
                    var lastPayment = _db.ThanhToans.Find(_ => true).SortByDescending(t => t.MaThanhToan).Limit(1).FirstOrDefault();
                    int nextMaThanhToan = (lastPayment != null ? lastPayment.MaThanhToan : 0) + 1;

                    var thanhToan = new ThanhToan
                    {
                        MaThanhToan = nextMaThanhToan,
                        MaDatLich = datLich.MaDatLich,
                        SoTienThanhToan = soTienDaCoc,
                        PhuongThuc = cleanMethod + " (" + payLabel + " - Admin ghi nhận)",
                        NoiDungThanhToan = "HAMA LD" + datLich.MaDatLich.ToString("D4") + " " + payCode,
                        NgayGiaoDich = DateTime.Now
                    };
                    _db.ThanhToans.InsertOne(thanhToan);
                }

                bool emailSent = false;
                if (GuiEmailXacNhan && !string.IsNullOrEmpty(cleanEmail) && EmailHelper.IsSmtpConfigured())
                {
                    try
                    {
                        string mailErr;
                        emailSent = EmailHelper.SendBookingConfirmationEmail(
                            cleanEmail,
                            cleanName,
                            datLich.MaDatLich,
                            dichVu.TenDichVu,
                            parsedDate.ToString("dd/MM/yyyy"),
                            cleanSlot,
                            cleanAddress,
                            tongTien,
                            soTienDaCoc,
                            out mailErr);
                    }
                    catch { }
                }

                return Json(new
                {
                    success = true,
                    maDatLich = datLich.MaDatLich,
                    maCode = "LD" + datLich.MaDatLich.ToString("D4"),
                    trangThai = cleanStatus,
                    tongTien = tongTien,
                    soTienDaCoc = soTienDaCoc,
                    emailSent = emailSent,
                    message = $"Đã tạo lịch #{datLich.MaDatLich} (LD{datLich.MaDatLich:D4}) thành công cho khách hàng {cleanName}."
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Lỗi khi đặt lịch: " + ex.Message });
            }
        }

        // ─────────────────────────────────────────────
        // KẾT NỐI FACEBOOK MESSENGER (ÁP DỤNG TỪ GODINE)
        // ─────────────────────────────────────────────
        private string BuildBaseUrl()
        {
            string ngrokDomain = EnvConfig.Get("NGROK_DOMAIN");
            if (!string.IsNullOrWhiteSpace(ngrokDomain))
            {
                string clean = ngrokDomain.Trim().TrimEnd('/');
                if (!clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    clean = "https://" + clean;
                }
                return clean;
            }
            return Request != null && Request.Host.HasValue ? $"{Request.Scheme}://{Request.Host}" : "http://localhost:44345";
        }

        private FacebookChannelAccount UpsertFacebookAccount(Action<FacebookChannelAccount> mutator)
        {
            var existing = _db.ChannelAccounts.Find(c => c.Channel == "facebook").FirstOrDefault();
            if (existing == null)
            {
                existing = MetaFacebookService.GetEffectiveConfig(_db);
                existing.Channel = "facebook";
                mutator(existing);
                existing.UpdatedAt = DateTime.Now;
                _db.ChannelAccounts.InsertOne(existing);
            }
            else
            {
                mutator(existing);
                existing.UpdatedAt = DateTime.Now;
                _db.ChannelAccounts.ReplaceOne(c => c.Id == existing.Id, existing);
            }
            return existing;
        }

        [HttpGet]
        public JsonResult GetFacebookConfig()
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            string baseUrl = BuildBaseUrl();
            var pendingPages = Session["FbOAuthPages"] as List<MetaOAuthPageItem>;
            string oauthError = TempData["FbOAuthError"] as string;
            string oauthNotice = TempData["FbOAuthNotice"] as string;

            return Json(new
            {
                success = true,
                config = new
                {
                    pageId = cfg.PageId ?? "",
                    pageName = cfg.PageName ?? "",
                    hasPageToken = !string.IsNullOrWhiteSpace(cfg.PageAccessToken),
                    maskedPageToken = MetaFacebookService.MaskSecret(cfg.PageAccessToken),
                    appId = cfg.AppId ?? "",
                    hasAppSecret = !string.IsNullOrWhiteSpace(cfg.AppSecret),
                    maskedAppSecret = MetaFacebookService.MaskSecret(cfg.AppSecret),
                    verifyToken = cfg.VerifyToken ?? MetaFacebookService.DefaultVerifyToken,
                    graphBaseUrl = cfg.GraphBaseUrl ?? MetaFacebookService.DefaultGraphBaseUrl,
                    autoAiReply = cfg.AutoAiReply,
                    isConnected = cfg.IsConnected && !string.IsNullOrWhiteSpace(cfg.PageId) && !string.IsNullOrWhiteSpace(cfg.PageAccessToken),
                    isWebhookSubscribed = cfg.IsWebhookSubscribed,
                    connectionMode = cfg.ConnectionMode ?? "token",
                    lastError = cfg.LastError ?? "",
                    updatedAt = cfg.UpdatedAt.ToString("HH:mm dd/MM/yyyy"),
                    webhookUrl = baseUrl + "/MetaWebhook",
                    oauthRedirectUri = baseUrl + "/Admin/FacebookOAuthCallback",
                    oauthReady = !string.IsNullOrWhiteSpace(cfg.AppId) && !string.IsNullOrWhiteSpace(cfg.AppSecret)
                },
                oauthPages = pendingPages != null
                    ? pendingPages.Select(p => new { pageId = p.PageId, pageName = p.PageName }).ToList()
                    : null,
                oauthError = oauthError ?? "",
                oauthNotice = oauthNotice ?? ""
            });
        }

        [HttpPost]
        public JsonResult SaveFacebookConfig(
            string pageId,
            string pageName,
            string pageAccessToken,
            string appId,
            string appSecret,
            string verifyToken,
            string graphBaseUrl,
            bool autoAiReply = true)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            string cleanPageId = (pageId ?? "").Trim();
            string cleanPageName = (pageName ?? "").Trim();
            string cleanToken = (pageAccessToken ?? "").Trim();
            string cleanAppId = (appId ?? "").Trim();
            string cleanSecret = (appSecret ?? "").Trim();
            string cleanVerify = (verifyToken ?? "").Trim();
            string cleanGraph = (graphBaseUrl ?? "").Trim();

            var saved = UpsertFacebookAccount(acc =>
            {
                acc.PageId = cleanPageId;
                if (!string.IsNullOrEmpty(cleanPageName)) acc.PageName = cleanPageName;
                if (!string.IsNullOrEmpty(cleanToken) && !cleanToken.StartsWith("••"))
                {
                    acc.PageAccessToken = cleanToken;
                }
                acc.AppId = cleanAppId;
                if (!string.IsNullOrEmpty(cleanSecret) && !cleanSecret.StartsWith("••"))
                {
                    acc.AppSecret = cleanSecret;
                }
                acc.VerifyToken = string.IsNullOrEmpty(cleanVerify) ? MetaFacebookService.DefaultVerifyToken : cleanVerify;
                acc.GraphBaseUrl = string.IsNullOrEmpty(cleanGraph) ? MetaFacebookService.DefaultGraphBaseUrl : cleanGraph.TrimEnd('/');
                acc.AutoAiReply = autoAiReply;
                acc.ConnectionMode = "token";
                acc.IsConnected = !string.IsNullOrWhiteSpace(acc.PageId) && !string.IsNullOrWhiteSpace(acc.PageAccessToken);
                acc.LastError = "";
            });

            return Json(new
            {
                success = true,
                isConnected = saved.IsConnected,
                message = saved.IsConnected
                    ? "Đã lưu cấu hình kết nối Facebook Page."
                    : "Đã lưu cấu hình. Nhập đủ Page ID và Page Access Token để kích hoạt kết nối."
            });
        }

        [HttpPost]
        public async Task<JsonResult> TestFacebookConnection()
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            string token = MetaFacebookService.ResolvePageToken(cfg, cfg.PageId);
            var res = await MetaFacebookService.TestConnectionAsync(cfg.PageId, token, cfg.GraphBaseUrl, cfg.AppId, cfg.AppSecret, cfg.PageName);

            UpsertFacebookAccount(acc =>
            {
                acc.IsConnected = res.Success;
                if (res.Success)
                {
                    if (!string.IsNullOrEmpty(res.PageId)) acc.PageId = res.PageId;
                    if (!string.IsNullOrEmpty(res.PageName)) acc.PageName = res.PageName;
                    acc.IsWebhookSubscribed = res.IsWebhookSubscribed;
                    acc.LastError = "";
                }
                else
                {
                    acc.LastError = res.Error ?? "Kiểm tra kết nối thất bại";
                }
            });

            if (!res.Success)
            {
                return Json(new { success = false, message = "Kết nối Meta Graph API thất bại: " + res.Error });
            }

            return Json(new
            {
                success = true,
                pageId = res.PageId,
                pageName = res.PageName,
                isWebhookSubscribed = res.IsWebhookSubscribed,
                message = $"Kết nối thành công tới Page \"{res.PageName}\" (ID: {res.PageId})."
            });
        }

        [HttpPost]
        public async Task<JsonResult> SubscribeFacebookWebhook()
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            string token = MetaFacebookService.ResolvePageToken(cfg, cfg.PageId);
            var res = await MetaFacebookService.SubscribeWebhookAsync(cfg.PageId, token, cfg.GraphBaseUrl);

            UpsertFacebookAccount(acc =>
            {
                acc.IsWebhookSubscribed = res.Success && res.IsWebhookSubscribed;
                acc.LastError = res.Success ? "" : (res.Error ?? "");
            });

            if (!res.Success)
            {
                return Json(new { success = false, message = "Đăng ký webhook thất bại: " + res.Error });
            }

            return Json(new
            {
                success = true,
                message = "Đã đăng ký nhận sự kiện messages & messaging_postbacks cho Page thành công."
            });
        }

        [HttpPost]
        public JsonResult ToggleFacebookAutoAi(bool enabled)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            UpsertFacebookAccount(acc =>
            {
                acc.AutoAiReply = enabled;
            });

            return Json(new
            {
                success = true,
                autoAiReply = enabled,
                message = enabled ? "Đã bật AI tự động trả lời trên Facebook Messenger." : "Đã tắt AI tự động trả lời trên Facebook Messenger."
            });
        }

        [HttpPost]
        public JsonResult DisconnectFacebook()
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            Session.Remove("FbOAuthPages");
            UpsertFacebookAccount(acc =>
            {
                acc.PageAccessToken = "";
                acc.IsConnected = false;
                acc.IsWebhookSubscribed = false;
                acc.LastError = "";
            });

            return Json(new { success = true, message = "Đã ngắt kết nối Facebook Page." });
        }

        [HttpGet]
        public ActionResult FacebookOAuthStart()
        {
            if (!IsAdmin()) return RedirectToAction("Login", "Account");

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            if (string.IsNullOrWhiteSpace(cfg.AppId) || string.IsNullOrWhiteSpace(cfg.AppSecret))
            {
                TempData["FbOAuthError"] = "Chưa cấu hình Meta App ID và App Secret để dùng Facebook OAuth.";
                return Redirect("/Admin#facebook-connect");
            }

            string state = Guid.NewGuid().ToString("N");
            Session["FbOAuthState"] = state;
            string redirectUri = BuildBaseUrl() + "/Admin/FacebookOAuthCallback";
            return Redirect(MetaFacebookService.BuildOAuthUrl(cfg.AppId, redirectUri, state));
        }

        [HttpGet]
        public async Task<ActionResult> FacebookOAuthCallback(string code, string state, string error, string error_description)
        {
            if (!IsAdmin()) return RedirectToAction("Login", "Account");

            if (!string.IsNullOrEmpty(error))
            {
                TempData["FbOAuthError"] = "Facebook OAuth bị từ chối: " + (error_description ?? error);
                return Redirect("/Admin#facebook-connect");
            }

            string expectedState = Session["FbOAuthState"] as string;
            Session.Remove("FbOAuthState");

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(expectedState) || state != expectedState)
            {
                TempData["FbOAuthError"] = "Phiên xác thực Facebook OAuth không hợp lệ hoặc đã hết hạn.";
                return Redirect("/Admin#facebook-connect");
            }

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            string redirectUri = BuildBaseUrl() + "/Admin/FacebookOAuthCallback";
            var ex = await MetaFacebookService.ExchangeOAuthCodeForPagesAsync(cfg.AppId, cfg.AppSecret, redirectUri, code, cfg.GraphBaseUrl);

            if (!ex.Success)
            {
                TempData["FbOAuthError"] = "Lấy danh sách Page thất bại: " + ex.Error;
                return Redirect("/Admin#facebook-connect");
            }

            if (ex.Pages == null || ex.Pages.Count == 0)
            {
                TempData["FbOAuthError"] = "Tài khoản Facebook này chưa quản lý Fanpage nào hoặc chưa cấp quyền pages_show_list.";
                return Redirect("/Admin#facebook-connect");
            }

            if (ex.Pages.Count == 1)
            {
                var p = ex.Pages[0];
                var sub = await MetaFacebookService.SubscribeWebhookAsync(p.PageId, p.AccessToken, cfg.GraphBaseUrl);
                UpsertFacebookAccount(acc =>
                {
                    acc.PageId = p.PageId;
                    acc.PageName = p.PageName;
                    acc.PageAccessToken = p.AccessToken;
                    acc.ConnectionMode = "oauth";
                    acc.IsConnected = true;
                    acc.IsWebhookSubscribed = sub.Success && sub.IsWebhookSubscribed;
                    acc.LastError = sub.Success ? "" : (sub.Error ?? "");
                });
                Session.Remove("FbOAuthPages");
                TempData["FbOAuthNotice"] = $"Đã kết nối Fanpage \"{p.PageName}\" qua Facebook OAuth thành công.";
                return Redirect("/Admin#facebook-connect");
            }

            Session["FbOAuthPages"] = ex.Pages;
            TempData["FbOAuthNotice"] = $"Tìm thấy {ex.Pages.Count} Fanpage. Chọn Page muốn kết nối bên dưới.";
            return Redirect("/Admin#facebook-connect");
        }

        [HttpPost]
        public async Task<JsonResult> SelectFacebookOAuthPage(string pageId)
        {
            if (!IsAdmin()) return Json(new { success = false, message = "Không có quyền truy cập." });

            var pages = Session["FbOAuthPages"] as List<MetaOAuthPageItem>;
            var chosen = pages?.FirstOrDefault(p => string.Equals(p.PageId, (pageId ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen == null)
            {
                return Json(new { success = false, message = "Không tìm thấy Fanpage trong phiên OAuth hiện tại." });
            }

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            var sub = await MetaFacebookService.SubscribeWebhookAsync(chosen.PageId, chosen.AccessToken, cfg.GraphBaseUrl);

            UpsertFacebookAccount(acc =>
            {
                acc.PageId = chosen.PageId;
                acc.PageName = chosen.PageName;
                acc.PageAccessToken = chosen.AccessToken;
                acc.ConnectionMode = "oauth";
                acc.IsConnected = true;
                acc.IsWebhookSubscribed = sub.Success && sub.IsWebhookSubscribed;
                acc.LastError = sub.Success ? "" : (sub.Error ?? "");
            });
            Session.Remove("FbOAuthPages");

            return Json(new
            {
                success = true,
                message = $"Đã kết nối Fanpage \"{chosen.PageName}\" thành công."
            });
        }
    }
}
