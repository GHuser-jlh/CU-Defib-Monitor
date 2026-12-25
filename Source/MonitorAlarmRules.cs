namespace DefibMonitor
{
    /// <summary>
    /// Pure rules for the supplemental monitor alarms. Kept free of Unity types so the
    /// thresholds and priority selection can be unit tested outside the game.
    /// </summary>
    public static class MonitorAlarmRules
    {
        public const int EcgAbnormal = 1;
        public const int LowBloodOxygen = 2;

        public const float DefaultEcgThreshold = 1f;
        public const float DefaultSpo2Threshold = 90f;

        /// <summary>
        /// Returns a bit mask of active alarm causes. Flatline is excluded here because the
        /// continuous flatline tone takes priority over the periodic alarms.
        /// </summary>
        public static int Evaluate(
            bool active,
            bool flatline,
            float fibrillationProgress,
            float bloodOxygen,
            float ecgThreshold,
            float spo2Threshold)
        {
            if (!active || flatline)
            {
                return 0;
            }

            int flags = 0;
            if (fibrillationProgress > ecgThreshold)
            {
                flags |= EcgAbnormal;
            }
            if (bloodOxygen < spo2Threshold)
            {
                flags |= LowBloodOxygen;
            }
            return flags;
        }

        /// <summary>
        /// ECG abnormality uses the more urgent pattern when both conditions are present.
        /// 0 = none, 1 = ECG alarm, 2 = low SpO2 alarm.
        /// </summary>
        public static int PriorityFromFlags(int flags)
        {
            if ((flags & EcgAbnormal) != 0)
            {
                return 1;
            }
            if ((flags & LowBloodOxygen) != 0)
            {
                return 2;
            }
            return 0;
        }
    }
}