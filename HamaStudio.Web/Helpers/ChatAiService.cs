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
        public string TenKhach { get; set; }
        public string SoDienThoai { get; set; }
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
        public string TenKhach { get; set; }
        public string SoDienThoai { get; set; }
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
        public ChatAiState UpdatedState { get; set; }
    }

    /// <summary>
    /// AI Orchestrator cho Hama Studio — thiết kế theo kiến trúc GoDine (TurnContext + TurnAnalysis + Slot Validation + Policy State Machine).
    /// </summary>
    public static class ChatAiService
    {
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(14) };
        private static readonly CultureInfo ViCulture = new CultureInfo("vi-VN");
        public static readonly string[] OfficialSlots = ChatNlpParsers.OfficialSlots;

        private const string StudioAddressFull = "Chụp tại Hama Studio (123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng)";
        private const string SafeOverrideText = "Dạ em đã ghi nhận thông tin dự kiến của anh/chị. Nhân viên Hama Studio sẽ kiểm tra và xác nhận lại ngay ạ.";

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

        private class GeminiTurnAnalysis
        {
            public string Intent { get; set; }
            public int? ServiceId { get; set; }
            public string Date { get; set; }
            public string Slot { get; set; }
            public string Address { get; set; }
            public string CustomerName { get; set; }
            public string CustomerPhone { get; set; }
            public string Confirmation { get; set; }
            public bool HandoffNeeded { get; set; }
            public string HandoffReason { get; set; }
            public bool AnswerInProfile { get; set; } = true;
            public string Reply { get; set; }
            public List<string> FollowUpSuggestions { get; set; } = new List<string>();
        }

        public static AdminContactInfo GetPublicContactInfo() => new AdminContactInfo();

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
                suggestions.Add($"Đặt lịch chụp kỷ yếu ngày {sampleDate} lúc 14h tại studio");
                suggestions.Add("Bảng giá các gói chụp hiện có là bao nhiêu?");
                if (services.Any())
                {
                    string topName = services[0].TenDichVu ?? "";
                    string displayTop = topName.StartsWith("Gói", StringComparison.OrdinalIgnoreCase) ? topName : ("Gói " + topName);
                    suggestions.Add(displayTop + " gồm những đặc quyền gì?");
                }
                suggestions.Add("Studio có gói nào dưới 3 triệu không?");
                suggestions.Add("Quy định đặt lịch và đặt cọc như thế nào?");
                suggestions.Add("Tôi muốn tư vấn concept riêng với nhân viên");
            }
            catch
            {
                suggestions.Add("Đặt lịch chụp ảnh cưới cuối tuần lúc 10h tại studio");
                suggestions.Add("Bảng giá các gói chụp hiện có?");
                suggestions.Add("Quy định đặt lịch và đặt cọc?");
                suggestions.Add("Tôi muốn gặp nhân viên tư vấn");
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
            bool isLoggedIn,
            string customerName = null,
            string customerPhone = null)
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
            bool available = bookedCount < maxSlots && !ChatNlpParsers.IsSlotInPast(targetDate, normalizedSlot, DateTime.Now);

            var altSlots = new List<string>();
            foreach (var s in OfficialSlots)
            {
                if (s == normalizedSlot) continue;
                if (ChatNlpParsers.IsSlotInPast(targetDate, s, DateTime.Now)) continue;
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
                TenKhach = (customerName ?? "").Trim(),
                SoDienThoai = (customerPhone ?? "").Trim(),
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
            return ChatNlpParsers.TryExtractTimeSlot(trimmed, out _) ?? "08:00";
        }

        public static Task<ChatReplyResult> AskAsync(
            MongoDBContext db,
            string userMessage,
            string previousInteractionId,
            ChatBookingDraft currentDraft,
            bool isLoggedIn,
            string uiLang)
        {
            var state = new ChatAiState
            {
                Draft = currentDraft,
                Status = (currentDraft != null && currentDraft.IsActive) ? "collecting" : "faq"
            };
            return AskWithContextAsync(db, userMessage, null, state, "web", isLoggedIn, uiLang);
        }

        public static async Task<ChatReplyResult> AskWithConversationAsync(
            MongoDBContext db,
            string userMessage,
            ChatConversation conv,
            bool isLoggedIn,
            string uiLang,
            ChatBookingDraft sessionFallbackDraft = null)
        {
            var history = ChatSessionStore.GetRecentHistoryForAi(conv, 16);
            var aiState = CloneAiState(ChatSessionStore.GetAiState(conv));
            if ((aiState.Draft == null || !aiState.Draft.IsActive) && sessionFallbackDraft != null && sessionFallbackDraft.IsActive)
            {
                aiState.Draft = CloneDraft(sessionFallbackDraft);
                if (string.IsNullOrEmpty(aiState.Status) || aiState.Status == "faq")
                    aiState.Status = "collecting";
            }

            string channel = !string.IsNullOrWhiteSpace(conv?.Channel) ? conv.Channel : "web";
            var result = await AskWithContextAsync(db, userMessage, history, aiState, channel, isLoggedIn, uiLang);

            if (conv != null && result.UpdatedState != null)
            {
                ChatSessionStore.SaveAiState(conv, result.UpdatedState);
            }
            return result;
        }

        private static async Task<ChatReplyResult> AskWithContextAsync(
            MongoDBContext db,
            string userMessage,
            List<ChatMessageRecord> history,
            ChatAiState aiState,
            string channel,
            bool isLoggedIn,
            string uiLang)
        {
            var snap = LoadSnapshot(db);
            var now = DateTime.Now;
            var state = CloneAiState(aiState);
            var parsedDate = ChatNlpParsers.TryExtractDateDetailed(userMessage, now.Date);

            // Ảnh / nhãn dán trên Messenger hoặc Web: phản hồi lịch sự ngay
            if (IsMediaOnlyMessage(userMessage))
            {
                return BuildMediaAckResult(state);
            }

            // Câu hỏi tra cứu khoảng cách / phí di chuyển tới địa điểm cụ thể:
            // Đo trực tiếp bằng GoogleMapsDistanceService (OSRM đa máy chủ + Gemini chuẩn hóa địa chỉ)
            // thay vì để LLM tự đoán khoảng cách gây sai lệch (> 200 km) hoặc đính nhầm phiếu đặt lịch cũ.
            var distanceReply = await TryAnswerTravelDistanceQueryAsync(userMessage, state);
            if (distanceReply != null)
            {
                return distanceReply;
            }

            // Nếu đã hoàn tất 1 đơn trước đó và giờ quay lại FAQ/đặt mới -> chuyển trạng thái nhẹ nhàng
            if (state.Status == "handed_off")
            {
                state.Status = (state.Draft != null && state.Draft.IsActive) ? "collecting" : "faq";
            }

            DateTime? availabilityDate = parsedDate.Date;
            if (!availabilityDate.HasValue && !string.IsNullOrWhiteSpace(state.Draft?.NgayChup) &&
                DateTime.TryParseExact(state.Draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime draftDt))
            {
                availabilityDate = draftDt;
            }

            string apiKey = EnvConfig.Get("GEMINI_API_KEY", "GeminiApiKey");
            bool hasGeminiKey = !string.IsNullOrWhiteSpace(apiKey) &&
                                !apiKey.Equals("YOUR_GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase);

            if (hasGeminiKey)
            {
                // Tự động đo khoảng cách thực tế nếu khách nhắc đến địa điểm chụp / hỏi tổng tiền / đang có địa điểm trong bản nháp
                TravelDistanceResult liveDistance = null;
                string liveLocQuery = ExtractLocationForLiveDistance(userMessage, state?.Draft?.DiaDiem);
                if (!string.IsNullOrWhiteSpace(liveLocQuery))
                {
                    try
                    {
                        liveDistance = await GoogleMapsDistanceService.CalculateAsync(null, null, liveLocQuery, detectAmbiguity: true);
                        if (liveDistance != null && liveDistance.IsAmbiguous && liveDistance.AmbiguousOptions.Count >= 2)
                        {
                            return BuildAmbiguousLocationClarificationResult(liveLocQuery, liveDistance.AmbiguousOptions, state);
                        }
                    }
                    catch { liveDistance = null; }
                }

                var candidateModels = ResolveGeminiModels();
                string systemInstruction = BuildSystemInstruction(db, snap, availabilityDate, state, channel, uiLang, now, liveDistance, liveLocQuery);

                foreach (var model in candidateModels)
                {
                    var geminiRes = await TryCallGeminiStructuredAsync(
                        db, snap, apiKey, model, systemInstruction, history, userMessage, state, channel, isLoggedIn, now);

                    if (geminiRes != null)
                    {
                        if (geminiRes.BookingProposal == null)
                            AttachRelevantLinks(geminiRes, userMessage, snap, state);
                        return geminiRes;
                    }
                }
            }

            return AnswerWithSmartEngine(db, snap, userMessage, parsedDate, history, state, channel, isLoggedIn, now);
        }

        private static List<string> ResolveGeminiModels()
        {
            var models = new List<string>();
            string configured = EnvConfig.Get("GEMINI_MODEL", "GeminiModel");
            if (!string.IsNullOrWhiteSpace(configured))
                models.Add(configured.Trim());

            foreach (var m in new[] { "gemini-3-flash-preview", "gemini-flash-latest", "gemini-3.5-flash-lite", "gemini-3.1-flash-lite-preview" })
            {
                if (!models.Any(x => x.Equals(m, StringComparison.OrdinalIgnoreCase)))
                    models.Add(m);
            }
            return models;
        }

        private static string BuildSystemInstruction(
            MongoDBContext db,
            StudioSnapshot snap,
            DateTime? availabilityDate,
            ChatAiState state,
            string channel,
            string uiLang,
            DateTime now,
            TravelDistanceResult liveDistance = null,
            string liveDistanceQuery = null)
        {
            var contact = GetPublicContactInfo();
            var sb = new StringBuilder();

            sb.AppendLine("Bạn là Trợ lý AI chính thức của Hama Studio (studio chụp ảnh nghệ thuật tại Đà Nẵng) trên Web và Facebook Messenger.");
            sb.AppendLine("Nhiệm vụ: đọc tin nhắn MỚI NHẤT của khách cùng lịch sử hội thoại và trả về JSON phân tích có cấu trúc.");
            sb.AppendLine();
            sb.AppendLine("QUY TẮC BẮT BUỘC (THEO CHUẨN GODINE):");
            sb.AppendLine("1. Chỉ trả lời dựa trên DỮ LIỆU DATABASE HAMA STUDIO bên dưới. KHÔNG bịa gói chụp, giá, đặc quyền, ưu đãi hoặc chính sách không có.");
            sb.AppendLine("2. KHÔNG BAO GIỜ nói 'đặt lịch thành công' / 'đã xác nhận đặt lịch'. Chỉ hệ thống hoặc nhân viên mới xác nhận cuối cùng.");
            sb.AppendLine("3. Trả lời bằng tiếng Việt thân thiện, xưng 'em', gọi 'anh/chị' (hoặc ngôn ngữ khách dùng; ưu tiên: " + (string.IsNullOrEmpty(uiLang) ? "vi" : uiLang) + "), ngắn gọn, đúng trọng tâm.");
            sb.AppendLine("4. Nếu khách hỏi ngoài phạm vi database (giảm giá riêng, hợp tác, tuyển dụng, concept chưa có bảng giá, câu hỏi không liên quan studio) HOẶC phàn nàn / xin gặp nhân viên -> đặt handoff_needed=true (intent='request_staff' hoặc 'out_of_scope').");
            sb.AppendLine("5. PHÂN BIỆT HỎI TRA CỨU vs ĐẶT LỊCH: Khách hỏi bảng giá, so sánh gói, ngân sách ('dưới 3 triệu'), lịch trống ('ngày mai còn gói nào?'), dịch vụ bổ sung -> intent='faq', KHÔNG tự coi câu hỏi là địa chỉ hoặc bắt đầu đặt lịch.");
            sb.AppendLine("6. ĐẶT LỊCH & CHEN NGANG FAQ: Khi đang ở trạng thái 'collecting' mà khách hỏi chen ngang FAQ -> vẫn giữ slot đã thu thập, trả lời FAQ rõ ràng rồi nhắc ngắn thông tin còn thiếu.");
            sb.AppendLine("7. XÁC NHẬN: Chỉ khi status='awaiting_confirmation' và khách nói đồng ý ('đúng rồi', 'ok', 'chốt', 'vâng') -> confirmation='yes'; muốn sửa -> confirmation='correction'; sai -> confirmation='no'. Trạng thái khác -> confirmation='none'.");
            sb.AppendLine("8. TRÍCH XUẤT ĐỦ 6 THÔNG TIN ĐẶT LỊCH: Trích thông tin khách cung cấp hoặc sửa trong lượt mới nhất:");
            sb.AppendLine("   - service_id: số nguyên MaDichVu đúng trong danh sách bên dưới (null nếu chưa rõ).");
            sb.AppendLine("   - date: định dạng yyyy-MM-dd dựa vào LỊCH 14 NGÀY TỚI bên dưới (nếu khách nói ngày không tồn tại như 30/02 -> giữ nguyên '30/02' để code kiểm tra).");
            sb.AppendLine("   - slot: CHỈ chọn trong 5 khung giờ chính thức (08:00, 10:00, 14:00, 16:00, 19:00) gần nhất.");
            sb.AppendLine("   - address: địa chỉ khách cung cấp, hoặc '" + StudioAddressFull + "' nếu khách nói chụp tại studio.");
            sb.AppendLine("   - customer_name: họ tên người đặt lịch (KHÔNG tự lấy 'Hama Studio' hay địa chỉ studio).");
            sb.AppendLine("   - customer_phone: số điện thoại liên hệ của khách đúng như khách nhập (KHÔNG lấy hotline studio +84 336 486 377).");
            sb.AppendLine("   LƯU Ý ĐẶT LỊCH: Khi khách muốn đặt lịch mà còn thiếu bất kỳ mục nào trong phần CÒN THIẾU bên dưới (đặc biệt là họ tên, số điện thoại người đặt), hãy hỏi ngắn gọn 1–2 mục còn thiếu trong `reply` và KHÔNG nói đã hoàn tất đặt lịch.");
            sb.AppendLine();
            sb.AppendLine("ĐỊNH DẠNG JSON BẮT BUỘC TRẢ VỀ:");
            sb.AppendLine("{\"intent\":\"faq|booking_new|booking_modify|booking_cancel|smalltalk|request_staff|out_of_scope\",\"service_id\":null,\"date\":null,\"slot\":null,\"address\":null,\"customer_name\":null,\"customer_phone\":null,\"confirmation\":\"none|yes|no|correction\",\"handoff_needed\":false,\"handoff_reason\":null,\"answer_in_profile\":true,\"reply\":\"...\",\"follow_up_suggestions\":[\"...\"]}");
            sb.AppendLine();

            sb.AppendLine("=== DỮ LIỆU HAMA STUDIO (DATABASE) ===");
            sb.AppendLine($"- Studio: {contact.StudioName} (từ 2019) | Địa chỉ: {contact.Address}");
            sb.AppendLine($"- Hotline: {contact.Phone} | Email: {contact.Email} | Giờ mở cửa: {contact.Hours}");
            sb.AppendLine($"- Khung giờ nhận chụp chính thức: {string.Join(", ", OfficialSlots)}");
            sb.AppendLine("- Thanh toán & Cọc: Đặt cọc 30% hoặc thanh toán 100% qua VietQR / ATM nội địa; 70% còn lại thanh toán sau buổi chụp. Đơn 'Chờ xác nhận' có thể hủy trong mục Lịch đã đặt.");
            sb.AppendLine("- Chính sách phí phụ thu di chuyển (pol_travel_200km_v5, tính từ Hama Studio Đà Nẵng):");
            sb.AppendLine("  • 0 – 10 km (hoặc chụp tại studio): Miễn phí (0 đ).");
            sb.AppendLine("  • 10 – 30 km: 6.000 đ/km (tối đa 120.000 đ).");
            sb.AppendLine("  • 30 – 60 km: Trọn gói 500.000 đ.");
            sb.AppendLine("  • 60 – 120 km: Trọn gói 900.000 đ.");
            sb.AppendLine("  • 120 – 200 km: Trọn gói 1.600.000 đ.");
            sb.AppendLine("  • Trên 200 km (hoặc không đo được khoảng cách): Khóa tự động tính phí di chuyển, khách vẫn có thể đặt lịch trước và cần liên hệ trực tiếp Admin để chốt phí phụ thu di chuyển (đơn sẽ gắn cảnh báo 'Liên hệ Studio ngay' và ghi chú 'Chưa chốt phí phụ thu di chuyển').");
            sb.AppendLine("- QUY TẮC ĐỊA CHỈ MƠ HỒ: CHỈ khi khách nêu địa chỉ mà KHÔNG có tên Tỉnh/Thành phố và hệ thống chưa có số liệu đo thực tế bên dưới, bạn mới lịch sự hỏi lại khách xác nhận rõ Tỉnh/Thành phố kèm 2–3 gợi ý địa chỉ có thể khớp. Nếu khách ĐÃ ghi rõ Tỉnh/Thành phố (vd: Huế, Đà Nẵng, Hội An...) hoặc đã có KẾT QUẢ ĐO KHOẢNG CÁCH THỰC TẾ bên dưới, TUYỆT ĐỐI KHÔNG hỏi lại tỉnh — hãy báo thẳng số km và phí di chuyển chính xác!");
            sb.AppendLine();

            if (liveDistance != null && liveDistance.Success)
            {
                var q = liveDistance.Quote ?? TravelFeePolicy.Calculate(liveDistance.DistanceKm);
                string destLabel = !string.IsNullOrWhiteSpace(liveDistance.ResolvedAddress) ? liveDistance.ResolvedAddress : liveDistanceQuery;
                sb.AppendLine("=== KẾT QUẢ ĐO KHOẢNG CÁCH & PHÍ DI CHUYỂN THỰC TẾ TỪ HỆ THỐNG (BẮT BUỘC DÙNG SỐ LIỆU NÀY, GHI ĐÈ MỌI TIN NHẮN CŨ) ===");
                sb.AppendLine($"- Địa điểm khách nhắc tới: \"{liveDistanceQuery}\" → Định vị thực tế: {destLabel}");
                sb.AppendLine($"- Khoảng cách lái xe ô tô thực tế từ Hama Studio Đà Nẵng: {liveDistance.DistanceKm} km" +
                    (!string.IsNullOrWhiteSpace(liveDistance.DurationText) ? $" (~{liveDistance.DurationText})" : ""));
                if (q.IsLockedOutOfRange)
                {
                    sb.AppendLine("- Phí di chuyển: KHÓA TỰ ĐỘNG (> 200 km) — cần liên hệ Admin chốt phí phụ thu, vẫn cho khách đặt lịch giữ chỗ trước.");
                }
                else
                {
                    sb.AppendLine($"- Phí di chuyển áp dụng theo pol_travel_200km_v5: {q.Fee.ToString("N0", ViCulture)} đ ({q.Note})");
                    sb.AppendLine("- TRẠNG THÁI: NẰM TRONG PHẠM VI 200 KM — TUYỆT ĐỐI KHÔNG NÓI 'trên 200 km' hay 'chưa tính được phí', KỂ CẢ KHI TIN NHẮN CŨ TRƯỚC ĐÓ TỪNG NÓI NHẦM!");
                    if (state?.Draft?.MaDichVu != null)
                    {
                        var draftSvc = snap.Services.FirstOrDefault(s => s.MaDichVu == state.Draft.MaDichVu.Value);
                        if (draftSvc != null)
                        {
                            decimal totalWithTravel = draftSvc.GiaTien + q.Fee;
                            sb.AppendLine($"- TỔNG TIỀN DỰ KIẾN CHO GÓI ĐANG CHỌN ({draftSvc.TenDichVu}): Giá gói {draftSvc.GiaTien.ToString("N0", ViCulture)} đ + Phí di chuyển {q.Fee.ToString("N0", ViCulture)} đ = {totalWithTravel.ToString("N0", ViCulture)} đ.");
                        }
                    }
                }
                sb.AppendLine();
            }

            sb.AppendLine("=== DANH MỤC & GÓI DỊCH VỤ ===");
            foreach (var s in snap.Services)
            {
                string catName = s.DanhMucDichVu != null ? s.DanhMucDichVu.TenDanhMuc : "Khác";
                sb.AppendLine($"* serviceId={s.MaDichVu} | {s.TenDichVu} | Danh mục: {catName} | Giá: {s.GiaTien.ToString("N0", ViCulture)} đ | Giới hạn ekip/ca: {s.GioiHanTho}");
                if (!string.IsNullOrWhiteSpace(s.MoTa)) sb.AppendLine($"  Mô tả: {s.MoTa}");
                if (s.DacQuyens != null && s.DacQuyens.Any())
                    sb.AppendLine("  Đặc quyền: " + string.Join("; ", s.DacQuyens.Select(p => $"{p.TieuDe}: {p.NoiDung}")));
                if (s.DichVuBoSungs != null && s.DichVuBoSungs.Any())
                    sb.AppendLine("  Dịch vụ bổ sung: " + string.Join("; ", s.DichVuBoSungs.Select(a => $"{a.TenDVBS} (+{a.GiaTien.ToString("N0", ViCulture)} đ)")));
                if (snap.ReviewCountByService.TryGetValue(s.MaDichVu, out int revCnt) && revCnt > 0)
                    sb.AppendLine($"  Đánh giá: {snap.AvgRatingByService[s.MaDichVu]:F1}/5 ({revCnt} lượt)");
            }
            if (snap.Reviews.Any())
                sb.AppendLine($"- Đánh giá chung: {snap.OverallAvgRating:F1}/5 sao ({snap.Reviews.Count} lượt)");
            if (snap.Portfolios.Any())
                sb.AppendLine("- Portfolio tiêu biểu: " + string.Join(", ", snap.Portfolios.Take(10).Select(p => p.TieuDe).Where(t => !string.IsNullOrWhiteSpace(t))));
            sb.AppendLine();

            sb.AppendLine($"=== NGỮ CẢNH LƯỢT HIỆN TẠI ({now:yyyy-MM-dd HH:mm}, {ChatNlpParsers.FoldDayLabel(now)}) ===");
            sb.AppendLine($"Kênh: {channel}");
            sb.AppendLine("LỊCH 14 NGÀY TỚI:");
            sb.AppendLine(ChatNlpParsers.BuildCalendarBlock(now.Date, 14));
            sb.AppendLine();
            sb.AppendLine($"TRẠNG THÁI HỘI THOẠI: {state.Status}");
            sb.AppendLine($"BẢN NHÁP ĐẶT LỊCH: serviceId={(state.Draft?.MaDichVu?.ToString() ?? "null")}, date={state.Draft?.NgayChup ?? "null"}, slot={state.Draft?.KhungGio ?? "null"}, address={state.Draft?.DiaDiem ?? "null"}, customer_name={state.Draft?.TenKhach ?? "null"}, customer_phone={state.Draft?.SoDienThoai ?? "null"}");
            var missingNames = GetMissingFieldLabelsPlain(state.Draft);
            sb.AppendLine("CÒN THIẾU: " + (missingNames.Any() ? string.Join(", ", missingNames) : "không"));
            if (state.LastDiscussedServiceIds != null && state.LastDiscussedServiceIds.Any())
                sb.AppendLine("GÓI ĐANG TRAO ĐỔI GẦN ĐÂY (serviceId): " + string.Join(", ", state.LastDiscussedServiceIds));

            if (availabilityDate.HasValue)
            {
                sb.AppendLine();
                sb.AppendLine("=== LỊCH TRỐNG THỰC TẾ TRONG MONGODB ===");
                sb.AppendLine(BuildDateAvailabilityText(db, snap, availabilityDate.Value, null, now));
            }

            return sb.ToString();
        }

        private static async Task<ChatReplyResult> TryCallGeminiStructuredAsync(
            MongoDBContext db,
            StudioSnapshot snap,
            string apiKey,
            string model,
            string systemInstruction,
            List<ChatMessageRecord> history,
            string userMessage,
            ChatAiState state,
            string channel,
            bool isLoggedIn,
            DateTime now)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                var contents = BuildGeminiContents(history, userMessage);
                var payload = new JObject
                {
                    ["systemInstruction"] = new JObject
                    {
                        ["parts"] = new JArray { new JObject { ["text"] = systemInstruction } }
                    },
                    ["contents"] = contents,
                    ["generationConfig"] = new JObject
                    {
                        ["temperature"] = 0.25,
                        ["maxOutputTokens"] = 900,
                        ["responseMimeType"] = "application/json"
                    }
                };

                string endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
                using (var req = new HttpRequestMessage(HttpMethod.Post, endpoint))
                {
                    req.Headers.Add("x-goog-api-key", apiKey);
                    req.Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json");

                    var resp = await _http.SendAsync(req);
                    string body = await resp.Content.ReadAsStringAsync();

                    if (!resp.IsSuccessStatusCode)
                    {
                        Console.WriteLine($"[Gemini] {model} HTTP {(int)resp.StatusCode}: {body}");
                        return null;
                    }

                    var json = JObject.Parse(body);
                    string rawText = json["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.ToString();
                    if (string.IsNullOrWhiteSpace(rawText)) return null;

                    var analysis = ParseGeminiAnalysis(rawText);
                    if (analysis == null || string.IsNullOrWhiteSpace(analysis.Reply))
                        return null;

                    return ApplyGeminiOutcomePolicy(db, snap, analysis, userMessage, state, channel, isLoggedIn, now);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Gemini generateContent exception: " + ex.Message);
                return null;
            }
        }

        private static JArray BuildGeminiContents(List<ChatMessageRecord> history, string currentUserMessage)
        {
            var turns = new List<Tuple<string, string>>();
            if (history != null && history.Any())
            {
                // Bỏ qua tin nhắn cuối cùng nếu trùng với userMessage vừa lưu vào DB trước khi gọi AI
                int limit = history.Count;
                if (limit > 0 && history[limit - 1].Sender == "user" &&
                    string.Equals((history[limit - 1].Text ?? "").Trim(), (currentUserMessage ?? "").Trim(), StringComparison.Ordinal))
                {
                    limit--;
                }

                for (int i = 0; i < limit; i++)
                {
                    var m = history[i];
                    if (string.IsNullOrWhiteSpace(m.Text)) continue;
                    string role = m.Sender == "user" ? "user" : "model";
                    string text = m.Sender == "admin" ? ("[Nhân viên]: " + m.Text) : m.Text;
                    AddOrMergeTurn(turns, role, text);
                }
            }

            AddOrMergeTurn(turns, "user", currentUserMessage);

            var arr = new JArray();
            foreach (var t in turns)
            {
                arr.Add(new JObject
                {
                    ["role"] = t.Item1,
                    ["parts"] = new JArray { new JObject { ["text"] = t.Item2 } }
                });
            }
            return arr;
        }

        private static void AddOrMergeTurn(List<Tuple<string, string>> turns, string role, string text)
        {
            if (turns.Count > 0 && turns[turns.Count - 1].Item1 == role)
            {
                int idx = turns.Count - 1;
                turns[idx] = Tuple.Create(role, turns[idx].Item2 + "\n" + text);
            }
            else
            {
                turns.Add(Tuple.Create(role, text));
            }
        }

        private static GeminiTurnAnalysis ParseGeminiAnalysis(string rawText)
        {
            string cleaned = rawText.Trim();
            cleaned = Regex.Replace(cleaned, @"^```(?:json)?\s*|\s*```$", "", RegexOptions.IgnoreCase).Trim();
            try
            {
                var obj = JObject.Parse(cleaned);
                var a = new GeminiTurnAnalysis
                {
                    Intent = obj["intent"]?.ToString() ?? "faq",
                    ServiceId = obj["service_id"]?.Type == JTokenType.Integer ? obj["service_id"].Value<int>() : (int?)null,
                    Date = obj["date"]?.ToString(),
                    Slot = obj["slot"]?.ToString(),
                    Address = obj["address"]?.ToString(),
                    CustomerName = obj["customer_name"]?.ToString(),
                    CustomerPhone = obj["customer_phone"]?.ToString(),
                    Confirmation = obj["confirmation"]?.ToString() ?? "none",
                    HandoffNeeded = obj["handoff_needed"]?.Value<bool>() ?? false,
                    HandoffReason = obj["handoff_reason"]?.ToString(),
                    AnswerInProfile = obj["answer_in_profile"]?.Value<bool>() ?? true,
                    Reply = obj["reply"]?.ToString() ?? ""
                };
                if (obj["follow_up_suggestions"] is JArray sugArr)
                {
                    foreach (var s in sugArr)
                    {
                        string val = s?.ToString();
                        if (!string.IsNullOrWhiteSpace(val)) a.FollowUpSuggestions.Add(val.Trim());
                    }
                }
                return a;
            }
            catch
            {
                return null;
            }
        }

        private static ChatReplyResult ApplyGeminiOutcomePolicy(
            MongoDBContext db,
            StudioSnapshot snap,
            GeminiTurnAnalysis a,
            string userMessage,
            ChatAiState state,
            string channel,
            bool isLoggedIn,
            DateTime now)
        {
            string reply = a.Reply.Trim();
            if (ChatNlpParsers.ContainsForbiddenBookingClaim(reply))
            {
                reply = SafeOverrideText;
            }

            var result = new ChatReplyResult
            {
                Reply = reply,
                PoweredBy = "gemini",
                NeedsAdminContact = a.HandoffNeeded || a.Intent == "request_staff" || a.Intent == "out_of_scope" || !a.AnswerInProfile,
                FollowUpSuggestions = a.FollowUpSuggestions.Take(3).ToList()
            };

            if (result.NeedsAdminContact)
            {
                result.ContactInfo = GetPublicContactInfo();
            }

            // Hủy đặt lịch
            if (a.Intent == "booking_cancel")
            {
                state.Draft = new ChatBookingDraft { IsActive = false };
                state.Status = "faq";
                result.UpdatedDraft = state.Draft;
                result.UpdatedState = state;
                return result;
            }

            // Cập nhật dịch vụ đang quan tâm vào state
            var discussed = FindMatchingServices(ChatNlpParsers.NormalizeWithAbbreviations(userMessage), snap);
            if (a.ServiceId.HasValue && snap.Services.Any(s => s.MaDichVu == a.ServiceId.Value))
            {
                state.LastDiscussedServiceIds = new List<int> { a.ServiceId.Value };
            }
            else if (discussed.Any())
            {
                state.LastDiscussedServiceIds = discussed.Take(3).Select(s => s.MaDichVu).ToList();
            }

            bool wasAwaiting = state.Status == "awaiting_confirmation" && IsDraftComplete(state.Draft);
            if (wasAwaiting && (a.Confirmation == "yes" || ChatNlpParsers.IsExplicitConfirmation(userMessage)))
            {
                var confirmRes = HandleExplicitConfirmation(db, snap, state, channel, isLoggedIn, "gemini");
                return confirmRes;
            }

            // Hợp nhất slot từ LLM vào Draft & validate chặt chẽ theo GoDine
            var draft = (state.Draft != null && state.Draft.IsActive) ? CloneDraft(state.Draft) : new ChatBookingDraft { IsActive = false };
            string msgPhoneErr, msgPhoneBad;
            string msgPhone = ChatNlpParsers.TryExtractCustomerPhone(userMessage, draft.IsActive && string.IsNullOrEmpty(draft.SoDienThoai), out msgPhoneErr, out msgPhoneBad);
            string msgNameErr, msgNameBad;
            string msgName = ChatNlpParsers.TryExtractCustomerName(userMessage, draft.IsActive && string.IsNullOrEmpty(draft.TenKhach), out msgNameErr, out msgNameBad);

            bool hasBookingSlot = a.ServiceId.HasValue
                || !string.IsNullOrWhiteSpace(a.Date)
                || !string.IsNullOrWhiteSpace(a.Slot)
                || !string.IsNullOrWhiteSpace(a.Address)
                || !string.IsNullOrWhiteSpace(a.CustomerName)
                || !string.IsNullOrWhiteSpace(a.CustomerPhone)
                || msgPhone != null || msgPhoneErr != null || msgName != null;

            if (a.Intent == "booking_new" || a.Intent == "booking_modify" || draft.IsActive || hasBookingSlot)
            {
                if (a.ServiceId.HasValue && snap.Services.Any(s => s.MaDichVu == a.ServiceId.Value))
                {
                    draft.MaDichVu = a.ServiceId.Value;
                    draft.IsActive = true;
                }

                if (!string.IsNullOrWhiteSpace(a.Date))
                {
                    var pd = ChatNlpParsers.TryExtractDateDetailed(a.Date, now.Date);
                    if (pd.ErrorCode == "date_unparseable")
                    {
                        result.Reply = $"Dạ ngày **{pd.InvalidRawDate ?? a.Date}** không tồn tại trên lịch ạ. Anh/chị kiểm tra lại giúp em ngày hợp lệ (vd 25/12) nhé!";
                        draft.IsActive = true;
                        state.Draft = draft;
                        state.Status = "collecting";
                        result.UpdatedDraft = draft;
                        result.UpdatedState = state;
                        return result;
                    }
                    if (pd.Date.HasValue)
                    {
                        if (pd.Date.Value.Date < now.Date)
                        {
                            result.Reply = $"Dạ ngày **{pd.Date.Value:dd/MM/yyyy}** đã qua rồi ạ. Anh/chị chọn giúp em ngày từ hôm nay (**{now:dd/MM/yyyy}**) trở đi nhé!";
                            draft.IsActive = true;
                            state.Draft = draft;
                            state.Status = "collecting";
                            result.UpdatedDraft = draft;
                            result.UpdatedState = state;
                            return result;
                        }
                        draft.NgayChup = pd.Date.Value.ToString("yyyy-MM-dd");
                        state.LastDiscussedDate = draft.NgayChup;
                        draft.IsActive = true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(a.Slot))
                {
                    string parsedSlot = OfficialSlots.Contains(a.Slot.Trim())
                        ? a.Slot.Trim()
                        : ChatNlpParsers.TryExtractTimeSlot(a.Slot, out _);
                    if (!string.IsNullOrEmpty(parsedSlot))
                    {
                        draft.KhungGio = parsedSlot;
                        draft.IsActive = true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(a.Address))
                {
                    draft.DiaDiem = a.Address.Trim();
                    draft.IsActive = true;
                }

                string candidateName = !string.IsNullOrWhiteSpace(a.CustomerName) ? a.CustomerName.Trim() : msgName;
                if (!string.IsNullOrWhiteSpace(candidateName))
                {
                    if (ChatNlpParsers.IsValidCustomerName(candidateName))
                    {
                        draft.TenKhach = candidateName;
                        draft.IsActive = true;
                    }
                    else
                    {
                        draft.IsActive = true;
                        state.Draft = draft;
                        state.Status = "collecting";
                        result.UpdatedDraft = draft;
                        result.UpdatedState = state;
                        result.Reply = "Dạ họ tên người đặt chưa hợp lệ ạ, anh/chị cho em xin lại họ tên đầy đủ của mình nhé!";
                        return result;
                    }
                }

                string candidatePhone = !string.IsNullOrWhiteSpace(a.CustomerPhone) ? a.CustomerPhone.Trim() : msgPhone;
                if (!string.IsNullOrWhiteSpace(candidatePhone) || msgPhoneErr != null)
                {
                    string rawPhoneCheck = candidatePhone ?? msgPhoneBad;
                    string normPhone = ChatNlpParsers.NormalizeVnMobile(rawPhoneCheck);
                    if (normPhone == null || msgPhoneErr == "phone_invalid")
                    {
                        draft.IsActive = true;
                        state.Draft = draft;
                        state.Status = "collecting";
                        result.UpdatedDraft = draft;
                        result.UpdatedState = state;
                        result.Reply = $"Dạ số điện thoại **{rawPhoneCheck}** chưa đúng định dạng di động Việt Nam (10 số, vd 0901234567) ạ. Anh/chị kiểm tra lại giúp em nhé!";
                        return result;
                    }
                    if (ChatNlpParsers.MatchesStudioPhone(normPhone) || msgPhoneErr == "phone_matches_studio")
                    {
                        draft.IsActive = true;
                        state.Draft = draft;
                        state.Status = "collecting";
                        result.UpdatedDraft = draft;
                        result.UpdatedState = state;
                        result.Reply = "Dạ số này là số hotline của Hama Studio ạ. Anh/chị cho em xin số điện thoại cá nhân của mình để studio liên hệ xác nhận nhé!";
                        return result;
                    }
                    draft.SoDienThoai = normPhone;
                    draft.IsActive = true;
                }

                // Kiểm tra giờ quá khứ nếu chọn hôm nay
                if (!string.IsNullOrEmpty(draft.NgayChup) && !string.IsNullOrEmpty(draft.KhungGio) &&
                    DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDt) &&
                    ChatNlpParsers.IsSlotInPast(parsedDt, draft.KhungGio, now))
                {
                    string remaining = string.Join(", ", OfficialSlots.Where(s => !ChatNlpParsers.IsSlotInPast(parsedDt, s, now)));
                    draft.KhungGio = null;
                    state.Draft = draft;
                    state.Status = "collecting";
                    result.UpdatedDraft = draft;
                    result.UpdatedState = state;
                    result.Reply = !string.IsNullOrEmpty(remaining)
                        ? $"Dạ khung giờ đó hôm nay đã qua rồi ạ. Hôm nay còn các khung giờ: **{remaining}** hoặc anh/chị chọn sang ngày mai nhé!"
                        : $"Dạ các khung giờ chụp hôm nay ({now:dd/MM}) đều đã qua rồi ạ. Anh/chị chọn sang ngày mai hoặc ngày khác giúp em nhé!";
                    return result;
                }

                if (draft.IsActive)
                {
                    state.Draft = draft;
                    result.UpdatedDraft = draft;
                }

                if (IsDraftComplete(draft))
                {
                    var svc = snap.Services.FirstOrDefault(s => s.MaDichVu == draft.MaDichVu.Value);
                    if (svc != null && DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                    {
                        var proposal = BuildBookingProposal(db, svc, dt, draft.KhungGio, draft.DiaDiem, isLoggedIn, draft.TenKhach, draft.SoDienThoai);
                        result.BookingProposal = proposal;
                        state.Status = proposal.IsSlotAvailable ? "awaiting_confirmation" : "collecting";

                        if (!proposal.IsSlotAvailable)
                        {
                            result.Reply += $"\n⚠️ Rất tiếc khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của gói **{svc.TenDichVu}** hiện đã kín lịch ({proposal.BookedCount}/{proposal.MaxSlots} ekip).";
                            if (proposal.AlternativeSlots.Any())
                            {
                                result.FollowUpSuggestions.Clear();
                                foreach (var alt in proposal.AlternativeSlots)
                                    result.FollowUpSuggestions.Add($"Đổi sang khung giờ {alt}");
                            }
                        }
                        else if (channel == "facebook")
                        {
                            result.Reply = BuildMessengerProposalSummary(proposal, null);
                        }
                    }
                }
                else if (draft.IsActive)
                {
                    state.Status = "collecting";
                    // Đảm bảo AI không quên hỏi họ tên / SĐT nếu còn thiếu
                    string normReply = ChatNlpParsers.NormalizeWithAbbreviations(result.Reply);
                    var needContact = new List<string>();
                    if (string.IsNullOrEmpty(draft.TenKhach) && !ChatNlpParsers.ContainsAny(normReply, "ho ten", "ten nguoi dat", "ten anh", "ten chi", "ten cua"))
                        needContact.Add("**họ tên người đặt**");
                    if (string.IsNullOrEmpty(draft.SoDienThoai) && !ChatNlpParsers.ContainsAny(normReply, "so dien thoai", "dien thoai", "lien he"))
                        needContact.Add("**số điện thoại liên hệ**");
                    if (needContact.Any() && a.Intent != "faq")
                    {
                        result.Reply += "\nAnh/chị cho em xin thêm " + string.Join(" và ", needContact) + " để hoàn tất phiếu lịch dự kiến nhé!";
                    }
                }
            }

            result.UpdatedState = state;
            return result;
        }

        private static bool IsMediaOnlyMessage(string userMessage)
        {
            return string.Equals((userMessage ?? "").Trim(), "[Khách hàng đã gửi hình ảnh/nhãn dán trên Facebook Messenger]", StringComparison.Ordinal);
        }

        private static ChatReplyResult BuildMediaAckResult(ChatAiState state)
        {
            var res = new ChatReplyResult
            {
                PoweredBy = "local-nlp",
                UpdatedState = state,
                UpdatedDraft = state?.Draft,
                Reply = "Dạ em đã nhận được hình ảnh/nhãn dán của anh/chị ạ! Anh/chị cần tư vấn concept chụp giống mẫu này, hỏi bảng giá hay đặt lịch chụp cứ nhắn cho em nhé."
            };
            res.FollowUpSuggestions.Add("Bảng giá các gói chụp hiện có?");
            res.FollowUpSuggestions.Add("Tư vấn concept riêng với nhân viên");
            return res;
        }

        private static async Task<ChatReplyResult> TryAnswerTravelDistanceQueryAsync(string userMessage, ChatAiState state)
        {
            if (string.IsNullOrWhiteSpace(userMessage)) return null;

            string norm = ChatNlpParsers.NormalizeText(userMessage);
            bool isDistanceOrFeeQuery =
                Regex.IsMatch(norm, @"\b(bao nhieu km|may km|bao xa|khoang cach|cach.*bao xa)\b") ||
                Regex.IsMatch(norm, @"\b(phi di chuyen|phu thu di chuyen|phi di lai|tien di chuyen)\b") ||
                Regex.IsMatch(norm, @"\b(tu day|tu studio|tu hama)\s+(ra|den|toi|di|vo|vao)\b");

            if (!isDistanceOrFeeQuery) return null;

            // Nếu khách đang gửi trọn vẹn yêu cầu đặt lịch (có cả gói/ngày/giờ) thì để luồng đặt lịch xử lý
            if (Regex.IsMatch(norm, @"\b(dat lich|book lich)\b") &&
                ChatNlpParsers.TryExtractTimeSlot(userMessage, out _) != null)
            {
                return null;
            }

            string destination = ExtractDestinationFromDistanceQuery(userMessage);
            if (string.IsNullOrWhiteSpace(destination) || destination.Length < 2)
            {
                return null; // Khách chỉ hỏi chung về bảng chính sách phí di chuyển -> để Gemini trả lời bảng giá
            }

            var dist = await GoogleMapsDistanceService.CalculateAsync(null, null, destination, detectAmbiguity: true);
            if (dist != null && dist.IsAmbiguous && dist.AmbiguousOptions.Count >= 2)
            {
                return BuildAmbiguousLocationClarificationResult(destination, dist.AmbiguousOptions, state);
            }
            if (dist == null || !dist.Success)
            {
                return null;
            }

            var quote = dist.Quote ?? TravelFeePolicy.Calculate(dist.DistanceKm);
            string displayDest = !string.IsNullOrWhiteSpace(dist.ResolvedAddress) ? dist.ResolvedAddress : destination;
            string durationPart = !string.IsNullOrWhiteSpace(dist.DurationText) ? $" (khoảng **{dist.DurationText}** đi ô tô)" : "";

            var sb = new StringBuilder();
            sb.AppendLine($"Dạ, khoảng cách lái xe ô tô từ **Hama Studio (123 Võ Nguyên Giáp, Đà Nẵng)** đến **{displayDest}** là khoảng **{dist.DistanceKm} km**{durationPart} ạ.");
            sb.AppendLine();

            bool needsAdmin = false;
            if (quote.IsLockedOutOfRange)
            {
                needsAdmin = true;
                sb.AppendLine($"- **Phí phụ thu di chuyển:** Khoảng cách **{dist.DistanceKm} km** vượt quá **200 km**, nên hệ thống khóa tự động tính phí.");
                sb.AppendLine("- Anh/chị vẫn có thể **đặt lịch giữ chỗ trước** trên hệ thống (đơn sẽ gắn ghi chú *\"Chưa chốt phí phụ thu di chuyển\"*) và **liên hệ trực tiếp Admin** để chốt phí phụ thu nhé!");
            }
            else if (quote.Fee == 0)
            {
                sb.AppendLine("- **Phí di chuyển:** **Miễn phí (0 ₫)** (nằm trong bán kính 0 – 10 km).");
            }
            else
            {
                string ruleDesc = dist.DistanceKm <= 30
                    ? "6.000 ₫/km (vùng 10 – 30 km, tối đa 120.000 ₫)"
                    : dist.DistanceKm <= 60
                        ? "trọn gói vùng 30 – 60 km"
                        : dist.DistanceKm <= 120
                            ? "trọn gói vùng 60 – 120 km"
                            : "trọn gói vùng 120 – 200 km";
                sb.AppendLine($"- **Phí di chuyển áp dụng:** **{quote.Fee.ToString("N0", ViCulture)} ₫** ({ruleDesc}).");
            }

            var res = new ChatReplyResult
            {
                Reply = sb.ToString().Trim(),
                PoweredBy = dist.UsedGeminiAi ? "gemini+routing" : "routing-engine",
                NeedsAdminContact = needsAdmin,
                ContactInfo = needsAdmin ? GetPublicContactInfo() : null,
                BookingProposal = null, // KHÔNG đính nhầm phiếu đặt lịch cũ khi khách chỉ hỏi khoảng cách
                UpdatedState = state,
                UpdatedDraft = state?.Draft
            };

            res.QuickLinks.Add(new ChatQuickLink
            {
                Label = "Đặt lịch & đo bản đồ chi tiết",
                Url = "/Booking?address=" + Uri.EscapeDataString(destination)
            });
            res.FollowUpSuggestions.Add("Bảng giá các gói chụp hiện có?");
            res.FollowUpSuggestions.Add("Tôi muốn đặt lịch chụp tại địa điểm này");
            return res;
        }

        private static ChatReplyResult BuildAmbiguousLocationClarificationResult(string rawLocation, List<string> options, ChatAiState state)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Dạ, địa chỉ **\"{rawLocation}\"** hiện có nhiều địa điểm trùng hoặc gần giống nhau ở các tỉnh/thành khác nhau. Để em tính khoảng cách và phí di chuyển chính xác nhất, anh/chị vui lòng xác nhận giúp em là địa điểm nào dưới đây (hoặc bổ sung thêm tên **Tỉnh/Thành phố**) nhé:");
            sb.AppendLine();
            foreach (var opt in options)
            {
                sb.AppendLine($"- **{opt}**");
            }

            var res = new ChatReplyResult
            {
                Reply = sb.ToString().Trim(),
                PoweredBy = "location-clarification",
                NeedsAdminContact = false,
                BookingProposal = null,
                UpdatedState = state,
                UpdatedDraft = state?.Draft
            };

            foreach (var opt in options.Take(3))
            {
                res.FollowUpSuggestions.Add("Chụp ở " + opt + " thì phí di chuyển bao nhiêu?");
            }
            return res;
        }

        private static string ExtractDestinationFromDistanceQuery(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();

            // 1. Khớp mẫu: "từ đây/studio (ra|đến|tới|đi|vào|vô) <địa điểm> (là bao nhiêu|bao nhiêu|mấy|bao xa|...)"
            var m1 = Regex.Match(
                s,
                @"(?:từ\s+(?:đây|studio|hama(?:\s+studio)?|đà\s+nẵng)|tu\s+(?:day|studio|hama|da\s+nang)|khoảng\s+cách(?:\s+(?:đến|tới|đi|ra))?|khoang\s+cach(?:\s+(?:den|toi|di|ra))?|(?:phí|phụ\s+thu)\s+(?:di\s+chuyển|đi\s+lại)\s+(?:ra|đến|tới|đi|về|vào|tại|ở)?|(?:phi|phu\s+thu)\s+(?:di\s+chuyen|di\s+lai)\s+(?:ra|den|toi|di|ve|vao|tai|o)?)\s*(?:ra|đến|tới|đi|vào|vô|về|tại|ở|den|toi|di|vao|vo|ve|tai|o)?\s+(.+)",
                RegexOptions.IgnoreCase);

            string candidate = m1.Success ? m1.Groups[1].Value : s;

            // Cắt bỏ phần câu hỏi ở đuôi
            candidate = Regex.Replace(
                candidate,
                @"\s*(?:là\s+)?(?:khoảng\s+)?(?:mất\s+|hết\s+|tính\s+)?(?:bao\s+nhiêu|bao\s+nhieu|mấy|may|bao\s+xa|nhiêu|nhieu|thế\s+nào|the\s+nao|như\s+thế\s+nào|sao|không|khong|ko|ạ|nhỉ|nhé|vậy|vây|hả|ha|km|cây\s+số|phí\s+di\s+chuyển|phi\s+di\s+chuyen|tiền\s+di\s+chuyển).*$",
                "",
                RegexOptions.IgnoreCase);

            // Cắt bỏ từ nối thừa ở đầu/cuối
            candidate = Regex.Replace(candidate, @"^(?:ra|đến|tới|đi|vào|vô|tại|ở|den|toi|di|vao|vo|tai|o)\s+", "", RegexOptions.IgnoreCase);
            candidate = candidate.Trim(' ', '?', '.', ',', '!', ':', ';', '-', '–');

            string normCand = ChatNlpParsers.NormalizeText(candidate);
            // Loại các chuỗi chung chung không phải địa điểm cụ thể
            if (string.IsNullOrWhiteSpace(normCand) ||
                normCand == "studio" ||
                normCand == "hama studio" ||
                normCand == "nhu the nao" ||
                normCand == "ra sao" ||
                normCand == "bao nhieu" ||
                normCand.StartsWith("chinh sach") ||
                normCand.StartsWith("quy dinh") ||
                normCand.StartsWith("tinh "))
            {
                return "";
            }

            return candidate;
        }

        private static string ExtractLocationForLiveDistance(string userMessage, string draftAddress)
        {
            if (string.IsNullOrWhiteSpace(userMessage)) return "";
            string norm = ChatNlpParsers.NormalizeText(userMessage);

            // Bỏ qua nếu khách chỉ nói chụp tại studio
            if (Regex.IsMatch(norm, @"\b(tai studio|o studio|hama studio)\b"))
                return "";

            // 1. Thử trích xuất địa điểm từ cụm "chụp ở / chụp tại / ở / tại <địa điểm>" (GIỮ NGUYÊN DẤU PHẨY trong địa chỉ, vd: "01 la hối, hội an")
            var m = Regex.Match(
                userMessage,
                @"(?:chụp\s+(?:ở|tại)|chup\s+(?:o|tai)|địa\s+điểm(?:\s+là)?|dia\s+diem(?:\s+la)?|(?:ở|tại)\s+(?=nội\s+thành|tp|thành\s+phố|tỉnh|huế|hội\s+an|đà\s+nẵng|quảng|hà\s+nội|hồ\s+chí\s+minh|sài\s+gòn|nha\s+trang|đà\s+lạt|bà\s+nà|quy\s+nhơn|vinh|hà\s+tĩnh|nghệ\s+an|\d+))\s*([^.;?!\n]+)",
                RegexOptions.IgnoreCase);

            if (m.Success)
            {
                string loc = m.Groups[1].Value.Trim();
                // Cắt các cụm hỏi giá/đặt lịch dính phía sau (kể cả sau dấu phẩy)
                loc = Regex.Replace(
                    loc,
                    @"[\s,]*(?:thì\s+sao|thi\s+sao|thì\s+thế\s+nào|thi\s+the\s+nao|tính\s+tổng|tinh\s+tong|tổng\s+tiền|tong\s+tien|tính\s+tiền|tinh\s+tien|bao\s+nhiêu|bao\s+nhieu|hết\s+bao|het\s+bao|giá\s+bao|gia\s+bao|mất\s+bao|mat\s+bao|phí\s+bao|phi\s+bao|là\s+bao|la\s+bao|nhé|ạ|nhỉ|cho\s+tôi|cho\s+em|cho\s+mình|cho\s+anh|cho\s+chị).*$",
                    "",
                    RegexOptions.IgnoreCase).Trim(' ', ',', '.', '?', '!');
                if (loc.Length >= 3)
                    return loc;
            }

            // 2. Trường hợp khách hỏi ngắn gọn không có từ "ở/tại" (vd: "100 trần phú huế thì sao", "100 trần phú thì sao", "cầu vàng bà nà thì sao")
            string strippedShort = Regex.Replace(
                userMessage.Trim(),
                @"^(?:nếu|neu|còn|con|vậy|vay|thế|the)\s+",
                "",
                RegexOptions.IgnoreCase);
            bool hasFollowUpTail = Regex.IsMatch(
                strippedShort,
                @"[\s,]*(?:thì\s+sao|thi\s+sao|thì\s+thế\s+nào|thi\s+the\s+nao|tính\s+tổng|tinh\s+tong|tổng\s+tiền|tong\s+tien|phí\s+bao\s+nhiêu|phi\s+bao\s+nhieu|bao\s+nhiêu\s+tiền|bao\s+nhieu\s+tien)\s*\??$",
                RegexOptions.IgnoreCase);
            string cleanedShort = Regex.Replace(
                strippedShort,
                @"[\s,]*(?:thì\s+sao|thi\s+sao|thì\s+thế\s+nào|thi\s+the\s+nao|tính\s+tổng|tinh\s+tong|tổng\s+tiền|tong\s+tien|tính\s+tiền|tinh\s+tien|bao\s+nhiêu|bao\s+nhieu|hết\s+bao|het\s+bao|giá\s+bao|gia\s+bao|mất\s+bao|mat\s+bao|phí\s+bao|phi\s+bao|là\s+bao|la\s+bao|nhé|ạ|nhỉ|cho\s+tôi|cho\s+em|cho\s+mình|cho\s+anh|cho\s+chị).*$",
                "",
                RegexOptions.IgnoreCase).Trim(' ', ',', '.', '?', '!');

            bool looksLikeAddress =
                Regex.IsMatch(cleanedShort, @"^\d+[a-zA-Z]?\s+\S+") ||
                Regex.IsMatch(ChatNlpParsers.NormalizeText(cleanedShort), @"\b(duong|pho|phuong|quan|huyen|xa|tinh|thanh pho|tp|hue|hoi an|da nang|quang nam|quang binh|quang tri|quang ngai|ha noi|sai gon|ho chi minh|ha tinh|nghe an|nha trang|da lat|ba na|quy nhon)\b");

            if (cleanedShort.Length >= 3 && (looksLikeAddress || (hasFollowUpTail && cleanedShort.Split(' ').Length <= 8 && !Regex.IsMatch(norm, @"\b(goi|dich vu|gia|bang gia|lich|gio|ngay)\b"))))
            {
                return cleanedShort;
            }

            // 3. Nếu khách hỏi tổng tiền / chi phí / phí di chuyển và trong bản nháp đã có địa điểm ngoài studio
            bool asksCost = Regex.IsMatch(norm, @"\b(tong tien|tinh tien|tinh tong|chi phi|bao nhieu tien|het bao nhieu|phi di chuyen|phu thu)\b");
            if (asksCost && !string.IsNullOrWhiteSpace(draftAddress))
            {
                string normDraft = ChatNlpParsers.NormalizeText(draftAddress);
                if (!normDraft.Contains("hama studio") && !normDraft.Contains("tai studio"))
                    return draftAddress.Trim();
            }

            return "";
        }

        private static void AttachRelevantLinks(ChatReplyResult res, string userMessage, StudioSnapshot snap, ChatAiState state)
        {
            string combined = ChatNlpParsers.NormalizeWithAbbreviations(userMessage + " " + res.Reply);
            var matched = FindMatchingServices(combined, snap);
            if (!matched.Any() && state?.LastDiscussedServiceIds != null && state.LastDiscussedServiceIds.Any())
            {
                matched = snap.Services.Where(s => state.LastDiscussedServiceIds.Contains(s.MaDichVu)).ToList();
            }

            foreach (var svc in matched.Take(2))
            {
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem gói " + svc.TenDichVu, Url = "/Home/ServiceDetail/" + svc.MaDichVu });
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
                res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi yêu cầu cho nhân viên", Url = "/Home/About#contact-section" });
            }
        }

        // =========================================================================
        // BỘ XỬ LÝ THÔNG MINH NỘI BỘ (THEO KIẾN TRÚC GODINE + NGỮ CẢNH HỘI THOẠI)
        // =========================================================================
        private static ChatReplyResult AnswerWithSmartEngine(
            MongoDBContext db,
            StudioSnapshot snap,
            string userMessage,
            ParsedDateResult parsedDate,
            List<ChatMessageRecord> history,
            ChatAiState state,
            string channel,
            bool isLoggedIn,
            DateTime now)
        {
            string norm = ChatNlpParsers.NormalizeWithAbbreviations(userMessage);
            var existingDraft = state.Draft;
            var res = new ChatReplyResult { PoweredBy = "local-nlp", UpdatedState = state };

            // 0. Nếu khách nhập ngày không tồn tại trên lịch (vd: 30/02, 31/04) -> báo rõ ngay theo GoDine
            if (parsedDate.ErrorCode == "date_unparseable")
            {
                res.Reply = $"Dạ ngày **{parsedDate.InvalidRawDate}** không hợp lệ trên lịch ạ. Anh/chị kiểm tra lại giúp em ngày cụ thể (vd 25/12/2026) nhé!";
                res.UpdatedDraft = existingDraft;
                return res;
            }

            // 1. Hủy bản nháp đặt lịch đang điền dở
            if (existingDraft != null && existingDraft.IsActive &&
                ChatNlpParsers.ContainsAny(norm, "huy dat", "thoi khong dat", "bo qua", "khong dat nua", "cancel booking"))
            {
                state.Draft = new ChatBookingDraft { IsActive = false };
                state.Status = "faq";
                res.UpdatedDraft = state.Draft;
                res.Reply = "Dạ em đã hủy yêu cầu đặt lịch vừa rồi ạ. Khi nào cần đặt lại hoặc xem bảng giá, anh/chị cứ nhắn em nhé!";
                return res;
            }

            // 2. Đang chờ khách xác nhận tóm tắt (awaiting_confirmation)
            if (state.Status == "awaiting_confirmation" && IsDraftComplete(existingDraft))
            {
                if (ChatNlpParsers.IsExplicitConfirmation(userMessage))
                {
                    return HandleExplicitConfirmation(db, snap, state, channel, isLoggedIn, "local-nlp");
                }
                if (ChatNlpParsers.IsExplicitRejection(userMessage))
                {
                    state.Status = "collecting";
                    res.UpdatedDraft = existingDraft;
                    res.Reply = "Dạ anh/chị muốn sửa lại thông tin nào (gói chụp, ngày, khung giờ hay địa chỉ) cứ nhắn em cập nhật ngay ạ!";
                    return res;
                }
            }

            // 3. Xin gặp nhân viên / khiếu nại / bực bội / yêu cầu ngoài phạm vi rõ ràng (GoDine Handoff)
            if (IsComplaintOrHandoffRequest(norm))
            {
                state.Status = "handed_off";
                res.UpdatedDraft = existingDraft;
                res.Reply = ChatNlpParsers.ContainsAny(norm, "khieu nai", "hoan tien", "te", "chup xau", "buc", "lua dao", "thai do")
                    ? "Dạ em rất xin lỗi vì trải nghiệm chưa mong muốn của anh/chị ạ. Em xin phép chuyển ngay cuộc trò chuyện để **nhân viên Hama Studio** trực tiếp kiểm tra và hỗ trợ anh/chị sớm nhất nhé!"
                    : "Dạ yêu cầu này cần trao đổi trực tiếp để đội ngũ Hama Studio hỗ trợ chính xác nhất cho anh/chị. Em đã báo **nhân viên tiếp nhận** hỗ trợ ngay, anh/chị cũng có thể liên hệ qua kênh công khai bên dưới ạ!";
                res.NeedsAdminContact = true;
                res.ContactInfo = GetPublicContactInfo();
                res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi lời nhắn cho nhân viên", Url = "/Home/About#contact-section" });
                return res;
            }

            // 4. Phân tích ý định, ngữ cảnh & thực thể
            var matchedServices = FindMatchingServices(norm, snap);
            bool usesAnaphora = ChatNlpParsers.HasToken(norm, "goi nay", "goi do", "goi kia", "goi vua roi", "goi vua xem", "cua no", "goi tren");
            if (!matchedServices.Any() && usesAnaphora && state.LastDiscussedServiceIds != null && state.LastDiscussedServiceIds.Any())
            {
                matchedServices = snap.Services.Where(s => state.LastDiscussedServiceIds.Contains(s.MaDichVu)).ToList();
            }

            string timeRoundedNote;
            string extractedSlot = ChatNlpParsers.TryExtractTimeSlot(userMessage, out timeRoundedNote, out _);

            bool asksAvailability = ChatNlpParsers.ContainsAny(norm,
                "con trong", "lich trong", "trong khong", "con cho", "con lich",
                "trong nhung", "nhung goi nao", "gio nao trong", "khung gio nao",
                "con slot", "slot trong", "available", "con ban", "con ca nao");

            bool asksBookingRulesOnly = ChatNlpParsers.ContainsAny(norm,
                "quy dinh", "nhu the nao", "cach dat", "quy trinh", "dat coc", "thanh toan", "huy lich", "bao nhieu %");

            bool isFaqInterruption = asksBookingRulesOnly || asksAvailability || ChatNlpParsers.ContainsAny(norm,
                "bang gia", "bao nhieu", "re nhat", "cao nhat", "dac quyen", "bo sung", "danh gia", "portfolio", "gallery", "dia chi studio", "gio mo cua", "so sanh");

            bool isModifyingExistingSlot = existingDraft != null && existingDraft.IsActive &&
                ChatNlpParsers.ContainsAny(norm, "doi sang", "doi thanh", "doi ngay", "doi gio", "sua thanh", "sua lai", "chuyen sang");

            bool explicitBookingIntent = !asksBookingRulesOnly && !asksAvailability && (
                isModifyingExistingSlot ||
                ChatNlpParsers.ContainsAny(norm, "dat lich", "len lich", "dat chup", "dang ky chup", "book lich", "muon dat", "cho dat", "chup goi", "dat goi", "len don", "chot lich", "doi khung gio", "doi gio")
            );

            // Kiểm tra chen ngang FAQ khi đang đặt lịch (GoDine BUG-001 pattern)
            if (existingDraft != null && existingDraft.IsActive && isFaqInterruption && !isModifyingExistingSlot)
            {
                var faqRes = AnswerFaqOnly(db, snap, userMessage, norm, matchedServices, parsedDate, state, now);
                if (faqRes != null)
                {
                    faqRes.UpdatedDraft = existingDraft;
                    faqRes.UpdatedState = state;
                    string missingPrompt = BuildMissingReminderShort(snap, existingDraft);
                    if (!string.IsNullOrEmpty(missingPrompt))
                    {
                        faqRes.Reply += "\n\n" + missingPrompt;
                    }
                    return faqRes;
                }
            }

            bool waitingForPhone = existingDraft != null && existingDraft.IsActive && string.IsNullOrEmpty(existingDraft.SoDienThoai);
            string phoneErr, phoneBad;
            string extractedPhone = ChatNlpParsers.TryExtractCustomerPhone(userMessage, waitingForPhone, out phoneErr, out phoneBad);

            bool waitingForName = existingDraft != null && existingDraft.IsActive && string.IsNullOrEmpty(existingDraft.TenKhach) &&
                !matchedServices.Any() && !parsedDate.Date.HasValue && string.IsNullOrEmpty(extractedSlot);
            string nameErr, nameBad;
            string extractedName = ChatNlpParsers.TryExtractCustomerName(userMessage, waitingForName, out nameErr, out nameBad);

            bool waitingOnlyForAddress = existingDraft != null && existingDraft.IsActive &&
                existingDraft.MaDichVu.HasValue &&
                !string.IsNullOrEmpty(existingDraft.NgayChup) &&
                !string.IsNullOrEmpty(existingDraft.KhungGio) &&
                string.IsNullOrEmpty(existingDraft.DiaDiem) &&
                extractedName == null && extractedPhone == null && phoneErr == null && nameErr == null;

            string extractedAddress = isFaqInterruption
                ? null
                : TryExtractAddress(userMessage, waitingOnlyForAddress, matchedServices);

            // Tránh bắt nhầm họ tên vừa trích thành địa chỉ
            if (!string.IsNullOrEmpty(extractedAddress) && !string.IsNullOrEmpty(extractedName) &&
                string.Equals(ChatNlpParsers.NormalizeText(extractedAddress), ChatNlpParsers.NormalizeText(extractedName), StringComparison.Ordinal))
            {
                extractedAddress = null;
            }

            int extractedFieldsCount =
                (matchedServices.Any() ? 1 : 0) +
                (parsedDate.Date.HasValue ? 1 : 0) +
                (!string.IsNullOrEmpty(extractedSlot) ? 1 : 0) +
                (!string.IsNullOrEmpty(extractedAddress) ? 1 : 0) +
                ((!string.IsNullOrEmpty(extractedName) || nameErr != null) ? 1 : 0) +
                ((!string.IsNullOrEmpty(extractedPhone) || phoneErr != null) ? 1 : 0);

            bool continueActiveDraft = existingDraft != null && existingDraft.IsActive &&
                extractedFieldsCount >= 1 && !isFaqInterruption;

            bool looksLikeBookingShorthand = !asksBookingRulesOnly && !asksAvailability && !userMessage.Contains("?") && (
                (extractedFieldsCount >= 2 && (parsedDate.Date.HasValue || !string.IsNullOrEmpty(extractedSlot) || !string.IsNullOrEmpty(extractedAddress) || !string.IsNullOrEmpty(extractedPhone))) ||
                (userMessage.Contains("+") && extractedFieldsCount >= 2)
            );

            if (explicitBookingIntent || continueActiveDraft || looksLikeBookingShorthand)
            {
                return HandleLocalBookingFlow(
                    db, snap, userMessage, matchedServices, parsedDate.Date,
                    extractedSlot, timeRoundedNote, extractedAddress,
                    extractedName, nameErr, extractedPhone, phoneErr, phoneBad,
                    state, channel, isLoggedIn, now);
            }

            // 5. Trả lời các câu hỏi FAQ / Tra cứu thông minh
            var standardRes = AnswerFaqOnly(db, snap, userMessage, norm, matchedServices, parsedDate, state, now);
            if (standardRes != null)
            {
                standardRes.UpdatedDraft = existingDraft;
                standardRes.UpdatedState = state;
                return standardRes;
            }

            // 6. Chào hỏi / Cảm ơn / Xã giao
            if (IsGreetingOrSmalltalk(norm, out string smalltalkReply))
            {
                if (smalltalkReply == null)
                {
                    string cats = string.Join(", ", snap.Categories.Select(c => c.TenDanhMuc));
                    res.Reply = $"Dạ em chào anh/chị! Em là trợ lý AI của **Hama Studio**. Hiện studio có **{snap.Services.Count} gói chụp** ({cats}).\nAnh/chị có thể hỏi bảng giá, lọc theo ngân sách, xem lịch trống hoặc nhắn **tên gói + ngày + giờ + địa chỉ** để em lên lịch giúp nhé!";
                    res.FollowUpSuggestions = GetSuggestedQuestions(db).Take(3).ToList();
                }
                else
                {
                    res.Reply = smalltalkReply;
                }
                res.UpdatedDraft = existingDraft;
                return res;
            }

            // 7. Ngoài phạm vi dữ liệu -> chuyển nhân viên hỗ trợ
            res.Reply = "Dạ câu hỏi này hiện nằm ngoài phạm vi tra cứu tự động của em (em hỗ trợ xem bảng giá, so sánh gói, kiểm tra lịch trống, tính chi phí bổ sung và lên lịch chụp dự kiến).\nĐể được hỗ trợ chính xác nhất, anh/chị có thể nhắn thêm thông tin hoặc liên hệ **nhân viên Hama Studio** qua thông tin dưới đây ạ!";
            res.NeedsAdminContact = true;
            res.ContactInfo = GetPublicContactInfo();
            res.QuickLinks.Add(new ChatQuickLink { Label = "Gửi lời nhắn cho nhân viên", Url = "/Home/About#contact-section" });
            res.FollowUpSuggestions.Add("Bảng giá các gói chụp hiện có?");
            res.FollowUpSuggestions.Add("Studio có gói nào dưới 3 triệu không?");
            res.UpdatedDraft = existingDraft;
            return res;
        }

        private static ChatReplyResult AnswerFaqOnly(
            MongoDBContext db,
            StudioSnapshot snap,
            string userMessage,
            string norm,
            List<DichVu> matchedServices,
            ParsedDateResult parsedDate,
            ChatAiState state,
            DateTime now)
        {
            var res = new ChatReplyResult { PoweredBy = "local-nlp" };

            // A. Hỏi lịch trống (hỗ trợ cả câu nối tiếp "còn ngày kia thì sao?")
            bool asksAvailability = ChatNlpParsers.ContainsAny(norm,
                "con trong", "lich trong", "trong khong", "con cho", "con lich",
                "trong nhung", "nhung goi nao", "gio nao trong", "khung gio nao",
                "con slot", "slot trong", "available", "con ca nao");
            bool followUpDateCheck = parsedDate.Date.HasValue &&
                !string.IsNullOrEmpty(state.LastDiscussedDate) &&
                norm.Length < 45 &&
                !ChatNlpParsers.ContainsAny(norm, "dat lich", "book");

            if (asksAvailability || followUpDateCheck)
            {
                DateTime targetDate = parsedDate.Date ?? now.Date.AddDays(1);
                if (targetDate.Date < now.Date)
                {
                    res.Reply = $"Dạ ngày **{targetDate:dd/MM/yyyy}** đã qua rồi ạ. Em kiểm tra lịch cho hôm nay hoặc ngày mai giúp anh/chị nhé!";
                    return res;
                }
                state.LastDiscussedDate = targetDate.ToString("yyyy-MM-dd");
                if (matchedServices.Any())
                    state.LastDiscussedServiceIds = matchedServices.Select(s => s.MaDichVu).ToList();

                res.Reply = BuildDateAvailabilityText(db, snap, targetDate, matchedServices, now)
                    + "\n\nNếu muốn đặt luôn, anh/chị chỉ cần nhắn **tên gói + ngày + khung giờ + địa chỉ** (hoặc *chụp tại studio*) là em lên lịch ngay ạ!";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Mở trang Đặt lịch", Url = matchedServices.Count == 1 ? ("/Booking?serviceId=" + matchedServices[0].MaDichVu) : "/Booking" });
                return res;
            }

            // B. Lọc theo ngân sách / tầm giá ("dưới 3 triệu", "từ 2 đến 5 triệu", "tầm 4tr")
            if (ChatNlpParsers.TryExtractBudgetRange(userMessage, out decimal? minVnd, out decimal? maxVnd))
            {
                var filtered = snap.Services
                    .Where(s => (!minVnd.HasValue || s.GiaTien >= minVnd.Value) && (!maxVnd.HasValue || s.GiaTien <= maxVnd.Value))
                    .OrderBy(s => s.GiaTien)
                    .ToList();

                if (!filtered.Any())
                {
                    var closest = snap.Services.OrderBy(s => s.GiaTien).Take(3).ToList();
                    res.Reply = "Dạ hiện chưa có gói nào nằm đúng trong khoảng giá đó ạ. Các gói có mức giá gần nhất tại Hama Studio:\n"
                        + string.Join("\n", closest.Select(s => $"• **{s.TenDichVu}** — **{s.GiaTien.ToString("N0", ViCulture)} đ**"));
                    return res;
                }

                state.LastDiscussedServiceIds = filtered.Take(3).Select(s => s.MaDichVu).ToList();
                var sb = new StringBuilder();
                sb.AppendLine($"Các gói chụp phù hợp ngân sách của anh/chị ({filtered.Count} gói):");
                foreach (var s in filtered.Take(6))
                {
                    string cat = s.DanhMucDichVu != null ? $" [{s.DanhMucDichVu.TenDanhMuc}]" : "";
                    sb.AppendLine($"• **{s.TenDichVu}**{cat} — **{s.GiaTien.ToString("N0", ViCulture)} đ**");
                }
                res.Reply = sb.ToString().Trim();
                foreach (var s in filtered.Take(2))
                    res.QuickLinks.Add(new ChatQuickLink { Label = "Xem " + s.TenDichVu, Url = "/Home/ServiceDetail/" + s.MaDichVu });
                res.FollowUpSuggestions.Add("So sánh các gói này giúp tôi");
                return res;
            }

            // C. So sánh các gói chụp ("so sánh ...", "khác nhau gì ...")
            bool asksCompare = ChatNlpParsers.ContainsAny(norm, "so sanh", "khac nhau", "khac gi", "chon goi nao", "nen chon");
            if (asksCompare)
            {
                var toCompare = matchedServices.Count >= 2
                    ? matchedServices.Take(3).ToList()
                    : (state.LastDiscussedServiceIds != null && state.LastDiscussedServiceIds.Count >= 2
                        ? snap.Services.Where(s => state.LastDiscussedServiceIds.Contains(s.MaDichVu)).Take(3).ToList()
                        : snap.Services.OrderBy(s => s.GiaTien).Take(3).ToList());

                if (toCompare.Count >= 2)
                {
                    state.LastDiscussedServiceIds = toCompare.Select(s => s.MaDichVu).ToList();
                    var sb = new StringBuilder();
                    sb.AppendLine("So sánh nhanh các gói chụp để anh/chị dễ chọn:");
                    foreach (var s in toCompare)
                    {
                        string rating = snap.ReviewCountByService.TryGetValue(s.MaDichVu, out int cnt) && cnt > 0
                            ? $" | {snap.AvgRatingByService[s.MaDichVu]:F1}/5 sao"
                            : "";
                        int dqCount = s.DacQuyens?.Count ?? 0;
                        string firstDq = dqCount > 0 ? $" — Nổi bật: {s.DacQuyens.First().TieuDe}" : "";
                        sb.AppendLine($"• **{s.TenDichVu}**: **{s.GiaTien.ToString("N0", ViCulture)} đ** (tối đa {Math.Max(1, s.GioiHanTho)} ekip/ca, {dqCount} đặc quyền{rating}){firstDq}");
                        res.QuickLinks.Add(new ChatQuickLink { Label = "Chi tiết " + s.TenDichVu, Url = "/Home/ServiceDetail/" + s.MaDichVu });
                    }
                    res.Reply = sb.ToString().Trim();
                    res.FollowUpSuggestions.Add("Đặt lịch " + toCompare[0].TenDichVu + " cuối tuần lúc 14h tại studio");
                    return res;
                }
            }

            // D. Tính tổng chi phí khi thêm dịch vụ bổ sung ("thêm makeup hết bao nhiêu?", "gói X cộng thêm Y")
            bool asksTotalWithAddons = ChatNlpParsers.ContainsAny(norm, "tong cong", "tong tien", "het bao nhieu", "cong them", "kem theo", "them ") &&
                snap.Addons.Any();
            if (asksTotalWithAddons && (matchedServices.Any() || (state.LastDiscussedServiceIds?.Any() ?? false)))
            {
                var targetSvc = matchedServices.FirstOrDefault()
                    ?? snap.Services.FirstOrDefault(s => state.LastDiscussedServiceIds.Contains(s.MaDichVu));
                if (targetSvc != null)
                {
                    var matchedAddons = FindMatchingAddons(norm, targetSvc, snap.Addons);
                    if (matchedAddons.Any())
                    {
                        decimal total = targetSvc.GiaTien + matchedAddons.Sum(a => a.GiaTien);
                        decimal deposit = Math.Round(total * 0.30m, 0);
                        state.LastDiscussedServiceIds = new List<int> { targetSvc.MaDichVu };

                        var sb = new StringBuilder();
                        sb.AppendLine($"Ước tính chi phí cho **{targetSvc.TenDichVu}** ({targetSvc.GiaTien.ToString("N0", ViCulture)} đ):");
                        foreach (var a in matchedAddons)
                            sb.AppendLine($"• Cộng thêm **{a.TenDVBS}**: +{a.GiaTien.ToString("N0", ViCulture)} đ");
                        sb.AppendLine($"=> **Tổng dự kiến:** **{total.ToString("N0", ViCulture)} đ** (đặt cọc 30% tương đương **{deposit.ToString("N0", ViCulture)} đ**).");
                        res.Reply = sb.ToString().Trim();
                        res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch gói này", Url = "/Booking?serviceId=" + targetSvc.MaDichVu });
                        return res;
                    }
                }
            }

            // E. Hỏi chi tiết gói chụp khớp trong MongoDB
            bool asksPrivileges = ChatNlpParsers.ContainsAny(norm, "dac quyen", "quyen loi", "bao gom", "gom gi", "co gi", "benefit", "include");
            bool asksAddons = ChatNlpParsers.ContainsAny(norm, "bo sung", "phu thu", "addon", "extra", "makeup", "trang diem", "flycam", "in anh", "album");

            if (matchedServices.Any() && !ChatNlpParsers.ContainsAny(norm, "tat ca cac goi", "toan bo bang gia"))
            {
                state.LastDiscussedServiceIds = matchedServices.Take(3).Select(s => s.MaDichVu).ToList();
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
                    res.FollowUpSuggestions.Add($"Đặt lịch {matchedServices[0].TenDichVu} ngày {sampleDate} lúc 14h tại studio");
                }
                else
                {
                    res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch chụp", Url = "/Booking" });
                }

                res.Reply = sb.ToString().Trim();
                res.FollowUpSuggestions.Add("Quy định đặt lịch và đặt cọc như thế nào?");
                return res;
            }

            // F. Dịch vụ bổ sung chung
            if (asksAddons)
            {
                if (!snap.Addons.Any())
                {
                    res.Reply = "Dạ hiện tại hệ thống chưa cập nhật danh sách dịch vụ bổ sung riêng. Anh/chị liên hệ nhân viên để được báo giá chi tiết theo yêu cầu nhé!";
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

            // G. Quy trình đặt lịch / đặt cọc / thanh toán (kiểm tra trước Bảng giá để "đặt cọc bao nhiêu %" không bị nhầm sang bảng giá)
            if (ChatNlpParsers.ContainsAny(norm, "dat coc", "tien coc", "thanh toan", "chuyen khoan", "vietqr", "huy lich", "quy trinh", "quy dinh", "deposit", "payment") ||
                (ChatNlpParsers.HasToken(norm, "coc") && !matchedServices.Any()))
            {
                res.Reply = "Quy trình đặt lịch & thanh toán tại Hama Studio:\n"
                    + "• **Bước 1:** Nhắn trực tiếp tại khung chat (**tên gói + ngày + giờ + địa chỉ**) hoặc vào mục **Đặt lịch chụp**.\n"
                    + "• **Bước 2:** Chọn ngày chụp, khung giờ trống (`08:00`, `10:00`, `14:00`, `16:00`, `19:00`) và địa điểm chụp.\n"
                    + "• **Bước 3:** Đặt cọc **30%** hoặc thanh toán **100%** qua VietQR / thẻ ATM nội địa; 70% còn lại thanh toán sau buổi chụp trong mục **Lịch đã đặt**.\n"
                    + "• Đơn ở trạng thái *Chờ xác nhận* có thể hủy trực tiếp trong **Lịch đã đặt**. Nếu cần dời lịch gấp, anh/chị nhắn nhân viên hỗ trợ nhé!";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch ngay", Url = "/Booking" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem lịch đã đặt", Url = "/Booking/MyBookings" });
                return res;
            }

            // H. Bảng giá / Rẻ nhất / Cao cấp nhất
            if (ChatNlpParsers.ContainsAny(norm, "bang gia", "bao nhieu", "gia", "goi chup", "dich vu", "re nhat", "thap nhat", "cao nhat", "dat nhat", "price", "package", "service", "danh muc"))
            {
                var ordered = ChatNlpParsers.ContainsAny(norm, "re nhat", "thap nhat", "tiet kiem", "cheapest")
                    ? snap.Services.OrderBy(s => s.GiaTien).Take(3).ToList()
                    : ChatNlpParsers.ContainsAny(norm, "cao nhat", "dat nhat", "vip", "premium", "cao cap")
                        ? snap.Services.OrderByDescending(s => s.GiaTien).Take(3).ToList()
                        : snap.Services.OrderBy(s => s.GiaTien).ToList();

                state.LastDiscussedServiceIds = ordered.Take(3).Select(s => s.MaDichVu).ToList();
                var sb = new StringBuilder();
                sb.AppendLine($"Hiện Hama Studio có **{snap.Services.Count} gói chụp** trong hệ thống:");
                foreach (var s in ordered)
                {
                    string cat = s.DanhMucDichVu != null ? $" [{s.DanhMucDichVu.TenDanhMuc}]" : "";
                    sb.AppendLine($"• **{s.TenDichVu}**{cat} — **{s.GiaTien.ToString("N0", ViCulture)} đ**");
                }
                sb.AppendLine("\nAnh/chị có thể nhắn **tên gói + ngày + giờ + địa chỉ** để em lên lịch giúp nhé!");
                res.Reply = sb.ToString().Trim();
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem trang Dịch vụ", Url = "/Home/Services" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Đặt lịch ngay", Url = "/Booking" });
                return res;
            }

            // I. Địa chỉ / Giờ mở cửa / Liên hệ
            if (ChatNlpParsers.ContainsAny(norm, "dia chi", "o dau", "gio mo cua", "gio lam viec", "may gio", "hotline", "so dien thoai", "email", "lien he", "address", "location", "open", "hours", "phone"))
            {
                var c = GetPublicContactInfo();
                res.Reply = $"Thông tin liên hệ của **{c.StudioName}**:\n"
                    + $"• **Địa chỉ:** {c.Address}\n"
                    + $"• **Giờ mở cửa:** {c.Hours}\n"
                    + $"• **Hotline:** {c.Phone}\n"
                    + $"• **Email:** {c.Email}";
                res.NeedsAdminContact = true;
                res.ContactInfo = c;
                return res;
            }

            // J. Đánh giá
            if (ChatNlpParsers.ContainsAny(norm, "danh gia", "review", "sao", "uy tin", "chat luong", "rating"))
            {
                res.Reply = snap.Reviews.Any()
                    ? $"Hama Studio hiện đạt đánh giá trung bình **{snap.OverallAvgRating:F1}/5 sao** từ **{snap.Reviews.Count} lượt nhận xét thực tế** của khách hàng đã trải nghiệm dịch vụ ạ."
                    : "Hama Studio được thành lập từ năm 2019 tại Đà Nẵng với hơn 1000+ dự án đã thực hiện và 98% khách hàng hài lòng ạ.";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Khám phá Dịch vụ", Url = "/Home/Services" });
                return res;
            }

            // K. Portfolio / Gallery
            if (ChatNlpParsers.ContainsAny(norm, "portfolio", "gallery", "anh mau", "bo suu tap", "album mau", "hinh anh"))
            {
                string samples = snap.Portfolios.Any()
                    ? string.Join(", ", snap.Portfolios.Take(5).Select(p => p.TieuDe).Where(t => !string.IsNullOrWhiteSpace(t)))
                    : "các bộ ảnh nghệ thuật mới nhất";
                res.Reply = $"Hama Studio hiện có **{snap.Portfolios.Count} tác phẩm** trưng bày trong thư viện, tiêu biểu như: {samples}.";
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem Portfolio", Url = "/Home/Portfolio" });
                res.QuickLinks.Add(new ChatQuickLink { Label = "Xem Gallery", Url = "/Home/Gallery" });
                return res;
            }

            return null;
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
            string extractedName,
            string nameErr,
            string extractedPhone,
            string phoneErr,
            string phoneBad,
            ChatAiState state,
            string channel,
            bool isLoggedIn,
            DateTime now)
        {
            var res = new ChatReplyResult { PoweredBy = "local-nlp", UpdatedState = state };
            var draft = state.Draft != null && state.Draft.IsActive
                ? CloneDraft(state.Draft)
                : new ChatBookingDraft { IsActive = true };
            draft.IsActive = true;

            // 1. Gói chụp
            List<DichVu> ambiguousCandidates = null;
            if (matchedServices.Count == 1)
            {
                draft.MaDichVu = matchedServices[0].MaDichVu;
                state.LastDiscussedServiceIds = new List<int> { matchedServices[0].MaDichVu };
            }
            else if (matchedServices.Count > 1)
            {
                string normMsg = ChatNlpParsers.NormalizeWithAbbreviations(userMessage);
                var exactMatch = matchedServices.FirstOrDefault(s => normMsg.Contains(ChatNlpParsers.NormalizeText(s.TenDichVu)));
                if (exactMatch != null)
                {
                    draft.MaDichVu = exactMatch.MaDichVu;
                    state.LastDiscussedServiceIds = new List<int> { exactMatch.MaDichVu };
                }
                else
                {
                    ambiguousCandidates = matchedServices.Take(3).ToList();
                }
            }

            // 2. Ngày chụp
            if (extractedDate.HasValue)
            {
                if (extractedDate.Value.Date < now.Date)
                {
                    state.Draft = draft;
                    state.Status = "collecting";
                    res.UpdatedDraft = draft;
                    res.Reply = $"Dạ ngày **{extractedDate.Value:dd/MM/yyyy}** đã qua rồi ạ. Anh/chị chọn giúp em ngày chụp từ hôm nay (**{now:dd/MM/yyyy}**) trở đi nhé!";
                    return res;
                }
                draft.NgayChup = extractedDate.Value.ToString("yyyy-MM-dd");
                state.LastDiscussedDate = draft.NgayChup;
            }

            // 3. Khung giờ + kiểm tra giờ đã qua trong ngày hôm nay (theo GoDine validators.py)
            if (!string.IsNullOrEmpty(extractedSlot))
            {
                DateTime? targetDay = null;
                if (!string.IsNullOrEmpty(draft.NgayChup) &&
                    DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDt))
                {
                    targetDay = parsedDt;
                }

                if (targetDay.HasValue && ChatNlpParsers.IsSlotInPast(targetDay.Value, extractedSlot, now))
                {
                    string remainingToday = string.Join(", ", OfficialSlots.Where(s => !ChatNlpParsers.IsSlotInPast(targetDay.Value, s, now)));
                    state.Draft = draft;
                    state.Status = "collecting";
                    res.UpdatedDraft = draft;
                    res.Reply = !string.IsNullOrEmpty(remainingToday)
                        ? $"Dạ khung giờ **{extractedSlot}** hôm nay đã qua rồi ạ. Hôm nay còn các khung giờ: **{remainingToday}** hoặc anh/chị đổi sang ngày mai nhé!"
                        : $"Dạ các khung giờ chụp hôm nay ({now:dd/MM}) đều đã qua rồi ạ. Anh/chị chọn ngày mai hoặc ngày khác giúp em nhé!";
                    foreach (var s in OfficialSlots.Where(s => !ChatNlpParsers.IsSlotInPast(targetDay.Value, s, now)))
                        res.FollowUpSuggestions.Add($"Chọn khung giờ {s}");
                    res.FollowUpSuggestions.Add("Đổi sang ngày mai");
                    return res;
                }
                draft.KhungGio = extractedSlot;
            }

            // 4. Địa chỉ
            if (!string.IsNullOrEmpty(extractedAddress))
            {
                draft.DiaDiem = extractedAddress;
            }

            // 5. Họ tên người đặt
            if (nameErr == "name_invalid")
            {
                state.Draft = draft;
                state.Status = "collecting";
                res.UpdatedDraft = draft;
                res.Reply = "Dạ họ tên người đặt chưa hợp lệ ạ. Anh/chị vui lòng cho em xin lại họ tên đầy đủ nhé!";
                return res;
            }
            if (!string.IsNullOrEmpty(extractedName))
            {
                draft.TenKhach = extractedName;
            }

            // 6. Số điện thoại liên hệ
            if (phoneErr == "phone_invalid")
            {
                state.Draft = draft;
                state.Status = "collecting";
                res.UpdatedDraft = draft;
                res.Reply = $"Dạ số điện thoại **{phoneBad}** chưa đúng định dạng di động Việt Nam (10 số, vd 0901234567) ạ. Anh/chị kiểm tra lại giúp em nhé!";
                return res;
            }
            if (phoneErr == "phone_matches_studio")
            {
                state.Draft = draft;
                state.Status = "collecting";
                res.UpdatedDraft = draft;
                res.Reply = "Dạ số này là hotline của Hama Studio ạ. Anh/chị cho em xin số điện thoại cá nhân của mình để nhân viên liên hệ xác nhận nhé!";
                return res;
            }
            if (!string.IsNullOrEmpty(extractedPhone))
            {
                draft.SoDienThoai = extractedPhone;
            }

            state.Draft = draft;
            res.UpdatedDraft = draft;

            // Nếu gói đang mơ hồ -> cho khách chọn nhanh
            if (ambiguousCandidates != null && !draft.MaDichVu.HasValue)
            {
                state.Status = "collecting";
                var sb = new StringBuilder();
                sb.AppendLine("Dạ em tìm thấy các gói chụp phù hợp với yêu cầu của anh/chị:");
                foreach (var c in ambiguousCandidates)
                {
                    sb.AppendLine($"• **{c.TenDichVu}** — **{c.GiaTien.ToString("N0", ViCulture)} đ**");
                    res.FollowUpSuggestions.Add("Chọn " + c.TenDichVu);
                }
                sb.AppendLine("\nAnh/chị chọn gói nào để em lên lịch giúp mình ạ?");
                res.Reply = sb.ToString().Trim();
                return res;
            }

            // Thiếu trường bắt buộc -> hỏi ngắn gọn 1 lần (lưu trạng thái collecting)
            var missing = GetMissingFields(draft);
            if (missing.Any())
            {
                state.Status = "collecting";
                var sb = new StringBuilder();
                bool hasAnyField = draft.MaDichVu.HasValue || !string.IsNullOrEmpty(draft.NgayChup) ||
                                   !string.IsNullOrEmpty(draft.KhungGio) || !string.IsNullOrEmpty(draft.DiaDiem) ||
                                   !string.IsNullOrEmpty(draft.TenKhach) || !string.IsNullOrEmpty(draft.SoDienThoai);

                if (hasAnyField)
                {
                    sb.AppendLine("Dạ em đã ghi nhận thông tin đặt lịch của anh/chị:");
                    if (draft.MaDichVu.HasValue)
                    {
                        var s = snap.Services.FirstOrDefault(x => x.MaDichVu == draft.MaDichVu.Value);
                        if (s != null) sb.AppendLine($"• Gói chụp: **{s.TenDichVu}** ({s.GiaTien.ToString("N0", ViCulture)} đ)");
                    }
                    if (!string.IsNullOrEmpty(draft.NgayChup) && DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedD))
                        sb.AppendLine($"• Ngày chụp: **{parsedD:dd/MM/yyyy}** ({ChatNlpParsers.FoldDayLabel(parsedD)})");
                    if (!string.IsNullOrEmpty(draft.KhungGio))
                        sb.AppendLine($"• Khung giờ: **{draft.KhungGio}**");
                    if (!string.IsNullOrEmpty(draft.DiaDiem))
                        sb.AppendLine($"• Địa điểm: **{draft.DiaDiem}**");
                    if (!string.IsNullOrEmpty(draft.TenKhach))
                        sb.AppendLine($"• Họ tên người đặt: **{draft.TenKhach}**");
                    if (!string.IsNullOrEmpty(draft.SoDienThoai))
                        sb.AppendLine($"• Số điện thoại: **{draft.SoDienThoai}**");

                    if (!string.IsNullOrEmpty(timeRoundedNote))
                        sb.AppendLine(timeRoundedNote);

                    sb.AppendLine("\nAnh/chị vui lòng bổ sung thêm " + string.Join(", ", missing) + " để em kiểm tra lịch trống và tạo lịch dự kiến nhé!");
                }
                else
                {
                    sb.AppendLine("Dạ em sẵn sàng hỗ trợ lên lịch chụp giúp anh/chị ạ!");
                    sb.AppendLine("Anh/chị vui lòng cho em biết " + string.Join(", ", missing) + " để em kiểm tra lịch trống ngay nhé!");
                }

                if (!draft.MaDichVu.HasValue)
                {
                    foreach (var topSvc in snap.Services.OrderByDescending(x => x.GiaTien).Take(3))
                        res.FollowUpSuggestions.Add("Chọn " + topSvc.TenDichVu);
                }
                else if (string.IsNullOrEmpty(draft.NgayChup))
                {
                    res.FollowUpSuggestions.Add("Ngày mai");
                    res.FollowUpSuggestions.Add("Cuối tuần này");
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

            // Đủ cả 6 thông tin -> kiểm tra MongoDB và tạo Proposal
            var selectedSvc = snap.Services.FirstOrDefault(s => s.MaDichVu == draft.MaDichVu.Value);
            if (selectedSvc == null)
            {
                draft.MaDichVu = null;
                state.Status = "collecting";
                res.Reply = "Dạ em chưa tìm thấy gói chụp này trong hệ thống. Anh/chị chọn lại gói chụp giúp em nhé!";
                return res;
            }

            DateTime shootDate = DateTime.ParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var proposal = BuildBookingProposal(db, selectedSvc, shootDate, draft.KhungGio, draft.DiaDiem, isLoggedIn, draft.TenKhach, draft.SoDienThoai);
            res.BookingProposal = proposal;

            if (proposal.IsSlotAvailable)
            {
                state.Status = "awaiting_confirmation";
                if (channel == "facebook")
                {
                    res.Reply = BuildMessengerProposalSummary(proposal, timeRoundedNote);
                }
                else
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"Tin vui! Khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của **{proposal.TenDichVu}** hiện **còn lịch trống** (còn {proposal.MaxSlots - proposal.BookedCount}/{proposal.MaxSlots} ekip).");
                    if (!string.IsNullOrEmpty(timeRoundedNote)) sb.AppendLine(timeRoundedNote);
                    sb.AppendLine("Anh/chị kiểm tra lại phiếu lịch dự kiến bên dưới, sau đó bấm **Xác nhận lịch** hoặc **Chỉnh sửa lịch** nhé!");
                    res.Reply = sb.ToString().Trim();
                }
            }
            else
            {
                state.Status = "collecting";
                var sb = new StringBuilder();
                sb.AppendLine($"Rất tiếc! Khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của **{proposal.TenDichVu}** hiện **không còn chỗ** ({proposal.BookedCount}/{proposal.MaxSlots} ekip).");
                if (proposal.AlternativeSlots.Any())
                {
                    sb.AppendLine($"Các khung giờ khác trong ngày **{proposal.NgayChupDisplay}** vẫn còn trống: **{string.Join(", ", proposal.AlternativeSlots)}**.");
                    sb.AppendLine("Anh/chị chọn khung giờ còn trống bên dưới hoặc nhắn ngày khác để em kiểm tra nhé!");
                    foreach (var alt in proposal.AlternativeSlots)
                        res.FollowUpSuggestions.Add($"Đổi sang khung giờ {alt}");
                }
                else
                {
                    sb.AppendLine($"Tất cả khung giờ còn lại ngày **{proposal.NgayChupDisplay}** đều không khả dụng. Anh/chị nhắn ngày chụp khác giúp em nhé!");
                }
                res.Reply = sb.ToString().Trim();
            }

            return res;
        }

        private static ChatReplyResult HandleExplicitConfirmation(
            MongoDBContext db,
            StudioSnapshot snap,
            ChatAiState state,
            string channel,
            bool isLoggedIn,
            string poweredBy)
        {
            var draft = state.Draft;
            var svc = snap.Services.FirstOrDefault(s => s.MaDichVu == draft.MaDichVu.Value);
            if (svc == null || !DateTime.TryParseExact(draft.NgayChup, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                state.Status = "collecting";
                return new ChatReplyResult
                {
                    PoweredBy = poweredBy,
                    UpdatedState = state,
                    UpdatedDraft = draft,
                    Reply = "Dạ thông tin lịch đang thiếu dữ liệu, anh/chị nhắn lại giúp em gói chụp và ngày muốn đặt ạ!"
                };
            }

            var proposal = BuildBookingProposal(db, svc, dt, draft.KhungGio, draft.DiaDiem, isLoggedIn, draft.TenKhach, draft.SoDienThoai);
            if (!proposal.IsSlotAvailable)
            {
                state.Status = "collecting";
                return new ChatReplyResult
                {
                    PoweredBy = poweredBy,
                    UpdatedState = state,
                    UpdatedDraft = draft,
                    BookingProposal = proposal,
                    Reply = $"Rất tiếc khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** vừa hết chỗ. Anh/chị chọn khung giờ khác hoặc đổi ngày giúp em nhé!"
                };
            }

            if (channel == "facebook")
            {
                // Theo GoDine I4: trên Messenger chuyển nhân viên xác nhận & gửi VietQR với đủ thông tin khách
                state.Status = "submitted";
                state.Draft = new ChatBookingDraft { IsActive = false };
                return new ChatReplyResult
                {
                    PoweredBy = poweredBy,
                    NeedsAdminContact = true,
                    ContactInfo = GetPublicContactInfo(),
                    UpdatedState = state,
                    UpdatedDraft = state.Draft,
                    Reply = $"Dạ em đã ghi nhận yêu cầu giữ lịch dự kiến cho anh/chị:\n"
                        + $"• Gói: **{proposal.TenDichVu}** ({proposal.GiaTienText})\n"
                        + $"• Thời gian: **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}**\n"
                        + $"• Địa điểm: **{proposal.DiaDiem}**\n"
                        + $"• Người đặt: **{proposal.TenKhach}** — SĐT: **{proposal.SoDienThoai}**\n\n"
                        + "Nhân viên Hama Studio đã nhận thông báo và sẽ liên hệ lại qua Messenger/SĐT để xác nhận lịch & hướng dẫn đặt cọc 30% sớm nhất ạ!"
                };
            }

            return new ChatReplyResult
            {
                PoweredBy = poweredBy,
                UpdatedState = state,
                UpdatedDraft = draft,
                BookingProposal = proposal,
                Reply = "Dạ lịch dự kiến của anh/chị vẫn còn trống! Anh/chị vui lòng bấm nút **Xác nhận lịch** ngay trên phiếu bên dưới để hệ thống tạo đơn chính thức (mã đơn `#HM...`) ạ."
            };
        }

        private static string BuildMessengerProposalSummary(ChatBookingProposal proposal, string timeRoundedNote)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Dạ khung giờ **{proposal.KhungGio}** ngày **{proposal.NgayChupDisplay}** của gói **{proposal.TenDichVu}** ({proposal.GiaTienText}) hiện **còn lịch trống** (còn {proposal.MaxSlots - proposal.BookedCount}/{proposal.MaxSlots} ekip)!");
            if (!string.IsNullOrEmpty(timeRoundedNote)) sb.AppendLine(timeRoundedNote);
            sb.AppendLine($"• Địa điểm: **{proposal.DiaDiem}**");
            if (!string.IsNullOrEmpty(proposal.TenKhach) || !string.IsNullOrEmpty(proposal.SoDienThoai))
                sb.AppendLine($"• Người đặt: **{proposal.TenKhach}** — SĐT: **{proposal.SoDienThoai}**");
            sb.AppendLine("Anh/chị nhắn **Đúng rồi / Chốt** để nhân viên xác nhận lịch & gửi thông tin đặt cọc 30%, hoặc nhắn nếu muốn sửa thông tin ạ!");
            return sb.ToString().Trim();
        }

        private static List<string> GetMissingFields(ChatBookingDraft draft)
        {
            var missing = new List<string>();
            if (!draft.MaDichVu.HasValue) missing.Add("**tên gói chụp** (vd: kỷ yếu, cưới studio, chân dung, gia đình...)");
            if (string.IsNullOrEmpty(draft.NgayChup)) missing.Add("**ngày chụp** (vd: ngày mai, cuối tuần, 25/12/2026)");
            if (string.IsNullOrEmpty(draft.KhungGio)) missing.Add("**khung giờ** (`08:00`, `10:00`, `14:00`, `16:00`, `19:00`)");
            if (string.IsNullOrEmpty(draft.DiaDiem)) missing.Add("**địa chỉ chụp** (hoặc *chụp tại studio*)");
            if (string.IsNullOrEmpty(draft.TenKhach)) missing.Add("**họ tên người đặt**");
            if (string.IsNullOrEmpty(draft.SoDienThoai)) missing.Add("**số điện thoại liên hệ**");
            return missing;
        }

        private static List<string> GetMissingFieldLabelsPlain(ChatBookingDraft draft)
        {
            var missing = new List<string>();
            if (draft == null || !draft.MaDichVu.HasValue) missing.Add("gói chụp (service_id)");
            if (draft == null || string.IsNullOrEmpty(draft.NgayChup)) missing.Add("ngày chụp (date)");
            if (draft == null || string.IsNullOrEmpty(draft.KhungGio)) missing.Add("khung giờ (slot)");
            if (draft == null || string.IsNullOrEmpty(draft.DiaDiem)) missing.Add("địa chỉ chụp (address)");
            if (draft == null || string.IsNullOrEmpty(draft.TenKhach)) missing.Add("họ tên người đặt (customer_name)");
            if (draft == null || string.IsNullOrEmpty(draft.SoDienThoai)) missing.Add("số điện thoại (customer_phone)");
            return missing;
        }

        private static string BuildMissingReminderShort(StudioSnapshot snap, ChatBookingDraft draft)
        {
            var missing = GetMissingFields(draft);
            if (!missing.Any())
                return "Hiện phiếu lịch dự kiến của anh/chị đã đủ thông tin — anh/chị nhắn **Ok** (hoặc bấm Xác nhận lịch) để hoàn tất nhé!";

            var parts = new List<string>();
            if (draft.MaDichVu.HasValue)
            {
                var s = snap.Services.FirstOrDefault(x => x.MaDichVu == draft.MaDichVu.Value);
                if (s != null) parts.Add(s.TenDichVu);
            }
            if (!string.IsNullOrEmpty(draft.NgayChup)) parts.Add(draft.NgayChup);
            if (!string.IsNullOrEmpty(draft.KhungGio)) parts.Add(draft.KhungGio);
            if (!string.IsNullOrEmpty(draft.DiaDiem)) parts.Add(draft.DiaDiem);
            if (!string.IsNullOrEmpty(draft.TenKhach)) parts.Add(draft.TenKhach);
            if (!string.IsNullOrEmpty(draft.SoDienThoai)) parts.Add(draft.SoDienThoai);

            string have = parts.Any() ? $" (đã ghi nhận: {string.Join(" • ", parts)})" : "";
            return $"Để tiếp tục lên lịch chụp{have}, anh/chị bổ sung giúp em {string.Join(", ", missing)} nhé!";
        }

        private static bool IsComplaintOrHandoffRequest(string norm)
        {
            return ChatNlpParsers.ContainsAny(norm,
                "admin", "nhan vien", "tiep quan", "nguoi that", "tu van vien", "tu van truc tiep",
                "khieu nai", "hoan tien", "chup xau", "thai do", "lua dao", "buc minh", "qua te",
                "giam gia rieng", "voucher", "khuyen mai rieng", "hop tac", "tuyen dung", "concept rieng",
                "doi lich gap", "gap chu", "contact admin", "human");
        }

        private static bool IsGreetingOrSmalltalk(string norm, out string customReply)
        {
            customReply = null;
            if (norm.Length > 45) return false;

            if (ChatNlpParsers.HasToken(norm, "cam on", "thanks", "thank you", "tks"))
            {
                customReply = "Dạ không có chi ạ! Anh/chị cần tư vấn thêm gói chụp hoặc kiểm tra lịch trống cứ nhắn em nhé.";
                return true;
            }
            if (ChatNlpParsers.HasToken(norm, "tam biet", "bye", "hen gap lai"))
            {
                customReply = "Dạ chào anh/chị, chúc anh/chị một ngày thật nhiều niềm vui! Hama Studio luôn sẵn sàng hỗ trợ khi anh/chị cần ạ.";
                return true;
            }
            if (ChatNlpParsers.HasToken(norm, "xin chao", "chao ban", "chao shop", "chao studio", "chao ad", "chao em", "hello", "hi", "hey", "alo", "ok", "oke"))
            {
                return true;
            }
            return false;
        }

        private static List<DichVuBoSung> FindMatchingAddons(string norm, DichVu targetSvc, List<DichVuBoSung> allAddons)
        {
            var candidates = (targetSvc.DichVuBoSungs != null && targetSvc.DichVuBoSungs.Any())
                ? targetSvc.DichVuBoSungs.ToList()
                : allAddons;

            var matched = new List<DichVuBoSung>();
            var queryTokens = new HashSet<string>(ChatNlpParsers.TokenizeWords(norm).Where(t => t.Length >= 2));

            foreach (var a in candidates)
            {
                string addonNorm = ChatNlpParsers.NormalizeText(a.TenDVBS);
                var addonTokens = ChatNlpParsers.TokenizeWords(addonNorm).Where(t => t.Length >= 2).ToList();
                bool hit = (!string.IsNullOrEmpty(addonNorm) && norm.Contains(addonNorm))
                    || addonTokens.Any(tok => queryTokens.Contains(tok))
                    || (norm.Contains("makeup") && addonNorm.Contains("trang diem"))
                    || (norm.Contains("trang diem") && addonNorm.Contains("makeup"));
                if (hit) matched.Add(a);
            }
            return matched;
        }

        private static string BuildDateAvailabilityText(
            MongoDBContext db,
            StudioSnapshot snap,
            DateTime targetDate,
            List<DichVu> filterServices,
            DateTime now)
        {
            var rangeStart = targetDate.Date.AddDays(-1);
            var rangeEnd = targetDate.Date.AddDays(2);
            var bookings = db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy")
                .ToList()
                .Where(b => b.NgayChup.ToLocalTime().Date == targetDate.Date || b.NgayChup.Date == targetDate.Date)
                .ToList();

            var servicesToCheck = (filterServices != null && filterServices.Any()) ? filterServices : snap.Services;
            var validSlotsForDay = OfficialSlots.Where(s => !ChatNlpParsers.IsSlotInPast(targetDate, s, now)).ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"Tình trạng lịch trống ngày **{targetDate:dd/MM/yyyy}** ({ChatNlpParsers.FoldDayLabel(targetDate)}):");

            if (!validSlotsForDay.Any())
            {
                sb.AppendLine("• Tất cả các khung giờ chụp trong ngày hôm nay đều đã qua ạ.");
                return sb.ToString().Trim();
            }

            var fullyOpen = new List<DichVu>();
            var partiallyBooked = new List<string>();
            var fullyBooked = new List<string>();

            foreach (var svc in servicesToCheck)
            {
                int maxSlots = Math.Max(1, svc.GioiHanTho);
                var svcBookings = bookings.Where(b => b.MaDichVu == svc.MaDichVu).ToList();

                var openSlots = new List<string>();
                var closedSlots = new List<string>();
                foreach (var s in validSlotsForDay)
                {
                    int cnt = svcBookings.Count(b => string.Equals((b.KhungGio ?? "").Trim(), s, StringComparison.OrdinalIgnoreCase));
                    if (cnt < maxSlots) openSlots.Add($"{s} (còn {maxSlots - cnt}/{maxSlots})");
                    else closedSlots.Add(s);
                }

                if (openSlots.Count == validSlotsForDay.Count && validSlotsForDay.Count == OfficialSlots.Length)
                {
                    fullyOpen.Add(svc);
                }
                else if (!openSlots.Any())
                {
                    fullyBooked.Add($"• **{svc.TenDichVu}**: Đã kín các khung giờ khả dụng.");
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
                    sb.AppendLine($"  • **{svc.TenDichVu}** — {svc.GiaTien.ToString("N0", ViCulture)} đ (tối đa {Math.Max(1, svc.GioiHanTho)} ekip/ca)");
            }

            if (partiallyBooked.Any())
            {
                sb.AppendLine("- **Các gói còn chỗ:**");
                foreach (var line in partiallyBooked) sb.AppendLine("  " + line);
            }

            if (fullyBooked.Any())
            {
                sb.AppendLine("- **Gói đã kín lịch:**");
                foreach (var line in fullyBooked) sb.AppendLine("  " + line);
            }

            return sb.ToString().Trim();
        }

        private static string TryExtractAddress(string message, bool waitingOnlyForAddress, List<DichVu> matchedServices)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            string trimmed = message.Trim();
            string normFull = ChatNlpParsers.NormalizeWithAbbreviations(trimmed);

            if (Regex.IsMatch(normFull, @"(?:chup\s+tai|tai|o)\s+(?:hama\s+)?studio\b") ||
                normFull.Contains("chup tai studio") ||
                normFull.Contains("hama studio"))
            {
                return StudioAddressFull;
            }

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
                        string segNorm = ChatNlpParsers.NormalizeWithAbbreviations(seg);
                        if (string.IsNullOrWhiteSpace(segNorm)) continue;

                        if (segNorm == "studio" || segNorm == "tai studio" || segNorm == "o studio" || segNorm == "chup tai studio")
                            return StudioAddressFull;

                        if (IsPureDateSegment(seg) || IsPureTimeSegment(seg)) continue;
                        if (ChatNlpParsers.NormalizeVnMobile(seg) != null) continue;
                        if (Regex.IsMatch(segNorm, @"^(?:ho\s*(?:va\s*)?ten|ten|sdt|so\s*dien\s*thoai|dien\s*thoai|nguoi\s*dat)\b")) continue;
                        if (IsPureServiceOrCommandSegment(seg, matchedServices)) continue;

                        string cleanedSeg = Regex.Replace(seg, @"^(?:địa\s*chỉ(?:\s*chụp)?|địa\s*điểm(?:\s*chụp)?|chụp\s*tại|chụp\s*ở|tại|ở|address)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
                        cleanedSeg = StripInlineDateTimeFromSegment(cleanedSeg);
                        if (string.IsNullOrWhiteSpace(cleanedSeg) || IsPureServiceOrCommandSegment(cleanedSeg, matchedServices)) continue;
                        if (cleanedSeg.Length >= 2) locationParts.Add(cleanedSeg);
                    }

                    if (locationParts.Any())
                    {
                        string joined = string.Join(", ", locationParts).Trim(' ', ',', '.', '-', ':');
                        if (joined.Length >= 3) return joined;
                    }
                }
            }

            var match = Regex.Match(
                trimmed,
                @"(?:địa\s*chỉ(?:\s*chụp)?|địa\s*điểm(?:\s*chụp)?|chụp\s*tại|chụp\s*ở|tại|ở|address)\s*:?\s*([^;\n]+)",
                RegexOptions.IgnoreCase);

            if (match.Success)
            {
                string addr = match.Groups[1].Value.Trim();
                addr = Regex.Split(addr, @"\s*(?:,?\s*(?:họ\s*(?:và\s*)?tên|tên(?:\s+người\s+đặt)?|sđt|sdt|số\s*điện\s*thoại)\b|\s+(?:vào\s+ngày|ngày\s+\d|lúc\s+\d|\d{1,2}h\b|\d{1,2}:\d{2}|khung\s+giờ|gói\s+)|0\d{9}\b|\+84\d{9}\b)", RegexOptions.IgnoreCase)[0];
                addr = addr.Trim(' ', ',', '.', '-', ':', '+');
                string addrNorm = ChatNlpParsers.NormalizeText(addr);
                if (addrNorm == "studio" || addrNorm == "hama studio") return StudioAddressFull;
                if (addr.Length >= 3 && !ChatNlpParsers.ContainsAny(addrNorm, "con trong", "bao nhieu", "goi nao"))
                    return addr;
            }

            string residual = ExtractResidualAddress(trimmed, matchedServices);
            if (!string.IsNullOrWhiteSpace(residual))
            {
                string resNorm = ChatNlpParsers.NormalizeText(residual);
                if (resNorm == "studio" || resNorm == "hama studio") return StudioAddressFull;
                return residual;
            }

            if (waitingOnlyForAddress)
            {
                if (normFull == "studio" || normFull.Contains("tai studio") || normFull.Contains("chup tai studio"))
                    return StudioAddressFull;

                string cleaned = Regex.Replace(trimmed, @"^(?:địa\s*chỉ|tại|ở)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
                if (cleaned.Length >= 3 && !ChatNlpParsers.ContainsAny(ChatNlpParsers.NormalizeText(cleaned), "huy", "thoi", "bang gia", "bao nhieu", "con trong"))
                    return cleaned;
            }

            return null;
        }

        private static bool IsPureDateSegment(string seg)
        {
            var pd = ChatNlpParsers.TryExtractDateDetailed(seg, DateTime.Today);
            if (!pd.Date.HasValue) return false;
            string s = ChatNlpParsers.NormalizeWithAbbreviations(seg);
            s = Regex.Replace(s, @"\b(hom nay|ngay mai|ngay kia|ngay mot|cuoi tuan|tuan sau|tuan toi|thu\s*[2-7]|thu\s*(hai|ba|tu|nam|sau|bay)|chu\s*nhat|t[2-7]|cn|today|tomorrow|vao|ngay|thang|nam|luc)\b", " ");
            s = Regex.Replace(s, @"\b\d{1,4}([\/\-]\d{1,2}){1,2}\b", " ");
            s = Regex.Replace(s, @"\b\d{1,4}\b", " ");
            return Regex.Replace(s, @"[^a-z0-9]", "").Trim().Length == 0;
        }

        private static bool IsPureTimeSegment(string seg)
        {
            if (ChatNlpParsers.TryExtractTimeSlot(seg, out _) == null) return false;
            string s = ChatNlpParsers.NormalizeWithAbbreviations(seg);
            s = Regex.Replace(s, @"\b\d{1,2}\s*(?::\d{2}|(?:h|g|gio)(?:\s*\d{0,2}|ruoi)?|ruoi)?\s*(?:sang|trua|chieu|toi|am|pm)?\b", " ");
            s = Regex.Replace(s, @"\b(khung|gio|luc|vao|buoi|sang|trua|chieu|muon|toi|ca)\b", " ");
            return Regex.Replace(s, @"[^a-z0-9]", "").Trim().Length == 0;
        }

        private static bool IsPureServiceOrCommandSegment(string seg, List<DichVu> matchedServices)
        {
            string norm = ChatNlpParsers.NormalizeWithAbbreviations(seg);
            if (Regex.IsMatch(norm, @"\b\d+[a-z]?\s+[a-z]{2,}")) return false;
            if (ChatNlpParsers.ContainsAny(norm, "da nang", "ha noi", "ho chi minh", "sai gon", "hue", "hoi an", "quang nam", "quang ngai", "nha trang", "da lat", "duong", "phuong", "quan", "thanh pho", "bien"))
                return false;

            var words = ChatNlpParsers.TokenizeWords(norm);
            if (!words.Any()) return true;

            var nonAddrWords = new HashSet<string>
            {
                "toi", "minh", "em", "anh", "chi", "muon", "can", "dat", "lich", "book", "booking", "chup",
                "goi", "dich", "vu", "chon", "cho", "giup", "len", "dang", "ky", "la", "va", "voi",
                "cuoi", "prewedding", "wedding", "studio", "ngoai", "canh", "cao", "cap", "co", "ban",
                "ky", "yeu", "lop", "premium", "gia", "dinh", "chan", "dung", "nghe", "thuat",
                "portrait", "profile", "doanh", "nhan", "san", "pham", "my", "nang", "tho", "vuon", "hoa",
                "su", "kien", "event", "em", "be", "newborn", "baby", "tot", "nghiep"
            };

            if (matchedServices != null)
            {
                foreach (var svc in matchedServices)
                {
                    foreach (var w in ChatNlpParsers.TokenizeWords(ChatNlpParsers.NormalizeText(svc.TenDichVu)))
                        nonAddrWords.Add(w);
                    if (svc.DanhMucDichVu != null)
                    {
                        foreach (var w in ChatNlpParsers.TokenizeWords(ChatNlpParsers.NormalizeText(svc.DanhMucDichVu.TenDanhMuc)))
                            nonAddrWords.Add(w);
                    }
                }
            }

            return words.All(w => nonAddrWords.Contains(w));
        }

        private static string StripInlineDateTimeFromSegment(string seg)
        {
            string s = seg;
            s = Regex.Replace(s, @"\b(?:vào\s+)?(?:ngày\s+)?\d{1,2}[\/\-]\d{1,2}(?:[\/\-]\d{4})?\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:lúc\s+)?\d{1,2}\s*(?::\d{2}|h\d{0,2}|giờ(?:\s*\d{2})?)\s*(?:sáng|trưa|chiều|tối|am|pm)?\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:hôm\s+nay|ngày\s+mai|ngày\s+kia|cuối\s+tuần)\b", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"^(?:tại|ở|địa\s*chỉ|địa\s*điểm)\s*:?\s*", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s{2,}", " ").Trim(' ', ',', '.', '-', ':');
        }

        private static string ExtractResidualAddress(string rawMessage, List<DichVu> matchedServices)
        {
            string s = rawMessage;
            s = Regex.Replace(s, @"\b\d{4}[\/\-]\d{1,2}[\/\-]\d{1,2}\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:vào\s+)?(?:ngày\s+)?\d{1,2}[\/\-]\d{1,2}(?:[\/\-]\d{4})?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?:ngày\s*)?\b\d{1,2}\s+tháng\s+\d{1,2}(?:\s*(?:năm\s*)?\d{4})?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:hôm\s+nay|ngày\s+mai|ngày\s+kia|ngày\s+mốt|cuối\s+tuần|tuần\s+sau|tuần\s+tới|thứ\s*[2-7]|chủ\s+nhật)\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:lúc\s+|khung\s+giờ\s+)?\d{1,2}\s*(?::\d{2}|h\d{0,2}|giờ(?:\s*\d{2})?)\s*(?:sáng|trưa|chiều|tối|am|pm)?\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(?:buổi\s+)?(?:sáng|trưa|chiều\s+muộn|chiều|tối)\b", " ", RegexOptions.IgnoreCase);

            if (matchedServices != null)
            {
                foreach (var svc in matchedServices)
                {
                    if (!string.IsNullOrWhiteSpace(svc.TenDichVu))
                        s = Regex.Replace(s, Regex.Escape(svc.TenDichVu), " ", RegexOptions.IgnoreCase);
                }
            }

            var strippedTokens = new List<string>();
            var leadNoise = new HashSet<string>
            {
                "toi", "minh", "em", "anh", "chi", "muon", "can", "dat", "lich", "book", "chup",
                "goi", "dich", "vu", "chon", "cho", "giup", "len", "dang", "ky", "vao", "luc",
                "ngay", "gio", "khung", "nhanh", "nhe", "nha", "a", "voi", "tai", "o", "dia", "chi", "diem",
                "doi", "sang", "sua", "chuyen", "cuoi", "prewedding", "wedding", "ky", "yeu", "gia", "dinh",
                "chan", "dung", "profile", "doanh", "nhan", "san", "pham", "my", "pham", "nang", "tho",
                "su", "kien", "em", "be", "newborn", "cao", "cap", "co", "ban", "ngoai", "canh", "premium", "lop"
            };

            var rawParts = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool startedAddress = false;
            foreach (var tok in rawParts)
            {
                string cleanTok = tok.Trim(',', '.', ';', '-', ':', '+');
                string normTok = ChatNlpParsers.NormalizeText(cleanTok);
                if (string.IsNullOrEmpty(normTok)) continue;

                if (!startedAddress && leadNoise.Contains(normTok)) continue;

                startedAddress = true;
                strippedTokens.Add(tok);
            }

            while (strippedTokens.Count > 0)
            {
                string lastNorm = ChatNlpParsers.NormalizeText(strippedTokens[strippedTokens.Count - 1].Trim(',', '.', '!', '?', ' '));
                if (lastNorm == "nhe" || lastNorm == "a" || lastNorm == "nha" || lastNorm == "giup" || lastNorm == "toi" || lastNorm == "voi")
                    strippedTokens.RemoveAt(strippedTokens.Count - 1);
                else
                    break;
            }

            string candidate = string.Join(" ", strippedTokens).Trim(' ', ',', '.', '-', ':', ';', '+');
            if (candidate.Length < 4) return null;

            string candNorm = ChatNlpParsers.NormalizeText(candidate);
            if (candidate.Contains("?") || ChatNlpParsers.ContainsAny(candNorm,
                "con trong", "trong khong", "lich trong", "con cho", "con lich", "nhung goi nao",
                "goi nao", "gio nao", "khung gio nao", "bao nhieu", "nhu the nao", "co khong",
                "tu van", "so sanh", "re nhat", "dat nhat", "cao nhat", "thap nhat", "duoi ",
                "bang gia", "dac quyen", "bo sung", "available", "what", "which", "how much"))
            {
                return null;
            }

            var candWords = ChatNlpParsers.TokenizeWords(candNorm);
            if (candWords.Count < 2 && !Regex.IsMatch(candidate, @"\d")) return null;

            return candidate;
        }

        private static List<DichVu> FindMatchingServices(string normalizedQuery, StudioSnapshot snap)
        {
            var scored = new List<Tuple<DichVu, int>>();
            var queryTokens = ChatNlpParsers.TokenizeWords(normalizedQuery);

            var stopWords = new HashSet<string>
            {
                "goi", "chup", "anh", "dich", "vu", "cua", "cho", "hoi", "ve", "la", "bao", "nhieu",
                "tien", "gia", "co", "khong", "nao", "gi", "gom", "nhung", "dac", "quyen", "toi",
                "muon", "xem", "chi", "tiet", "studio", "hama", "tai", "duoc", "the", "voi", "ngay",
                "mai", "hom", "nay", "sao", "nhu", "khi", "thi", "trong", "nha", "ngoai", "dat",
                "lich", "luc", "gio", "dia", "chi", "chon", "book", "va", "da", "nang", "tran", "phu"
            };

            var meaningfulTokens = queryTokens.Where(t => t.Length >= 2 && !stopWords.Contains(t)).Distinct().ToList();

            foreach (var svc in snap.Services)
            {
                int score = 0;
                string svcName = ChatNlpParsers.NormalizeText(svc.TenDichVu);
                string catName = ChatNlpParsers.NormalizeText(svc.DanhMucDichVu?.TenDanhMuc ?? "");
                string desc = ChatNlpParsers.NormalizeText(svc.MoTa ?? "");

                var svcWords = new HashSet<string>(ChatNlpParsers.TokenizeWords(svcName));
                var catWords = new HashSet<string>(ChatNlpParsers.TokenizeWords(catName));
                var descWords = new HashSet<string>(ChatNlpParsers.TokenizeWords(desc));

                if (!string.IsNullOrEmpty(svcName) && normalizedQuery.Contains(svcName)) score += 25;
                if (!string.IsNullOrEmpty(catName) && catName.Length >= 4 && normalizedQuery.Contains(catName)) score += 12;

                foreach (var tok in meaningfulTokens)
                {
                    if (svcWords.Contains(tok)) score += 6;
                    if (catWords.Contains(tok)) score += 5;
                    if (descWords.Contains(tok)) score += 2;
                }

                if (normalizedQuery.Contains("ngoai canh") && svcName.Contains("ngoai canh")) score += 8;
                if (normalizedQuery.Contains("cao cap") && svcName.Contains("cao cap")) score += 8;
                if (normalizedQuery.Contains("co ban") && svcName.Contains("co ban")) score += 8;
                if (normalizedQuery.Contains("cuoi studio") && svcName.Contains("cuoi studio")) score += 12;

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

                if (score >= 6) scored.Add(Tuple.Create(svc, score));
            }

            if (!scored.Any()) return new List<DichVu>();
            int topScore = scored.Max(x => x.Item2);
            return scored
                .Where(x => x.Item2 >= Math.Max(6, (int)(topScore * 0.72)))
                .OrderByDescending(x => x.Item2)
                .Select(x => x.Item1)
                .ToList();
        }

        private static bool IsDraftComplete(ChatBookingDraft d)
        {
            return d != null && d.IsActive &&
                   d.MaDichVu.HasValue &&
                   !string.IsNullOrWhiteSpace(d.NgayChup) &&
                   !string.IsNullOrWhiteSpace(d.KhungGio) &&
                   !string.IsNullOrWhiteSpace(d.DiaDiem) &&
                   !string.IsNullOrWhiteSpace(d.TenKhach) &&
                   !string.IsNullOrWhiteSpace(d.SoDienThoai);
        }

        private static ChatBookingDraft CloneDraft(ChatBookingDraft src)
        {
            if (src == null) return null;
            return new ChatBookingDraft
            {
                MaDichVu = src.MaDichVu,
                NgayChup = src.NgayChup,
                KhungGio = src.KhungGio,
                DiaDiem = src.DiaDiem,
                TenKhach = src.TenKhach,
                SoDienThoai = src.SoDienThoai,
                IsActive = src.IsActive
            };
        }

        private static ChatAiState CloneAiState(ChatAiState src)
        {
            if (src == null) return new ChatAiState();
            return new ChatAiState
            {
                Status = string.IsNullOrWhiteSpace(src.Status) ? "faq" : src.Status,
                Draft = CloneDraft(src.Draft),
                LastDiscussedServiceIds = src.LastDiscussedServiceIds != null ? new List<int>(src.LastDiscussedServiceIds) : new List<int>(),
                LastDiscussedDate = src.LastDiscussedDate ?? "",
                LastAskedField = src.LastAskedField ?? "",
                ErrorStreak = src.ErrorStreak
            };
        }
    }
}
