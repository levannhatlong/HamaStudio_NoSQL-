using System;

namespace HamaStudio.Helpers
{
    public class TravelFeeQuote
    {
        public string PolicyId { get; set; } = TravelFeePolicy.PolicyId;
        public int DistanceKm { get; set; }
        public decimal Fee { get; set; }
        public bool IsLockedOutOfRange { get; set; }
        public string Action { get; set; }
        public string RuleType { get; set; }
        public string Note { get; set; }
    }

    /// <summary>
    /// Chính sách tính phí di chuyển chính thức pol_travel_200km_v5:
    /// - 0..10 km: Miễn phí (0đ)
    /// - 10..30 km: 6.000đ/km (tối đa 120.000đ)
    /// - 30..60 km: Trọn gói 500.000đ
    /// - 60..120 km: Trọn gói 900.000đ
    /// - 120..200 km: Trọn gói 1.600.000đ
    /// - Trên 200 km hoặc lỗi API định vị: khóa tự động tính phí, yêu cầu liên hệ Admin để chốt phụ thu (vẫn cho đặt lịch trước).
    /// </summary>
    public static class TravelFeePolicy
    {
        public const string PolicyId = "pol_travel_200km_v5";
        public const int AutoQuoteMaxKm = 200;
        public const string OutOfRangeAction = "REDIRECT_TO_ADMIN_CHAT";
        public const string UnconfirmedNoteText = "Chưa chốt phí phụ thu di chuyển";
        public const string ContactStudioWarningText = "Liên hệ Studio ngay";

        public static TravelFeeQuote Calculate(int distanceKm)
        {
            if (distanceKm < 0) distanceKm = 0;

            if (distanceKm <= 10)
            {
                return new TravelFeeQuote
                {
                    DistanceKm = distanceKm,
                    Fee = 0m,
                    RuleType = "FREE",
                    Note = $"Phí di chuyển: Miễn phí ({distanceKm} km)"
                };
            }

            if (distanceKm <= 30)
            {
                decimal fee = Math.Min(120000m, (distanceKm - 10) * 6000m);
                return new TravelFeeQuote
                {
                    DistanceKm = distanceKm,
                    Fee = fee,
                    RuleType = "PER_KM",
                    Note = $"Phí di chuyển: {fee:N0}đ ({distanceKm} km)"
                };
            }

            if (distanceKm <= 60)
            {
                return new TravelFeeQuote
                {
                    DistanceKm = distanceKm,
                    Fee = 500000m,
                    RuleType = "FLAT_ZONE",
                    Note = $"Phí di chuyển: 500.000đ ({distanceKm} km - vùng 30-60 km)"
                };
            }

            if (distanceKm <= 120)
            {
                return new TravelFeeQuote
                {
                    DistanceKm = distanceKm,
                    Fee = 900000m,
                    RuleType = "FLAT_ZONE",
                    Note = $"Phí di chuyển: 900.000đ ({distanceKm} km - vùng 60-120 km)"
                };
            }

            if (distanceKm <= AutoQuoteMaxKm)
            {
                return new TravelFeeQuote
                {
                    DistanceKm = distanceKm,
                    Fee = 1600000m,
                    RuleType = "FLAT_ZONE",
                    Note = $"Phí di chuyển: 1.600.000đ ({distanceKm} km - vùng 120-200 km)"
                };
            }

            return new TravelFeeQuote
            {
                DistanceKm = distanceKm,
                Fee = 0m,
                IsLockedOutOfRange = true,
                Action = OutOfRangeAction,
                RuleType = "OUT_OF_RANGE",
                Note = UnconfirmedNoteText + $" ({distanceKm} km > {AutoQuoteMaxKm} km)"
            };
        }
    }
}
