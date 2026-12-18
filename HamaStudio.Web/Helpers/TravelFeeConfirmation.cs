namespace HamaStudio.Helpers
{
    public static class TravelFeeConfirmation
    {
        public const decimal Threshold = 1000000m;

        public static bool IsAcknowledged(decimal fee, bool confirmed, decimal confirmedFee)
        {
            return fee <= Threshold ||
                (confirmed && decimal.Round(confirmedFee) == decimal.Round(fee));
        }
    }
}
