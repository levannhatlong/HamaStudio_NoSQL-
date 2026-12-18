using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using HamaStudio.Infrastructure;
using HamaStudio.Helpers;
using HamaStudio.Models;
using MongoDB.Driver;

namespace HamaStudio.Controllers
{
    [BlockAdmin]
    public class ChatController : AppController
    {
        private readonly MongoDBContext _db = new MongoDBContext();
        private const string SessionInteractionKey = "HamaChatInteractionId";
        private const string SessionDraftKey = "HamaChatBookingDraft";

        [HttpGet]
        public JsonResult Suggestions()
        {
            var suggestions = ChatAiService.GetSuggestedQuestions(_db);
            string apiKey = EnvConfig.Get("GEMINI_API_KEY", "GeminiApiKey");
            bool geminiReady = !string.IsNullOrWhiteSpace(apiKey) &&
                               !apiKey.Equals("YOUR_GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase);

            return Json(new
            {
                success = true,
                suggestions = suggestions,
                aiEngine = geminiReady ? "gemini" : "local-nlp",
                contactInfo = ChatAiService.GetPublicContactInfo()
            });
        }

        [HttpGet]
        public JsonResult History(long afterId = 0)
        {
            string convId = Session["HamaChatConvId"] as string;
            bool isLoggedInCustomer = Session["UserId"] != null && !(Session["IsAdmin"] is bool f && f);
            if (isLoggedInCustomer)
            {
                convId = ChatSessionStore.ResolveConversationId(Session);
            }

            var conv = !string.IsNullOrEmpty(convId) ? ChatSessionStore.GetById(convId) : null;
            if (conv == null)
            {
                return Json(new
                {
                    success = true,
                    hasHistory = false,
                    isAdminTakeover = false,
                    assignedAdminName = "",
                    clearedBeforeId = 0L,
                    messages = new object[0]
                });
            }

            var newMessages = ChatSessionStore.GetMessagesForUserAfter(conv, afterId);
            bool hasVisibleHistory = ChatSessionStore.HasVisibleHistoryForUser(conv);
            bool isTakeover = conv.IsAdminTakeover;
            string adminName = conv.AssignedAdminName ?? "";

            return Json(new
            {
                success = true,
                hasHistory = hasVisibleHistory,
                conversationId = conv.ConversationId,
                isAdminTakeover = isTakeover,
                assignedAdminName = adminName,
                clearedBeforeId = conv.UserClearedBeforeId,
                messages = newMessages.Select(m => new
                {
                    m.Id,
                    m.Sender,
                    m.SenderName,
                    m.Text,
                    m.ImageUrl,
                    m.Timestamp,
                    m.NeedsAdminContact,
                    m.ContactInfo,
                    m.QuickLinks,
                    m.BookingProposal
                }).ToList()
            });
        }

        [HttpPost]
        public async Task<JsonResult> UploadImage(IFormFile file)
        {
            if (file == null || file.Length == 0)
            {
                return Json(new { success = false, message = "Vui lòng chọn hoặc dán một hình ảnh hợp lệ." });
            }

            if (file.Length > 10 * 1024 * 1024)
            {
                return Json(new { success = false, message = "Ảnh vượt quá dung lượng tối đa 10 MB." });
            }

            string ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext))
            {
                string ct = (file.ContentType ?? "").ToLowerInvariant();
                if (ct.Contains("png")) ext = ".png";
                else if (ct.Contains("webp")) ext = ".webp";
                else if (ct.Contains("gif")) ext = ".gif";
                else ext = ".jpg";
            }

            var allowed = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            if (!allowed.Contains(ext))
            {
                return Json(new { success = false, message = "Chỉ hỗ trợ định dạng ảnh JPG, PNG, GIF, WEBP." });
            }

            string folder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "Content", "Uploads", "Chat");
            Directory.CreateDirectory(folder);

