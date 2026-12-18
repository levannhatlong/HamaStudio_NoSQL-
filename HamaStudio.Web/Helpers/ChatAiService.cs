using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HamaStudio.Models;
using MongoDB.Driver;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HamaStudio.Helpers
{
    public class ChatQuickLink
    {
        public string Label { get; set; }
        public string Url { get; set; }
    }

    public class AdminContactInfo
    {
        public string StudioName { get; set; } = "Hama Studio";
        public string Phone { get; set; } = "+84 336 486 377";
        public string PhoneRaw { get; set; } = "+84336486377";
        public string Email { get; set; } = "hello@hamastudio.vn";
        public string Address { get; set; } = "123 Võ Nguyên Giáp, Quận Ngũ Hành Sơn, Đà Nẵng";
        public string Hours { get; set; } = "08:00 - 21:00 (Hằng ngày)";
        public string ContactPageUrl { get; set; } = "/Home/About#contact-section";
    }

    public class ChatBookingDraft
    {
        public int? MaDichVu { get; set; }
        public string NgayChup { get; set; }   // yyyy-MM-dd
        public string KhungGio { get; set; }   // 08:00, 10:00, 14:00, 16:00, 19:00
        public string DiaDiem { get; set; }
        public bool IsActive { get; set; }
    }

    public class ChatBookingProposal
    {
        public int MaDichVu { get; set; }
        public string TenDichVu { get; set; }
        public decimal GiaTien { get; set; }
        public string GiaTienText { get; set; }
        public string NgayChup { get; set; }
        public string NgayChupDisplay { get; set; }
        public string KhungGio { get; set; }
        public string DiaDiem { get; set; }
        public bool IsSlotAvailable { get; set; }
        public int BookedCount { get; set; }
        public int MaxSlots { get; set; }
        public List<string> AlternativeSlots { get; set; } = new List<string>();
        public string EditUrl { get; set; }
        public bool IsLoggedIn { get; set; }
    }

    public class ChatReplyResult
    {
        public string Reply { get; set; }
        public string PoweredBy { get; set; }
        public bool NeedsAdminContact { get; set; }
        public string NewInteractionId { get; set; }
        public List<ChatQuickLink> QuickLinks { get; set; } = new List<ChatQuickLink>();
        public List<string> FollowUpSuggestions { get; set; } = new List<string>();
        public AdminContactInfo ContactInfo { get; set; }
        public ChatBookingProposal BookingProposal { get; set; }
        public ChatBookingDraft UpdatedDraft { get; set; }
    }

    public static class ChatAiService
    {
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        private const string ContactMarker = "[[CONTACT_ADMIN]]";
        private static readonly CultureInfo ViCulture = new CultureInfo("vi-VN");
        public static readonly string[] OfficialSlots = { "08:00", "10:00", "14:00", "16:00", "19:00" };
        private static readonly int[] OfficialSlotHours = { 8, 10, 14, 16, 19 };

        private class StudioSnapshot
        {
            public List<DanhMucDichVu> Categories { get; set; } = new List<DanhMucDichVu>();
            public List<DichVu> Services { get; set; } = new List<DichVu>();
            public List<DacQuyen> Privileges { get; set; } = new List<DacQuyen>();
            public List<DichVuBoSung> Addons { get; set; } = new List<DichVuBoSung>();
            public List<Portfolio> Portfolios { get; set; } = new List<Portfolio>();
            public List<DanhGia> Reviews { get; set; } = new List<DanhGia>();
            public Dictionary<int, double> AvgRatingByService { get; set; } = new Dictionary<int, double>();
            public Dictionary<int, int> ReviewCountByService { get; set; } = new Dictionary<int, int>();
            public double OverallAvgRating { get; set; }
        }

        public static AdminContactInfo GetPublicContactInfo()
        {
            return new AdminContactInfo();
        }

        private static StudioSnapshot LoadSnapshot(MongoDBContext db)
        {
            var snap = new StudioSnapshot
            {
                Categories = db.DanhMucDichVus.Find(_ => true).ToList(),
                Services = db.DichVus.Find(_ => true).ToList(),
                Privileges = db.DacQuyens.Find(_ => true).ToList(),
                Addons = db.DichVuBoSungs.Find(_ => true).ToList(),
                Portfolios = db.Portfolios.Find(_ => true).ToList(),
                Reviews = db.DanhGias.Find(_ => true).ToList()
            };

            var catMap = snap.Categories.ToDictionary(c => c.MaDanhMuc);
            foreach (var s in snap.Services)
            {
                if (s.MaDanhMuc.HasValue && catMap.TryGetValue(s.MaDanhMuc.Value, out var cat))
                    s.DanhMucDichVu = cat;
                s.DacQuyens = snap.Privileges.Where(p => p.MaDichVu == s.MaDichVu).ToList();
                s.DichVuBoSungs = snap.Addons.Where(a => a.MaDichVu == s.MaDichVu).ToList();
            }

            if (snap.Reviews.Any())
            {
                var rated = snap.Reviews.Where(r => r.SoSao.HasValue).ToList();
                if (rated.Any())
                    snap.OverallAvgRating = rated.Average(r => r.SoSao.Value);

                var reviewBookingIds = snap.Reviews.Where(r => r.MaDatLich.HasValue).Select(r => r.MaDatLich.Value).Distinct().ToList();
                if (reviewBookingIds.Any())
                {
                    var bookings = db.DatLiches.Find(b => reviewBookingIds.Contains(b.MaDatLich)).ToList();
                    var bookingToService = bookings
                        .Where(b => b.MaDichVu.HasValue)
                        .ToDictionary(b => b.MaDatLich, b => b.MaDichVu.Value);

                    var grouped = snap.Reviews
                        .Where(r => r.SoSao.HasValue && r.MaDatLich.HasValue && bookingToService.ContainsKey(r.MaDatLich.Value))
                        .GroupBy(r => bookingToService[r.MaDatLich.Value]);

                    foreach (var g in grouped)
                    {
                        snap.AvgRatingByService[g.Key] = g.Average(x => x.SoSao.Value);
                        snap.ReviewCountByService[g.Key] = g.Count();
                    }
                }
            }

            return snap;
        }

        public static List<string> GetSuggestedQuestions(MongoDBContext db)
        {
            var suggestions = new List<string>();
            try
            {
                var services = db.DichVus.Find(_ => true).SortByDescending(d => d.GiaTien).Limit(3).ToList();
                var sampleDate = DateTime.Today.AddDays(5).ToString("dd/MM/yyyy");
                suggestions.Add($"Đặt lịch chụp kỷ yếu ngày {sampleDate} lúc 14h tại 123 Võ Nguyên Giáp, Đà Nẵng");
                suggestions.Add("Bảng giá các gói chụp hiện có là bao nhiêu?");
                if (services.Any())
                {
                    string topName = services[0].TenDichVu ?? "";
                    string displayTop = topName.StartsWith("Gói", StringComparison.OrdinalIgnoreCase)
                        ? topName
                        : ("Gói " + topName);
                    suggestions.Add(displayTop + " gồm những đặc quyền gì?");
                }
                suggestions.Add("Studio có những dịch vụ bổ sung nào?");
                suggestions.Add("Quy định đặt lịch và đặt cọc như thế nào?");
                suggestions.Add("Tôi muốn tư vấn concept riêng với Admin");
            }
            catch
            {
                suggestions.Add("Đặt lịch chụp ảnh cưới ngày mai lúc 10h tại Đà Nẵng");
                suggestions.Add("Bảng giá các gói chụp hiện có?");
                suggestions.Add("Quy định đặt lịch và đặt cọc?");
                suggestions.Add("Liên hệ Admin tư vấn trực tiếp");
            }
            return suggestions;
        }

        public static string BuildEditBookingUrl(int serviceId, string dateYmd, string slot, string address)
        {
            return "/Booking?serviceId=" + serviceId
                + "&date=" + Uri.EscapeDataString(dateYmd ?? "")
                + "&slot=" + Uri.EscapeDataString(slot ?? "")
                + "&address=" + Uri.EscapeDataString(address ?? "");
        }

        public static ChatBookingProposal BuildBookingProposal(
            MongoDBContext db,
            DichVu svc,
            DateTime targetDate,
            string slot,
            string address,
            bool isLoggedIn)
        {
            string normalizedSlot = NormalizeSlotOrDefault(slot);
            var rangeStart = targetDate.Date.AddDays(-1);
            var rangeEnd = targetDate.Date.AddDays(2);

            var sameDayBookings = db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == svc.MaDichVu)
                .ToList()
                .Where(b => b.NgayChup.ToLocalTime().Date == targetDate.Date || b.NgayChup.Date == targetDate.Date)
                .ToList();

            int maxSlots = Math.Max(1, svc.GioiHanTho);
            int bookedCount = sameDayBookings.Count(b => string.Equals((b.KhungGio ?? "").Trim(), normalizedSlot, StringComparison.OrdinalIgnoreCase));
            bool available = bookedCount < maxSlots;

            var altSlots = new List<string>();
            foreach (var s in OfficialSlots)
            {
                if (s == normalizedSlot) continue;
                int cnt = sameDayBookings.Count(b => string.Equals((b.KhungGio ?? "").Trim(), s, StringComparison.OrdinalIgnoreCase));
                if (cnt < maxSlots) altSlots.Add(s);
            }

            string dateYmd = targetDate.ToString("yyyy-MM-dd");
            string cleanAddr = (address ?? "").Trim();

            return new ChatBookingProposal
            {
                MaDichVu = svc.MaDichVu,
                TenDichVu = svc.TenDichVu,
                GiaTien = svc.GiaTien,
                GiaTienText = svc.GiaTien.ToString("N0", ViCulture) + " ₫",
                NgayChup = dateYmd,
                NgayChupDisplay = targetDate.ToString("dd/MM/yyyy"),
                KhungGio = normalizedSlot,
                DiaDiem = cleanAddr,
                IsSlotAvailable = available,
                BookedCount = bookedCount,
                MaxSlots = maxSlots,
                AlternativeSlots = altSlots,
                EditUrl = BuildEditBookingUrl(svc.MaDichVu, dateYmd, normalizedSlot, cleanAddr),
                IsLoggedIn = isLoggedIn
            };
        }

        public static string NormalizeSlotOrDefault(string rawSlot)
        {
            if (string.IsNullOrWhiteSpace(rawSlot)) return "08:00";
            string trimmed = rawSlot.Trim();
            if (OfficialSlots.Contains(trimmed)) return trimmed;

            string note;
            string extracted = TryExtractTimeSlot(trimmed, out note);
            return extracted ?? "08:00";
        }

        private static DateTime? TryExtractDate(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            string norm = NormalizeText(message);

            if (norm.Contains("hom nay") || norm.Contains("today"))
                return DateTime.Today;
            if (norm.Contains("ngay mai") || norm.Contains("tomorrow"))
                return DateTime.Today.AddDays(1);
            if (norm.Contains("ngay kia") || Regex.IsMatch(norm, @"\bngay mot\b"))
                return DateTime.Today.AddDays(2);

            // dd/MM/yyyy or dd-MM-yyyy
            var m1 = Regex.Match(message, @"\b(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})\b");
            if (m1.Success &&
                int.TryParse(m1.Groups[1].Value, out int d1) &&
                int.TryParse(m1.Groups[2].Value, out int mo1) &&
                int.TryParse(m1.Groups[3].Value, out int y1))
            {
                try { return new DateTime(y1, mo1, d1); } catch { }
            }

            // yyyy-MM-dd
            var m2 = Regex.Match(message, @"\b(\d{4})[\/\-](\d{1,2})[\/\-](\d{1,2})\b");
            if (m2.Success &&
                int.TryParse(m2.Groups[1].Value, out int y2) &&
                int.TryParse(m2.Groups[2].Value, out int mo2) &&
                int.TryParse(m2.Groups[3].Value, out int d2))
            {
                try { return new DateTime(y2, mo2, d2); } catch { }
            }

            // "ngày 20 tháng 12 [năm 2026]"
            var m3 = Regex.Match(norm, @"(?:ngay\s*)?(\d{1,2})\s+thang\s+(\d{1,2})(?:\s*(?:nam\s*)?(\d{4}))?");
            if (m3.Success &&
                int.TryParse(m3.Groups[1].Value, out int d3) &&
                int.TryParse(m3.Groups[2].Value, out int mo3))
            {
                int y3 = m3.Groups[3].Success && int.TryParse(m3.Groups[3].Value, out int parsedY)
                    ? parsedY
                    : DateTime.Today.Year;
                try
                {
                    var dt = new DateTime(y3, mo3, d3);
                    if (!m3.Groups[3].Success && dt < DateTime.Today)
                        dt = new DateTime(y3 + 1, mo3, d3);
                    return dt;
                }
                catch { }
            }

            // dd/MM or dd-MM (không có năm)
            var m4 = Regex.Match(message, @"(?:ng[aà]y\s+)?\b(\d{1,2})[\/\-](\d{1,2})\b(?!\s*[\/\-]\d)");
            if (m4.Success &&
                int.TryParse(m4.Groups[1].Value, out int d4) &&
                int.TryParse(m4.Groups[2].Value, out int mo4) &&
                mo4 >= 1 && mo4 <= 12 && d4 >= 1 && d4 <= 31)
            {
                try
                {
                    var dt = new DateTime(DateTime.Today.Year, mo4, d4);
                    if (dt < DateTime.Today)
                        dt = new DateTime(DateTime.Today.Year + 1, mo4, d4);
                    return dt;
                }
                catch { }
            }

            return null;
        }

        private static string TryExtractTimeSlot(string message, out string roundedNote)
        {
            roundedNote = null;
            if (string.IsNullOrWhiteSpace(message)) return null;
            string norm = NormalizeText(message);

            // Match explicit hour formats: "14:00", "14h30", "14h", "2h chieu", "8 gio sang", "7h toi"
            var m = Regex.Match(norm, @"\b(\d{1,2})\s*(?::(\d{2})|h(\d{2})?|gio(?:\s*(\d{2}))?)\s*(sang|trua|chieu|toi|am|pm)?\b");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int hour))
            {
                string period = m.Groups[5].Success ? m.Groups[5].Value : "";
                if (period == "chieu" || period == "toi" || period == "pm")
                {
                    if (hour >= 1 && hour <= 11) hour += 12;
                }
                else if (hour >= 1 && hour <= 6 && period != "sang" && period != "am")
                {
                    // Ví dụ "2h", "4h" trong ngữ cảnh chụp ảnh thường là 14h, 16h
                    hour += 12;
                }

                if (hour >= 6 && hour <= 22)
                {
                    int bestIdx = 0;
                    int minDiff = int.MaxValue;
                    for (int i = 0; i < OfficialSlotHours.Length; i++)
                    {
                        int diff = Math.Abs(OfficialSlotHours[i] - hour);
                        if (diff < minDiff)
                        {
                            minDiff = diff;
                            bestIdx = i;
                        }
                    }

                    string mapped = OfficialSlots[bestIdx];
                    if (OfficialSlotHours[bestIdx] != hour)
                    {
                        roundedNote = $"Giờ bạn chọn ({hour:D2}:00) được khớp vào khung giờ gần nhất của studio là **{mapped}**.";
                    }
                    return mapped;
                }
            }

            // Match Vietnamese time-of-day phrases
            if (norm.Contains("chieu muon")) return "16:00";
            if (norm.Contains("buoi sang") || Regex.IsMatch(norm, @"\bsang\b")) return "08:00";
            if (norm.Contains("buoi trua") || Regex.IsMatch(norm, @"\btrua\b")) return "10:00";
            if (norm.Contains("buoi chieu") || Regex.IsMatch(norm, @"\bchieu\b")) return "14:00";
            if (norm.Contains("buoi toi") || Regex.IsMatch(norm, @"\btoi\b")) return "19:00";

            return null;
        }

        private static string TryExtractAddress(string message, bool waitingOnlyForAddress, List<DichVu> matchedServices)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            string trimmed = message.Trim();
            string normFull = NormalizeText(trimmed);

            // 0. Nhận diện nhanh "Chụp tại studio" / "tại studio" / "ở studio" / "hama studio"
            if (Regex.IsMatch(normFull, @"(?:chup\s+tai|tai|o)\s+(?:hama\s+)?studio\b") ||
                normFull.Contains("chup tai studio") ||
                normFull.Contains("hama studio"))
            {
                return "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";
            }

            // 1. Dạng phân tách rõ ràng bằng dấu "+", ",", ";", "|", xuống dòng hoặc " - "
            //    VD: "doanh nhân, ngày mai, 10 giờ, 9 châu văn liêm, đà nẵng"
            //    VD: "kỷ yếu + 25/12/2026 + 14h + 123 Võ Nguyên Giáp, Đà Nẵng"
            if (Regex.IsMatch(trimmed, @"[+,;|\r\n]") || trimmed.Contains(" - "))
            {
                var rawSegments = Regex.Split(trimmed, @"\s*(?:[+,;|\r\n]+|\s+-\s+)\s*")
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();

                if (rawSegments.Count >= 2)
                {
                    var locationParts = new List<string>();
                    foreach (var seg in rawSegments)
                    {
                        string segNorm = NormalizeText(seg);
                        if (string.IsNullOrWhiteSpace(segNorm)) continue;

                        // Kiểm tra segment độc lập chỉ ghi "studio"
                        if (segNorm == "studio" || segNorm == "tai studio" || segNorm == "o studio" || segNorm == "chup tai studio")
                        {
                            return "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";
                        }

                        // Bỏ qua segment chỉ là ngày hoặc chỉ là giờ
                        if (IsPureDateSegment(seg)) continue;
                        if (IsPureTimeSegment(seg)) continue;

                        // Bỏ qua segment chỉ là tên gói / lời mở đầu đặt lịch
                        if (IsPureServiceOrCommandSegment(seg, matchedServices)) continue;

                        // Bóc sạch tiền tố địa chỉ nếu có trong segment
                        string cleanedSeg = Regex.Replace(seg, @"^(?:địa\s*chỉ(?:\s*chụp)?|địa\s*điểm(?:\s*chụp)?|chụp\s*tại|chụp\s*ở|tại|ở|address)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
                        // Nếu segment trộn lẫn "ngày/giờ + địa chỉ" hoặc "ngày/giờ + tên gói"
                        cleanedSeg = StripInlineDateTimeFromSegment(cleanedSeg);
                        if (string.IsNullOrWhiteSpace(cleanedSeg) || IsPureServiceOrCommandSegment(cleanedSeg, matchedServices)) continue;
                        if (cleanedSeg.Length >= 2)
                        {
                            locationParts.Add(cleanedSeg);
                        }
                    }

                    if (locationParts.Any())
                    {
                        string joined = string.Join(", ", locationParts).Trim(' ', ',', '.', '-', ':');
                        if (joined.Length >= 3)
                            return joined;
                    }
                }
            }

            // 2. Dạng ngôn ngữ tự nhiên có từ khóa chỉ địa chỉ: "địa chỉ ...", "tại ...", "ở ..."
            var match = Regex.Match(
                trimmed,
                @"(?:địa\s*chỉ(?:\s*chụp)?|địa\s*điểm(?:\s*chụp)?|chụp\s*tại|chụp\s*ở|tại|ở|address)\s*:?\s*([^;\n]+)",
                RegexOptions.IgnoreCase);

            if (match.Success)
            {
                string addr = match.Groups[1].Value.Trim();
                addr = Regex.Split(addr, @"\s+(?:vào\s+ngày|ngày\s+\d|lúc\s+\d|\d{1,2}h\b|\d{1,2}:\d{2}|khung\s+giờ|gói\s+)", RegexOptions.IgnoreCase)[0];
                addr = addr.Trim(' ', ',', '.', '-', ':', '+');
                string addrNorm = NormalizeText(addr);
                if (addrNorm == "studio" || addrNorm == "hama studio")
                    return "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";
                if (addr.Length >= 3)
                    return addr;
            }

            // 3. Dạng tự do KHÔNG dấu phẩy và KHÔNG từ khóa "tại/ở" (VD: "doanh nhân ngày mai 10 giờ 9 châu văn liêm đà nẵng")
            string residual = ExtractResidualAddress(trimmed, matchedServices);
            if (!string.IsNullOrWhiteSpace(residual))
            {
                string resNorm = NormalizeText(residual);
                if (resNorm == "studio" || resNorm == "hama studio")
                    return "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";
                return residual;
            }

            // 4. Nếu đang trong luồng chờ đúng duy nhất địa chỉ, chấp nhận câu trả lời ngắn gọn của khách
            if (waitingOnlyForAddress)
            {
                if (normFull == "studio" || normFull.Contains("tai studio") || normFull.Contains("chup tai studio"))
                    return "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";

                string cleaned = Regex.Replace(trimmed, @"^(?:địa\s*chỉ|tại|ở)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
                if (cleaned.Length >= 3 && !ContainsAny(NormalizeText(cleaned), "huy", "thoi", "bang gia", "bao nhieu"))
                    return cleaned;
            }

            return null;
        }

        private static bool IsPureDateSegment(string seg)
        {
            if (!TryExtractDate(seg).HasValue) return false;
            string s = NormalizeText(seg);
            s = Regex.Replace(s, @"\b(hom nay|ngay mai|ngay kia|ngay mot|today|tomorrow|vao|ngay|thang|nam|luc)\b", " ");
            s = Regex.Replace(s, @"\b\d{1,4}([\/\-]\d{1,2}){1,2}\b", " ");
            s = Regex.Replace(s, @"\b\d{1,4}\b", " ");
            s = Regex.Replace(s, @"[^a-z0-9]", "").Trim();
            return s.Length == 0;
        }

        private static bool IsPureTimeSegment(string seg)
        {
            string dummy;
            if (TryExtractTimeSlot(seg, out dummy) == null) return false;
            string s = NormalizeText(seg);
            s = Regex.Replace(s, @"\b\d{1,2}\s*(?::\d{2}|h\d{0,2}|gio(?:\s*\d{2})?)\s*(?:sang|trua|chieu|toi|am|pm)?\b", " ");
            s = Regex.Replace(s, @"\b(khung|gio|luc|vao|buoi|sang|trua|chieu|muon|toi|doi|sang)\b", " ");
            s = Regex.Replace(s, @"[^a-z0-9]", "").Trim();
            return s.Length == 0;
        }

        private static bool IsPureServiceOrCommandSegment(string seg, List<DichVu> matchedServices)
        {
            string norm = NormalizeText(seg);
            // Nếu segment có chứa số nhà (chữ số kèm tên đường) hoặc tên tỉnh/thành phổ biến -> KHÔNG phải tên gói
            if (Regex.IsMatch(norm, @"\b\d+[a-z]?\s+[a-z]{2,}")) return false;
            if (ContainsAny(norm, "da nang", "ha noi", "ho chi minh", "sai gon", "hue", "hoi an", "quang nam", "quang ngai", "nha trang", "da lat", "ha tinh", "duong", "phuong", "quan", "thanh pho", "bien"))
                return false;

            var words = TokenizeWords(norm);
            if (!words.Any()) return true;

            var nonAddrWords = new HashSet<string>
            {
                "toi", "minh", "em", "anh", "chi", "muon", "can", "dat", "lich", "book", "booking", "chup",
                "goi", "dich", "vu", "chon", "cho", "giup", "len", "dang", "ky", "anh", "la", "va", "voi",
                "cuoi", "prewedding", "wedding", "studio", "ngoai", "canh", "cao", "cap", "co", "ban",
                "ky", "yeu", "lop", "premium", "gia", "dinh", "niem", "chan", "dung", "nghe", "thuat",
                "portrait", "profile", "doanh", "nhan", "san", "pham", "my", "nang", "tho", "vuon", "hoa",
                "su", "kien", "event", "nua", "ngay", "em", "be", "newborn", "baby", "tot", "nghiep"
            };

            if (matchedServices != null)
            {
                foreach (var svc in matchedServices)
                {
                    foreach (var w in TokenizeWords(NormalizeText(svc.TenDichVu)))
                        nonAddrWords.Add(w);
                    if (svc.DanhMucDichVu != null)
                    {
                        foreach (var w in TokenizeWords(NormalizeText(svc.DanhMucDichVu.TenDanhMuc)))
                            nonAddrWords.Add(w);
                    }
                }
            }

            int unknownCount = words.Count(w => !nonAddrWords.Contains(w));
            return unknownCount == 0;
        }

        private static string StripInlineDateTimeFromSegment(string seg)
        {
            string s = seg;
            s = Regex.Replace(s, @"\b(?:vào\s+)?(?:ngày\s+)?\d{1,2}[\/\-]\d{1,2}(?:[\/\-]\d{4})?\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:lúc\s+)?\d{1,2}\s*(?::\d{2}|h\d{0,2}|giờ(?:\s*\d{2})?)\s*(?:sáng|trưa|chiều|tối|am|pm)?\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:hôm\s+nay|ngày\s+mai|ngày\s+kia)\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"^(?:tại|ở|địa\s*chỉ|địa\s*điểm)\s*:?\s*", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s{2,}", " ").Trim(' ', ',', '.', '-', ':');
        }

        private static string ExtractResidualAddress(string rawMessage, List<DichVu> matchedServices)
        {
            string s = rawMessage;
            // Xóa ngày & giờ
            s = Regex.Replace(s, @"\b\d{4}[\/\-]\d{1,2}[\/\-]\d{1,2}\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:vào\s+)?(?:ngày\s+)?\d{1,2}[\/\-]\d{1,2}(?:[\/\-]\d{4})?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?:ngày\s*)?\b\d{1,2}\s+tháng\s+\d{1,2}(?:\s*(?:năm\s*)?\d{4})?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:hôm\s+nay|ngày\s+mai|ngày\s+kia|ngày\s+mốt)\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:lúc\s+|khung\s+giờ\s+)?\d{1,2}\s*(?::\d{2}|h\d{0,2}|giờ(?:\s*\d{2})?)\s*(?:sáng|trưa|chiều|tối|am|pm)?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:buổi\s+)?(?:sáng|trưa|chiều\s+muộn|chiều|tối)\b", " ", RegexOptions.IgnoreCase);

            // Xóa cụm tên gói đã khớp
            if (matchedServices != null)
            {
                foreach (var svc in matchedServices)
                {
                    if (!string.IsNullOrWhiteSpace(svc.TenDichVu))
                        s = Regex.Replace(s, Regex.Escape(svc.TenDichVu), " ", RegexOptions.IgnoreCase);
                }
            }

            // Xóa các từ khóa đặt lịch & từ khóa tên gói ngắn ở đầu câu
            var strippedTokens = new List<string>();
            var leadNoise = new HashSet<string>
            {
                "toi", "minh", "em", "anh", "chi", "muon", "can", "dat", "lich", "book", "chup",
                "goi", "dich", "vu", "chon", "cho", "giup", "len", "dang", "ky", "vao", "luc",
                "ngay", "gio", "khung", "nhanh", "nhe", "nha", "a", "voi", "tai", "o", "dia", "chi", "diem",
                "cuoi", "prewedding", "wedding", "ky", "yeu", "gia", "dinh", "chan", "dung",
                "profile", "doanh", "nhan", "san", "pham", "my", "pham", "nang", "tho", "su", "kien",
                "em", "be", "newborn", "cao", "cap", "co", "ban", "ngoai", "canh", "premium", "lop"
            };

            var rawParts = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool startedAddress = false;
            foreach (var tok in rawParts)
            {
                string cleanTok = tok.Trim(',', '.', ';', '-', ':', '+');
                string normTok = NormalizeText(cleanTok);
                if (string.IsNullOrEmpty(normTok)) continue;

                if (!startedAddress && leadNoise.Contains(normTok))
                    continue;

                startedAddress = true;
                strippedTokens.Add(tok);
            }

            // Cắt các từ đệm cuối câu ("nhé", "ạ", "giúp tôi")
            while (strippedTokens.Count > 0)
            {
                string lastNorm = NormalizeText(strippedTokens[strippedTokens.Count - 1].Trim(',', '.', '!', '?', ' '));
                if (lastNorm == "nhe" || lastNorm == "a" || lastNorm == "nha" || lastNorm == "giup" || lastNorm == "toi" || lastNorm == "voi")
                    strippedTokens.RemoveAt(strippedTokens.Count - 1);
                else
                    break;
            }

            string candidate = string.Join(" ", strippedTokens).Trim(' ', ',', '.', '-', ':', ';', '+');
            if (candidate.Length < 4) return null;

            // Tuyệt đối không bắt nhầm câu hỏi (hỏi lịch trống, hỏi giá, hỏi gói...) thành địa chỉ
            string candNorm = NormalizeText(candidate);
            if (candidate.Contains("?") || ContainsAny(candNorm,
                "con trong", "trong khong", "lich trong", "con cho", "con lich", "nhung goi nao",
                "goi nao", "gio nao", "khung gio nao", "bao nhieu", "nhu the nao", "co khong",
                "tu van", "so sanh", "re nhat", "dat nhat", "cao nhat", "thap nhat", "duoi ",
                "bang gia", "dac quyen", "bo sung", "available", "what", "which", "how much"))
            {
                return null;
            }

            // Yêu cầu tối thiểu có số nhà hoặc >= 2 từ để tránh bắt nhầm 1 từ rời rạc
            var candWords = TokenizeWords(candNorm);
            if (candWords.Count < 2 && !Regex.IsMatch(candidate, @"\d"))
                return null;

            return candidate;
        }

        private static string BuildDateAvailabilityText(MongoDBContext db, StudioSnapshot snap, DateTime targetDate, List<DichVu> filterServices = null)
        {
            var rangeStart = targetDate.Date.AddDays(-1);
            var rangeEnd = targetDate.Date.AddDays(2);
            var bookings = db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy")
                .ToList()
                .Where(b => b.NgayChup.ToLocalTime().Date == targetDate.Date || b.NgayChup.Date == targetDate.Date)
                .ToList();

            var servicesToCheck = (filterServices != null && filterServices.Any())
                ? filterServices
                : snap.Services;

            var sb = new StringBuilder();
            sb.AppendLine($"Tình trạng lịch trống ngày **{targetDate:dd/MM/yyyy}** (5 khung giờ chính thức: `{string.Join("`, `", OfficialSlots)}`):");

            var fullyOpen = new List<DichVu>();
            var partiallyBooked = new List<string>();
            var fullyBooked = new List<string>();

            foreach (var svc in servicesToCheck)
            {
                int maxSlots = Math.Max(1, svc.GioiHanTho);
                var svcBookings = bookings.Where(b => b.MaDichVu == svc.MaDichVu).ToList();
                if (!svcBookings.Any())
                {
                    fullyOpen.Add(svc);
                    continue;
                }

                var openSlots = new List<string>();
                var closedSlots = new List<string>();
                foreach (var s in OfficialSlots)
                {
                    int cnt = svcBookings.Count(b => string.Equals((b.KhungGio ?? "").Trim(), s, StringComparison.OrdinalIgnoreCase));
                    if (cnt < maxSlots) openSlots.Add($"{s} (còn {maxSlots - cnt}/{maxSlots})");
                    else closedSlots.Add(s);
                }

                if (!openSlots.Any())
                {
                    fullyBooked.Add($"• **{svc.TenDichVu}**: Đã kín tất cả các khung giờ.");
                }
                else
                {
                    string closedNote = closedSlots.Any() ? $" | Hết chỗ: {string.Join(", ", closedSlots)}" : "";
                    partiallyBooked.Add($"• **{svc.TenDichVu}** ({svc.GiaTien.ToString("N0", ViCulture)} đ): Còn trống {string.Join(", ", openSlots)}{closedNote}");
                }
            }

            if (fullyOpen.Any())
            {
                sb.AppendLine($"- **Còn trống đầy đủ cả 5 khung giờ** ({fullyOpen.Count} gói):");
                foreach (var svc in fullyOpen)
                {
                    sb.AppendLine($"  • **{svc.TenDichVu}** — {svc.GiaTien.ToString("N0", ViCulture)} đ (tối đa {Math.Max(1, svc.GioiHanTho)} ekip/ca)");
                }
            }

            if (partiallyBooked.Any())
            {
                sb.AppendLine("- **Gói đã có khách đặt một phần (vẫn còn chỗ):**");
                foreach (var line in partiallyBooked) sb.AppendLine("  " + line);
            }

            if (fullyBooked.Any())
            {
                sb.AppendLine("- **Gói đã kín lịch trong ngày:**");
                foreach (var line in fullyBooked) sb.AppendLine("  " + line);
            }

            return sb.ToString().Trim();
        }

        private static string BuildSystemInstruction(MongoDBContext db, StudioSnapshot snap, DateTime? queriedDate, ChatBookingDraft draft, string uiLang)
        {
            var contact = GetPublicContactInfo();
            var sb = new StringBuilder();

            sb.AppendLine("Bạn là Trợ lý AI chính thức của Hama Studio (studio chụp ảnh nghệ thuật tại Đà Nẵng).");
            sb.AppendLine("NHIỆM VỤ:");
            sb.AppendLine("1. Phân tích ngôn ngữ tự nhiên của khách hàng và CHỈ trả lời dựa trên DỮ LIỆU DATABASE HAMA STUDIO bên dưới.");
            sb.AppendLine("2. Trả lời thân thiện, ngắn gọn, ĐÚNG TRỌNG TÂM câu hỏi khách vừa nêu, đúng ngôn ngữ khách dùng (ưu tiên: " + (string.IsNullOrEmpty(uiLang) ? "vi" : uiLang) + ").");
            sb.AppendLine("   - PHÂN BIỆT RÕ CÂU HỎI TRA CỨU (hỏi lịch trống ngày mai/ngày cụ thể, hỏi bảng giá, so sánh gói, hỏi dịch vụ bổ sung...) VỚI YÊU CẦU ĐẶT LỊCH: Nếu khách chỉ đang HỎI (ví dụ: 'ngày mai còn trống những gói nào?', 'gói nào rẻ nhất?'), hãy trả lời TRỰC TIẾP câu hỏi dựa trên dữ liệu bên dưới — TUYỆT ĐỐI KHÔNG tự ý tạo bản nháp đặt lịch hay coi nội dung câu hỏi là địa chỉ.");
            sb.AppendLine("3. HỖ TRỢ ĐẶT LỊCH NHANH: Chỉ khi khách thể hiện ý định ĐẶT LỊCH (hoặc gửi đủ cụm tên gói + ngày + giờ + địa chỉ), bạn mới ánh xạ sang đúng MaDichVu, ngày (yyyy-MM-dd từ hôm nay " + DateTime.Today.ToString("yyyy-MM-dd") + " trở đi), giờ (5 khung giờ chính thức: 08:00, 10:00, 14:00, 16:00, 19:00), và địa chỉ (hoặc 'Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)' nếu khách chọn chụp tại studio).");
            sb.AppendLine("   - Nếu khách muốn đặt lịch nhưng còn thiếu thông tin nào (gói chụp / ngày / giờ / địa chỉ), hãy hỏi ngắn gọn những mục còn thiếu và gợi ý các gói phù hợp.");
            sb.AppendLine("   - Khi đã xác định ĐỦ cả 4 thông tin (serviceId, date định dạng yyyy-MM-dd từ hôm nay " + DateTime.Today.ToString("yyyy-MM-dd") + " trở đi, slot thuộc 08:00/10:00/14:00/16:00/19:00, address), hãy trả lời ngắn gọn rằng bạn đã lên lịch dự kiến và BẮT BUỘC gắn ở dòng cuối cùng đúng định dạng:");
            sb.AppendLine("     [[BOOKING_DRAFT:{\"serviceId\":1,\"date\":\"2026-12-25\",\"slot\":\"14:00\",\"address\":\"123 Võ Nguyên Giáp, Đà Nẵng\"}]]");
            sb.AppendLine("   - Hệ thống server sẽ tự động kiểm tra lịch trống thực tế trong MongoDB và hiển thị thẻ Xác nhận lịch / Chỉnh sửa lịch cho khách.");
            sb.AppendLine($"4. QUY TẮC NGOÀI PHẠM VI DATABASE: Nếu câu hỏi KHÔNG có trong dữ liệu bên dưới (thương lượng giảm giá riêng, khiếu nại, concept thiết kế riêng chưa có trong bảng giá, hợp tác, câu hỏi ngoài Hama Studio...), KHÔNG bịa đặt; mời khách liên hệ Admin và thêm đúng `{ContactMarker}` ở dòng cuối cùng.");
            sb.AppendLine();

            if (draft != null && draft.IsActive)
            {
                sb.AppendLine("=== THÔNG TIN LỊCH KHÁCH ĐANG ĐIỀN DỞ TRONG PHIÊN NÀY ===");
                sb.AppendLine($"- MaDichVu: {(draft.MaDichVu.HasValue ? draft.MaDichVu.Value.ToString() : "chưa có")}");
                sb.AppendLine($"- NgayChup: {(string.IsNullOrEmpty(draft.NgayChup) ? "chưa có" : draft.NgayChup)}");
                sb.AppendLine($"- KhungGio: {(string.IsNullOrEmpty(draft.KhungGio) ? "chưa có" : draft.KhungGio)}");
                sb.AppendLine($"- DiaDiem: {(string.IsNullOrEmpty(draft.DiaDiem) ? "chưa có" : draft.DiaDiem)}");
                sb.AppendLine();
            }

            sb.AppendLine("=== THÔNG TIN CÔNG KHAI HAMA STUDIO ===");
            sb.AppendLine($"- Ngày hiện tại: {DateTime.Today:dd/MM/yyyy} ({DateTime.Today:yyyy-MM-dd})");
            sb.AppendLine($"- Tên studio: {contact.StudioName} (thành lập năm 2019)");
            sb.AppendLine($"- Địa chỉ: {contact.Address}");
            sb.AppendLine($"- Hotline / Điện thoại: {contact.Phone}");
            sb.AppendLine($"- Email công khai: {contact.Email}");
            sb.AppendLine($"- Giờ mở cửa: {contact.Hours}");
            sb.AppendLine($"- Khung giờ nhận chụp chính thức: {string.Join(", ", OfficialSlots)}");
            sb.AppendLine("- Quy trình thanh toán: Đặt cọc 30% hoặc thanh toán 100% qua VietQR / ATM nội địa; 70% còn lại thanh toán sau buổi chụp.");
            sb.AppendLine("- Chính sách phí phụ thu di chuyển (pol_travel_200km_v5, tính từ Hama Studio Đà Nẵng):");
            sb.AppendLine("  • 0 – 10 km (hoặc chụp tại studio): Miễn phí (0 đ).");
            sb.AppendLine("  • 10 – 30 km: 6.000 đ/km (tối đa 120.000 đ).");
            sb.AppendLine("  • 30 – 60 km: Trọn gói 500.000 đ.");
            sb.AppendLine("  • 60 – 120 km: Trọn gói 900.000 đ.");
            sb.AppendLine("  • 120 – 200 km: Trọn gói 1.600.000 đ.");
            sb.AppendLine("  • Trên 200 km (hoặc không đo được khoảng cách): Khóa tự động tính phí di chuyển, khách vẫn có thể đặt lịch trước và cần liên hệ trực tiếp Admin để chốt phí phụ thu di chuyển (đơn sẽ gắn cảnh báo 'Liên hệ Studio ngay' và ghi chú 'Chưa chốt phí phụ thu di chuyển').");
            sb.AppendLine();

            sb.AppendLine("=== DANH MỤC DỊCH VỤ (MongoDB: DanhMucDichVu) ===");
            foreach (var c in snap.Categories)
                sb.AppendLine($"- [ID {c.MaDanhMuc}] {c.TenDanhMuc}");
            sb.AppendLine();

            sb.AppendLine("=== DANH SÁCH GÓI DỊCH VỤ (MongoDB: DichVu + DacQuyen + DichVuBoSung + DanhGia) ===");
            foreach (var s in snap.Services)
            {
                string catName = s.DanhMucDichVu != null ? s.DanhMucDichVu.TenDanhMuc : "Chưa phân loại";
                sb.AppendLine($"* serviceId={s.MaDichVu}: {s.TenDichVu} | Danh mục: {catName} | Giá: {s.GiaTien.ToString("N0", ViCulture)} đ | Giới hạn ekip/khung giờ: {s.GioiHanTho}");
                if (!string.IsNullOrWhiteSpace(s.MoTa))
                    sb.AppendLine($"  Mô tả: {s.MoTa}");
                if (s.DacQuyens != null && s.DacQuyens.Any())
                    sb.AppendLine("  Đặc quyền: " + string.Join("; ", s.DacQuyens.Select(p => $"{p.TieuDe}: {p.NoiDung}")));
                if (s.DichVuBoSungs != null && s.DichVuBoSungs.Any())
                    sb.AppendLine("  Dịch vụ bổ sung: " + string.Join("; ", s.DichVuBoSungs.Select(a => $"{a.TenDVBS} (+{a.GiaTien.ToString("N0", ViCulture)} đ)")));
                if (snap.ReviewCountByService.TryGetValue(s.MaDichVu, out int revCnt) && revCnt > 0)
                    sb.AppendLine($"  Đánh giá: {snap.AvgRatingByService[s.MaDichVu]:F1}/5 sao ({revCnt} lượt)");
            }
            sb.AppendLine();

            if (snap.Reviews.Any())
                sb.AppendLine($"=== ĐÁNH GIÁ STUDIO: {snap.OverallAvgRating:F1}/5 sao ({snap.Reviews.Count} lượt) ===");

            if (snap.Portfolios.Any())
                sb.AppendLine("=== PORTFOLIO TIÊU BIỂU: " + string.Join(", ", snap.Portfolios.Take(10).Select(p => p.TieuDe).Where(t => !string.IsNullOrWhiteSpace(t))) + " ===");

            if (queriedDate.HasValue)
                sb.AppendLine("\n=== " + BuildDateAvailabilityText(db, snap, queriedDate.Value));

            return sb.ToString();
        }

        public static async Task<ChatReplyResult> AskAsync(
            MongoDBContext db,
            string userMessage,
            string previousInteractionId,
            ChatBookingDraft currentDraft,
            bool isLoggedIn,
            string uiLang)
        {
            var snap = LoadSnapshot(db);
            DateTime? queriedDate = TryExtractDate(userMessage);

            string apiKey = EnvConfig.Get("GEMINI_API_KEY", "GeminiApiKey");
            bool hasGeminiKey = !string.IsNullOrWhiteSpace(apiKey) &&
                                !apiKey.Equals("YOUR_GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase);

            if (hasGeminiKey)
            {
                string configuredModel = EnvConfig.Get("GEMINI_MODEL", "GeminiModel");
                var candidateModels = new List<string>();
                if (!string.IsNullOrWhiteSpace(configuredModel)) candidateModels.Add(configuredModel.Trim());
                foreach (var fallback in new[] { "gemini-3.5-flash-lite", "gemini-flash-latest" })
                {
                    if (!candidateModels.Any(m => m.Equals(fallback, StringComparison.OrdinalIgnoreCase)))
                        candidateModels.Add(fallback);
                }

                string systemInstruction = BuildSystemInstruction(db, snap, queriedDate, currentDraft, uiLang);
                ChatReplyResult geminiRes = null;

                for (int i = 0; i < candidateModels.Count; i++)
                {
                    string prevForTry = (i == 0) ? previousInteractionId : null;
                    geminiRes = await TryCallGeminiInteractionsAsync(db, snap, apiKey, candidateModels[i], systemInstruction, userMessage, prevForTry, isLoggedIn);
                    if (geminiRes != null) break;
                }

                if (geminiRes != null)
                {
                    if (geminiRes.BookingProposal == null)
                        AttachRelevantLinks(geminiRes, userMessage, snap);
                    return geminiRes;
                }
            }

            return AnswerWithLocalNlp(db, snap, userMessage, queriedDate, currentDraft, isLoggedIn);
        }

        private static async Task<ChatReplyResult> TryCallGeminiInteractionsAsync(
            MongoDBContext db,
            StudioSnapshot snap,
            string apiKey,
            string model,
            string systemInstruction,
            string userMessage,
            string previousInteractionId,
            bool isLoggedIn)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                var payload = new JObject
                {
                    ["model"] = model,
                    ["system_instruction"] = systemInstruction,
                    ["input"] = userMessage,
                    ["generation_config"] = new JObject
                    {
                        ["max_output_tokens"] = 750
                    }
                };

                if (!string.IsNullOrWhiteSpace(previousInteractionId))
                    payload["previous_interaction_id"] = previousInteractionId;

                using (var req = new HttpRequestMessage(HttpMethod.Post, "https://generativelanguage.googleapis.com/v1beta/interactions"))
                {
                    req.Headers.Add("x-goog-api-key", apiKey);
                    req.Headers.Add("Api-Revision", "2026-05-20");
                    req.Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json");

                    var resp = await _http.SendAsync(req);
                    string body = await resp.Content.ReadAsStringAsync();

                    if (!resp.IsSuccessStatusCode)
                    {
                        Console.WriteLine($"[Gemini] {model} HTTP {(int)resp.StatusCode}: {body}");
                        return null;
                    }

                    var json = JObject.Parse(body);
                    string newId = json["id"]?.ToString();
                    var textBuilder = new StringBuilder();

                    var steps = json["steps"] as JArray;
                    if (steps != null)
                    {
                        foreach (var step in steps)
                        {
                            if ((step["type"]?.ToString() ?? "") == "model_output")
                            {
                                var contents = step["content"] as JArray;
                                if (contents != null)
                                {
                                    foreach (var item in contents)
                                    {
                                        if ((item["type"]?.ToString() ?? "") == "text")
                                        {
                                            string t = item["text"]?.ToString();
                                            if (!string.IsNullOrEmpty(t))
                                                textBuilder.Append(t);
                                        }
                                    }
                                }
                            }
                        }
                    }

                    string rawText = textBuilder.ToString().Trim();
                    if (string.IsNullOrEmpty(rawText))
                        return null;

                    bool needsAdmin = rawText.IndexOf(ContactMarker, StringComparison.OrdinalIgnoreCase) >= 0;
                    string cleanReply = Regex.Replace(rawText, @"\[\[CONTACT_ADMIN\]\]", "", RegexOptions.IgnoreCase).Trim();

                    var result = new ChatReplyResult
                    {
                        Reply = cleanReply,
                        PoweredBy = "gemini",
                        NeedsAdminContact = needsAdmin,
                        NewInteractionId = newId,
                        ContactInfo = needsAdmin ? GetPublicContactInfo() : null
                    };

                    // Parse structured [[BOOKING_DRAFT:{...}]] nếu Gemini đã thu thập đủ 4 thông tin
                    var draftMatch = Regex.Match(cleanReply, @"\[\[BOOKING_DRAFT:(\{.*?\})\]\]", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    if (draftMatch.Success)
                    {
                        result.Reply = cleanReply.Replace(draftMatch.Value, "").Trim();
                        try
                        {
                            var bJson = JObject.Parse(draftMatch.Groups[1].Value);
                            int svcId = bJson["serviceId"]?.Value<int>() ?? 0;
                            string dateStr = bJson["date"]?.ToString() ?? "";
                            string slotStr = bJson["slot"]?.ToString() ?? "";
                            string addrStr = bJson["address"]?.ToString() ?? "";

                            var svc = snap.Services.FirstOrDefault(s => s.MaDichVu == svcId);
                            if (svc != null &&
                                DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt) &&
                                dt.Date >= DateTime.Today &&
                                !string.IsNullOrWhiteSpace(addrStr))
                            {
                                var proposal = BuildBookingProposal(db, svc, dt, slotStr, addrStr, isLoggedIn);
                                result.BookingProposal = proposal;
                                result.UpdatedDraft = new ChatBookingDraft
                                {
                                    MaDichVu = svc.MaDichVu,
                                    NgayChup = proposal.NgayChup,
                                    KhungGio = proposal.KhungGio,
                                    DiaDiem = proposal.DiaDiem,
                                    IsActive = true
                                };

                                if (!proposal.IsSlotAvailable)
                                {
                                    result.Reply += $"\n⚠️ Rất tiếc khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của gói **{svc.TenDichVu}** hiện đã kín lịch ({proposal.BookedCount}/{proposal.MaxSlots} ekip).";
                                    if (proposal.AlternativeSlots.Any())
                                    {
                                        result.Reply += " Bạn có thể chọn khung giờ còn trống khác bên dưới!";
                                        foreach (var alt in proposal.AlternativeSlots)
                                            result.FollowUpSuggestions.Add($"Đổi sang khung giờ {alt}");
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    return result;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Gemini call exception: " + ex.Message);
                return null;
            }
        }

        private static void AttachRelevantLinks(ChatReplyResult res, string userMessage, StudioSnapshot snap)
        {
            string combined = NormalizeText(userMessage + " " + res.Reply);
            var matched = FindMatchingServices(combined, snap);
            foreach (var svc in matched.Take(2))
            {
                res.QuickLinks.Add(new ChatQuickLink
                {
                    Label = "Xem gói " + svc.TenDichVu,
                    Url = "/Home/ServiceDetail/" + svc.MaDichVu
                });
            }

            if (combined.Contains("dat lich") || combined.Contains("book") || matched.Any())
            {
                string bookUrl = matched.Count == 1 ? ("/Booking?serviceId=" + matched[0].MaDichVu) : "/Booking";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch ngay", Url = bookUrl });
            }
            else if (combined.Contains("bang gia") || combined.Contains("dich vu"))
            {
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem tất cả dịch vụ", Url = "/Home/Services" });
            }

            if (res.NeedsAdminContact)
            {
                res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi yêu cầu cho Admin", Url = "/Home/About#contact-section" });
            }
        }

        // =========================================================================
        // BỘ PHÂN TÍCH NGÔN NGỮ TỰ NHIÊN DỰ PHÒNG (HỖ TRỢ ĐẦY ĐỦ AI ĐẶT LỊCH)
        // =========================================================================
        private static ChatReplyResult AnswerWithLocalNlp(
            MongoDBContext db,
            StudioSnapshot snap,
            string userMessage,
            DateTime? queriedDate,
            ChatBookingDraft existingDraft,
            bool isLoggedIn)
        {
            string norm = NormalizeText(userMessage);
            var res = new ChatReplyResult { PoweredBy = "local-nlp" };

            // 0. Nếu khách muốn hủy bản nháp đặt lịch đang điền dở
            if (existingDraft != null && existingDraft.IsActive &&
                ContainsAny(norm, "huy dat", "thoi khong dat", "bo qua", "cancel booking"))
            {
                res.UpdatedDraft = new ChatBookingDraft { IsActive = false };
                res.Reply = "Tôi đã hủy bản nháp đặt lịch vừa rồi. Khi nào cần đặt lại hoặc xem bảng giá, bạn cứ nhắn tôi nhé!";
                return res;
            }

            // 1. Kiểm tra nhu cầu liên hệ Admin / yêu cầu ngoài phạm vi rõ ràng
            if (ContainsAny(norm, "admin", "nhan vien", "tu van truc tiep", "khieu nai", "hoan tien",
                "giam gia rieng", "voucher", "khuyen mai", "hop tac", "tuyen dung", "concept rieng",
                "doi lich gap", "gap chu", "contact admin", "human"))
            {
                res.Reply = "Yêu cầu này cần được trao đổi trực tiếp để đội ngũ Hama Studio hỗ trợ chính xác nhất cho bạn. Bạn vui lòng liên hệ Admin qua các kênh công khai bên dưới nhé!";
                res.NeedsAdminContact = true;
                res.ContactInfo = GetPublicContactInfo();
                res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi lời nhắn cho Admin", Url = "/Home/About#contact-section" });
                return res;
            }

            // 2. KIỂM TRA CÂU HỎI LỊCH TRỐNG TRƯỚC KHI PHÂN TÍCH ĐẶT LỊCH
            var matchedServices = FindMatchingServices(norm, snap);
            string timeRoundedNote;
            string extractedSlot = TryExtractTimeSlot(userMessage, out timeRoundedNote);

            bool asksAvailability = ContainsAny(norm,
                "con trong", "lich trong", "trong khong", "con cho", "con lich",
                "trong nhung", "nhung goi nao", "gio nao trong", "khung gio nao",
                "con slot", "slot trong", "available");

            bool asksBookingRulesOnly = ContainsAny(norm, "quy dinh", "nhu the nao", "cach dat", "quy trinh", "dat coc", "thanh toan", "huy lich", "bao nhieu %");
            bool explicitBookingIntent = !asksBookingRulesOnly && !asksAvailability &&
                ContainsAny(norm, "dat lich", "len lich", "dat chup", "dang ky chup", "book lich", "muon dat", "cho dat", "chup goi", "doi sang khung gio", "doi khung gio", "doi gio");

            if (asksAvailability && !explicitBookingIntent)
            {
                DateTime targetDate = queriedDate ?? DateTime.Today.AddDays(1);
                res.Reply = BuildDateAvailabilityText(db, snap, targetDate, matchedServices)
                    + "\n\nNếu bạn muốn đặt luôn, chỉ cần nhắn **tên gói + ngày + khung giờ + địa chỉ** (hoặc *chụp tại studio*) là tôi lên lịch dự kiến ngay!";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Mở trang Đặt lịch", Url = matchedServices.Count == 1 ? ("/Booking?serviceId=" + matchedServices[0].MaDichVu) : "/Booking" });
                return res;
            }

            bool waitingOnlyForAddress = existingDraft != null && existingDraft.IsActive &&
                existingDraft.MaDichVu.HasValue &&
                !string.IsNullOrEmpty(existingDraft.NgayChup) &&
                !string.IsNullOrEmpty(existingDraft.KhungGio) &&
                string.IsNullOrEmpty(existingDraft.DiaDiem);

            string extractedAddress = TryExtractAddress(userMessage, waitingOnlyForAddress, matchedServices);

            int extractedFieldsCount =
                (matchedServices.Any() ? 1 : 0) +
                (queriedDate.HasValue ? 1 : 0) +
                (!string.IsNullOrEmpty(extractedSlot) ? 1 : 0) +
                (!string.IsNullOrEmpty(extractedAddress) ? 1 : 0);

            bool continueActiveDraft = existingDraft != null && existingDraft.IsActive && extractedFieldsCount >= 1 &&
                !asksAvailability &&
                !ContainsAny(norm, "bang gia", "danh gia", "portfolio", "gallery", "dia chi studio", "gio mo cua");

            bool looksLikeBookingShorthand = !asksBookingRulesOnly && !asksAvailability && !userMessage.Contains("?") && (
                (extractedFieldsCount >= 2 && (queriedDate.HasValue || !string.IsNullOrEmpty(extractedSlot) || !string.IsNullOrEmpty(extractedAddress))) ||
                (userMessage.Contains("+") && extractedFieldsCount >= 2)
            );

            if (explicitBookingIntent || continueActiveDraft || looksLikeBookingShorthand)
            {
                return HandleLocalBookingFlow(db, snap, userMessage, matchedServices, queriedDate, extractedSlot, timeRoundedNote, extractedAddress, existingDraft, isLoggedIn);
            }

            // 3. Chào hỏi
            if (IsGreetingOnly(norm))
            {
                string cats = string.Join(", ", snap.Categories.Select(c => c.TenDanhMuc));
                res.Reply = $"Xin chào! Tôi là trợ lý AI của Hama Studio. Hiện studio có **{snap.Services.Count} gói chụp** ({cats}).\nBạn có thể hỏi bảng giá, đặc quyền, hoặc nhắn trực tiếp **tên gói + ngày + giờ + địa chỉ** để tôi lên lịch giúp bạn ngay nhé!";
                res.FollowUpSuggestions = GetSuggestedQuestions(db).Take(3).ToList();
                return res;
            }

            // 4. Hỏi lịch trống theo ngày cụ thể
            if (queriedDate.HasValue && ContainsAny(norm, "lich", "trong", "slot", "con cho", "khung gio", "available"))
            {
                res.Reply = BuildDateAvailabilityText(db, snap, queriedDate.Value) + "\nNếu muốn đặt luôn, bạn chỉ cần nhắn **tên gói + khung giờ + địa chỉ** là tôi lên lịch ngay!";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Mở trang Đặt lịch", Url = "/Booking" });
                return res;
            }

            // 5. Hỏi chi tiết gói chụp khớp trong MongoDB
            bool asksPrivileges = ContainsAny(norm, "dac quyen", "quyen loi", "bao gom", "gom gi", "co gi", "benefit", "include");
            bool asksAddons = ContainsAny(norm, "bo sung", "them", "phu thu", "addon", "extra", "makeup", "trang diem", "flycam", "in anh", "album");

            if (matchedServices.Any() && !ContainsAny(norm, "tat ca cac goi", "toan bo bang gia"))
            {
                var sb = new StringBuilder();
                foreach (var svc in matchedServices.Take(3))
                {
                    string cat = svc.DanhMucDichVu != null ? $" ({svc.DanhMucDichVu.TenDanhMuc})" : "";
                    sb.AppendLine($"• **{svc.TenDichVu}**{cat}: **{svc.GiaTien.ToString("N0", ViCulture)} đ**");
                    if (!string.IsNullOrWhiteSpace(svc.MoTa))
                        sb.AppendLine($"  {svc.MoTa}");

                    if (svc.DacQuyens != null && svc.DacQuyens.Any() && (asksPrivileges || matchedServices.Count == 1))
                    {
                        sb.AppendLine("  Đặc quyền đi kèm:");
                        foreach (var dq in svc.DacQuyens)
                            sb.AppendLine($"   - {dq.TieuDe}: {dq.NoiDung}");
                    }

                    if (svc.DichVuBoSungs != null && svc.DichVuBoSungs.Any() && (asksAddons || matchedServices.Count == 1))
                    {
                        sb.AppendLine("  Dịch vụ bổ sung:");
                        foreach (var bs in svc.DichVuBoSungs)
                            sb.AppendLine($"   - {bs.TenDVBS}: +{bs.GiaTien.ToString("N0", ViCulture)} đ");
                    }

                    if (snap.ReviewCountByService.TryGetValue(svc.MaDichVu, out int cnt) && cnt > 0)
                        sb.AppendLine($"  Đánh giá: {snap.AvgRatingByService[svc.MaDichVu]:F1}/5 sao ({cnt} lượt).");

                    res.QuickLinks.Add(new ChatQuickLink { Label = "Chi tiết " + svc.TenDichVu, Url = "/Home/ServiceDetail/" + svc.MaDichVu });
                }

                if (matchedServices.Count == 1)
                {
                    res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch gói này", Url = "/Booking?serviceId=" + matchedServices[0].MaDichVu });
                    string sampleDate = DateTime.Today.AddDays(5).ToString("dd/MM/yyyy");
                    res.FollowUpSuggestions.Add($"Đặt lịch {matchedServices[0].TenDichVu} ngày {sampleDate} lúc 14h tại Đà Nẵng");
                }
                else
                {
                    res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch chụp", Url = "/Booking" });
                }

                res.Reply = sb.ToString().Trim();
                res.FollowUpSuggestions.Add("Quy định đặt lịch và đặt cọc như thế nào?");
                return res;
            }

            // 6. Hỏi dịch vụ bổ sung chung
            if (asksAddons)
            {
                if (!snap.Addons.Any())
                {
                    res.Reply = "Hiện tại trong hệ thống chưa cập nhật danh sách dịch vụ bổ sung riêng. Bạn có thể liên hệ Admin để được báo giá chi tiết theo yêu cầu.";
                    res.NeedsAdminContact = true;
                    res.ContactInfo = GetPublicContactInfo();
                    return res;
                }

                var svcMap = snap.Services.ToDictionary(s => s.MaDichVu, s => s.TenDichVu);
                var sb = new StringBuilder();
                sb.AppendLine("Các dịch vụ bổ sung hiện có tại Hama Studio:");
                foreach (var a in snap.Addons.Take(10))
                {
                    string parent = (a.MaDichVu.HasValue && svcMap.TryGetValue(a.MaDichVu.Value, out string pName)) ? $" (áp dụng cho {pName})" : "";
                    sb.AppendLine($"• **{a.TenDVBS}**: +{a.GiaTien.ToString("N0", ViCulture)} đ{parent}");
                }
                res.Reply = sb.ToString().Trim();
                res.QuickLinks.Add(new ChatQuickLink { Label = "Chọn gói & đặt lịch", Url = "/Booking" });
                return res;
            }

            // 7. Hỏi bảng giá / gói rẻ nhất / cao cấp nhất
            if (ContainsAny(norm, "bang gia", "bao nhieu", "gia", "goi chup", "dich vu", "re nhat", "thap nhat", "cao nhat", "dat nhat", "price", "package", "service", "danh muc"))
            {
                var ordered = ContainsAny(norm, "re nhat", "thap nhat", "tiet kiem", "cheapest")
                    ? snap.Services.OrderBy(s => s.GiaTien).Take(3).ToList()
                    : ContainsAny(norm, "cao nhat", "dat nhat", "vip", "premium", "cao cap")
                        ? snap.Services.OrderByDescending(s => s.GiaTien).Take(3).ToList()
                        : snap.Services.OrderBy(s => s.GiaTien).ToList();

                var sb = new StringBuilder();
                sb.AppendLine($"Hiện Hama Studio có **{snap.Services.Count} gói chụp** trong hệ thống:");
                foreach (var s in ordered)
                {
                    string cat = s.DanhMucDichVu != null ? $" [{s.DanhMucDichVu.TenDanhMuc}]" : "";
                    sb.AppendLine($"• **{s.TenDichVu}**{cat} — **{s.GiaTien.ToString("N0", ViCulture)} đ**");
                }
                sb.AppendLine("\nBạn có thể nhắn **tên gói + ngày + giờ + địa chỉ** để tôi lên lịch ngay cho bạn!");
                res.Reply = sb.ToString().Trim();
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem trang Dịch vụ", Url = "/Home/Services" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch ngay", Url = "/Booking" });
                return res;
            }

            // 8. Hỏi quy trình đặt lịch / đặt cọc / thanh toán
            if (ContainsAny(norm, "dat lich", "dat coc", "coc", "thanh toan", "chuyen khoan", "vietqr", "huy lich", "quy trinh", "quy dinh", "booking", "deposit", "payment"))
            {
                res.Reply = "Quy trình đặt lịch & thanh toán tại Hama Studio:\n"
                    + "• **Bước 1:** Bạn có thể nhắn trực tiếp tại khung chat (**tên gói + ngày + giờ + địa chỉ**) hoặc vào mục **Đặt lịch chụp**.\n"
                    + "• **Bước 2:** Chọn ngày chụp, khung giờ trống (`08:00`, `10:00`, `14:00`, `16:00`, `19:00`) và địa điểm chụp.\n"
                    + "• **Bước 3:** Thanh toán **đặt cọc trước 30%** hoặc **100%** qua VietQR / thẻ ATM nội địa; phần 70% còn lại thanh toán sau buổi chụp trong mục **Lịch đã đặt**.\n"
                    + "• Đơn ở trạng thái *Chờ xác nhận* có thể hủy trực tiếp trong **Lịch đã đặt**. Nếu cần dời lịch gấp, hãy liên hệ Admin.";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch ngay", Url = "/Booking" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem lịch đã đặt", Url = "/Booking/MyBookings" });
                return res;
            }

            // 9. Hỏi địa chỉ / giờ mở cửa / liên hệ
            if (ContainsAny(norm, "dia chi", "o dau", "gio mo cua", "gio lam viec", "may gio", "hotline", "so dien thoai", "sdt", "email", "lien he", "address", "location", "open", "hours", "phone"))
            {
                var c = GetPublicContactInfo();
                res.Reply = $"Thông tin công khai của **{c.StudioName}**:\n"
                    + $"• **Địa chỉ:** {c.Address}\n"
                    + $"• **Giờ mở cửa:** {c.Hours}\n"
                    + $"• **Hotline:** {c.Phone}\n"
                    + $"• **Email:** {c.Email}";
                res.NeedsAdminContact = true;
                res.ContactInfo = c;
                return res;
            }

            // 10. Hỏi đánh giá
            if (ContainsAny(norm, "danh gia", "review", "sao", "uy tin", "chat luong", "rating"))
            {
                res.Reply = snap.Reviews.Any()
                    ? $"Hama Studio hiện đạt đánh giá trung bình **{snap.OverallAvgRating:F1}/5 sao** từ **{snap.Reviews.Count} lượt nhận xét thực tế** của khách hàng đã trải nghiệm dịch vụ."
                    : "Hama Studio được thành lập từ năm 2019 tại Đà Nẵng với hơn 1000+ dự án đã thực hiện và 98% khách hàng hài lòng.";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Khám phá Dịch vụ", Url = "/Home/Services" });
                return res;
            }

            // 11. Hỏi Portfolio / Gallery
            if (ContainsAny(norm, "portfolio", "gallery", "anh mau", "bo suu tap", "album mau", "hinh anh"))
            {
                string samples = snap.Portfolios.Any()
                    ? string.Join(", ", snap.Portfolios.Take(5).Select(p => p.TieuDe).Where(t => !string.IsNullOrWhiteSpace(t)))
                    : "các bộ ảnh nghệ thuật mới nhất";
                res.Reply = $"Hama Studio hiện có **{snap.Portfolios.Count} tác phẩm** trưng bày trong thư viện, tiêu biểu như: {samples}.";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem Portfolio", Url = "/Home/Portfolio" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem Gallery", Url = "/Home/Gallery" });
                return res;
            }

            // 12. NGOÀI PHẠM VI DATABASE -> Chuyển hướng liên hệ Admin công khai
            res.Reply = "Xin lỗi, câu hỏi này hiện nằm ngoài phạm vi dữ liệu tự động của Hama Studio (tôi chỉ tra cứu được bảng giá gói chụp, đặc quyền, dịch vụ bổ sung, kiểm tra lịch trống và hỗ trợ đặt lịch).\nĐể được hỗ trợ chính xác và nhanh nhất, bạn vui lòng liên hệ trực tiếp với **Admin Hama Studio** qua thông tin công khai dưới đây nhé!";
            res.NeedsAdminContact = true;
            res.ContactInfo = GetPublicContactInfo();
            res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi lời nhắn cho Admin", Url = "/Home/About#contact-section" });
            res.FollowUpSuggestions.Add("Bảng giá các gói chụp hiện có?");
            res.FollowUpSuggestions.Add("Quy định đặt lịch và đặt cọc?");
            return res;
        }

        private static ChatReplyResult HandleLocalBookingFlow(
            MongoDBContext db,
            StudioSnapshot snap,
            string userMessage,
            List<DichVu> matchedServices,
            DateTime? extractedDate,
            string extractedSlot,
            string timeRoundedNote,
            string extractedAddress,
            ChatBookingDraft existingDraft,
            bool isLoggedIn)
        {
            var res = new ChatReplyResult { PoweredBy = "local-nlp" };
            var draft = existingDraft != null && existingDraft.IsActive
                ? new ChatBookingDraft
                {
                    MaDichVu = existingDraft.MaDichVu,
                    NgayChup = existingDraft.NgayChup,
                    KhungGio = existingDraft.KhungGio,
                    DiaDiem = existingDraft.DiaDiem,
                    IsActive = true
                }
                : new ChatBookingDraft { IsActive = true };

            // 1. Gói chụp: nếu có nhiều gói khớp cùng lúc (vd: "ảnh cưới" khớp cả Studio và Ngoại cảnh)
            List<DichVu> ambiguousCandidates = null;
            if (matchedServices.Count == 1)
            {
                draft.MaDichVu = matchedServices[0].MaDichVu;
            }
            else if (matchedServices.Count > 1)
            {
                // Kiểm tra xem có gói nào khớp gần như chính xác tên không
                string normMsg = NormalizeText(userMessage);
                var exactMatch = matchedServices.FirstOrDefault(s => normMsg.Contains(NormalizeText(s.TenDichVu)));
                if (exactMatch != null)
                {
                    draft.MaDichVu = exactMatch.MaDichVu;
                }
                else
                {
                    ambiguousCandidates = matchedServices.Take(3).ToList();
                }
            }

            // 2. Ngày chụp
            if (extractedDate.HasValue)
            {
                if (extractedDate.Value.Date < DateTime.Today)
                {
                    res.UpdatedDraft = draft;
                    res.Reply = $"Ngày **{extractedDate.Value:dd/MM/yyyy}** đã qua. Bạn vui lòng chọn ngày chụp từ hôm nay (**{DateTime.Today:dd/MM/yyyy}**) trở đi nhé!";
                    return res;
                }
                draft.NgayChup = extractedDate.Value.ToString("yyyy-MM-dd");
            }

            // 3. Khung giờ
            if (!string.IsNullOrEmpty(extractedSlot))
            {
                draft.KhungGio = extractedSlot;
            }

            // 4. Địa chỉ
            if (!string.IsNullOrEmpty(extractedAddress))
            {
                draft.DiaDiem = extractedAddress;
            }

            res.UpdatedDraft = draft;

            // Nếu tên gói đang mơ hồ (khớp nhiều gói phù hợp) -> cho khách chọn nhanh bằng chip!
            if (ambiguousCandidates != null && !draft.MaDichVu.HasValue)
            {
                var sb = new StringBuilder();
                sb.AppendLine("Tôi tìm thấy các gói chụp phù hợp với yêu cầu của bạn:");
                foreach (var c in ambiguousCandidates)
                {
                    sb.AppendLine($"• **{c.TenDichVu}** — **{c.GiaTien.ToString("N0", ViCulture)} đ**");
                    res.FollowUpSuggestions.Add("Chọn " + c.TenDichVu);
                }
                sb.AppendLine("\nBạn chọn gói nào để tôi tiếp tục lên lịch giúp bạn ạ?");
                res.Reply = sb.ToString().Trim();
                return res;
            }

            // Kiểm tra còn thiếu trường nào không
            var missing = new List<string>();
            if (!draft.MaDichVu.HasValue) missing.Add("**tên gói chụp** (vd: kỷ yếu, cưới studio, chân dung, gia đình...)");
            if (string.IsNullOrEmpty(draft.NgayChup)) missing.Add("**ngày chụp** (vd: 25/12/2026)");
            if (string.IsNullOrEmpty(draft.KhungGio)) missing.Add("**khung giờ** (`08:00`, `10:00`, `14:00`, `16:00`, `19:00`)");
            if (string.IsNullOrEmpty(draft.DiaDiem)) missing.Add("**địa chỉ chụp** (vd: 123 Võ Nguyên Giáp, Đà Nẵng)");

            if (missing.Any())
            {
                var sb = new StringBuilder();
                sb.AppendLine("Tôi đã ghi nhận thông tin đặt lịch của bạn:");
                if (draft.MaDichVu.HasValue)
                {
                    var s = snap.Services.FirstOrDefault(x => x.MaDichVu == draft.MaDichVu.Value);
                    if (s != null) sb.AppendLine($"• Gói chụp: **{s.TenDichVu}** ({s.GiaTien.ToString("N0", ViCulture)} đ)");
                }
                if (!string.IsNullOrEmpty(draft.NgayChup) && DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedD))
                    sb.AppendLine($"• Ngày chụp: **{parsedD:dd/MM/yyyy}**");
                if (!string.IsNullOrEmpty(draft.KhungGio))
                    sb.AppendLine($"• Khung giờ: **{draft.KhungGio}**");
                if (!string.IsNullOrEmpty(draft.DiaDiem))
                    sb.AppendLine($"• Địa điểm: **{draft.DiaDiem}**");

                if (!string.IsNullOrEmpty(timeRoundedNote))
                    sb.AppendLine(timeRoundedNote);

                sb.AppendLine("\nBạn vui lòng bổ sung thêm " + string.Join(", ", missing) + " để tôi kiểm tra lịch trống và tạo lịch dự kiến nhé!");

                if (!draft.MaDichVu.HasValue)
                {
                    foreach (var topSvc in snap.Services.OrderByDescending(x => x.GiaTien).Take(3))
                        res.FollowUpSuggestions.Add("Chọn " + topSvc.TenDichVu);
                }
                else if (string.IsNullOrEmpty(draft.KhungGio))
                {
                    res.FollowUpSuggestions.Add("Khung giờ 08:00");
                    res.FollowUpSuggestions.Add("Khung giờ 14:00");
                    res.FollowUpSuggestions.Add("Khung giờ 16:00");
                }
                else if (string.IsNullOrEmpty(draft.DiaDiem))
                {
                    res.FollowUpSuggestions.Add("Chụp tại studio");
                    res.FollowUpSuggestions.Add("Tại 123 Võ Nguyên Giáp, Đà Nẵng");
                }

                res.Reply = sb.ToString().Trim();
                return res;
            }

            // ĐÃ ĐỦ CẢ 4 THÔNG TIN -> Kiểm tra lịch trống thực tế trong MongoDB và tạo thẻ BookingProposal!
            var selectedSvc = snap.Services.FirstOrDefault(s => s.MaDichVu == draft.MaDichVu.Value);
            if (selectedSvc == null)
            {
                draft.MaDichVu = null;
                res.Reply = "Xin lỗi, tôi không tìm thấy gói chụp này trong database. Bạn vui lòng chọn lại gói chụp nhé!";
                return res;
            }

            DateTime shootDate = DateTime.ParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var proposal = BuildBookingProposal(db, selectedSvc, shootDate, draft.KhungGio, draft.DiaDiem, isLoggedIn);
            res.BookingProposal = proposal;

            if (proposal.IsSlotAvailable)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Tin vui! Khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của **{proposal.TenDichVu}** hiện **còn lịch trống** (còn {proposal.MaxSlots - proposal.BookedCount}/{proposal.MaxSlots} ekip).");
                if (!string.IsNullOrEmpty(timeRoundedNote))
                    sb.AppendLine(timeRoundedNote);
                sb.AppendLine("Bạn kiểm tra lại phiếu lịch dự kiến bên dưới, sau đó chọn **Xác nhận lịch** hoặc **Chỉnh sửa lịch** để bổ sung thêm dịch vụ đi kèm / tính phí di chuyển nhé!");
                res.Reply = sb.ToString().Trim();
            }
            else
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Rất tiếc! Khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của **{proposal.TenDichVu}** hiện **đã hết chỗ** ({proposal.BookedCount}/{proposal.MaxSlots} ekip).");
                if (proposal.AlternativeSlots.Any())
                {
                    sb.AppendLine($"Các khung giờ khác trong ngày **{proposal.NgayChupDisplay}** vẫn còn trống: **{string.Join(", ", proposal.AlternativeSlots)}**.");
                    sb.AppendLine("Bạn hãy chọn một khung giờ còn trống bên dưới hoặc bấm **Chỉnh sửa lịch** để chọn ngày khác nhé!");
                    foreach (var alt in proposal.AlternativeSlots)
                        res.FollowUpSuggestions.Add($"Đổi sang khung giờ {alt}");
                }
                else
                {
                    sb.AppendLine($"Tất cả khung giờ ngày **{proposal.NgayChupDisplay}** đều đã kín. Bạn vui lòng nhắn ngày chụp khác hoặc bấm **Chỉnh sửa lịch** nhé!");
                }
                res.Reply = sb.ToString().Trim();
            }

            return res;
        }

        private static List<DichVu> FindMatchingServices(string normalizedQuery, StudioSnapshot snap)
        {
            var scored = new List<Tuple<DichVu, int>>();
            var queryTokens = TokenizeWords(normalizedQuery);

            var stopWords = new HashSet<string>
            {
                "goi", "chup", "anh", "dich", "vu", "cua", "cho", "hoi", "ve", "la", "bao", "nhieu",
                "tien", "gia", "co", "khong", "nao", "gi", "gom", "nhung", "dac", "quyen", "toi",
                "muon", "xem", "chi", "tiet", "studio", "hama", "tai", "duoc", "the", "voi", "ngay",
                "mai", "hom", "nay", "sao", "nhu", "khi", "thi", "trong", "nha", "ngoai", "dat",
                "lich", "luc", "gio", "dia", "chi", "chon", "book", "va", "tai", "da", "nang", "tran", "phu"
            };

            var meaningfulTokens = queryTokens.Where(t => t.Length >= 2 && !stopWords.Contains(t)).Distinct().ToList();

            foreach (var svc in snap.Services)
            {
                int score = 0;
                string svcName = NormalizeText(svc.TenDichVu);
                string catName = NormalizeText(svc.DanhMucDichVu?.TenDanhMuc ?? "");
                string desc = NormalizeText(svc.MoTa ?? "");

                var svcWords = new HashSet<string>(TokenizeWords(svcName));
                var catWords = new HashSet<string>(TokenizeWords(catName));
                var descWords = new HashSet<string>(TokenizeWords(desc));

                if (!string.IsNullOrEmpty(svcName) && normalizedQuery.Contains(svcName))
                    score += 25;
                if (!string.IsNullOrEmpty(catName) && catName.Length >= 4 && normalizedQuery.Contains(catName))
                    score += 12;

                foreach (var tok in meaningfulTokens)
                {
                    if (svcWords.Contains(tok)) score += 6;
                    if (catWords.Contains(tok)) score += 5;
                    if (descWords.Contains(tok)) score += 2;
                }

                // Distinguishing modifiers (studio vs ngoai canh / cao cap / co ban)
                if (normalizedQuery.Contains("ngoai canh") && svcName.Contains("ngoai canh")) score += 8;
                if (normalizedQuery.Contains("cao cap") && svcName.Contains("cao cap")) score += 8;
                if (normalizedQuery.Contains("co ban") && svcName.Contains("co ban")) score += 8;
                if (normalizedQuery.Contains("cuoi studio") && svcName.Contains("cuoi studio")) score += 12;

                // Synonym boost (VI + EN)
                if ((normalizedQuery.Contains("wedding") || normalizedQuery.Contains("cuoi") || normalizedQuery.Contains("prewedding")) &&
                    (svcName.Contains("cuoi") || catName.Contains("cuoi") || svcName.Contains("wedding")))
                    score += 10;
                if ((normalizedQuery.Contains("ky yeu") || normalizedQuery.Contains("tot nghiep") || normalizedQuery.Contains("graduation")) &&
                    (svcName.Contains("ky yeu") || catName.Contains("ky yeu")))
                    score += 10;
                if ((normalizedQuery.Contains("gia dinh") || normalizedQuery.Contains("family")) &&
                    (svcName.Contains("gia dinh") || catName.Contains("gia dinh")))
                    score += 10;
                if ((normalizedQuery.Contains("chan dung") || normalizedQuery.Contains("portrait") || normalizedQuery.Contains("profile")) &&
                    (svcName.Contains("chan dung") || catName.Contains("chan dung") || svcName.Contains("profile")))
                    score += 10;
                if ((normalizedQuery.Contains("san pham") || normalizedQuery.Contains("product") || normalizedQuery.Contains("my pham")) &&
                    (svcName.Contains("san pham") || catName.Contains("san pham")))
                    score += 10;
                if ((normalizedQuery.Contains("em be") || normalizedQuery.Contains("newborn") || normalizedQuery.Contains("baby")) &&
                    (svcName.Contains("newborn") || catName.Contains("em be")))
                    score += 10;
                if ((normalizedQuery.Contains("su kien") || normalizedQuery.Contains("event")) &&
                    (svcName.Contains("su kien") || catName.Contains("su kien")))
                    score += 10;
                if ((normalizedQuery.Contains("nang tho") || normalizedQuery.Contains("vuon hoa")) &&
                    (svcName.Contains("nang tho") || catName.Contains("nang tho")))
                    score += 10;
                if (normalizedQuery.Contains("doanh nhan") && svcName.Contains("doanh nhan"))
                    score += 10;

                if (score >= 6)
                    scored.Add(Tuple.Create(svc, score));
            }

            if (!scored.Any()) return new List<DichVu>();
            int topScore = scored.Max(x => x.Item2);
            return scored
                .Where(x => x.Item2 >= Math.Max(6, (int)(topScore * 0.72)))
                .OrderByDescending(x => x.Item2)
                .Select(x => x.Item1)
                .ToList();
        }

        private static List<string> TokenizeWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();
            return text
                .Split(new[] { ' ', ',', '.', '?', '!', ':', ';', '-', '/', '(', ')', '[', ']', '+', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();
        }

        private static bool IsGreetingOnly(string norm)
        {
            if (norm.Length > 35) return false;
            return ContainsAny(norm, "xin chao", "chao ban", "chao shop", "chao studio", "hello", "hi", "hey", "alo", "ni hao");
        }

        private static bool ContainsAny(string haystack, params string[] keywords)
        {
            foreach (var kw in keywords)
            {
                if (haystack.Contains(kw)) return true;
            }
            return false;
        }

        private static string NormalizeText(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            string formD = input.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (char ch in formD)
            {
                var uc = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (uc != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch == 'đ' ? 'd' : ch);
                }
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }
    }
}
