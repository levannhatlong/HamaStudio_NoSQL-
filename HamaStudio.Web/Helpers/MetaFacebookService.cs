using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HamaStudio.Models;
using MongoDB.Driver;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HamaStudio.Helpers
{
    public class MetaGraphOpResult
    {
        public bool Success { get; set; }
        public string PageId { get; set; }
        public string PageName { get; set; }
        public bool IsWebhookSubscribed { get; set; }
        public string ExternalMessageId { get; set; }
        public string Error { get; set; }
    }

    public class MetaOAuthPageItem
    {
        public string PageId { get; set; }
        public string PageName { get; set; }
        public string AccessToken { get; set; }
    }

    public class MetaOAuthExchangeResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<MetaOAuthPageItem> Pages { get; set; } = new List<MetaOAuthPageItem>();
    }

    /// <summary>
    /// Dịch vụ kết nối Facebook Messenger (Meta Graph API + Webhook + OAuth),
    /// áp dụng theo thiết kế của GoDine (in-meta, out-send, meta-setup-for-bd).
    /// </summary>
    public static class MetaFacebookService
    {
        public const string DefaultGraphBaseUrl = "https://graph.facebook.com/v21.0";
        public const string DefaultVerifyToken = "hamastudio_meta_verify";

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        static MetaFacebookService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
        }

        public static FacebookChannelAccount GetEffectiveConfig(MongoDBContext db)
        {
            FacebookChannelAccount stored = null;
            if (db != null)
            {
                stored = db.ChannelAccounts.Find(c => c.Channel == "facebook").FirstOrDefault();
            }

            var cfg = stored ?? new FacebookChannelAccount { Channel = "facebook" };

            string envAppId = EnvConfig.Get("META_APP_ID", "MetaAppId");
            string envSecret = EnvConfig.Get("META_APP_SECRET", "MetaAppSecret");
            string envVerify = EnvConfig.Get("META_VERIFY_TOKEN", "MetaVerifyToken");
            string envGraph = EnvConfig.Get("META_GRAPH_BASE_URL", "MetaGraphBaseUrl");

            if (string.IsNullOrWhiteSpace(cfg.AppId) && !string.IsNullOrWhiteSpace(envAppId))
                cfg.AppId = envAppId;

            if (string.IsNullOrWhiteSpace(cfg.AppSecret) && !string.IsNullOrWhiteSpace(envSecret))
                cfg.AppSecret = envSecret;

            if (string.IsNullOrWhiteSpace(cfg.VerifyToken))
                cfg.VerifyToken = !string.IsNullOrWhiteSpace(envVerify) ? envVerify : DefaultVerifyToken;

            if (string.IsNullOrWhiteSpace(cfg.GraphBaseUrl))
                cfg.GraphBaseUrl = !string.IsNullOrWhiteSpace(envGraph) ? envGraph.TrimEnd('/') : DefaultGraphBaseUrl;
            else
                cfg.GraphBaseUrl = cfg.GraphBaseUrl.TrimEnd('/');

            // Fallback từ META_PAGE_TOKENS & SEED_CHANNEL_ACCOUNTS giống GoDine
            var envTokens = ParseEnvPageTokens();
            if (string.IsNullOrWhiteSpace(cfg.PageId) || string.IsNullOrWhiteSpace(cfg.PageAccessToken))
            {
                var seedAcc = TryReadFacebookSeedAccount();
                if (string.IsNullOrWhiteSpace(cfg.PageId) && seedAcc != null)
                {
                    cfg.PageId = seedAcc.Item1;
                    if (string.IsNullOrWhiteSpace(cfg.PageName)) cfg.PageName = seedAcc.Item2;
                }

                if (string.IsNullOrWhiteSpace(cfg.PageId) && envTokens.Count > 0)
                {
                    foreach (var kv in envTokens)
                    {
                        cfg.PageId = kv.Key;
                        break;
                    }
                }

                if (!string.IsNullOrWhiteSpace(cfg.PageId) &&
                    string.IsNullOrWhiteSpace(cfg.PageAccessToken) &&
                    envTokens.TryGetValue(cfg.PageId, out string tok))
                {
                    cfg.PageAccessToken = tok;
                    cfg.IsConnected = true;
                }
            }

            return cfg;
        }

        public static Dictionary<string, string> ParseEnvPageTokens()
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string raw = EnvConfig.Get("META_PAGE_TOKENS", "MetaPageTokens");
            if (string.IsNullOrWhiteSpace(raw)) return dict;
            try
            {
                var obj = JObject.Parse(raw);
                foreach (var prop in obj.Properties())
                {
                    string key = (prop.Name ?? "").Trim();
                    string val = (prop.Value?.ToString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
                    {
                        dict[key] = val;
                    }
                }
            }
            catch { }
            return dict;
        }

        private static Tuple<string, string> TryReadFacebookSeedAccount()
        {
            string raw = EnvConfig.Get("SEED_CHANNEL_ACCOUNTS", "SeedChannelAccounts");
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                var arr = JArray.Parse(raw);
                foreach (var item in arr)
                {
                    if (string.Equals(item["channel"]?.ToString(), "facebook", StringComparison.OrdinalIgnoreCase))
                    {
                        string id = (item["account_id"]?.ToString() ?? "").Trim();
                        string name = (item["display_name"]?.ToString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(id)) return Tuple.Create(id, name);
                    }
                }
            }
            catch { }
            return null;
        }

        public static string ResolvePageToken(FacebookChannelAccount cfg, string pageId)
        {
            string targetId = (pageId ?? "").Trim();
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.PageAccessToken))
            {
                if (string.IsNullOrEmpty(targetId) || string.Equals(cfg.PageId, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    return cfg.PageAccessToken.Trim();
                }
            }

            var envTokens = ParseEnvPageTokens();
            if (!string.IsNullOrEmpty(targetId) && envTokens.TryGetValue(targetId, out string tok))
            {
                return tok;
            }
            return "";
        }

        public static string MaskSecret(string secret)
        {
            if (string.IsNullOrWhiteSpace(secret)) return "";
            string s = secret.Trim();
            if (s.Length <= 6) return new string('•', s.Length);
            return "••••••" + s.Substring(s.Length - 4);
        }

        public static bool VerifyHubSignature256(byte[] rawBody, string signatureHeader, string appSecret)
        {
            if (rawBody == null || string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrWhiteSpace(appSecret))
                return false;

            var match = Regex.Match(signatureHeader.Trim(), "^sha256=([a-fA-F0-9]{64})$");
            if (!match.Success) return false;

            byte[] provided = HexToBytes(match.Groups[1].Value);
            if (provided == null) return false;

            using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(appSecret)))
            {
                byte[] expected = hmac.ComputeHash(rawBody);
                return FixedTimeEquals(provided, expected);
            }
        }

        private static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return null;
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return bytes;
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }

        public static async Task<MetaGraphOpResult> TestConnectionAsync(
            string pageId,
            string pageToken,
            string graphBaseUrl,
            string appId = null,
            string appSecret = null,
            string existingPageName = null)
        {
            string cleanPageId = (pageId ?? "").Trim();
            string cleanToken = (pageToken ?? "").Trim();
            string baseUrl = string.IsNullOrWhiteSpace(graphBaseUrl) ? DefaultGraphBaseUrl : graphBaseUrl.TrimEnd('/');

            if (string.IsNullOrEmpty(cleanPageId) || string.IsNullOrEmpty(cleanToken))
            {
                return new MetaGraphOpResult { Success = false, Error = "Thiếu Page ID hoặc Page Access Token." };
            }

            try
            {
                string resolvedId = cleanPageId;
                string resolvedName = (existingPageName ?? "").Trim();
                bool verified = false;
                string primaryError = null;

                // 1. Thử lấy thông tin Page trực tiếp (cần quyền pages_read_engagement nếu có)
                var pageReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/{Uri.EscapeDataString(cleanPageId)}?fields=id,name");
                pageReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cleanToken);
                var pageResp = await _http.SendAsync(pageReq);
                string pageBody = await pageResp.Content.ReadAsStringAsync();

                if (pageResp.IsSuccessStatusCode)
                {
                    var pageJson = JObject.Parse(pageBody);
                    resolvedId = pageJson["id"]?.ToString() ?? cleanPageId;
                    resolvedName = pageJson["name"]?.ToString() ?? resolvedName;
                    verified = true;
                }
                else
                {
                    primaryError = FormatGraphError((int)pageResp.StatusCode, pageBody);

                    // 1b. Dự phòng bằng /debug_token cho Page Access Token chỉ có quyền pages_messaging (mặc định từ Messenger API Setup)
                    string cleanAppId = (appId ?? "").Trim();
                    string cleanAppSecret = (appSecret ?? "").Trim();
                    if (!string.IsNullOrEmpty(cleanAppId) && !string.IsNullOrEmpty(cleanAppSecret))
                    {
                        string debugUrl = $"{baseUrl}/debug_token?input_token={Uri.EscapeDataString(cleanToken)}&access_token={Uri.EscapeDataString(cleanAppId + "|" + cleanAppSecret)}";
                        var debugResp = await _http.GetAsync(debugUrl);
                        string debugBody = await debugResp.Content.ReadAsStringAsync();
                        if (debugResp.IsSuccessStatusCode)
                        {
                            var dbgData = JObject.Parse(debugBody)["data"] as JObject;
                            bool isValid = dbgData?["is_valid"]?.Value<bool>() ?? false;
                            string tokenType = (dbgData?["type"]?.ToString() ?? "").Trim();
                            string profileId = (dbgData?["profile_id"]?.ToString() ?? "").Trim();
                            string appName = (dbgData?["application"]?.ToString() ?? "").Trim();
                            var scopes = (dbgData?["scopes"] as JArray)?.Select(s => s.ToString()).ToList() ?? new List<string>();

                            if (isValid && string.Equals(tokenType, "PAGE", StringComparison.OrdinalIgnoreCase))
                            {
                                if (!string.IsNullOrEmpty(profileId) && !string.Equals(profileId, cleanPageId, StringComparison.OrdinalIgnoreCase))
                                {
                                    return new MetaGraphOpResult
                                    {
                                        Success = false,
                                        Error = $"Page Access Token thuộc về Page ID {profileId}, không khớp với Page ID bạn nhập ({cleanPageId})."
                                    };
                                }

                                if (!scopes.Any(s => string.Equals(s, "pages_messaging", StringComparison.OrdinalIgnoreCase)))
                                {
                                    return new MetaGraphOpResult
                                    {
                                        Success = false,
                                        Error = "Token hợp lệ nhưng chưa có quyền 'pages_messaging' để gửi/nhận tin nhắn Messenger."
                                    };
                                }

                                if (!string.IsNullOrEmpty(profileId)) resolvedId = profileId;
                                if (string.IsNullOrWhiteSpace(resolvedName))
                                {
                                    resolvedName = !string.IsNullOrWhiteSpace(appName)
                                        ? $"{appName} (Page #{resolvedId})"
                                        : $"Fanpage #{resolvedId}";
                                }
                                verified = true;
                            }
                        }
                    }
                }

                if (!verified)
                {
                    return new MetaGraphOpResult
                    {
                        Success = false,
                        Error = primaryError ?? "Không thể xác thực Page Access Token với Meta Graph API."
                    };
                }

                // 2. Kiểm tra trạng thái subscribed_apps (không bắt buộc thành công nếu thiếu quyền, nhưng báo rõ)
                bool subscribed = false;
                try
                {
                    var subReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/{Uri.EscapeDataString(resolvedId)}/subscribed_apps");
                    subReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cleanToken);
                    var subResp = await _http.SendAsync(subReq);
                    if (subResp.IsSuccessStatusCode)
                    {
                        var subJson = JObject.Parse(await subResp.Content.ReadAsStringAsync());
                        var arr = subJson["data"] as JArray;
                        if (arr != null && arr.Count > 0)
                        {
                            foreach (var app in arr)
                            {
                                var fields = app["subscribed_fields"] as JArray;
                                if (fields != null)
                                {
                                    foreach (var f in fields)
                                    {
                                        if (string.Equals(f.ToString(), "messages", StringComparison.OrdinalIgnoreCase))
                                        {
                                            subscribed = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }

                return new MetaGraphOpResult
                {
                    Success = true,
                    PageId = resolvedId,
                    PageName = resolvedName,
                    IsWebhookSubscribed = subscribed
                };
            }
            catch (Exception ex)
            {
                return new MetaGraphOpResult { Success = false, Error = "network_error: " + ex.Message };
            }
        }

        public static async Task<MetaGraphOpResult> SubscribeWebhookAsync(string pageId, string pageToken, string graphBaseUrl)
        {
            string cleanPageId = (pageId ?? "").Trim();
            string cleanToken = (pageToken ?? "").Trim();
            string baseUrl = string.IsNullOrWhiteSpace(graphBaseUrl) ? DefaultGraphBaseUrl : graphBaseUrl.TrimEnd('/');

            if (string.IsNullOrEmpty(cleanPageId) || string.IsNullOrEmpty(cleanToken))
            {
                return new MetaGraphOpResult { Success = false, Error = "Thiếu Page ID hoặc Page Access Token." };
            }

            try
            {
                var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"{baseUrl}/{Uri.EscapeDataString(cleanPageId)}/subscribed_apps?subscribed_fields=messages,messaging_postbacks");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cleanToken);

                var resp = await _http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                {
                    return new MetaGraphOpResult
                    {
                        Success = false,
                        Error = FormatGraphError((int)resp.StatusCode, body)
                    };
                }

                bool ok = true;
                try
                {
                    var j = JObject.Parse(body);
                    if (j["success"] != null) ok = j["success"].Value<bool>();
                }
                catch { }

                return new MetaGraphOpResult
                {
                    Success = ok,
                    PageId = cleanPageId,
                    IsWebhookSubscribed = ok,
                    Error = ok ? null : "Meta không xác nhận subscribed_apps."
                };
            }
            catch (Exception ex)
            {
                return new MetaGraphOpResult { Success = false, Error = "network_error: " + ex.Message };
            }
        }

        public static async Task<MetaGraphOpResult> SendMessengerTextAsync(MongoDBContext db, string pageId, string psid, string text)
        {
            if (string.IsNullOrWhiteSpace(psid))
                return new MetaGraphOpResult { Success = false, Error = "missing_recipient_psid" };
            if (string.IsNullOrWhiteSpace(text))
                return new MetaGraphOpResult { Success = false, Error = "empty_message" };

            var cfg = GetEffectiveConfig(db);
            string token = ResolvePageToken(cfg, pageId);
            if (string.IsNullOrEmpty(token))
                return new MetaGraphOpResult { Success = false, Error = "no_page_token: " + pageId };

            string baseUrl = string.IsNullOrWhiteSpace(cfg.GraphBaseUrl) ? DefaultGraphBaseUrl : cfg.GraphBaseUrl.TrimEnd('/');

            try
            {
                var payload = new
                {
                    recipient = new { id = psid.Trim() },
                    messaging_type = "RESPONSE",
                    message = new { text = text.Trim() }
                };

                var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/me/messages");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");

                var resp = await _http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (resp.IsSuccessStatusCode)
                {
                    string mid = null;
                    try { mid = JObject.Parse(body)["message_id"]?.ToString(); } catch { }
                    return new MetaGraphOpResult { Success = true, ExternalMessageId = mid };
                }

                return new MetaGraphOpResult
                {
                    Success = false,
                    Error = FormatGraphError((int)resp.StatusCode, body)
                };
            }
            catch (Exception ex)
            {
                return new MetaGraphOpResult { Success = false, Error = "network_error: " + ex.Message };
            }
        }

        public static async Task<string> FetchSenderNameAsync(string psid, string pageToken, string graphBaseUrl)
        {
            if (string.IsNullOrWhiteSpace(psid) || string.IsNullOrWhiteSpace(pageToken)) return null;
            string baseUrl = string.IsNullOrWhiteSpace(graphBaseUrl) ? DefaultGraphBaseUrl : graphBaseUrl.TrimEnd('/');

            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/{Uri.EscapeDataString(psid.Trim())}?fields=name,first_name,last_name");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pageToken.Trim());
                var resp = await _http.SendAsync(req);
                if (!resp.IsSuccessStatusCode) return null;

                var j = JObject.Parse(await resp.Content.ReadAsStringAsync());
                string name = j["name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();

                string combined = ((j["first_name"]?.ToString() ?? "") + " " + (j["last_name"]?.ToString() ?? "")).Trim();
                return string.IsNullOrWhiteSpace(combined) ? null : combined;
            }
            catch
            {
                return null;
            }
        }

        public static string BuildOAuthUrl(string appId, string redirectUri, string state)
        {
            return "https://www.facebook.com/v21.0/dialog/oauth"
                + "?client_id=" + Uri.EscapeDataString((appId ?? "").Trim())
                + "&redirect_uri=" + Uri.EscapeDataString((redirectUri ?? "").Trim())
                + "&state=" + Uri.EscapeDataString((state ?? "").Trim())
                + "&scope=" + Uri.EscapeDataString("pages_show_list,pages_messaging,pages_manage_metadata")
                + "&response_type=code";
        }

        public static async Task<MetaOAuthExchangeResult> ExchangeOAuthCodeForPagesAsync(
            string appId,
            string appSecret,
            string redirectUri,
            string code,
            string graphBaseUrl)
        {
            string baseUrl = string.IsNullOrWhiteSpace(graphBaseUrl) ? DefaultGraphBaseUrl : graphBaseUrl.TrimEnd('/');
            try
            {
                string tokenUrl = $"{baseUrl}/oauth/access_token"
                    + "?client_id=" + Uri.EscapeDataString((appId ?? "").Trim())
                    + "&redirect_uri=" + Uri.EscapeDataString((redirectUri ?? "").Trim())
                    + "&client_secret=" + Uri.EscapeDataString((appSecret ?? "").Trim())
                    + "&code=" + Uri.EscapeDataString((code ?? "").Trim());

                var tokenResp = await _http.GetAsync(tokenUrl);
                string tokenBody = await tokenResp.Content.ReadAsStringAsync();
                if (!tokenResp.IsSuccessStatusCode)
                {
                    return new MetaOAuthExchangeResult
                    {
                        Success = false,
                        Error = FormatGraphError((int)tokenResp.StatusCode, tokenBody)
                    };
                }

                string userToken = JObject.Parse(tokenBody)["access_token"]?.ToString();
                if (string.IsNullOrWhiteSpace(userToken))
                {
                    return new MetaOAuthExchangeResult { Success = false, Error = "Facebook không trả về user access token." };
                }

                // Lấy danh sách Page do user quản lý (GET /me/accounts)
                var accReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/me/accounts?fields=id,name,access_token");
                accReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
                var accResp = await _http.SendAsync(accReq);
                string accBody = await accResp.Content.ReadAsStringAsync();

                if (!accResp.IsSuccessStatusCode)
                {
                    return new MetaOAuthExchangeResult
                    {
                        Success = false,
                        Error = FormatGraphError((int)accResp.StatusCode, accBody)
                    };
                }

                var result = new MetaOAuthExchangeResult { Success = true };
                var arr = JObject.Parse(accBody)["data"] as JArray;
                if (arr != null)
                {
                    foreach (var item in arr)
                    {
                        string pid = item["id"]?.ToString() ?? "";
                        string pname = item["name"]?.ToString() ?? "";
                        string ptok = item["access_token"]?.ToString() ?? "";
                        if (!string.IsNullOrEmpty(pid) && !string.IsNullOrEmpty(ptok))
                        {
                            result.Pages.Add(new MetaOAuthPageItem
                            {
                                PageId = pid,
                                PageName = pname,
                                AccessToken = ptok
                            });
                        }
                    }
                }
                return result;
            }
            catch (Exception ex)
            {
                return new MetaOAuthExchangeResult { Success = false, Error = "network_error: " + ex.Message };
            }
        }

        /// <summary>
        /// Phân loại mã lỗi Meta Graph API theo chuẩn của GoDine out-send.
        /// </summary>
        public static string FormatGraphError(int statusCode, string rawBody)
        {
            int? code = null;
            int? subcode = null;
            string msg = null;

            try
            {
                var obj = JObject.Parse(rawBody);
                var err = obj["error"] as JObject;
                if (err != null)
                {
                    if (err["code"] != null) code = err["code"].Value<int?>();
                    if (err["error_subcode"] != null) subcode = err["error_subcode"].Value<int?>();
                    msg = err["message"]?.ToString();
                }
                if (string.IsNullOrWhiteSpace(msg))
                {
                    msg = obj["error_description"]?.ToString() ?? obj["message"]?.ToString();
                }
            }
            catch
            {
                msg = rawBody;
            }

            if (string.IsNullOrWhiteSpace(msg)) msg = "unknown";
            if (msg.Length > 260) msg = msg.Substring(0, 260);

            string lower = msg.ToLowerInvariant();
            string tag = "";
            if (code == 190 || statusCode == 401 || lower.Contains("access token") || lower.Contains("session has expired") || lower.Contains("invalidoauth"))
                tag = " (token_expired)";
            else if (subcode == 2018001 || (code == 10 && lower.Contains("outside of allowed window")))
                tag = " (outside_24h_window)";
            else if (code == 200 && (lower.Contains("permission") || lower.Contains("pages_messaging")))
                tag = " (missing_permission)";
            else if (subcode == 2534014 || subcode == 2534015 || (code == 100 && lower.Contains("cannot message this user")))
                tag = " (user_not_reachable)";
            else if (statusCode >= 500)
                tag = " (server_error)";

            string codeInfo = code.HasValue ? $" [code {code.Value}{(subcode.HasValue ? ", subcode " + subcode.Value : "")}]" : "";
            return $"graph_{statusCode}{tag}{codeInfo}: {msg}";
        }
    }
}
