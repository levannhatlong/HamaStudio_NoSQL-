using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Mvc;
using HamaStudio.Helpers;
using Newtonsoft.Json.Linq;

namespace HamaStudio.Controllers
{
    /// <summary>
    /// Webhook tiếp nhận và xác minh tin nhắn Facebook Messenger từ Meta (áp dụng theo luồng in-meta của GoDine).
    /// URL: /MetaWebhook
    /// </summary>
    public class MetaWebhookController : Controller
    {
        private readonly MongoDBContext _db = new MongoDBContext();

        [HttpGet]
        public ActionResult Index()
        {
            string mode = Request.QueryString["hub.mode"];
            string token = Request.QueryString["hub.verify_token"];
            string challenge = Request.QueryString["hub.challenge"];

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);
            bool ok = string.Equals(mode, "subscribe", StringComparison.Ordinal)
                   && !string.IsNullOrWhiteSpace(cfg.VerifyToken)
                   && string.Equals(token, cfg.VerifyToken, StringComparison.Ordinal);

            if (!ok)
            {
                return new HttpStatusCodeResult(403, "Forbidden");
            }

            return Content(challenge ?? "", "text/plain", Encoding.UTF8);
        }

        [HttpPost]
        public async Task<ActionResult> Index(string _unused = null)
        {
            byte[] rawBytes;
            if (Request.InputStream.CanSeek) Request.InputStream.Position = 0;
            using (var ms = new MemoryStream())
            {
                await Request.InputStream.CopyToAsync(ms);
                rawBytes = ms.ToArray();
            }

            var cfg = MetaFacebookService.GetEffectiveConfig(_db);

            // Nếu đã cấu hình App Secret thì bắt buộc kiểm tra X-Hub-Signature-256 như in-meta.json của GoDine
            if (!string.IsNullOrWhiteSpace(cfg.AppSecret))
            {
                string sig = Request.Headers["X-Hub-Signature-256"];
                if (!MetaFacebookService.VerifyHubSignature256(rawBytes, sig, cfg.AppSecret))
                {
                    Response.StatusCode = 401;
                    return Json(new
                    {
                        error = new
                        {
                            code = "unauthorized",
                            message = "invalid or missing X-Hub-Signature-256"
                        }
                    });
                }
            }

            string rawJson = Encoding.UTF8.GetString(rawBytes);
            JObject body;
            try
            {
                body = JObject.Parse(rawJson);
            }
            catch
            {
                return Content("EVENT_RECEIVED", "text/plain");
            }

            if (!string.Equals(body["object"]?.ToString(), "page", StringComparison.OrdinalIgnoreCase))
            {
                return Content("EVENT_RECEIVED", "text/plain");
            }

            var entries = body["entry"] as JArray;
            if (entries == null) return Content("EVENT_RECEIVED", "text/plain");

            foreach (var entry in entries)
            {
                string pageId = (entry["id"]?.ToString() ?? "").Trim();
                if (string.IsNullOrEmpty(pageId)) continue;

                // Nếu đã kết nối cụ thể một Page ID trong hệ thống, bỏ qua Page lạ (nếu có token riêng vẫn hỗ trợ)
                string pageToken = MetaFacebookService.ResolvePageToken(cfg, pageId);
                if (!string.IsNullOrWhiteSpace(cfg.PageId) &&
                    !string.Equals(cfg.PageId, pageId, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(pageToken))
                {
                    continue;
                }

                var messaging = entry["messaging"] as JArray;
                if (messaging == null) continue;

                foreach (var ev in messaging)
                {
                    var msgObj = ev["message"] as JObject;
                    if (msgObj == null) continue;

                    bool isEcho = msgObj["is_echo"]?.Value<bool>() ?? false;
                    if (isEcho) continue;

                    string psid = (ev["sender"]?["id"]?.ToString() ?? "").Trim();
                    string mid = (msgObj["mid"]?.ToString() ?? "").Trim();
                    if (string.IsNullOrEmpty(psid) || string.IsNullOrEmpty(mid)) continue;

                    string rawText = msgObj["text"]?.ToString();
                    bool hasAttachments = msgObj["attachments"] is JArray arr && arr.Count > 0;
                    bool hasSticker = msgObj["sticker_id"] != null;
                    bool isText = !string.IsNullOrWhiteSpace(rawText) && !hasAttachments && !hasSticker;
                    string cleanText = isText
                        ? rawText.Trim()
                        : (!string.IsNullOrWhiteSpace(rawText) ? rawText.Trim() : "[Khách hàng đã gửi hình ảnh/nhãn dán trên Facebook Messenger]");

                    await ProcessInboundFacebookMessageAsync(cfg, pageId, pageToken, psid, mid, cleanText);
                }
            }

            return Content("EVENT_RECEIVED", "text/plain", Encoding.UTF8);
        }

        private async Task ProcessInboundFacebookMessageAsync(
            Models.FacebookChannelAccount cfg,
            string pageId,
            string pageToken,
            string psid,
            string mid,
            string text)
        {
            var existing = ChatSessionStore.GetById("fb_" + pageId + "_" + psid);
            string displayName = null;
            if (existing == null && !string.IsNullOrWhiteSpace(pageToken))
            {
                displayName = await MetaFacebookService.FetchSenderNameAsync(psid, pageToken, cfg.GraphBaseUrl);
            }

            var conv = ChatSessionStore.GetOrCreateFacebookConversation(pageId, psid, displayName);
            if (ChatSessionStore.HasExternalMessageId(conv, mid))
            {
                return;
            }

            ChatSessionStore.AppendMessage(conv, "user", conv.CustomerName, text, externalMessageId: mid);

            bool isTakeover;
            lock (conv)
            {
                isTakeover = conv.IsAdminTakeover;
            }

            if (isTakeover || !cfg.AutoAiReply)
            {
                return;
            }

            try
            {
                var aiRes = await ChatAiService.AskAsync(_db, text, null, null, false, "vi");
                string replyText = !string.IsNullOrWhiteSpace(aiRes?.Reply)
                    ? aiRes.Reply
                    : "Cảm ơn bạn đã nhắn tin cho Hama Studio! Nhân viên tư vấn sẽ phản hồi bạn ngay ạ.";

                ChatSessionStore.AppendMessage(
                    conv,
                    "ai",
                    "Trợ lý AI Hama",
                    replyText,
                    aiRes != null && aiRes.NeedsAdminContact,
                    aiRes?.ContactInfo);

                if (!string.IsNullOrWhiteSpace(pageToken))
                {
                    var sendRes = await MetaFacebookService.SendMessengerTextAsync(_db, pageId, psid, replyText);
                    lock (conv)
                    {
                        conv.LastDeliveryError = sendRes.Success ? "" : (sendRes.Error ?? "Gửi Messenger thất bại");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("MetaWebhook AI Error: " + ex.Message);
            }
        }
    }
}
