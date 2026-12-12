using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("DanhGia")]
    [BsonIgnoreExtraElements]
    public class DanhGia
    {
        [Key]
        public int MaDanhGia { get; set; }

        public int? MaDatLich { get; set; }

        public int? MaKhachHang { get; set; }

        [Range(1, 5)]
        public int? SoSao { get; set; }

        public string NoiDungBinhLuan { get; set; }

        public DateTime? NgayGui { get; set; } = DateTime.Now;

        [ForeignKey("MaDatLich")]
        [BsonIgnore]
        public virtual DatLich DatLich { get; set; }

        [ForeignKey("MaKhachHang")]
        [BsonIgnore]
        public virtual KhachHang KhachHang { get; set; }
    }
}
