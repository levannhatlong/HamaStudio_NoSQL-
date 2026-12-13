using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace HamaStudio.Models
{
    /// <summary>
    /// Lưu cấu hình kết nối kênh Facebook Messenger (áp dụng theo mô hình ChannelAccount của GoDine).
    /// </summary>
    public class FacebookChannelAccount
    {
        [BsonId]
        public ObjectId Id { get; set; }

        public string Channel { get; set; } = "facebook";
        public string PageId { get; set; } = "";
        public string PageName { get; set; } = "";
        public string PageAccessToken { get; set; } = "";
        public string AppId { get; set; } = "";
        public string AppSecret { get; set; } = "";
        public string VerifyToken { get; set; } = "";
        public string GraphBaseUrl { get; set; } = "https://graph.facebook.com/v21.0";
        public bool AutoAiReply { get; set; } = true;
        public bool IsConnected { get; set; } = false;
        public bool IsWebhookSubscribed { get; set; } = false;
        public string ConnectionMode { get; set; } = "token"; // "token" | "oauth"
        public string LastError { get; set; } = "";
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }
}
