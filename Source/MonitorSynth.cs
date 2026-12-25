using System;

namespace DefibMonitor
{
    public struct MonitorAudioParams
    {
        public bool Active;
        public bool Flatline;
        public int BeepSerial;
        public float BeepVolume;
        public float BeepFrequency;
        public float BeepDurationSeconds;
        public float FlatlineVolume;
        public float FlatlineFrequency;
        public int AlarmFlags;
        public float AlarmVolume;
        public float EcgAlarmFrequency;
        public float Spo2AlarmFrequency;
    }

    /// <summary>
    /// Sample-accurate, allocation-free tone generator. Runs on Unity's audio thread inside
    /// OnAudioFilterRead. Beeps are gated envelopes generated from a 1 kHz-style sine; the
    /// flatline tone keeps its oscillator phase running so "滴——" is truly continuous with
    /// no loop seam or per-frame gaps. The periodic alarms are generated from sample-clocked
    /// pulse patterns so their cadence never depends on frame rate. Short attack/release
    /// ramps avoid clicks.
    /// </summary>
    public sealed class MonitorSynth
    {
        private const double TwoPi = Math.PI * 2.0;
        private const double BeepAttackTau = 0.0025;
        private const double BeepReleaseTau = 0.007;
        private const double FlatlineAttackTau = 0.012;
        private const double FlatlineReleaseTau = 0.010;
        private const double AlarmAttackTau = 0.003;
        private const double AlarmReleaseTau = 0.008;
        private const double EnvelopeFloor = 1e-7;

        // ECG abnormal alarm (higher priority): three pairs of quick pulses.
        // Pattern: 嘀嘀 嘀嘀 嘀嘀, then pause, repeating every 1.6 s.
        public const double EcgAlarmCycleSeconds = 1.60;
        private const double EcgAlarmPulseDuration = 0.075;
        private static readonly double[] EcgAlarmStarts = { 0.00, 0.13, 0.48, 0.61, 0.96, 1.09 };

        // Low SpO2 alarm: three evenly spaced pulses.
        // Pattern: 嘀 嘀 嘀, then pause, repeating every 2.4 s.
        public const double Spo2AlarmCycleSeconds = 2.40;
        private const double Spo2AlarmPulseDuration = 0.095;
        private static readonly double[] Spo2AlarmStarts = { 0.00, 0.19, 0.38 };

        private int _sampleRate;
        private double _beepAttackCoef;
        private double _beepReleaseCoef;
        private double _flatlineAttackCoef;
        private double _flatlineReleaseCoef;
        private double _alarmAttackCoef;
        private double _alarmReleaseCoef;

        private int _seenBeepSerial;
        private int _beepSamplesLeft;
        private double _beepEnvelope;
        private double _flatlineEnvelope;
        private double _alarmEnvelope;
        private double _beepPhase;
        private double _flatlinePhase;
        private double _alarmPhase;
        private double _alarmTime;
        private int _alarmPriority;
        private bool _alarmGateWasOn;

        public MonitorSynth()
        {
            _sampleRate = 0;
        }

        public void Render(float[] data, int channels, int sampleRate, MonitorAudioParams p)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }
            if (channels < 1)
            {
                channels = 1;
            }
            if (sampleRate < 8000)
            {
                sampleRate = 44100;
            }
            if (_sampleRate != sampleRate)
            {
                _sampleRate = sampleRate;
                UpdateCoefficients();
            }

            int alarmPriority = p.Active && !p.Flatline
                ? MonitorAlarmRules.PriorityFromFlags(p.AlarmFlags)
                : 0;
            if (alarmPriority != _alarmPriority)
            {
                _alarmPriority = alarmPriority;
                _alarmTime = 0.0;
                _alarmGateWasOn = false;
            }

