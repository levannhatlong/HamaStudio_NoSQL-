using System;
using System.Collections.Generic;
using System.Linq;
using HamaStudio.Infrastructure;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace HamaStudio.Helpers
{
    [BsonIgnoreExtraElements]
    public class ChatMessageRecord
    {
        public long Id { get; set; }
        public string Sender { get; set; } // "user" | "ai" | "admin" | "system"
        public string SenderName { get; set; }
        public string Text { get; set; }
        public string ImageUrl { get; set; }
        public string Timestamp { get; set; }
        public DateTime CreatedAt { get; set; }
        public string ExternalMessageId { get; set; }
        public bool NeedsAdminContact { get; set; }
        public AdminContactInfo ContactInfo { get; set; }
        public List<ChatQuickLink> QuickLinks { get; set; }
        public ChatBookingProposal BookingProposal { get; set; }
    }

    [BsonIgnoreExtraElements]
    public class ChatAiState
    {
        public string Status { get; set; } = "faq"; // "faq" | "collecting" | "awaiting_confirmation" | "submitted" | "handed_off"
        public ChatBookingDraft Draft { get; set; }
        public List<int> LastDiscussedServiceIds { get; set; } = new List<int>();
        public string LastDiscussedDate { get; set; } = "";
        public string LastAskedField { get; set; } = "";
        public int ErrorStreak { get; set; }
    }

    [BsonIgnoreExtraElements]
    public class ChatConversation
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; }

        public string ConversationId { get; set; }
        public string Channel { get; set; } = "web"; // "web" | "facebook"
        public string ChannelAccountId { get; set; } = "";
        public string ExternalUserId { get; set; } = "";
        public int? UserId { get; set; }
        public string CustomerName { get; set; }
        public string CustomerUsername { get; set; }
        public bool IsAdminTakeover { get; set; }
        public string AssignedAdminName { get; set; }
        public bool NeedsAdminAttention { get; set; }
        public int UnreadByAdminCount { get; set; }
        public string LastDeliveryError { get; set; } = "";
        public ChatAiState AiState { get; set; } = new ChatAiState();

        // Cơ chế xóa độc lập 2 phía:
        // - Khách xóa: chỉ cập nhật UserClearedBeforeId -> Admin vẫn thấy toàn bộ lịch sử
        // - Admin xóa: chỉ cập nhật AdminClearedBeforeId -> Khách vẫn thấy toàn bộ lịch sử
        public long UserClearedBeforeId { get; set; }
        public long AdminClearedBeforeId { get; set; }
        public long NextMessageId { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime LastActivityAt { get; set; }
        public List<ChatMessageRecord> Messages { get; set; } = new List<ChatMessageRecord>();
    }

    /// <summary>
    /// Lưu trữ bền vững toàn bộ lịch sử trò chuyện trong collection MongoDB "ChatHistory".
    /// Không mất lịch sử khi đăng xuất hay khởi động lại server; thao tác xóa của khách và Admin hoàn toàn độc lập.
    /// </summary>
    public static class ChatSessionStore
    {
        private static readonly object _sync = new object();

        private static IMongoCollection<ChatConversation> GetCollection()
        {
            var db = new MongoDBContext();
            return db.ChatHistories;
        }

        private static long EnsureNextMessageId(ChatConversation conv)
        {
            long maxExisting = (conv.Messages != null && conv.Messages.Count > 0)
                ? conv.Messages.Max(m => m.Id)
                : 0;
            if (conv.NextMessageId < maxExisting)
            {
                conv.NextMessageId = maxExisting;
            }
            conv.NextMessageId++;
            return conv.NextMessageId;
        }

        private static void SaveConversation(IMongoCollection<ChatConversation> col, ChatConversation conv)
        {
            if (string.IsNullOrEmpty(conv.Id))
            {
                conv.Id = ObjectId.GenerateNewId().ToString();
            }

            var filter = Builders<ChatConversation>.Filter.Eq(c => c.ConversationId, conv.ConversationId);
            col.ReplaceOne(filter, conv, new ReplaceOptions { IsUpsert = true });
        }

        public static string ResolveConversationId(SessionFacade session)
        {
            if (session == null) return "guest_default";

            bool isAdmin = session["IsAdmin"] is bool flag && flag;
            if (!isAdmin && session["UserId"] != null)
            {
                int userId = (int)session["UserId"];
                string userKey = "user_" + userId;

                // Nếu trước khi đăng nhập khách đã chat ở dạng khách vãng lai, hợp nhất tin nhắn mới vào lịch sử tài khoản
                string oldGuestKey = session["HamaChatConvId"] as string;
                if (!string.IsNullOrEmpty(oldGuestKey) &&
                    oldGuestKey.StartsWith("guest_", StringComparison.OrdinalIgnoreCase) &&
                    !oldGuestKey.Equals(userKey, StringComparison.OrdinalIgnoreCase))
                {
                    MergeGuestIntoUser(session, oldGuestKey, userKey);
                }

                session["HamaChatConvId"] = userKey;
                return userKey;
            }

            string existing = session["HamaChatConvId"] as string;
            if (string.IsNullOrEmpty(existing))
            {
                existing = "guest_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                session["HamaChatConvId"] = existing;
            }
            return existing;
        }

        private static void MergeGuestIntoUser(SessionFacade session, string guestKey, string userKey)
        {
            lock (_sync)
            {
                var col = GetCollection();
                var guestConv = col.Find(c => c.ConversationId == guestKey).FirstOrDefault();
                if (guestConv == null) return;

                var guestMessages = (guestConv.Messages ?? new List<ChatMessageRecord>())
                    .Where(m => m.Id > guestConv.UserClearedBeforeId)
                    .OrderBy(m => m.Id)
                    .ToList();

                if (guestMessages.Any())
                {
                    var userConv = GetOrCreateInternal(col, session, userKey);
                    if (userConv.Messages == null) userConv.Messages = new List<ChatMessageRecord>();

                    foreach (var m in guestMessages)
                    {
                        m.Id = EnsureNextMessageId(userConv);
                        if (m.Sender == "user")
                        {
                            m.SenderName = userConv.CustomerName;
                        }
                        userConv.Messages.Add(m);
                    }

                    if (guestConv.LastActivityAt > userConv.LastActivityAt)
                    {
                        userConv.LastActivityAt = guestConv.LastActivityAt;
                    }
                    if (guestConv.IsAdminTakeover)
                    {
                        userConv.IsAdminTakeover = true;
                        userConv.AssignedAdminName = guestConv.AssignedAdminName;
                    }
                    if (guestConv.NeedsAdminAttention)
                    {
                        userConv.NeedsAdminAttention = true;
                    }
                    userConv.UnreadByAdminCount += guestConv.UnreadByAdminCount;

                    SaveConversation(col, userConv);
                }

                col.DeleteOne(c => c.ConversationId == guestKey);
            }
        }

        private static ChatConversation GetOrCreateInternal(IMongoCollection<ChatConversation> col, SessionFacade session, string convId)
        {
            bool isAdmin = session != null && session["IsAdmin"] is bool flag && flag;
            int? userId = (!isAdmin && session != null && session["UserId"] != null) ? (int?)session["UserId"] : null;
            string fullName = (!isAdmin && session != null) ? (session["FullName"] as string) : null;
            string username = (!isAdmin && session != null) ? (session["Username"] as string) : null;

            string displayName = !string.IsNullOrWhiteSpace(fullName)
                ? fullName.Trim()
                : (!string.IsNullOrWhiteSpace(username) ? username.Trim() : ("Khách #" + convId.Substring(Math.Max(0, convId.Length - 4)).ToUpper()));

            var existing = col.Find(c => c.ConversationId == convId).FirstOrDefault();
            if (existing == null)
            {
                var now = DateTime.UtcNow;
                existing = new ChatConversation
                {
                    Id = ObjectId.GenerateNewId().ToString(),
                    ConversationId = convId,
                    UserId = userId,
                    CustomerName = displayName,
                    CustomerUsername = username ?? "",
                    CreatedAt = now,
                    LastActivityAt = now,
                    Messages = new List<ChatMessageRecord>()
                };
                SaveConversation(col, existing);
                return existing;
            }

            if (existing.Messages == null) existing.Messages = new List<ChatMessageRecord>();

            bool changed = false;
            if (userId.HasValue)
            {
                if (existing.UserId != userId) { existing.UserId = userId; changed = true; }
                if (!string.IsNullOrWhiteSpace(fullName) && existing.CustomerName != fullName.Trim()) { existing.CustomerName = fullName.Trim(); changed = true; }
                if (!string.IsNullOrWhiteSpace(username) && existing.CustomerUsername != username.Trim()) { existing.CustomerUsername = username.Trim(); changed = true; }
            }

            if (changed)
            {
                SaveConversation(col, existing);
            }

            return existing;
        }

        public static ChatConversation GetOrCreate(SessionFacade session, string explicitId = null)
        {
            string convId = explicitId ?? ResolveConversationId(session);
            lock (_sync)
            {
                var col = GetCollection();
                return GetOrCreateInternal(col, session, convId);
            }
        }

        public static ChatConversation GetOrCreateFacebookConversation(string pageId, string psid, string displayName = null)
        {
            string cleanPageId = (pageId ?? "").Trim();
            string cleanPsid = (psid ?? "").Trim();
            string convId = "fb_" + cleanPageId + "_" + cleanPsid;
            string tail = cleanPsid.Length > 4 ? cleanPsid.Substring(cleanPsid.Length - 4) : cleanPsid;
            string fallbackName = "Facebook #" + tail;

            lock (_sync)
            {
                var col = GetCollection();
                var conv = col.Find(c => c.ConversationId == convId).FirstOrDefault();
                if (conv == null)
                {
                    var now = DateTime.UtcNow;
                    conv = new ChatConversation
                    {
                        Id = ObjectId.GenerateNewId().ToString(),
                        ConversationId = convId,
                        Channel = "facebook",
                        ChannelAccountId = cleanPageId,
                        ExternalUserId = cleanPsid,
                        CustomerName = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : fallbackName,
                        CustomerUsername = "Messenger",
                        CreatedAt = now,
                        LastActivityAt = now,
                        Messages = new List<ChatMessageRecord>()
                    };
                    SaveConversation(col, conv);
                    return conv;
                }

                if (conv.Messages == null) conv.Messages = new List<ChatMessageRecord>();
                bool changed = false;
                if (conv.Channel != "facebook") { conv.Channel = "facebook"; changed = true; }
                if (conv.ChannelAccountId != cleanPageId) { conv.ChannelAccountId = cleanPageId; changed = true; }
                if (conv.ExternalUserId != cleanPsid) { conv.ExternalUserId = cleanPsid; changed = true; }
                if (!string.IsNullOrWhiteSpace(displayName) && conv.CustomerName != displayName.Trim())
                {
                    conv.CustomerName = displayName.Trim();
                    changed = true;
                }
                if (changed) SaveConversation(col, conv);
                return conv;
            }
        }

        public static bool HasExternalMessageId(ChatConversation conv, string externalMessageId)
        {
            if (conv == null || string.IsNullOrWhiteSpace(externalMessageId)) return false;
            lock (conv)
            {
                return conv.Messages.Any(m => string.Equals(m.ExternalMessageId, externalMessageId, StringComparison.Ordinal));
            }
        }

        public static ChatConversation GetById(string conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return null;
            string cleanId = conversationId.Trim();
            var col = GetCollection();
            return col.Find(c => c.ConversationId == cleanId).FirstOrDefault();
        }

        public static ChatMessageRecord AppendMessage(
            ChatConversation conv,
            string sender,
            string senderName,
            string text,
            bool needsAdminContact = false,
            AdminContactInfo contactInfo = null,
            List<ChatQuickLink> quickLinks = null,
            ChatBookingProposal bookingProposal = null,
            string externalMessageId = null,
            string imageUrl = null)
        {
            if (conv == null || string.IsNullOrWhiteSpace(conv.ConversationId)) return null;

            lock (_sync)
            {
                var col = GetCollection();
                var fresh = col.Find(c => c.ConversationId == conv.ConversationId).FirstOrDefault() ?? conv;
                if (fresh.Messages == null) fresh.Messages = new List<ChatMessageRecord>();

                var nowUtc = DateTime.UtcNow;
                var nowLocal = nowUtc.ToLocalTime();

                var msg = new ChatMessageRecord
                {
                    Id = EnsureNextMessageId(fresh),
                    Sender = sender,
                    SenderName = senderName,
                    Text = text,
                    ImageUrl = string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl.Trim(),
                    CreatedAt = nowUtc,
                    Timestamp = nowLocal.ToString("HH:mm"),
                    ExternalMessageId = externalMessageId,
                    NeedsAdminContact = needsAdminContact,
                    ContactInfo = contactInfo,
                    QuickLinks = quickLinks,
                    BookingProposal = bookingProposal
                };

                fresh.Messages.Add(msg);
                fresh.LastActivityAt = nowUtc;

                if (sender == "user")
                {
                    fresh.UnreadByAdminCount++;
                }
                else if (sender == "ai" && needsAdminContact)
                {
                    fresh.NeedsAdminAttention = true;
                }
                else if (sender == "admin")
                {
                    fresh.UnreadByAdminCount = 0;
                    fresh.NeedsAdminAttention = false;
                }

                SaveConversation(col, fresh);

                // Đồng bộ lại các thuộc tính trạng thái cho đối tượng caller đang giữ
                conv.IsAdminTakeover = fresh.IsAdminTakeover;
                conv.AssignedAdminName = fresh.AssignedAdminName;
                conv.NextMessageId = fresh.NextMessageId;
                return msg;
            }
        }

        public static List<ChatMessageRecord> GetMessagesForUserAfter(ChatConversation conv, long afterId)
        {
            if (conv == null || conv.Messages == null) return new List<ChatMessageRecord>();
            long threshold = Math.Max(afterId, conv.UserClearedBeforeId);
            return conv.Messages
                .Where(m => m.Id > threshold)
                .OrderBy(m => m.Id)
                .ToList();
        }

        public static bool HasVisibleHistoryForUser(ChatConversation conv)
        {
            if (conv == null || conv.Messages == null) return false;
            return conv.Messages.Any(m => m.Id > conv.UserClearedBeforeId);
        }

        public static List<object> GetAllSummariesForAdmin()
        {
            var col = GetCollection();
            var all = col.Find(_ => true)
                .SortByDescending(c => c.LastActivityAt)
                .ToList();

            var list = new List<object>();
            foreach (var c in all)
            {
                var visibleMsgs = (c.Messages ?? new List<ChatMessageRecord>())
                    .Where(m => m.Id > c.AdminClearedBeforeId)
                    .OrderBy(m => m.Id)
                    .ToList();

                if (!visibleMsgs.Any()) continue;

                var lastMsg = visibleMsgs.Last();
                string preview = lastMsg.Text ?? "";
                if (preview.Length > 70) preview = preview.Substring(0, 70) + "...";

                DateTime lastLocal = (lastMsg.CreatedAt != default(DateTime) ? lastMsg.CreatedAt : c.LastActivityAt).ToLocalTime();

                list.Add(new
                {
                    c.ConversationId,
                    c.Channel,
                    c.ChannelAccountId,
                    c.ExternalUserId,
                    c.UserId,
                    c.CustomerName,
                    c.CustomerUsername,
                    c.IsAdminTakeover,
                    c.AssignedAdminName,
                    c.NeedsAdminAttention,
                    c.UnreadByAdminCount,
                    c.LastDeliveryError,
                    MessageCount = visibleMsgs.Count,
                    LastMessagePreview = preview,
                    LastSender = lastMsg.Sender ?? "",
                    LastTime = lastLocal.ToString("HH:mm dd/MM")
                });
            }

            return list;
        }

        public static object GetConversationDetailForAdmin(string conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return null;
            string cleanId = conversationId.Trim();

            lock (_sync)
            {
                var col = GetCollection();
                var conv = col.Find(c => c.ConversationId == cleanId).FirstOrDefault();
                if (conv == null) return null;

                var visibleMsgs = (conv.Messages ?? new List<ChatMessageRecord>())
                    .Where(m => m.Id > conv.AdminClearedBeforeId)
                    .OrderBy(m => m.Id)
                    .ToList();

                if (!visibleMsgs.Any()) return null;

                if (conv.UnreadByAdminCount != 0)
                {
                    conv.UnreadByAdminCount = 0;
                    SaveConversation(col, conv);
                }

                return new
                {
                    conv.ConversationId,
                    conv.Channel,
                    conv.ChannelAccountId,
                    conv.ExternalUserId,
                    conv.UserId,
                    conv.CustomerName,
                    conv.CustomerUsername,
                    conv.IsAdminTakeover,
                    conv.AssignedAdminName,
                    conv.NeedsAdminAttention,
                    conv.LastDeliveryError,
                    Messages = visibleMsgs.Select(m => new
                    {
                        m.Id,
                        m.Sender,
                        m.SenderName,
                        m.Text,
                        m.ImageUrl,
                        m.Timestamp,
                        m.NeedsAdminContact,
                        m.BookingProposal
                    }).ToList()
                };
            }
        }

        public static bool SetAdminTakeover(string conversationId, bool takeover, string adminName)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return false;
            string cleanId = conversationId.Trim();
            string cleanAdmin = string.IsNullOrWhiteSpace(adminName) ? "Admin Hama Studio" : adminName.Trim();

            ChatConversation conv;
            bool changed;

            lock (_sync)
            {
                var col = GetCollection();
                conv = col.Find(c => c.ConversationId == cleanId).FirstOrDefault();
                if (conv == null) return false;

                changed = conv.IsAdminTakeover != takeover;
                conv.IsAdminTakeover = takeover;
                conv.AssignedAdminName = takeover ? cleanAdmin : "";
                if (takeover)
                {
                    conv.NeedsAdminAttention = false;
                    conv.UnreadByAdminCount = 0;
                }
                SaveConversation(col, conv);
            }

            if (changed)
            {
                string notice = takeover
                    ? $"Admin {cleanAdmin} đã tham gia cuộc trò chuyện để hỗ trợ bạn trực tiếp."
                    : "Admin đã kết thúc hỗ trợ trực tiếp và chuyển lại cho Trợ lý AI Hama Studio.";
                AppendMessage(conv, "system", "Hệ thống", notice);
            }

            return true;
        }

        public static ChatMessageRecord SendAdminReply(string conversationId, string adminName, string messageText, string imageUrl = null)
        {
            if (string.IsNullOrWhiteSpace(conversationId) ||
                (string.IsNullOrWhiteSpace(messageText) && string.IsNullOrWhiteSpace(imageUrl))) return null;
            string cleanId = conversationId.Trim();
            string cleanAdmin = string.IsNullOrWhiteSpace(adminName) ? "Admin Hama Studio" : adminName.Trim();

            ChatConversation conv;
            bool needTakeoverNotice = false;

            lock (_sync)
            {
                var col = GetCollection();
                conv = col.Find(c => c.ConversationId == cleanId).FirstOrDefault();
                if (conv == null) return null;

                if (!conv.IsAdminTakeover)
                {
                    conv.IsAdminTakeover = true;
                    conv.AssignedAdminName = cleanAdmin;
                    needTakeoverNotice = true;
                }
                else if (string.IsNullOrEmpty(conv.AssignedAdminName))
                {
                    conv.AssignedAdminName = cleanAdmin;
                }
                conv.NeedsAdminAttention = false;
                conv.UnreadByAdminCount = 0;
                SaveConversation(col, conv);
            }

            if (needTakeoverNotice)
            {
                AppendMessage(conv, "system", "Hệ thống", $"Admin {cleanAdmin} đã tham gia cuộc trò chuyện để hỗ trợ bạn trực tiếp.");
            }

            return AppendMessage(conv, "admin", "Admin " + cleanAdmin, (messageText ?? "").Trim(), false, null, null, null, null, imageUrl);
        }

        /// <summary>
        /// Xóa lịch sử cuộc trò chuyện CHỈ ở phía Admin (lịch sử phía khách hàng vẫn được giữ nguyên).
        /// </summary>
        public static bool ClearForAdmin(string conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return false;
            string cleanId = conversationId.Trim();

            lock (_sync)
            {
                var col = GetCollection();
                var conv = col.Find(c => c.ConversationId == cleanId).FirstOrDefault();
                if (conv == null) return false;

                long latestId = (conv.Messages != null && conv.Messages.Count > 0)
                    ? Math.Max(conv.NextMessageId, conv.Messages.Max(m => m.Id))
                    : conv.NextMessageId;

                conv.AdminClearedBeforeId = latestId;
                conv.UnreadByAdminCount = 0;
                conv.NeedsAdminAttention = false;
                // Trả lại chế độ AI âm thầm (không chèn tin nhắn hệ thống để tránh làm thay đổi khung chat khách)
                conv.IsAdminTakeover = false;
                conv.AssignedAdminName = "";

                SaveConversation(col, conv);
                return true;
            }
        }

        /// <summary>
        /// Xóa lịch sử cuộc trò chuyện CHỈ ở phía khách hàng (lịch sử phía Admin vẫn được giữ nguyên).
        /// </summary>
        public static long ClearForUser(SessionFacade session)
        {
            if (session == null) return 0;

            string convId = session["HamaChatConvId"] as string;
            bool isAdmin = session["IsAdmin"] is bool flag && flag;
            if (!isAdmin && session["UserId"] != null)
            {
                convId = "user_" + (int)session["UserId"];
            }
            if (string.IsNullOrEmpty(convId)) return 0;

            lock (_sync)
            {
                var col = GetCollection();
                var conv = col.Find(c => c.ConversationId == convId).FirstOrDefault();
                if (conv == null) return 0;

                long latestId = (conv.Messages != null && conv.Messages.Count > 0)
                    ? Math.Max(conv.NextMessageId, conv.Messages.Max(m => m.Id))
                    : conv.NextMessageId;

                conv.UserClearedBeforeId = latestId;
                conv.AiState = new ChatAiState();
                SaveConversation(col, conv);
                return latestId;
            }
        }

        public static ChatAiState GetAiState(ChatConversation conv)
        {
            if (conv == null) return new ChatAiState();
            lock (_sync)
            {
                return conv.AiState ?? new ChatAiState();
            }
        }

        public static void SaveAiState(ChatConversation conv, ChatAiState aiState)
        {
            if (conv == null || string.IsNullOrWhiteSpace(conv.ConversationId)) return;
            lock (_sync)
            {
                var col = GetCollection();
                var fresh = col.Find(c => c.ConversationId == conv.ConversationId).FirstOrDefault() ?? conv;
                fresh.AiState = aiState ?? new ChatAiState();
                SaveConversation(col, fresh);
                conv.AiState = fresh.AiState;
            }
        }

        public static List<ChatMessageRecord> GetRecentHistoryForAi(ChatConversation conv, int maxMessages = 16)
        {
            if (conv == null || conv.Messages == null) return new List<ChatMessageRecord>();
            lock (_sync)
            {
                long floorId = string.Equals(conv.Channel, "facebook", StringComparison.OrdinalIgnoreCase)
                    ? conv.AdminClearedBeforeId
                    : conv.UserClearedBeforeId;

                var list = conv.Messages
                    .Where(m => m.Id > floorId && (m.Sender == "user" || m.Sender == "ai" || m.Sender == "admin"))
                    .OrderBy(m => m.Id)
                    .ToList();

                if (list.Count > maxMessages)
                {
                    list = list.Skip(list.Count - maxMessages).ToList();
                }
                return list;
            }
        }
    }
}
