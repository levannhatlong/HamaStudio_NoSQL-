using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HamaStudio.Helpers
{
    public class ParsedDateResult
    {
        public bool HasExplicitDateText { get; set; }
        public DateTime? Date { get; set; }
        public string InvalidRawDate { get; set; }
        public string ErrorCode { get; set; }
    }

    /// <summary>
    /// Bộ phân tích tiếng Việt, ngày/giờ, ngân sách và xác nhận theo kiến trúc GoDine.
    /// </summary>
    public static class ChatNlpParsers
    {
        public static readonly string[] OfficialSlots = { "08:00", "10:00", "14:00", "16:00", "19:00" };
        public static readonly int[] OfficialSlotHours = { 8, 10, 14, 16, 19 };

        private static readonly Tuple<int, string[]>[] WeekdayPatterns =
        {
            Tuple.Create(1, new[] { "thu 2", "thu hai", "t2" }), // Monday (DayOfWeek = 1)
            Tuple.Create(2, new[] { "thu 3", "thu ba", "t3" }),
            Tuple.Create(3, new[] { "thu 4", "thu tu", "t4" }),
            Tuple.Create(4, new[] { "thu 5", "thu nam", "t5" }),
            Tuple.Create(5, new[] { "thu 6", "thu sau", "t6" }),
            Tuple.Create(6, new[] { "thu 7", "thu bay", "t7" }),
            Tuple.Create(0, new[] { "chu nhat", "cn" })         // Sunday (DayOfWeek = 0)
        };

        private static readonly HashSet<string> ConfirmEdgeFillers = new HashSet<string>
        {
            "da", "a", "em", "anh", "chi", "ad", "shop", "studio", "ban", "oi",
            "nha", "nhe", "hen", "he", "luon", "di", "nhen", "ne"
        };

        private static readonly HashSet<string> ConfirmNonWords = new HashSet<string>
        {
            "khong", "ko", "k", "chua", "sai", "nham", "sua", "doi", "them", "bot",
            "nhung", "huy", "thoi", "khoan", "tu", "cho", "hoi", "sao", "gi", "nao",
            "dau", "may", "bao"
        };

        private static readonly HashSet<string> ExplicitConfirmations = new HashSet<string>
        {
            "dung", "dung roi", "dung vay", "dung the", "dung het", "dung het roi",
            "chinh xac", "chinh xac roi", "chuan", "chuan roi", "dong y", "xac nhan",
            "chot", "chot don", "chot lich", "ok", "oke", "okay", "okie", "yes",
            "vang", "u", "uk", "ok dung", "ok dung roi", "dung roi ok", "vang ok"
        };

        private static readonly string[] ForbiddenClaims =
        {
            "dat thanh cong",
            "dat lich thanh cong",
            "da xac nhan dat lich",
            "booking thanh cong",
            "giu lich thanh cong"
        };

        public static string NormalizeText(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            string formD = input.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (char ch in formD)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch);
                }
            }
            return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
        }

        public static string NormalizeWithAbbreviations(string rawInput)
        {
            string norm = NormalizeText(rawInput);
            if (string.IsNullOrEmpty(norm)) return "";

            norm = Regex.Replace(norm, @"\b(hnay|h nay)\b", "hom nay");
            norm = Regex.Replace(norm, @"\bngaymai\b", "ngay mai");
            norm = Regex.Replace(norm, @"\b(ko|k|kh|hok|hong)\b", "khong");
            norm = Regex.Replace(norm, @"\bdc\b", "duoc");
            norm = Regex.Replace(norm, @"\bntn\b", "nhu the nao");
            norm = Regex.Replace(norm, @"\b(bn|bnhiu|nhiu)\b", "bao nhieu");
            norm = Regex.Replace(norm, @"\bkyyeu\b", "ky yeu");
            norm = Regex.Replace(norm, @"\bsdt\b", "so dien thoai");
            return Regex.Replace(norm, @"\s+", " ").Trim();
        }

        public static bool HasToken(string foldedText, params string[] keywords)
        {
            if (string.IsNullOrEmpty(foldedText)) return false;
            foreach (var kw in keywords)
            {
                if (string.IsNullOrEmpty(kw)) continue;
                string pattern = @"(?<![a-z0-9])" + Regex.Escape(kw) + @"(?![a-z0-9])";
                if (Regex.IsMatch(foldedText, pattern)) return true;
            }
            return false;
        }

        public static bool ContainsAny(string haystack, params string[] keywords)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            foreach (var kw in keywords)
            {
                if (!string.IsNullOrEmpty(kw) && haystack.Contains(kw)) return true;
            }
            return false;
        }

        public static List<string> TokenizeWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();
            return text
                .Split(new[] { ' ', ',', '.', '?', '!', ':', ';', '-', '/', '(', ')', '[', ']', '+', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();
        }

        public static string FoldDayLabel(DateTime d)
        {
            return d.DayOfWeek switch
            {
                DayOfWeek.Monday => "Thứ 2",
                DayOfWeek.Tuesday => "Thứ 3",
                DayOfWeek.Wednesday => "Thứ 4",
                DayOfWeek.Thursday => "Thứ 5",
                DayOfWeek.Friday => "Thứ 6",
                DayOfWeek.Saturday => "Thứ 7",
                _ => "Chủ nhật"
            };
        }

        public static string BuildCalendarBlock(DateTime today, int days = 14)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < days; i++)
            {
                var d = today.Date.AddDays(i);
                string hint = i == 0 ? " (hôm nay)" : (i == 1 ? " (ngày mai)" : (i == 2 ? " (ngày kia)" : ""));
                sb.AppendLine($"- {d:yyyy-MM-dd}: {FoldDayLabel(d)}{hint}");
            }
            return sb.ToString().TrimEnd();
        }

        public static ParsedDateResult TryExtractDateDetailed(string message, DateTime today)
        {
            var result = new ParsedDateResult();
            if (string.IsNullOrWhiteSpace(message)) return result;

            string norm = NormalizeWithAbbreviations(message);

            // 1. yyyy-MM-dd
            var isoMatch = Regex.Match(message, @"(?<!\d)(\d{4})[\/\-](\d{1,2})[\/\-](\d{1,2})(?!\d)");
            if (isoMatch.Success)
            {
                result.HasExplicitDateText = true;
                if (int.TryParse(isoMatch.Groups[1].Value, out int y) &&
                    int.TryParse(isoMatch.Groups[2].Value, out int m) &&
                    int.TryParse(isoMatch.Groups[3].Value, out int d))
                {
                    if (TryCreateDate(y, m, d, out DateTime parsed))
                    {
                        result.Date = parsed;
                    }
                    else
                    {
                        result.InvalidRawDate = isoMatch.Value;
                        result.ErrorCode = "date_unparseable";
                    }
                }
                return result;
            }

            // 2. dd/MM/yyyy or dd-MM-yyyy
            var dmyMatch = Regex.Match(message, @"(?<!\d)(\d{1,2})\s*[\/\-]\s*(\d{1,2})\s*[\/\-]\s*(\d{2,4})(?!\d)");
            if (dmyMatch.Success)
            {
                result.HasExplicitDateText = true;
                if (int.TryParse(dmyMatch.Groups[1].Value, out int d) &&
                    int.TryParse(dmyMatch.Groups[2].Value, out int m) &&
                    int.TryParse(dmyMatch.Groups[3].Value, out int y))
                {
                    if (y < 100) y += 2000;
                    if (TryCreateDate(y, m, d, out DateTime parsed))
                    {
                        result.Date = parsed;
                    }
                    else
                    {
                        result.InvalidRawDate = dmyMatch.Value;
                        result.ErrorCode = "date_unparseable";
                    }
                }
                return result;
            }

            // 3. "ngày 20 tháng 12 [năm 2026]"
            var textMonthMatch = Regex.Match(norm, @"(?:ngay\s*)?\b(\d{1,2})\s+thang\s+(\d{1,2})(?:\s*(?:nam\s*)?(\d{4}))?\b");
            if (textMonthMatch.Success)
            {
                result.HasExplicitDateText = true;
                int d = int.Parse(textMonthMatch.Groups[1].Value);
                int m = int.Parse(textMonthMatch.Groups[2].Value);
                int y = textMonthMatch.Groups[3].Success ? int.Parse(textMonthMatch.Groups[3].Value) : today.Year;
                if (TryCreateDate(y, m, d, out DateTime parsed))
                {
                    if (!textMonthMatch.Groups[3].Success && parsed < today.Date)
                    {
                        TryCreateDate(y + 1, m, d, out parsed);
                    }
                    result.Date = parsed;
                }
                else
                {
                    result.InvalidRawDate = textMonthMatch.Value;
                    result.ErrorCode = "date_unparseable";
                }
                return result;
            }

            // 4. dd/MM or dd-MM (không có năm)
            var dmMatch = Regex.Match(message, @"(?<!\d)(\d{1,2})\s*[\/\-]\s*(\d{1,2})(?!\s*[\/\-]\d|\d)");
            if (dmMatch.Success)
            {
                result.HasExplicitDateText = true;
                int d = int.Parse(dmMatch.Groups[1].Value);
                int m = int.Parse(dmMatch.Groups[2].Value);
                if (TryCreateDate(today.Year, m, d, out DateTime parsed))
                {
                    if (parsed < today.Date)
                    {
                        TryCreateDate(today.Year + 1, m, d, out parsed);
                    }
                    result.Date = parsed;
                }
                else
                {
                    result.InvalidRawDate = dmMatch.Value;
                    result.ErrorCode = "date_unparseable";
                }
                return result;
            }

            // 5. Cụm tương đối (theo GoDine slots.py)
            if (HasToken(norm, "hom nay", "toi nay", "trua nay", "chieu nay", "sang nay", "bua nay", "today"))
            {
                result.HasExplicitDateText = true;
                result.Date = today.Date;
                return result;
            }
            if (HasToken(norm, "ngay kia", "ngay mot", "toi mot"))
            {
                result.HasExplicitDateText = true;
                result.Date = today.Date.AddDays(2);
                return result;
            }
            if (HasToken(norm, "ngay mai", "toi mai", "trua mai", "chieu mai", "sang mai", "tomorrow", "mai"))
            {
                result.HasExplicitDateText = true;
                result.Date = today.Date.AddDays(1);
                return result;
            }

            // 6. Thứ trong tuần + "tuần sau" / "tuần tới" + "cuối tuần"
            bool nextWeek = HasToken(norm, "tuan sau", "tuan toi");
            foreach (var wp in WeekdayPatterns)
            {
                if (HasToken(norm, wp.Item2))
                {
                    result.HasExplicitDateText = true;
                    int todayDow = (int)today.DayOfWeek; // 0=Sun..6=Sat
                    int targetIso = wp.Item1 == 0 ? 7 : wp.Item1;
                    int todayIso = todayDow == 0 ? 7 : todayDow;
                    if (nextWeek)
                    {
                        int daysToNextMonday = 8 - todayIso;
                        result.Date = today.Date.AddDays(daysToNextMonday + (targetIso - 1));
                    }
                    else
                    {
                        int offset = (targetIso - todayIso + 7) % 7;
                        result.Date = today.Date.AddDays(offset);
                    }
                    return result;
                }
            }

            if (HasToken(norm, "cuoi tuan"))
            {
                result.HasExplicitDateText = true;
                if (today.DayOfWeek == DayOfWeek.Saturday || today.DayOfWeek == DayOfWeek.Sunday)
                    result.Date = today.Date;
                else
                    result.Date = today.Date.AddDays(DayOfWeek.Saturday - today.DayOfWeek);
                return result;
            }

            // 7. "ngày 25" / "mùng 5"
            var dayOnlyMatch = Regex.Match(norm, @"\b(?:ngay|mung)\s+(\d{1,2})(?!\d)");
            if (dayOnlyMatch.Success)
            {
                result.HasExplicitDateText = true;
                int day = int.Parse(dayOnlyMatch.Groups[1].Value);
                if (TryCreateDate(today.Year, today.Month, day, out DateTime parsed))
                {
                    if (parsed < today.Date)
                    {
                        int nextMonth = today.Month == 12 ? 1 : today.Month + 1;
                        int nextYear = today.Month == 12 ? today.Year + 1 : today.Year;
                        TryCreateDate(nextYear, nextMonth, day, out parsed);
                    }
                    if (parsed != default(DateTime)) result.Date = parsed;
                    else
                    {
                        result.InvalidRawDate = dayOnlyMatch.Value;
                        result.ErrorCode = "date_unparseable";
                    }
                }
                else
                {
                    result.InvalidRawDate = dayOnlyMatch.Value;
                    result.ErrorCode = "date_unparseable";
                }
            }

            return result;
        }

        private static bool TryCreateDate(int year, int month, int day, out DateTime dt)
        {
            dt = default(DateTime);
            if (year < 2000 || year > 2100 || month < 1 || month > 12 || day < 1 || day > 31)
                return false;
            try
            {
                dt = new DateTime(year, month, day);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string TryExtractTimeSlot(string message, out string roundedNote)
        {
            return TryExtractTimeSlot(message, out roundedNote, out _);
        }

        public static string TryExtractTimeSlot(string message, out string roundedNote, out int? rawHour)
        {
            roundedNote = null;
            rawHour = null;
            if (string.IsNullOrWhiteSpace(message)) return null;

            string lowerRaw = message.ToLowerInvariant();
            string norm = NormalizeWithAbbreviations(message);

            // 1. Giờ cụ thể: "14:00", "14h30", "14h", "2h chiều", "2h rưỡi", "8 giờ sáng", "7 rưỡi tối"
            var m = Regex.Match(norm, @"\b(\d{1,2})\s*(?::(\d{2})|(?:h|g|gio)(?:\s*(\d{2}|ruoi))?|ruoi)\s*(sang|trua|chieu|toi|am|pm)?\b");

            if (m.Success && int.TryParse(m.Groups[1].Value, out int hour))
            {
                string period = m.Groups[4].Success ? m.Groups[4].Value : "";

                if (period == "chieu" || period == "toi" || period == "pm")
                {
                    if (hour >= 1 && hour <= 11) hour += 12;
                }
                else if (hour >= 1 && hour <= 6 && period != "sang" && period != "am")
                {
                    // Trong ngữ cảnh đặt lịch chụp ảnh, 1h-6h không kèm "sáng" là buổi chiều (13h-18h)
                    hour += 12;
                }

                if (hour >= 6 && hour <= 22)
                {
                    rawHour = hour;
                    return MapHourToOfficialSlot(hour, out roundedNote);
                }
            }

            // 2. Cụm buổi CÓ DẤU trước để tuyệt đối KHÔNG bắt nhầm "tôi" -> "tối" hay "đổi sang" -> "sáng"
            if (Regex.IsMatch(lowerRaw, @"chiều\s+muộn")) { rawHour = 16; return "16:00"; }
            if (Regex.IsMatch(lowerRaw, @"(?:buổi\s+tối|tối\s+(?:nay|mai|kia|mốt|thứ|chủ|t\d)|(?:lúc|vào|ca)\s+tối\b|(?<!\p{L})tối(?!\p{L}))")) { rawHour = 19; return "19:00"; }
            if (Regex.IsMatch(lowerRaw, @"(?:buổi\s+chiều|chiều\s+(?:nay|mai|kia|mốt|thứ|chủ|t\d)|(?:lúc|vào|ca)\s+chiều\b|(?<!\p{L})chiều(?!\p{L}))")) { rawHour = 14; return "14:00"; }
            if (Regex.IsMatch(lowerRaw, @"(?:buổi\s+trưa|trưa\s+(?:nay|mai|kia|mốt|thứ|chủ|t\d)|(?:lúc|vào|ca)\s+trưa\b|(?<!\p{L})trưa(?!\p{L}))")) { rawHour = 10; return "10:00"; }
            if (Regex.IsMatch(lowerRaw, @"(?:buổi\s+sáng|sáng\s+(?:nay|mai|kia|mốt|thứ|chủ|t\d)|(?:lúc|vào|ca)\s+sáng\b|(?<!\p{L})sáng(?!\p{L}))")) { rawHour = 8; return "08:00"; }

            // 3. Cụm buổi KHÔNG DẤU chỉ nhận khi có ngữ cảnh rõ ràng ("buoi toi", "toi mai", "sang nay", "luc sang")
            if (norm.Contains("chieu muon")) { rawHour = 16; return "16:00"; }
            if (Regex.IsMatch(norm, @"\b(?:buoi|luc|vao|ca)\s+toi\b|\btoi\s+(?:nay|mai|kia|mot|thu\s*[2-7]|t[2-7]|chu\s*nhat|cn)\b")) { rawHour = 19; return "19:00"; }
            if (Regex.IsMatch(norm, @"\b(?:buoi|luc|vao|ca)\s+chieu\b|\bchieu\s+(?:nay|mai|kia|mot|thu\s*[2-7]|t[2-7]|chu\s*nhat|cn)\b")) { rawHour = 14; return "14:00"; }
            if (Regex.IsMatch(norm, @"\b(?:buoi|luc|vao|ca)\s+trua\b|\btrua\s+(?:nay|mai|kia|mot|thu\s*[2-7]|t[2-7]|chu\s*nhat|cn)\b")) { rawHour = 10; return "10:00"; }
            if (Regex.IsMatch(norm, @"\b(?:buoi|luc|vao|ca)\s+sang\b|\bsang\s+(?:nay|mai|kia|mot|thu\s*[2-7]|t[2-7]|chu\s*nhat|cn)\b")) { rawHour = 8; return "08:00"; }

            return null;
        }

        public static string MapHourToOfficialSlot(int hour, out string roundedNote)
        {
            roundedNote = null;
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

        public static int ParseSlotHour(string slot)
        {
            if (!string.IsNullOrWhiteSpace(slot))
            {
                var parts = slot.Trim().Split(':');
                if (parts.Length >= 1 && int.TryParse(parts[0], out int h)) return h;
            }
            return 8;
        }

        public static bool IsSlotInPast(DateTime targetDate, string slot, DateTime now)
        {
            if (targetDate.Date < now.Date) return true;
            if (targetDate.Date > now.Date) return false;
            int h = ParseSlotHour(slot);
            return h <= now.Hour;
        }

        public static bool IsExplicitConfirmation(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText) || rawText.Contains("?")) return false;
            string cleaned = Regex.Replace(NormalizeWithAbbreviations(rawText), @"[,.;:!?~()""'\-]+", " ").Trim();
            if (string.IsNullOrEmpty(cleaned) || Regex.IsMatch(cleaned, @"\d")) return false;

            var tokens = cleaned.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (tokens.Any(t => ConfirmNonWords.Contains(t))) return false;

            while (tokens.Count > 0 && ConfirmEdgeFillers.Contains(tokens[0])) tokens.RemoveAt(0);
            while (tokens.Count > 0 && ConfirmEdgeFillers.Contains(tokens[tokens.Count - 1])) tokens.RemoveAt(tokens.Count - 1);
            if (tokens.Count > 1 && tokens[0] == "vang") tokens.RemoveAt(0);

            return ExplicitConfirmations.Contains(string.Join(" ", tokens));
        }

        public static bool IsExplicitRejection(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return false;
            string norm = NormalizeWithAbbreviations(rawText);
            return HasToken(norm, "sai roi", "khong dung", "chua dung", "nham roi", "sua lai");
        }

        public static bool ContainsForbiddenBookingClaim(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply)) return false;
            string norm = NormalizeText(reply);
            return ContainsAny(norm, ForbiddenClaims);
        }

        public static bool TryExtractBudgetRange(string rawMessage, out decimal? minVnd, out decimal? maxVnd)
        {
            minVnd = null;
            maxVnd = null;
            if (string.IsNullOrWhiteSpace(rawMessage)) return false;

            string norm = NormalizeWithAbbreviations(rawMessage);
            if (!HasToken(norm, "duoi", "tren", "tu", "tam", "khoang", "ngan sach", "budget", "trieu", "tr", "cu", "k"))
                return false;

            // Dạng khoảng: "tu 2 den 5 trieu" / "2 - 5 tr"
            var rangeMatch = Regex.Match(norm, @"\b(?:tu\s+)?(\d+(?:[.,]\d+)?)\s*(tr|trieu|cu|k)?\s*(?:den|toi|-)\s*(\d+(?:[.,]\d+)?)\s*(tr|trieu|cu|k)\b");
            if (rangeMatch.Success)
            {
                string unit2 = rangeMatch.Groups[4].Value;
                string unit1 = rangeMatch.Groups[2].Success ? rangeMatch.Groups[2].Value : unit2;
                minVnd = ParseMoneyToken(rangeMatch.Groups[1].Value, unit1);
                maxVnd = ParseMoneyToken(rangeMatch.Groups[3].Value, unit2);
                return minVnd.HasValue || maxVnd.HasValue;
            }

            // "duoi X trieu/tr/k"
            var underMatch = Regex.Match(norm, @"\b(?:duoi|khong qua|toi da|<=)\s*(\d+(?:[.,]\d+)?)\s*(tr|trieu|cu|k)\b");
            if (underMatch.Success)
            {
                maxVnd = ParseMoneyToken(underMatch.Groups[1].Value, underMatch.Groups[2].Value);
                return maxVnd.HasValue;
            }

            // "tren X trieu/tr/k"
            var overMatch = Regex.Match(norm, @"\b(?:tren|tu|>=)\s*(\d+(?:[.,]\d+)?)\s*(tr|trieu|cu|k)\b");
            if (overMatch.Success)
            {
                minVnd = ParseMoneyToken(overMatch.Groups[1].Value, overMatch.Groups[2].Value);
                return minVnd.HasValue;
            }

            // "tam / khoang X trieu/tr/k" -> ±30%
            var aroundMatch = Regex.Match(norm, @"\b(?:tam|khoang|quanh|gia)\s*(\d+(?:[.,]\d+)?)\s*(tr|trieu|cu|k)\b");
            if (aroundMatch.Success)
            {
                decimal? mid = ParseMoneyToken(aroundMatch.Groups[1].Value, aroundMatch.Groups[2].Value);
                if (mid.HasValue)
                {
                    minVnd = mid.Value * 0.65m;
                    maxVnd = mid.Value * 1.35m;
                    return true;
                }
            }

            return false;
        }

        private static decimal? ParseMoneyToken(string numStr, string unit)
        {
            string normalizedNum = numStr.Replace(",", ".");
            if (!decimal.TryParse(normalizedNum, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                return null;

            return unit switch
            {
                "k" => val * 1000m,
                "tr" or "trieu" or "cu" => val * 1000000m,
                _ => val
            };
        }

        public static string NormalizeVnMobile(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            string digits = Regex.Replace(trimmed, @"\D", "");
            if (string.IsNullOrEmpty(digits)) return null;

            string national = null;
            if ((trimmed.StartsWith("+84") || digits.StartsWith("84")) && digits.Length == 11)
                national = digits.Substring(2);
            else if (digits.StartsWith("0") && digits.Length == 10)
                national = digits.Substring(1);
            else if (digits.Length == 9)
                national = digits;

            if (national != null && national.Length == 9 && "35789".IndexOf(national[0]) >= 0)
                return "0" + national;

            return null;
        }

        public static bool MatchesStudioPhone(string normalizedNationalPhone)
        {
            if (string.IsNullOrWhiteSpace(normalizedNationalPhone)) return false;
            return string.Equals(normalizedNationalPhone, "0336486377", StringComparison.Ordinal);
        }

        public static string TryExtractCustomerPhone(string rawMessage, bool waitingForPhone, out string errorCode, out string badRaw)
        {
            errorCode = null;
            badRaw = null;
            if (string.IsNullOrWhiteSpace(rawMessage)) return null;

            // 1. Dạng gắn nhãn rõ ràng: "sđt: ...", "số điện thoại ...", "đt ..."
            var labeled = Regex.Match(rawMessage, @"(?:sđt|sdt|số\s*điện\s*thoại|số\s*đt|điện\s*thoại|phone|tel)\s*:?\s*([+\d][\d\s.\-]{2,18})", RegexOptions.IgnoreCase);
            if (labeled.Success)
            {
                string cand = labeled.Groups[1].Value.Trim();
                string norm = NormalizeVnMobile(cand);
                if (norm != null)
                {
                    if (MatchesStudioPhone(norm))
                    {
                        errorCode = "phone_matches_studio";
                        badRaw = cand;
                        return null;
                    }
                    return norm;
                }
                errorCode = "phone_invalid";
                badRaw = cand;
                return null;
            }

            // 2. Chuỗi số trông giống SĐT đứng tự do (tránh nhầm dd/MM/yyyy hoặc 14:00)
            var phoneLikeMatches = Regex.Matches(rawMessage, @"(?<![\/:\d])(?:\+?84|0)\s*\d(?:[\s.\-]?\d){7,10}(?![\/:\d])");
            foreach (Match m in phoneLikeMatches)
            {
                string cand = m.Value.Trim();
                string norm = NormalizeVnMobile(cand);
                if (norm != null)
                {
                    if (MatchesStudioPhone(norm))
                    {
                        errorCode = "phone_matches_studio";
                        badRaw = cand;
                        return null;
                    }
                    return norm;
                }
                errorCode = "phone_invalid";
                badRaw = cand;
                return null;
            }

            // 3. Nếu đang hỏi SĐT và khách chỉ gõ một chuỗi số sai độ dài (vd: "1234", "09123")
            if (waitingForPhone)
            {
                var bareDigits = Regex.Match(rawMessage.Trim(), @"^[+\d][\d\s.\-]{2,15}$");
                if (bareDigits.Success)
                {
                    string cand = bareDigits.Value.Trim();
                    string norm = NormalizeVnMobile(cand);
                    if (norm != null)
                    {
                        if (MatchesStudioPhone(norm))
                        {
                            errorCode = "phone_matches_studio";
                            badRaw = cand;
                            return null;
                        }
                        return norm;
                    }
                    errorCode = "phone_invalid";
                    badRaw = cand;
                    return null;
                }
            }

            return null;
        }

        public static bool IsValidCustomerName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return false;
            string cleaned = Regex.Replace(rawName.Trim(), @"\s+", " ");
            if (cleaned.Length < 2 || cleaned.Length > 60) return false;
            if (!cleaned.Any(char.IsLetter) || Regex.IsMatch(cleaned, @"\d")) return false;

            string folded = NormalizeWithAbbreviations(cleaned);
            if (HasToken(folded, "hama", "hama studio", "studio", "khach hang", "admin", "nhan vien", "chua co", "bo qua", "huy", "khong", "ok", "oke", "dung roi"))
                return false;

            var words = TokenizeWords(folded);
            if (words.Count == 0 || words.Count > 6) return false;
            return true;
        }

        public static string TryExtractCustomerName(string rawMessage, bool waitingForName, out string errorCode, out string badRaw)
        {
            errorCode = null;
            badRaw = null;
            if (string.IsNullOrWhiteSpace(rawMessage)) return null;

            // 1. Dạng có nhãn: "tên Nguyễn Văn An", "họ tên: ...", "mình là ...", "người đặt ..."
            var labeled = Regex.Match(
                rawMessage,
                @"(?:họ\s*(?:và\s*)?tên|tên(?:\s+người\s+đặt|\s+tôi|\s+mình|\s+em|\s+anh|\s+chị)?|mình\s+là|em\s+là|tôi\s+là|anh\s+là|chị\s+là|người\s+đặt)\s*:?\s*([\p{L}][\p{L}\s'.\-]{1,45})",
                RegexOptions.IgnoreCase);
            if (labeled.Success)
            {
                string cand = labeled.Groups[1].Value;
                cand = Regex.Split(cand, @"\s*(?:[,;+|\r\n]|\b(?:sđt|sdt|số\s*điện\s*thoại|địa\s*chỉ|tại|ở|lúc|ngày|gói)\b|\d{4,})", RegexOptions.IgnoreCase)[0];
                cand = Regex.Replace(cand.Trim(' ', ',', '.', '-', ':'), @"\s+", " ");
                if (IsValidCustomerName(cand)) return cand;

                if (!string.IsNullOrWhiteSpace(cand))
                {
                    errorCode = "name_invalid";
                    badRaw = cand;
                    return null;
                }
            }

            // 2. Dạng phân tách bằng dấu phẩy / + / ; / - ("kỷ yếu, mai, 14h, studio, Nguyễn Văn An, 0901234567")
            if (Regex.IsMatch(rawMessage, @"[+,;|\r\n]") || rawMessage.Contains(" - "))
            {
                var segments = Regex.Split(rawMessage, @"\s*(?:[+,;|\r\n]+|\s+-\s+)\s*")
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();

                foreach (var seg in segments)
                {
                    if (Regex.IsMatch(seg, @"\d")) continue;
                    string normSeg = NormalizeWithAbbreviations(seg);
                    if (ContainsAny(normSeg, "studio", "da nang", "ha noi", "ho chi minh", "sai gon", "duong", "phuong", "quan",
                        "goi", "chup", "dat lich", "ky yeu", "cuoi", "gia dinh", "chan dung", "doanh nhan", "san pham",
                        "nang tho", "su kien", "newborn", "hom nay", "ngay mai", "ngay kia", "cuoi tuan", "thu ", "chu nhat"))
                        continue;

                    var words = TokenizeWords(normSeg);
                    if (words.Count >= 2 && words.Count <= 4 && IsValidCustomerName(seg))
                        return Regex.Replace(seg, @"\s+", " ");
                }
            }

            // 3. Nếu AI đang hỏi họ tên và khách trả lời trực tiếp ("Nguyễn Văn An" hoặc "An")
            if (waitingForName && !rawMessage.Contains("?"))
            {
                string trimmed = Regex.Replace(rawMessage.Trim(), @"^(?:tên|họ\s*tên|mình|em|tôi)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
                // Không bắt nhầm nếu câu trả lời là ngày/giờ/gói/địa chỉ rõ ràng
                var pd = TryExtractDateDetailed(trimmed, DateTime.Today);
                if (!pd.HasExplicitDateText && TryExtractTimeSlot(trimmed, out _) == null)
                {
                    string norm = NormalizeWithAbbreviations(trimmed);
                    if (!ContainsAny(norm, "studio", "da nang", "duong", "phuong", "quan", "goi", "dat lich", "huy", "bao nhieu", "bang gia"))
                    {
                        if (IsValidCustomerName(trimmed)) return Regex.Replace(trimmed, @"\s+", " ");
                        if (Regex.IsMatch(trimmed, @"^[\d\W]+$"))
                        {
                            errorCode = "name_invalid";
                            badRaw = trimmed;
                        }
                    }
                }
            }

            return null;
        }
    }
}