            if (p.BeepSerial != _seenBeepSerial)
            {
                _seenBeepSerial = p.BeepSerial;
                if (p.Active && !p.Flatline)
                {
                    float seconds = p.BeepDurationSeconds;
                    if (!(seconds > 0.001f))
                    {
                        seconds = 0.09f;
                    }
                    if (seconds > 1f)
                    {
                        seconds = 1f;
                    }
                    _beepSamplesLeft = (int)(seconds * sampleRate + 0.5f);
                    if (_beepSamplesLeft < 1)
                    {
                        _beepSamplesLeft = 1;
                    }
                    if (_beepEnvelope < 0.01)
                    {
                        _beepPhase = 0.0;
                    }
                }
            }

            if (!p.Active || p.Flatline)
            {
                _beepSamplesLeft = 0;
            }

            bool beepGate = p.Active && !p.Flatline;
            bool flatGate = p.Active && p.Flatline;
            bool alarmActive = alarmPriority != 0;

            if (!beepGate && !flatGate && !alarmActive && _beepSamplesLeft == 0
                && _beepEnvelope < 1e-6 && _flatlineEnvelope < 1e-6 && _alarmEnvelope < 1e-6)
            {
                Array.Clear(data, 0, data.Length);
                _beepEnvelope = 0.0;
                _flatlineEnvelope = 0.0;
                _alarmEnvelope = 0.0;
                _beepPhase = 0.0;
                _flatlinePhase = 0.0;
                _alarmPhase = 0.0;
                _alarmTime = 0.0;
                _alarmGateWasOn = false;
                return;
            }

            double beepVolume = Clamp01(p.BeepVolume);
            double flatlineVolume = Clamp01(p.FlatlineVolume);
            double alarmVolume = Clamp01(p.AlarmVolume);
            double beepFrequency = SanitizeFrequency(p.BeepFrequency, 1000f, sampleRate);
            double flatlineFrequency = SanitizeFrequency(p.FlatlineFrequency, 1000f, sampleRate);
            double alarmFrequency = alarmPriority == 2
                ? SanitizeFrequency(p.Spo2AlarmFrequency, 1200f, sampleRate)
                : SanitizeFrequency(p.EcgAlarmFrequency, 1500f, sampleRate);
            double beepIncrement = TwoPi * beepFrequency / sampleRate;
            double flatlineIncrement = TwoPi * flatlineFrequency / sampleRate;
            double alarmIncrement = TwoPi * alarmFrequency / sampleRate;
            double sampleSeconds = 1.0 / sampleRate;

