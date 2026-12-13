using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web;

namespace HamaStudio.Helpers
{
    public class ChatMessageRecord
    {
        public long Id { get; set; }
        public string Sender { get; set; } // "user" | "ai" | "admin" | "system"
        public string SenderName { get; set; }
        public string Text { get; set; }
        public string Timestamp { get; set; }
        public DateTime CreatedAt { get; set; }
        public string ExternalMessageId { get; set; }
        public bool NeedsAdminContact { get; set; }
        public AdminContactInfo ContactInfo { get; set; }
        public List<ChatQuickLink> QuickLinks { get; set; }
        public ChatBookingProposal BookingProposal { get; set; }
    }

    public class ChatConversation
    {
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
        public DateTime CreatedAt { get; set; }
        public DateTime LastActivityAt { get; set; }
        public List<ChatMessageRecord> Messages { get; set; } = new List<ChatMessageRecord>();
    }

    /// <summary>
    /// Lưu lịch sử hội thoại tạm thời trong RAM (bộ nhớ tạm) cho tới khi khách đăng xuất hoặc làm mới.
    /// Cho phép Admin theo dõi toàn bộ cuộc trò chuyện và can thiệp trả lời thủ công trực tiếp.
    /// </summary>
    public static class ChatSessionStore
    {
        private static readonly ConcurrentDictionary<string, ChatConversation> _conversations =
            new ConcurrentDictionary<string, ChatConversation>(StringComparer.OrdinalIgnoreCase);

        private static long _messageSeq = 0;

        private static long NextMessageId()
        {
            return Interlocked.Increment(ref _messageSeq);
        }

        public static string ResolveConversationId(HttpSessionStateBase session)
        {
            if (session == null) return "guest_default";

            bool isAdmin = session["IsAdmin"] is bool flag && flag;
            if (!isAdmin && session["UserId"] != null)
            {
                int userId = (int)session["UserId"];
                string userKey = "user_" + userId;

                // Nếu trước khi đăng nhập khách đã chat ở dạng guest, hợp nhất sang phiên user
                string oldGuestKey = session["HamaChatConvId"] as string;
                if (!string.IsNullOrEmpty(oldGuestKey) &&
                    oldGuestKey.StartsWith("guest_") &&
                    oldGuestKey != userKey &&
                    _conversations.TryRemove(oldGuestKey, out var guestConv))
                {
                    var userConv = GetOrCreate(session, userKey);
                    lock (userConv)
                    {
                        if (!userConv.Messages.Any() && guestConv.Messages.Any())
                        {
                            userConv.Messages.AddRange(guestConv.Messages);
                            userConv.LastActivityAt = guestConv.LastActivityAt;
                            userConv.IsAdminTakeover = guestConv.IsAdminTakeover;
                            userConv.AssignedAdminName = guestConv.AssignedAdminName;
                            userConv.NeedsAdminAttention = guestConv.NeedsAdminAttention;
                            userConv.UnreadByAdminCount = guestConv.UnreadByAdminCount;
                        }
                    }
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

        public static ChatConversation GetOrCreate(HttpSessionStateBase session, string explicitId = null)
        {
            string convId = explicitId ?? ResolveConversationId(session);
            bool isAdmin = session != null && session["IsAdmin"] is bool flag && flag;
            int? userId = (!isAdmin && session != null && session["UserId"] != null) ? (int?)session["UserId"] : null;
            string fullName = (!isAdmin && session != null) ? (session["FullName"] as string) : null;
            string username = (!isAdmin && session != null) ? (session["Username"] as string) : null;

            string displayName = !string.IsNullOrWhiteSpace(fullName)
                ? fullName.Trim()
                : (!string.IsNullOrWhiteSpace(username) ? username.Trim() : ("Khách #" + convId.Substring(Math.Max(0, convId.Length - 4)).ToUpper()));

            var conv = _conversations.GetOrAdd(convId, id => new ChatConversation
            {
                ConversationId = id,
                UserId = userId,
                CustomerName = displayName,
                CustomerUsername = username ?? "",
                CreatedAt = DateTime.Now,
                LastActivityAt = DateTime.Now
            });

            lock (conv)
            {
                if (userId.HasValue)
                {
                    conv.UserId = userId;
                    if (!string.IsNullOrWhiteSpace(fullName)) conv.CustomerName = fullName.Trim();
                    if (!string.IsNullOrWhiteSpace(username)) conv.CustomerUsername = username.Trim();
                }
            }

            return conv;
        }

        public static ChatConversation GetOrCreateFacebookConversation(string pageId, string psid, string displayName = null)
        {
            string cleanPageId = (pageId ?? "").Trim();
            string cleanPsid = (psid ?? "").Trim();
            string convId = "fb_" + cleanPageId + "_" + cleanPsid;
            string tail = cleanPsid.Length > 4 ? cleanPsid.Substring(cleanPsid.Length - 4) : cleanPsid;
            string fallbackName = "Facebook #" + tail;

            var conv = _conversations.GetOrAdd(convId, id => new ChatConversation
            {
                ConversationId = id,
                Channel = "facebook",
                ChannelAccountId = cleanPageId,
                ExternalUserId = cleanPsid,
                CustomerName = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : fallbackName,
                CustomerUsername = "Messenger",
                CreatedAt = DateTime.Now,
                LastActivityAt = DateTime.Now
            });

            lock (conv)
            {
                conv.Channel = "facebook";
                conv.ChannelAccountId = cleanPageId;
                conv.ExternalUserId = cleanPsid;
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    conv.CustomerName = displayName.Trim();
                }
            }

            return conv;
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
            _conversations.TryGetValue(conversationId.Trim(), out var conv);
            return conv;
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
            string externalMessageId = null)
        {
            if (conv == null) return null;

            var now = DateTime.Now;
            var msg = new ChatMessageRecord
            {
                Id = NextMessageId(),
                Sender = sender,
                SenderName = senderName,
                Text = text,
                CreatedAt = now,
                Timestamp = now.ToString("HH:mm"),
                ExternalMessageId = externalMessageId,
                NeedsAdminContact = needsAdminContact,
                ContactInfo = contactInfo,
                QuickLinks = quickLinks,
                BookingProposal = bookingProposal
            };

            lock (conv)
            {
                conv.Messages.Add(msg);
                // Giới hạn tối đa 150 tin nhắn trong bộ nhớ tạm cho mỗi phiên
                if (conv.Messages.Count > 150)
                {
                    conv.Messages.RemoveRange(0, conv.Messages.Count - 150);
                }

                conv.LastActivityAt = now;
                if (sender == "user")
                {
                    conv.UnreadByAdminCount++;
                }
                else if (sender == "ai" && needsAdminContact)
                {
                    conv.NeedsAdminAttention = true;
                }
                else if (sender == "admin")
                {
                    conv.UnreadByAdminCount = 0;
                    conv.NeedsAdminAttention = false;
                }
            }

            return msg;
        }

        public static List<ChatMessageRecord> GetMessagesAfter(ChatConversation conv, long afterId)
        {
            if (conv == null) return new List<ChatMessageRecord>();
            lock (conv)
            {
                return conv.Messages.Where(m => m.Id > afterId).ToList();
            }
        }

        public static List<object> GetAllSummariesForAdmin()
        {
            // Tự dọn các phiên khách vãng lai không hoạt động quá 12 giờ
            var cutoff = DateTime.Now.AddHours(-12);
            foreach (var kv in _conversations.ToList())
            {
                if (!kv.Value.UserId.HasValue && kv.Value.LastActivityAt < cutoff)
                {
                    _conversations.TryRemove(kv.Key, out _);
                }
            }

            var list = new List<object>();
            var ordered = _conversations.Values
                .Where(c =>
                {
                    lock (c) { return c.Messages.Count > 0; }
                })
                .OrderByDescending(c => c.LastActivityAt)
                .ToList();

            foreach (var c in ordered)
            {
                lock (c)
                {
                    var lastMsg = c.Messages.LastOrDefault();
                    string preview = lastMsg != null ? (lastMsg.Text ?? "") : "";
                    if (preview.Length > 70) preview = preview.Substring(0, 70) + "...";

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
                        MessageCount = c.Messages.Count,
                        LastMessagePreview = preview,
                        LastSender = lastMsg != null ? lastMsg.Sender : "",
                        LastTime = c.LastActivityAt.ToString("HH:mm dd/MM")
                    });
                }
            }

            return list;
        }

