using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Helpers; // Namespace chứa file MongoDBContext của bạn
using MongoDB.Driver;
using MongoDB.Bson;
using System.Collections.Generic;
using System.Text;

namespace HamaStudio.Controllers
{
    public class TestConnectController : AppController
    {
        // Khởi tạo kết nối MongoDB Context
        private readonly MongoDBContext _db = new MongoDBContext();

        // Đường dẫn khi chạy sẽ là: /TestConnect/Index
        public ActionResult Index()
        {
            try
            {
                // Thử truy vấn lấy danh sách từ collection KhachHang
                List<BsonDocument> danhSachKhachHang = _db.KhachHang.Find(new BsonDocument()).ToList();

                // Tạo chuỗi HTML đơn giản để in kết quả ra màn hình trình duyệt
                StringBuilder html = new StringBuilder();
                html.Append("<h2 style='color: green;'>✅ Kết nối MongoDB (HamaStudioDB) thành công!</h2>");
                html.Append($"<h3>Tìm thấy {danhSachKhachHang.Count} bản ghi trong collection KhachHang:</h3>");
                html.Append("<ul>");

                foreach (var kh in danhSachKhachHang)
                {
                    // Lấy các trường dữ liệu tương ứng trong document
                    string hoTen = kh.Contains("HoTen") ? kh["HoTen"].AsString : "Không có tên";
                    string sdt = kh.Contains("SoDienThoai") ? kh["SoDienThoai"].AsString : "Không có SĐT";
                    string email = kh.Contains("Email") ? kh["Email"].AsString : "Không có Email";

                    html.Append($"<li><b>{hoTen}</b> - SĐT: {sdt} - Email: {email}</li>");
                }

                html.Append("</ul>");

                return Content(html.ToString(), "text/html", Encoding.UTF8);
            }
            catch (System.Exception ex)
            {
                // Nếu lỗi kết nối, hiển thị thông báo lỗi màu đỏ
                return Content($"<h2 style='color: red;'>❌ Lỗi kết nối MongoDB: {ex.Message}</h2>", "text/html", Encoding.UTF8);
            }
        }
    }
}