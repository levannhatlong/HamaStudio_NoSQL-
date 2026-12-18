namespace HamaStudio.Helpers
{
    public static class TravelFeeConfirmation
    {
        public const decimal Threshold = 1000000m;
        public const int AutomaticPricingDistanceLimitKm = 200;

        public static bool RequiresSeparateAgreement(int distanceKm)
        {
            return distanceKm > AutomaticPricingDistanceLimitKm;
        }

        public static bool IsAcknowledged(decimal fee, bool confirmed, decimal confirmedFee)
        {
            return fee <= Threshold ||
                (confirmed && decimal.Round(confirmedFee) == decimal.Round(fee));
        }
    }
}
