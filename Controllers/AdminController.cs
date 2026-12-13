using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;
using HamaStudio.Models;
using HamaStudio.Helpers;
using MongoDB.Driver;

namespace HamaStudio.Controllers
{
    public class AdminController : Controller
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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

            var list = bookings.Select(d => new
            {
                d.MaDatLich,
                KhachHang = (d.MaKhachHang.HasValue && khachHangDict.TryGetValue(d.MaKhachHang.Value, out var kh)) ? kh.HoTen : "N/A",
                SoDienThoai = (d.MaKhachHang.HasValue && khachHangDict.TryGetValue(d.MaKhachHang.Value, out var kh2)) ? kh2.SoDienThoai : "",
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
            });

            return Json(list, JsonRequestBehavior.AllowGet);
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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

            return Json(list, JsonRequestBehavior.AllowGet);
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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
            }, JsonRequestBehavior.AllowGet);
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ DỊCH VỤ
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetDichVu()
        {
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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

            return Json(list, JsonRequestBehavior.AllowGet);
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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
            return Json(list, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        public JsonResult ThemPortfolio(string tieuDe, int? maDichVu)
        {
            if (!IsAdmin()) return Json(new { success = false });

            string linkFileAnh = "";
            var fileAnh = Request.Files["fileAnh"];
            if (fileAnh != null && fileAnh.ContentLength > 0)
            {
                try
                {
                    string folder = Server.MapPath("~/Content/Uploads/Portfolio/");
                    if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
                    string ext = System.IO.Path.GetExtension(fileAnh.FileName);
                    string fileName = DateTime.Now.Ticks + ext;
                    fileAnh.SaveAs(System.IO.Path.Combine(folder, fileName));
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

            var fileAnh = Request.Files["fileAnh"];
            if (fileAnh != null && fileAnh.ContentLength > 0)
            {
                try
                {
                    string folder = Server.MapPath("~/Content/Uploads/Portfolio/");
                    if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
                    string ext = System.IO.Path.GetExtension(fileAnh.FileName);
                    string fileName = DateTime.Now.Ticks + ext;
                    fileAnh.SaveAs(System.IO.Path.Combine(folder, fileName));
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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
            return Json(list, JsonRequestBehavior.AllowGet);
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
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);
            var list = _db.DanhMucDichVus.Find(_ => true).ToList().Select(d => new { d.MaDanhMuc, d.TenDanhMuc }).ToList();
            return Json(list, JsonRequestBehavior.AllowGet);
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

            if (kh == null || string.IsNullOrWhiteSpace(kh.Email))
            {
                return Json(new { success = false, message = "Khách hàng chưa cập nhật địa chỉ Email." });
            }

            var dv = booking.MaDichVu.HasValue
                ? _db.DichVus.Find(d => d.MaDichVu == booking.MaDichVu.Value).FirstOrDefault()
                : null;

            string serviceName = dv != null ? dv.TenDichVu : ("Gói chụp #" + booking.MaDichVu);
            string err;
            bool sent = EmailHelper.SendReminderEmail(
                kh.Email,
                kh.HoTen,
                serviceName,
                booking.NgayChup.ToString("dd/MM/yyyy"),
                booking.KhungGio,
                booking.DiaDiem,
                out err);

            if (sent)
            {
                return Json(new { success = true, message = "Đã gửi email nhắc lịch thành công đến " + kh.Email });
            }

            return Json(new { success = false, message = err });
        }

        // ─────────────────────────────────────────────
        // QUẢN LÝ YÊU CẦU LIÊN HỆ
        // ─────────────────────────────────────────────
        [HttpGet]
        public JsonResult GetLienHe()
        {
            if (!IsAdmin()) return Json(new { success = false }, JsonRequestBehavior.AllowGet);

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

            return Json(list, JsonRequestBehavior.AllowGet);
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
    }
}
