using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using HamaStudio.Helpers;
using HamaStudio.Infrastructure;
using HamaStudio.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Trợ lý AI Hama Studio, lịch sử trò chuyện bền vững (MongoDB ChatHistory) và đặt lịch nhanh qua chat.</summary>
    [Route("api/chat")]
    [Tags("4. Chat AI & Hỗ trợ")]
    public class ChatApiController : ApiBaseController
    {
        private static readonly ConcurrentDictionary<int, Dictionary<string, object>> _apiUserState = new();

        public class AskRequest
        {
            [Required] public string Message { get; set; }
            /// <summary>Ngôn ngữ phản hồi: vi, en, zh.</summary>
            public string Lang { get; set; } = "vi";
        }

        public class ConfirmChatBookingRequest
        {
            [Required] public int ServiceId { get; set; }
            /// <summary>yyyy-MM-dd</summary>
            [Required] public string Date { get; set; }
            [Required] public string Slot { get; set; }
            [Required] public string Address { get; set; }
            public string CustomerName { get; set; }
            public string CustomerPhone { get; set; }
        }

        private SessionFacade CreateCustomerSessionFacade()
        {
            var bag = _apiUserState.GetOrAdd(CurrentUserId, _ => new Dictionary<string, object>());
            lock (bag)
            {
                bag["UserId"] = CurrentUserId;
                bag["Username"] = CurrentUsername;
                bag["FullName"] = CurrentFullName;
                bag["IsAdmin"] = false;
            }
            return new SessionFacade(bag);
        }

        /// <summary>Lấy danh sách câu hỏi gợi ý và thông tin liên hệ công khai của Hama Studio.</summary>
        [HttpGet("suggestions")]
        [AllowAnonymous]
        public IActionResult Suggestions()
        {
            var suggestions = ChatAiService.GetSuggestedQuestions(_db);
            string apiKey = EnvConfig.Get("GEMINI_API_KEY", "GeminiApiKey");
            bool geminiReady = !string.IsNullOrWhiteSpace(apiKey) && !apiKey.Equals("YOUR_GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase);
            return Ok(new { success = true, aiEngine = geminiReady ? "gemini" : "local-nlp", suggestions, contactInfo = ChatAiService.GetPublicContactInfo() });
        }

        /// <summary>Lấy lịch sử chat của khách hàng hiện tại (lưu trong MongoDB ChatHistory).</summary>
        [HttpGet("history")]
        [Authorize(Roles = "Customer")]
        public IActionResult History([FromQuery] long afterId = 0)
        {
            var session = CreateCustomerSessionFacade();
            string convId = ChatSessionStore.ResolveConversationId(session);
            var conv = ChatSessionStore.GetById(convId);
            if (conv == null)
            {
                return Ok(new { success = true, hasHistory = false, isAdminTakeover = false, assignedAdminName = "", clearedBeforeId = 0L, messages = new object[0] });
            }

            var msgs = ChatSessionStore.GetMessagesForUserAfter(conv, afterId);
            return Ok(new
            {
                success = true,
                hasHistory = ChatSessionStore.HasVisibleHistoryForUser(conv),
                conversationId = conv.ConversationId,
                isAdminTakeover = conv.IsAdminTakeover,
                assignedAdminName = conv.AssignedAdminName ?? "",
                clearedBeforeId = conv.UserClearedBeforeId,
                messages = msgs
            });
        }

        /// <summary>Gửi tin nhắn cho Trợ lý AI (hoặc Admin nếu Admin đang can thiệp thủ công).</summary>
        [HttpPost("ask")]
        [Authorize(Roles = "Customer")]
        public async Task<IActionResult> Ask([FromBody] AskRequest req)
        {
            string clean = (req?.Message ?? "").Trim();
            if (string.IsNullOrEmpty(clean))
                return BadRequest(new { success = false, message = "Vui lòng nhập nội dung tin nhắn." });
            if (clean.Length > 1000) clean = clean.Substring(0, 1000);

            var session = CreateCustomerSessionFacade();
            var conv = ChatSessionStore.GetOrCreate(session);
            var userMsg = ChatSessionStore.AppendMessage(conv, "user", conv.CustomerName, clean);

            if (conv.IsAdminTakeover)
            {
                return Ok(new
                {
                    success = true,
                    handledByAdmin = true,
                    isAdminTakeover = true,
                    assignedAdminName = conv.AssignedAdminName ?? "Admin Hama Studio",
                    userMessageId = userMsg?.Id ?? 0
                });
            }

            var draft = session["HamaChatBookingDraft"] as ChatBookingDraft;
            var result = await ChatAiService.AskWithConversationAsync(_db, clean, conv, true, req?.Lang, draft);

            if (!string.IsNullOrWhiteSpace(result.NewInteractionId))
                session["HamaChatInteractionId"] = result.NewInteractionId;

            if (result.UpdatedDraft != null)
            {
                if (result.UpdatedDraft.IsActive) session["HamaChatBookingDraft"] = result.UpdatedDraft;
                else session.Remove("HamaChatBookingDraft");
            }

            var aiMsg = ChatSessionStore.AppendMessage(conv, "ai", "Trợ lý AI Hama", result.Reply, result.NeedsAdminContact, result.ContactInfo, result.QuickLinks, result.BookingProposal);
            return Ok(new
            {
                success = true,
                handledByAdmin = false,
                isAdminTakeover = false,
                userMessageId = userMsg?.Id ?? 0,
                replyMessageId = aiMsg?.Id ?? 0,
                reply = result.Reply,
                poweredBy = result.PoweredBy,
                needsAdminContact = result.NeedsAdminContact,
                contactInfo = result.ContactInfo,
                quickLinks = result.QuickLinks,
                followUpSuggestions = result.FollowUpSuggestions,
                bookingProposal = result.BookingProposal
            });
        }

        /// <summary>Xác nhận đặt lịch nhanh từ đề xuất của Trợ lý AI.</summary>
        [HttpPost("confirm-booking")]
        [Authorize(Roles = "Customer")]
        public IActionResult ConfirmBooking([FromBody] ConfirmChatBookingRequest req)
        {
            if (req == null) return BadRequest(new { success = false, message = "Thiếu thông tin đặt lịch." });

            var svc = _db.DichVus.Find(d => d.MaDichVu == req.ServiceId).FirstOrDefault();
            if (svc == null) return NotFound(new { success = false, message = "Không tìm thấy gói dịch vụ." });

            if (!DateTime.TryParseExact((req.Date ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate) || parsedDate.Date < DateTime.Today)
                return BadRequest(new { success = false, message = "Ngày chụp không hợp lệ hoặc nằm trong quá khứ." });

            string cleanSlot = ChatAiService.NormalizeSlotOrDefault(req.Slot);
            string cleanAddress = (req.Address ?? "").Trim();
            if (string.IsNullOrEmpty(cleanAddress))
                return BadRequest(new { success = false, message = "Vui lòng cung cấp địa chỉ chụp." });

            int maxSlots = svc.GioiHanTho > 0 ? svc.GioiHanTho : 1;
            var rangeStart = parsedDate.Date.AddDays(-1);
            var rangeEnd = parsedDate.Date.AddDays(2);
            var dayBookings = _db.DatLiches
                .Find(b => b.NgayChup >= rangeStart && b.NgayChup < rangeEnd && b.TrangThai != "Đã hủy" && b.MaDichVu == svc.MaDichVu)
                .ToList()
                .Where(b => b.NgayChup.ToLocalTime().Date == parsedDate.Date || b.NgayChup.Date == parsedDate.Date)
                .ToList();
            int bookedCount = dayBookings.Count(b => string.Equals(b.KhungGio, cleanSlot, StringComparison.OrdinalIgnoreCase));
            if (bookedCount >= maxSlots)
            {
                var altSlots = ChatAiService.OfficialSlots
                    .Where(s => dayBookings.Count(b => string.Equals(b.KhungGio, s, StringComparison.OrdinalIgnoreCase)) < maxSlots)
                    .ToList();
                return Conflict(new { success = false, message = $"Khung giờ {cleanSlot} ngày {parsedDate:dd/MM/yyyy} đã kín lịch.", alternativeSlots = altSlots });
            }

            var last = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
            int nextId = (last != null ? last.MaDatLich : 0) + 1;

            string contactNote = "";
            string cleanCustomerName = (req.CustomerName ?? "").Trim();
            string cleanCustomerPhone = (req.CustomerPhone ?? "").Trim();
            if (!string.IsNullOrEmpty(cleanCustomerName) || !string.IsNullOrEmpty(cleanCustomerPhone))
                contactNote = $" | Người đặt: {cleanCustomerName} ({cleanCustomerPhone})";

            var dl = new DatLich
            {
                MaDatLich = nextId,
                MaKhachHang = CurrentUserId,
                MaDichVu = svc.MaDichVu,
                NgayChup = parsedDate,
                KhungGio = cleanSlot,
                DiaDiem = cleanAddress,
                GhiChu = "[Đặt lịch nhanh qua Trợ lý AI - API]" + contactNote,
                TrangThai = "Chờ xác nhận",
                TongTien = svc.GiaTien,
                SoTienDaCoc = 0m,
                NgayHeThongGhiNhan = DateTime.Now
            };
            _db.DatLiches.InsertOne(dl);

            var session = CreateCustomerSessionFacade();
            session.Remove("HamaChatBookingDraft");
            var conv = ChatSessionStore.GetOrCreate(session);
            ChatSessionStore.AppendMessage(conv, "ai", "Trợ lý AI Hama", $"Đã tạo lịch #{nextId} cho gói {svc.TenDichVu} vào {cleanSlot} ngày {parsedDate:dd/MM/yyyy}.");

            return StatusCode(201, new { success = true, maDatLich = nextId, trangThai = dl.TrangThai, tongTien = dl.TongTien });
        }

        /// <summary>Xóa lịch sử trò chuyện ở phía khách hàng (không ảnh hưởng lịch sử phía Admin).</summary>
        [HttpDelete("history")]
        [Authorize(Roles = "Customer")]
        public IActionResult ClearHistory()
        {
            var session = CreateCustomerSessionFacade();
            long clearedBeforeId = ChatSessionStore.ClearForUser(session);
            session.Remove("HamaChatInteractionId");
            session.Remove("HamaChatBookingDraft");
            return Ok(new { success = true, clearedBeforeId });
        }
    }
}