            for (int i = 0; i < data.Length; i += channels)
            {
                double beepTarget = (beepGate && _beepSamplesLeft > 0) ? 1.0 : 0.0;
                if (beepTarget > _beepEnvelope)
                {
                    _beepEnvelope += (beepTarget - _beepEnvelope) * _beepAttackCoef;
                }
                else
                {
                    _beepEnvelope += (beepTarget - _beepEnvelope) * _beepReleaseCoef;
                }
                if (_beepSamplesLeft > 0)
                {
                    _beepSamplesLeft--;
                }

                double flatlineTarget = flatGate ? 1.0 : 0.0;
                if (flatlineTarget > _flatlineEnvelope)
                {
                    _flatlineEnvelope += (flatlineTarget - _flatlineEnvelope) * _flatlineAttackCoef;
                }
                else
                {
                    _flatlineEnvelope += (flatlineTarget - _flatlineEnvelope) * _flatlineReleaseCoef;
                }

                bool alarmGate = false;
                if (alarmPriority == 1)
                {
                    alarmGate = IsPulseActive(EcgAlarmStarts, _alarmTime, EcgAlarmPulseDuration);
                    _alarmTime += sampleSeconds;
                    if (_alarmTime >= EcgAlarmCycleSeconds)
                    {
                        _alarmTime -= EcgAlarmCycleSeconds;
                    }
                }
                else if (alarmPriority == 2)
                {
                    alarmGate = IsPulseActive(Spo2AlarmStarts, _alarmTime, Spo2AlarmPulseDuration);
                    _alarmTime += sampleSeconds;
                    if (_alarmTime >= Spo2AlarmCycleSeconds)
                    {
                        _alarmTime -= Spo2AlarmCycleSeconds;
                    }
                }
                if (alarmGate && !_alarmGateWasOn && _alarmEnvelope < 0.05)
                {
                    _alarmPhase = 0.0;
                }
                _alarmGateWasOn = alarmGate;

                double alarmTarget = alarmGate ? 1.0 : 0.0;
                if (alarmTarget > _alarmEnvelope)
                {
                    _alarmEnvelope += (alarmTarget - _alarmEnvelope) * _alarmAttackCoef;
                }
                else
                {
                    _alarmEnvelope += (alarmTarget - _alarmEnvelope) * _alarmReleaseCoef;
                }

                double sample = 0.0;
                if (_beepEnvelope > EnvelopeFloor)
                {
                    sample += Math.Sin(_beepPhase) * _beepEnvelope * beepVolume;
                    _beepPhase += beepIncrement;
                    if (_beepPhase >= TwoPi)
                    {
                        _beepPhase -= TwoPi;
                    }
                }
                else
                {
                    _beepEnvelope = 0.0;
                    _beepPhase = 0.0;
                }

                if (_flatlineEnvelope > EnvelopeFloor)
                {
                    sample += Math.Sin(_flatlinePhase) * _flatlineEnvelope * flatlineVolume;
                    _flatlinePhase += flatlineIncrement;
                    if (_flatlinePhase >= TwoPi)
                    {
                        _flatlinePhase -= TwoPi;
                    }
                }
                else
                {
                    _flatlineEnvelope = 0.0;
                    _flatlinePhase = 0.0;
                }

                if (_alarmEnvelope > EnvelopeFloor)
                {
                    sample += Math.Sin(_alarmPhase) * _alarmEnvelope * alarmVolume;
                    _alarmPhase += alarmIncrement;
                    if (_alarmPhase >= TwoPi)
                    {
                        _alarmPhase -= TwoPi;
                    }
                }
                else
                {
                    _alarmEnvelope = 0.0;
                    _alarmPhase = 0.0;
                }

                if (sample > 1.0)
                {
                    sample = 1.0;
                }
                else if (sample < -1.0)
                {
                    sample = -1.0;
                }

                float value = (float)sample;
                int remaining = data.Length - i;
                int writes = channels < remaining ? channels : remaining;
                for (int c = 0; c < writes; c++)
                {
                    data[i + c] = value;
                }
            }
        }

        private static bool IsPulseActive(double[] starts, double time, double duration)
        {
            for (int i = 0; i < starts.Length; i++)
            {
                double start = starts[i];
                if (time >= start && time < start + duration)
                {
                    return true;
                }
                if (time < start)
                {
                    break;
                }
            }
            return false;
        }

        private void UpdateCoefficients()
        {
            double rate = _sampleRate;
            _beepAttackCoef = 1.0 - Math.Exp(-1.0 / (BeepAttackTau * rate));
            _beepReleaseCoef = 1.0 - Math.Exp(-1.0 / (BeepReleaseTau * rate));
            _flatlineAttackCoef = 1.0 - Math.Exp(-1.0 / (FlatlineAttackTau * rate));
            _flatlineReleaseCoef = 1.0 - Math.Exp(-1.0 / (FlatlineReleaseTau * rate));
            _alarmAttackCoef = 1.0 - Math.Exp(-1.0 / (AlarmAttackTau * rate));
            _alarmReleaseCoef = 1.0 - Math.Exp(-1.0 / (AlarmReleaseTau * rate));
        }

        private static double Clamp01(float value)
        {
            if (!(value > 0f))
            {
                return 0.0;
            }
            if (value > 1f)
            {
                return 1.0;
            }
            return value;
        }

        private static double SanitizeFrequency(float hz, float fallback, int sampleRate)
        {
            double frequency = hz;
            if (double.IsNaN(frequency) || double.IsInfinity(frequency) || frequency < 20.0)
            {
                frequency = fallback;
            }
            double maximum = sampleRate * 0.45;
            if (frequency > maximum)
            {
                frequency = maximum;
            }
            return frequency;
        }
    }
}