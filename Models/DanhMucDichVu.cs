using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("DanhMucDichVu")]
    [BsonIgnoreExtraElements]
    public class DanhMucDichVu
    {
        [Key]
        public int MaDanhMuc { get; set; }

        [Required]
        [StringLength(100)]
        public string TenDanhMuc { get; set; }

        [BsonIgnore]
        public virtual ICollection<DichVu> DichVus { get; set; }
    }
}
