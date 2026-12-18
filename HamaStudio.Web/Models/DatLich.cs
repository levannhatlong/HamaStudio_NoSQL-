using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    [Table("DatLich")]
    [BsonIgnoreExtraElements]
    public class DatLich
    {
        [Key]
        public int MaDatLich { get; set; }

        public int? MaKhachHang { get; set; }

        public int? MaDichVu { get; set; }

        public DateTime? NgayHeThongGhiNhan { get; set; } = DateTime.Now;

        [Column(TypeName = "date")]
        public DateTime NgayChup { get; set; }

        [Required]
        [StringLength(20)]
        public string KhungGio { get; set; }

        [StringLength(255)]
        public string DiaDiem { get; set; }

        [Column(TypeName = "decimal")]
        public decimal? TongTien { get; set; } = 0;

        [Column(TypeName = "decimal")]
        public decimal PhiDiChuyen { get; set; } = 0;

        public int QuangDuongKm { get; set; } = 0;

        public bool CanThoaThuanPhiDiChuyenRieng { get; set; } = false;

        public bool DaXacNhanPhiDiChuyen { get; set; } = false;

        [Column(TypeName = "decimal")]
        public decimal? PhiDiChuyenDaXacNhan { get; set; }

        public DateTime? NgayXacNhanPhiDiChuyen { get; set; }

        [Column(TypeName = "decimal")]
        public decimal? SoTienDaCoc { get; set; } = 0;

        [StringLength(50)]
        public string TrangThai { get; set; } = "Chờ xác nhận";

        public string GhiChu { get; set; }
        
        [StringLength(500)]
        public string LinkAnhBanGiao { get; set; }

        // Phí phụ thu di chuyển (> 200 km hoặc lỗi API định vị cần chốt trực tiếp với Studio)
        public bool ChuaChotPhiDiChuyen { get; set; } = false;

        public int? KhoangCachKm { get; set; }

        // Thông tin dành cho khách hàng ngoài hệ thống (Admin nhập lịch thủ công)
        public bool LaKhachNgoai { get; set; } = false;

        [StringLength(100)]
        public string TenKhachNgoai { get; set; }

        [StringLength(20)]
        public string SoDienThoaiKhachNgoai { get; set; }

        [StringLength(100)]
        public string EmailKhachNgoai { get; set; }

        [ForeignKey("MaKhachHang")]
        [BsonIgnore]
        public virtual KhachHang KhachHang { get; set; }

        [ForeignKey("MaDichVu")]
        [BsonIgnore]
        public virtual DichVu DichVu { get; set; }

        [BsonIgnore]
        public virtual ICollection<ThanhToan> ThanhToans { get; set; }
        [BsonIgnore]
        public virtual ICollection<DanhGia> DanhGias { get; set; }
    }
}
