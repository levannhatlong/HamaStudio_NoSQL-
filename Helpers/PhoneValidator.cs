using System;
using System.Text.RegularExpressions;

namespace HamaStudio.Helpers
{
    public static class PhoneValidator
    {
        // Di động Việt Nam 10 số: 03[2-9], 05[25689], 07[06-9], 08[1-9], 09[0-9]
        private static readonly Regex VnMobileRegex = new Regex(@"^0(?:3[2-9]|5[25689]|7[06-9]|8[1-9]|9[0-9])\d{7}$", RegexOptions.Compiled);
        // Máy bàn Việt Nam 11 số: 02xxxxxxxxx
        private static readonly Regex VnLandlineRegex = new Regex(@"^02\d{9}$", RegexOptions.Compiled);
        // Chỉ cho phép chữ số, dấu +, khoảng trắng, dấu chấm, gạch ngang, ngoặc đơn
        private static readonly Regex AllowedCharsRegex = new Regex(@"^[0-9+\s.\-()]+$", RegexOptions.Compiled);

        public static bool IsValid(string rawPhone)
        {
            string normalized, error;
            return NormalizeAndValidate(rawPhone, true, out normalized, out error);
        }

        public static bool NormalizeAndValidate(string rawPhone, bool required, out string normalizedPhone, out string errorMessage)
        {
            normalizedPhone = "";
            errorMessage = "";

            string trimmed = (rawPhone ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                if (required)
                {
                    errorMessage = "Vui lòng nhập số điện thoại liên hệ.";
                    return false;
                }
                return true;
            }

            if (!AllowedCharsRegex.IsMatch(trimmed))
            {
                errorMessage = "Số điện thoại không được chứa chữ cái hoặc ký tự đặc biệt (VD hợp lệ: 0905123456 hoặc +84905123456).";
                return false;
            }

            // Loại bỏ khoảng trắng, dấu chấm, gạch ngang, ngoặc đơn
            string cleaned = Regex.Replace(trimmed, @"[\s.\-()]", "");

            // Chuyển tiền tố +84 hoặc 84 về 0
            if (cleaned.StartsWith("+84"))
            {
                cleaned = "0" + cleaned.Substring(3);
            }
            else if (cleaned.StartsWith("84") && (cleaned.Length == 11 || cleaned.Length == 12))
            {
                cleaned = "0" + cleaned.Substring(2);
            }

            if (cleaned.Contains("+"))
            {
                errorMessage = "Định dạng mã quốc gia không hợp lệ. Vui lòng dùng 0... hoặc +84...";
                return false;
            }

            if (!VnMobileRegex.IsMatch(cleaned) && !VnLandlineRegex.IsMatch(cleaned))
            {
                errorMessage = "Số điện thoại không hợp lệ. Vui lòng nhập số Việt Nam gồm 10 chữ số (đầu 03, 05, 07, 08, 09) hoặc số cố định 11 số (đầu 02).";
                return false;
            }

            normalizedPhone = cleaned;
            return true;
        }
    }
}
