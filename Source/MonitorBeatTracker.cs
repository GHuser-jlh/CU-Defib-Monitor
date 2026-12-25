namespace DefibMonitor
{
    public struct MonitorDecision
    {
        public bool Active;
        public bool Flatline;
        public bool TriggerBeep;
    }

    /// <summary>
    /// Main-thread beat scheduler. The game advances Body.heartProg from 0 to 1 once per
    /// heartbeat and plays its own heart thump when it crosses 0.3, which lines up with the
    /// QRS complex on the ECG. Following the same phase keeps every monitor beep in sync
    /// with both the ECG trace and changes in heart rate.
    /// </summary>
    public sealed class MonitorBeatTracker
    {
        public const float TriggerPhase = 0.3f;
        public const float FlatlineHeartRate = 0.5f;

        // If the defib UI is opened after a beat has already passed, fire one prompt beep.
        private const float ImmediateMinPhase = 0.36f;
        private const float ImmediateMaxPhase = 0.98f;

        private bool _hasPrevious;
        private float _previousProgress;
        private double _lastBeepTime;

        public MonitorDecision Update(bool active, float heartRate, float heartProgress, double now, float minBeepInterval)
        {
            MonitorDecision decision = default(MonitorDecision);
            if (!active)
            {
                _hasPrevious = false;
                _previousProgress = 0f;
                _lastBeepTime = double.NegativeInfinity;
                return decision;
            }

            decision.Active = true;
            decision.Flatline = !(heartRate >= FlatlineHeartRate);
            if (!(minBeepInterval > 0f))
            {
                minBeepInterval = 0f;
            }

            if (!_hasPrevious)
            {
                _hasPrevious = true;
                _previousProgress = heartProgress;
                if (!decision.Flatline && heartProgress >= ImmediateMinPhase && heartProgress <= ImmediateMaxPhase)
                {
                    decision.TriggerBeep = true;
                    _lastBeepTime = now;
                }
                return decision;
            }

            if (!decision.Flatline)
            {
                bool crossedTrigger = _previousProgress < TriggerPhase && heartProgress >= TriggerPhase;
                if (crossedTrigger && now - _lastBeepTime >= minBeepInterval)
                {
                    decision.TriggerBeep = true;
                    _lastBeepTime = now;
                }
            }

            _previousProgress = heartProgress;
            return decision;
        }
    }
}