using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("Portfolio")]
    [BsonIgnoreExtraElements]
    public class Portfolio
    {
        [Key]
        public int MaAnh { get; set; }

        public int? MaDichVu { get; set; }

        [Required]
        [StringLength(255)]
        public string LinkFileAnh { get; set; }

        [StringLength(200)]
        public string TieuDe { get; set; }

        [ForeignKey("MaDichVu")]
        [BsonIgnore]
        public virtual DichVu DichVu { get; set; }
    }
}