        public static object GetConversationDetailForAdmin(string conversationId)
        {
            var conv = GetById(conversationId);
            if (conv == null) return null;

            lock (conv)
            {
                conv.UnreadByAdminCount = 0;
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
                    Messages = conv.Messages.Select(m => new
                    {
                        m.Id,
                        m.Sender,
                        m.SenderName,
                        m.Text,
                        m.Timestamp,
                        m.NeedsAdminContact,
                        m.BookingProposal
                    }).ToList()
                };
            }
        }

        public static bool SetAdminTakeover(string conversationId, bool takeover, string adminName)
        {
            var conv = GetById(conversationId);
            if (conv == null) return false;

            bool changed;
            lock (conv)
            {
                changed = conv.IsAdminTakeover != takeover;
                conv.IsAdminTakeover = takeover;
                conv.AssignedAdminName = takeover ? (string.IsNullOrWhiteSpace(adminName) ? "Admin Hama Studio" : adminName.Trim()) : "";
                if (takeover)
                {
                    conv.NeedsAdminAttention = false;
                    conv.UnreadByAdminCount = 0;
                }
            }

            if (changed)
            {
                string notice = takeover
                    ? $"Admin {(string.IsNullOrWhiteSpace(adminName) ? "Hama Studio" : adminName.Trim())} đã tham gia cuộc trò chuyện để hỗ trợ bạn trực tiếp."
                    : "Admin đã kết thúc hỗ trợ trực tiếp và chuyển lại cho Trợ lý AI Hama Studio.";
                AppendMessage(conv, "system", "Hệ thống", notice);
            }

            return true;
        }

        public static ChatMessageRecord SendAdminReply(string conversationId, string adminName, string messageText)
        {
            var conv = GetById(conversationId);
            if (conv == null || string.IsNullOrWhiteSpace(messageText)) return null;

            string cleanAdmin = string.IsNullOrWhiteSpace(adminName) ? "Admin Hama Studio" : adminName.Trim();
            bool needTakeoverNotice = false;

            lock (conv)
            {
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
            }

            if (needTakeoverNotice)
            {
                AppendMessage(conv, "system", "Hệ thống", $"Admin {cleanAdmin} đã tham gia cuộc trò chuyện để hỗ trợ bạn trực tiếp.");
            }

            return AppendMessage(conv, "admin", "Admin " + cleanAdmin, messageText.Trim());
        }

        public static bool RemoveConversation(string conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId)) return false;
            return _conversations.TryRemove(conversationId.Trim(), out _);
        }

        public static void ClearForSession(HttpSessionStateBase session)
        {
            if (session == null) return;
            string convId = session["HamaChatConvId"] as string;
            if (!string.IsNullOrEmpty(convId))
            {
                _conversations.TryRemove(convId, out _);
            }

            bool isAdmin = session["IsAdmin"] is bool flag && flag;
            if (!isAdmin && session["UserId"] != null)
            {
                string userKey = "user_" + (int)session["UserId"];
                _conversations.TryRemove(userKey, out _);
            }
        }
    }
}
