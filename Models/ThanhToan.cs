using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("ThanhToan")]
    [BsonIgnoreExtraElements]
    public class ThanhToan
    {
        [Key]
        public int MaThanhToan { get; set; }

        public int? MaDatLich { get; set; }

        [Column(TypeName = "decimal")]
        public decimal SoTienThanhToan { get; set; }

        [StringLength(50)]
        public string PhuongThuc { get; set; }

        public DateTime? NgayGiaoDich { get; set; } = DateTime.Now;

        [StringLength(255)]
        public string NoiDungThanhToan { get; set; }

        [ForeignKey("MaDatLich")]
        [BsonIgnore]
        public virtual DatLich DatLich { get; set; }
    }
}