            string fileName = "chat_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ext;
            string fullPath = Path.Combine(folder, fileName);
            using (var stream = new FileStream(fullPath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            return Json(new
            {
                success = true,
                imageUrl = "/Content/Uploads/Chat/" + fileName
            });
        }

        [HttpPost]
        public async Task<JsonResult> Ask(string message, string lang, string imageUrl = null)
        {
            string cleanMessage = (message ?? "").Trim();
            string cleanImageUrl = (imageUrl ?? "").Trim();
            if (!string.IsNullOrEmpty(cleanImageUrl) && !cleanImageUrl.StartsWith("/Content/Uploads/Chat/", StringComparison.OrdinalIgnoreCase))
            {
                cleanImageUrl = "";
            }

            if (string.IsNullOrEmpty(cleanMessage) && string.IsNullOrEmpty(cleanImageUrl))
            {
                return Json(new { success = false, message = "Vui lòng nhập câu hỏi hoặc chọn ảnh để gửi." });
            }

            if (cleanMessage.Length > 1000)
            {
                cleanMessage = cleanMessage.Substring(0, 1000);
            }

            var conv = ChatSessionStore.GetOrCreate(Session);
            var userMsg = ChatSessionStore.AppendMessage(conv, "user", conv.CustomerName, cleanMessage, false, null, null, null, null, cleanImageUrl);

            // Nếu Admin đang can thiệp trả lời thủ công -> KHÔNG cho AI tự động ngắt lời
            bool isAdminTakeover;
            string assignedAdmin;
            lock (conv)
            {
                isAdminTakeover = conv.IsAdminTakeover;
                assignedAdmin = conv.AssignedAdminName ?? "Admin Hama Studio";
            }

            if (isAdminTakeover)
            {
                return Json(new
                {
                    success = true,
                    handledByAdmin = true,
                    isAdminTakeover = true,
                    assignedAdminName = assignedAdmin,
                    userMessageId = userMsg != null ? userMsg.Id : 0,
                    userImageUrl = cleanImageUrl
                });
            }

            try
            {
                var currentDraft = Session[SessionDraftKey] as ChatBookingDraft;
                bool isLoggedIn = Session["UserId"] != null && !(Session["IsAdmin"] != null && (bool)Session["IsAdmin"]);

                string aiInput = string.IsNullOrEmpty(cleanMessage) ? "[Khách hàng gửi hình ảnh]" : cleanMessage;
                var result = await ChatAiService.AskWithConversationAsync(_db, aiInput, conv, isLoggedIn, lang, currentDraft);

                if (!string.IsNullOrWhiteSpace(result.NewInteractionId))
                {
                    Session[SessionInteractionKey] = result.NewInteractionId;
                }

                if (result.UpdatedDraft != null)
                {
                    if (result.UpdatedDraft.IsActive)
                        Session[SessionDraftKey] = result.UpdatedDraft;
                    else
                        Session.Remove(SessionDraftKey);
                }

                var aiMsg = ChatSessionStore.AppendMessage(
                    conv,
                    "ai",
                    "Trợ lý AI Hama",
                    result.Reply,
                    result.NeedsAdminContact,
                    result.ContactInfo,
                    result.QuickLinks,
                    result.BookingProposal);

                return Json(new
                {
                    success = true,
                    handledByAdmin = false,
                    isAdminTakeover = false,
                    userMessageId = userMsg != null ? userMsg.Id : 0,
                    replyMessageId = aiMsg != null ? aiMsg.Id : 0,
                    replyTimestamp = aiMsg != null ? aiMsg.Timestamp : DateTime.Now.ToString("HH:mm"),
                    reply = result.Reply,
                    poweredBy = result.PoweredBy,
                    needsAdminContact = result.NeedsAdminContact,
                    contactInfo = result.ContactInfo,
                    quickLinks = result.QuickLinks,
                    followUpSuggestions = result.FollowUpSuggestions,
                    bookingProposal = result.BookingProposal
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ChatController.Ask Error: " + ex.Message);
                var fallbackContact = ChatAiService.GetPublicContactInfo();
                var fallbackLinks = new List<ChatQuickLink>
                {
                    new ChatQuickLink { Label = "Mở trang Liên hệ", Url = "/Home/About#contact-section" }
                };
                string fallbackText = "Hiện tại trợ lý AI đang bận. Bạn vui lòng liên hệ trực tiếp Admin Hama Studio để được hỗ trợ ngay nhé!";
                var aiMsg = ChatSessionStore.AppendMessage(conv, "ai", "Trợ lý AI Hama", fallbackText, true, fallbackContact, fallbackLinks, null);

                return Json(new
                {
                    success = true,
                    handledByAdmin = false,
                    isAdminTakeover = false,
                    userMessageId = userMsg != null ? userMsg.Id : 0,
                    replyMessageId = aiMsg != null ? aiMsg.Id : 0,
                    reply = fallbackText,
                    poweredBy = "fallback",
                    needsAdminContact = true,
                    contactInfo = fallbackContact,
                    quickLinks = fallbackLinks,
                    followUpSuggestions = new string[0]
                });
            }
        }

        [HttpPost]
        public JsonResult ConfirmBooking(int serviceId, string date, string slot, string address, string customerName = null, string customerPhone = null)
        {
            if (Session["UserId"] == null)
            {
                string editUrl = ChatAiService.BuildEditBookingUrl(serviceId, date, slot, address);
                return Json(new
                {
                    success = false,
                    requiresLogin = true,
                    loginUrl = "/Account/Login",
                    editUrl = editUrl,
                    message = "Bạn cần đăng nhập tài khoản khách hàng để xác nhận đặt lịch nhanh. Hãy đăng nhập trước nhé!"
                });
            }

            if (Session["IsAdmin"] != null && (bool)Session["IsAdmin"])
            {
                return Json(new
                {
                    success = false,
                    message = "Tài khoản Quản trị viên không thể tự đặt lịch chụp. Vui lòng đăng nhập bằng tài khoản khách hàng."
                });
            }

            var svc = _db.DichVus.Find(d => d.MaDichVu == serviceId).FirstOrDefault();
            if (svc == null)
            {
                return Json(new { success = false, message = "Không tìm thấy gói dịch vụ đã chọn trong hệ thống." });
            }

            if (!DateTime.TryParseExact((date ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
            {
                return Json(new { success = false, message = "Ngày chụp không hợp lệ." });
            }

            if (parsedDate.Date < DateTime.Today)
            {
                return Json(new { success = false, message = "Không thể đặt lịch cho ngày trong quá khứ." });
            }

            string cleanSlot = ChatAiService.NormalizeSlotOrDefault(slot);
            string cleanAddress = (address ?? "").Trim();
            if (string.IsNullOrEmpty(cleanAddress))
            {
                return Json(new { success = false, message = "Vui lòng cung cấp địa chỉ chụp." });
            }

            var check = ChatAiService.BuildBookingProposal(_db, svc, parsedDate, cleanSlot, cleanAddress, true);
            if (!check.IsSlotAvailable)
            {
                return Json(new
                {
                    success = false,
                    message = $"Rất tiếc khung giờ {cleanSlot} ngày {parsedDate:dd/MM/yyyy} vừa mới hết chỗ. Bạn vui lòng chọn khung giờ khác hoặc bấm Chỉnh sửa lịch nhé!"
                });
            }

            try
            {
                int userId = (int)Session["UserId"];
                var lastBooking = _db.DatLiches.Find(_ => true).SortByDescending(b => b.MaDatLich).Limit(1).FirstOrDefault();
                int nextMaDatLich = (lastBooking != null ? lastBooking.MaDatLich : 0) + 1;

                string contactNote = "";
                string cleanCustomerName = (customerName ?? "").Trim();
                string cleanCustomerPhone = (customerPhone ?? "").Trim();
                if (!string.IsNullOrEmpty(cleanCustomerName) || !string.IsNullOrEmpty(cleanCustomerPhone))
                    contactNote = $" | Người đặt: {cleanCustomerName} ({cleanCustomerPhone})";

                var datLich = new DatLich
                {
                    MaDatLich = nextMaDatLich,
                    MaKhachHang = userId,
                    MaDichVu = svc.MaDichVu,
                    NgayChup = parsedDate,
                    KhungGio = cleanSlot,
                    DiaDiem = cleanAddress,
                    GhiChu = "[Đặt lịch nhanh qua Trợ lý AI Hama Studio]" + contactNote,
                    TrangThai = "Chờ xác nhận",
                    TongTien = svc.GiaTien,
                    SoTienDaCoc = 0,
                    NgayHeThongGhiNhan = DateTime.Now
                };

                _db.DatLiches.InsertOne(datLich);
                Session.Remove(SessionDraftKey);

                string confirmText = $"Đặt lịch thành công! Mã đơn của bạn là **LD{datLich.MaDatLich:D4}** ({svc.TenDichVu} — {parsedDate:dd/MM/yyyy} lúc {cleanSlot}). Bạn có thể thanh toán ngay hoặc quản lý đơn trong **Lịch đã đặt**.";
                var links = new List<ChatQuickLink>
                {
                    new ChatQuickLink { Label = "Thanh toán ngay", Url = "/Booking/PayRemaining/" + datLich.MaDatLich },
                    new ChatQuickLink { Label = "Xem lịch đã đặt", Url = "/Booking/MyBookings" }
                };
                var conv = ChatSessionStore.GetOrCreate(Session);
                ChatSessionStore.SaveAiState(conv, new ChatAiState { Status = "submitted", Draft = new ChatBookingDraft { IsActive = false } });
                var savedMsg = ChatSessionStore.AppendMessage(conv, "ai", "Trợ lý AI Hama", confirmText, false, null, links, null);

                try
                {
                    var kh = _db.KhachHangs.Find(k => k.MaKhachHang == userId).FirstOrDefault();
                    if (kh != null && !string.IsNullOrEmpty(kh.Email) && EmailHelper.IsSmtpConfigured())
                    {
                        string mailErr;
                        EmailHelper.SendBookingConfirmationEmail(
                            kh.Email,
                            kh.HoTen,
                            datLich.MaDatLich,
                            svc.TenDichVu,
                            datLich.NgayChup.ToString("dd/MM/yyyy"),
                            datLich.KhungGio,
                            datLich.DiaDiem,
                            svc.GiaTien,
                            0m,
                            out mailErr);
                    }
                }
                catch { }

                return Json(new
                {
                    success = true,
                    maDatLich = datLich.MaDatLich,
                    messageId = savedMsg != null ? savedMsg.Id : 0,
                    myBookingsUrl = "/Booking/MyBookings",
                    payUrl = "/Booking/PayRemaining/" + datLich.MaDatLich,
                    message = confirmText
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Có lỗi khi tạo lịch đặt: " + ex.Message });
            }
        }

        [HttpPost]
        public JsonResult Reset()
        {
            // Chỉ xóa lịch sử hiển thị ở phía khách hàng; lịch sử phía Admin vẫn được giữ nguyên trong ChatHistory
            long clearedBeforeId = ChatSessionStore.ClearForUser(Session);
            Session.Remove(SessionInteractionKey);
            Session.Remove(SessionDraftKey);
            return Json(new { success = true, clearedBeforeId = clearedBeforeId });
        }
    }
}
