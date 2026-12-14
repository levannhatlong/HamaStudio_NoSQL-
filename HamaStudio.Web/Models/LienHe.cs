using System;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [BsonIgnoreExtraElements]
    public class LienHe
    {
        public int MaLienHe { get; set; }
        public string HoTen { get; set; }
        public string Email { get; set; }
        public string SoDienThoai { get; set; }
        public string DichVuQuanTam { get; set; }
        public string NoiDung { get; set; }
        public DateTime NgayGui { get; set; } = DateTime.Now;
        public string TrangThai { get; set; } = "Chưa xử lý";
    }
}
