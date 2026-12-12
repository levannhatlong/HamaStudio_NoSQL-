using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("DichVu")]
    [BsonIgnoreExtraElements]
    public class DichVu
    {
        [Key]
        public int MaDichVu { get; set; }

        public int? MaDanhMuc { get; set; }

        [Required]
        [StringLength(200)]
        public string TenDichVu { get; set; }

        [Column(TypeName = "decimal")]
        public decimal GiaTien { get; set; } = 0;

        public int GioiHanTho { get; set; } = 1;

        public string MoTa { get; set; }

        [StringLength(255)]
        public string LinkAnhDaiDien { get; set; }

        [ForeignKey("MaDanhMuc")]
        [BsonIgnore]
        public virtual DanhMucDichVu DanhMucDichVu { get; set; }

        [BsonIgnore]
        public virtual ICollection<DatLich> DatLiches { get; set; }
        [BsonIgnore]
        public virtual ICollection<Portfolio> Portfolios { get; set; }
        [BsonIgnore]
        public virtual ICollection<DacQuyen> DacQuyens { get; set; }
        [BsonIgnore]
        public virtual ICollection<DichVuBoSung> DichVuBoSungs { get; set; }
    }
}
