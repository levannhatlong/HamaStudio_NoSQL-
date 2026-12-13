using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Web.Mvc;
using HamaStudio.Helpers;
using HamaStudio.Models;
using MongoDB.Driver;

namespace HamaStudio.Controllers
{
    [BlockAdmin]
    public class ChatController : Controller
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
            }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        public async Task<JsonResult> Ask(string message, string lang)
        {
            string cleanMessage = (message ?? "").Trim();
            if (string.IsNullOrEmpty(cleanMessage))
            {
                return Json(new { success = false, message = "Vui lòng nhập câu hỏi của bạn." });
            }

            if (cleanMessage.Length > 1000)
            {
                cleanMessage = cleanMessage.Substring(0, 1000);
            }

            try
            {
                string prevId = Session[SessionInteractionKey] as string;
                var currentDraft = Session[SessionDraftKey] as ChatBookingDraft;
                bool isLoggedIn = Session["UserId"] != null && !(Session["IsAdmin"] != null && (bool)Session["IsAdmin"]);

                var result = await ChatAiService.AskAsync(_db, cleanMessage, prevId, currentDraft, isLoggedIn, lang);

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

                return Json(new
                {
                    success = true,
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
                return Json(new
                {
                    success = true,
                    reply = "Hiện tại trợ lý AI đang bận. Bạn vui lòng liên hệ trực tiếp Admin Hama Studio để được hỗ trợ ngay nhé!",
                    poweredBy = "fallback",
                    needsAdminContact = true,
                    contactInfo = ChatAiService.GetPublicContactInfo(),
                    quickLinks = new[] { new { Label = "Mở trang Liên hệ", Url = "/Home/About#contact-section" } },
                    followUpSuggestions = new string[0]
                });
            }
        }

        [HttpPost]
        public JsonResult ConfirmBooking(int serviceId, string date, string slot, string address)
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

            // Kiểm tra lại slot trống thực tế trong MongoDB trước khi lưu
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

                var datLich = new DatLich
                {
                    MaDatLich = nextMaDatLich,
                    MaKhachHang = userId,
                    MaDichVu = svc.MaDichVu,
                    NgayChup = parsedDate,
                    KhungGio = cleanSlot,
                    DiaDiem = cleanAddress,
                    GhiChu = "[Đặt lịch nhanh qua Trợ lý AI Hama Studio]",
                    TrangThai = "Chờ xác nhận",
                    TongTien = svc.GiaTien,
                    SoTienDaCoc = 0,
                    NgayHeThongGhiNhan = DateTime.Now
                };

                _db.DatLiches.InsertOne(datLich);
                Session.Remove(SessionDraftKey);

                // Gửi email xác nhận tự động nếu SMTP đã được cấu hình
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
                    myBookingsUrl = "/Booking/MyBookings",
                    payUrl = "/Booking/PayRemaining/" + datLich.MaDatLich,
                    message = $"Đặt lịch thành công! Mã đơn của bạn là **#HM{datLich.MaDatLich:D4}** ({svc.TenDichVu} — {parsedDate:dd/MM/yyyy} lúc {cleanSlot}). Bạn có thể thanh toán ngay hoặc quản lý đơn trong **Lịch đã đặt**."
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
            Session.Remove(SessionInteractionKey);
            Session.Remove(SessionDraftKey);
            return Json(new { success = true });
        }
    }
}
