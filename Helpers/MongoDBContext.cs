using System.Configuration;
using MongoDB.Driver;
using MongoDB.Bson;
using HamaStudio.Models;

namespace HamaStudio.Helpers
{
    public class MongoDBContext
    {
        private readonly IMongoDatabase _database;

        public MongoDBContext()
        {
            var connectionString = ConfigurationManager.ConnectionStrings["MongoConnection"]?.ConnectionString ?? "mongodb://localhost:27017";
            var dbName = ConfigurationManager.ConnectionStrings["DatabaseName"]?.ConnectionString ?? "HamaStudioDB";

            var client = new MongoClient(connectionString);
            _database = client.GetDatabase(dbName);
        }

        public IMongoDatabase Database => _database;

        // BsonDocument collections (hỗ trợ các truy vấn Document linh hoạt và tương thích TestConnect)
        public IMongoCollection<BsonDocument> KhachHang => _database.GetCollection<BsonDocument>("KhachHang");
        public IMongoCollection<BsonDocument> DichVu => _database.GetCollection<BsonDocument>("DichVu");
        public IMongoCollection<BsonDocument> QuanTriVien => _database.GetCollection<BsonDocument>("QuanTriVien");
        public IMongoCollection<BsonDocument> LichChup => _database.GetCollection<BsonDocument>("LichChup");

        // Strongly-Typed Collections (sử dụng trực tiếp Model class)
        public IMongoCollection<KhachHang> KhachHangs => _database.GetCollection<KhachHang>("KhachHang");
        public IMongoCollection<DichVu> DichVus => _database.GetCollection<DichVu>("DichVu");
        public IMongoCollection<QuanTriVien> QuanTriViens => _database.GetCollection<QuanTriVien>("QuanTriVien");
        public IMongoCollection<DanhMucDichVu> DanhMucDichVus => _database.GetCollection<DanhMucDichVu>("DanhMucDichVu");
        public IMongoCollection<DatLich> DatLiches => _database.GetCollection<DatLich>("DatLich");
        public IMongoCollection<Portfolio> Portfolios => _database.GetCollection<Portfolio>("Portfolio");
        public IMongoCollection<ThanhToan> ThanhToans => _database.GetCollection<ThanhToan>("ThanhToan");
        public IMongoCollection<DanhGia> DanhGias => _database.GetCollection<DanhGia>("DanhGia");
        public IMongoCollection<DacQuyen> DacQuyens => _database.GetCollection<DacQuyen>("DacQuyen");
        public IMongoCollection<DichVuBoSung> DichVuBoSungs => _database.GetCollection<DichVuBoSung>("DichVuBoSung");
        public IMongoCollection<LichChup> LichChups => _database.GetCollection<LichChup>("LichChup");
        public IMongoCollection<LienHe> LienHes => _database.GetCollection<LienHe>("LienHe");
        public IMongoCollection<FacebookChannelAccount> ChannelAccounts => _database.GetCollection<FacebookChannelAccount>("ChannelAccounts");
    }
}