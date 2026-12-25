using System.Threading;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace DefibMonitor
{
    /// <summary>
    /// Lives on the BepInEx plugin's persistent manager object. Update() reads the live
    /// defibrillator state on the main thread and publishes a tiny lock-free control state;
    /// OnAudioFilterRead() renders the monitor tones on Unity's audio thread with
    /// sample-accurate continuity.
    /// </summary>
    public sealed class DefibMonitorController : MonoBehaviour
    {
        private const string SilenceClipName = "DefibMonitorSilence";

        private ConfigEntry<bool> _cfgEnabled;
        private ConfigEntry<bool> _cfgOnlyOnTorso;
        private ConfigEntry<bool> _cfgDebugLog;
        private ConfigEntry<bool> _cfgAlarmEnabled;
        private ConfigEntry<float> _cfgEcgAbnormalThreshold;
        private ConfigEntry<float> _cfgSpo2AlarmThreshold;
        private ConfigEntry<float> _cfgBeepVolume;
        private ConfigEntry<float> _cfgBeepFrequency;
        private ConfigEntry<int> _cfgBeepDurationMs;
        private ConfigEntry<float> _cfgFlatlineVolume;
        private ConfigEntry<float> _cfgFlatlineFrequency;
        private ConfigEntry<float> _cfgMinBeepInterval;
        private ConfigEntry<float> _cfgAlarmVolume;
        private ConfigEntry<float> _cfgEcgAlarmFrequency;
        private ConfigEntry<float> _cfgSpo2AlarmFrequency;

        private ManualLogSource _log;
        private MonitorBeatTracker _tracker;
        private MonitorSynth _synth;
        private AudioSource _audioSource;

        private volatile bool _audioActive;
        private volatile bool _audioFlatline;
        private volatile int _audioAlarmFlags;
        private int _beepSerial;
        private volatile float _beepVolume;
        private volatile float _beepFrequency;
        private volatile float _beepDurationSeconds;
        private volatile float _flatlineVolume;
        private volatile float _flatlineFrequency;
        private volatile float _alarmVolume;
        private volatile float _ecgAlarmFrequency;
        private volatile float _spo2AlarmFrequency;
        private volatile int _sampleRate;
        private volatile bool _audioReady;
        private volatile bool _debugLogEnabled;
        private int _debugAudioCallbacks;

        private bool _initialized;
        private int _loggedMode = -1;
        private bool _loggedFlatline;
        private int _loggedAlarmFlags;
        private int _loggedFlatlineAlarmFlags;
        private bool _loggedAudioCallback;
        private bool _loggedUpdateLoop;
        private bool _loggedFirstBeep;

        private void Awake()
        {
            _tracker = new MonitorBeatTracker();
            _synth = new MonitorSynth();
        }

        public void Initialize(
            ManualLogSource log,
            ConfigEntry<bool> enabled,
            ConfigEntry<bool> onlyOnTorso,
            ConfigEntry<bool> debugLog,
            ConfigEntry<bool> alarmEnabled,
            ConfigEntry<float> ecgAbnormalThreshold,
            ConfigEntry<float> spo2AlarmThreshold,
            ConfigEntry<float> beepVolume,
            ConfigEntry<float> beepFrequency,
            ConfigEntry<int> beepDurationMs,
            ConfigEntry<float> flatlineVolume,
            ConfigEntry<float> flatlineFrequency,
            ConfigEntry<float> minBeepInterval,
            ConfigEntry<float> alarmVolume,
            ConfigEntry<float> ecgAlarmFrequency,
            ConfigEntry<float> spo2AlarmFrequency)
        {
            _log = log;
            _cfgEnabled = enabled;
            _cfgOnlyOnTorso = onlyOnTorso;
            _cfgDebugLog = debugLog;
            _cfgAlarmEnabled = alarmEnabled;
            _cfgEcgAbnormalThreshold = ecgAbnormalThreshold;
            _cfgSpo2AlarmThreshold = spo2AlarmThreshold;
            _cfgBeepVolume = beepVolume;
            _cfgBeepFrequency = beepFrequency;
            _cfgBeepDurationMs = beepDurationMs;
            _cfgFlatlineVolume = flatlineVolume;
            _cfgFlatlineFrequency = flatlineFrequency;
            _cfgMinBeepInterval = minBeepInterval;
            _cfgAlarmVolume = alarmVolume;
            _cfgEcgAlarmFrequency = ecgAlarmFrequency;
            _cfgSpo2AlarmFrequency = spo2AlarmFrequency;

            _sampleRate = SanitizeSampleRate(AudioSettings.outputSampleRate);
            ApplyConfigValues();

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.loop = true;
            _audioSource.spatialBlend = 0f;
            _audioSource.volume = 1f;
            _audioSource.pitch = 1f;
            _audioSource.priority = 0;
            _audioSource.bypassEffects = false;
            _audioSource.bypassListenerEffects = false;
            _audioSource.bypassReverbZones = true;
            _audioSource.reverbZoneMix = 0f;
            _audioSource.dopplerLevel = 0f;
            _audioSource.clip = AudioClip.Create(SilenceClipName, 44100, 1, 44100, false);

            _audioReady = true;
            _audioSource.Play();
            _initialized = true;
        }

        private void Update()
        {
            if (!_initialized)
            {
                return;
            }

            _sampleRate = SanitizeSampleRate(AudioSettings.outputSampleRate);
            if (_audioSource != null && !_audioSource.isPlaying)
            {
                _audioSource.Play();
            }
            ApplyConfigValues();

            bool enabled = _cfgEnabled.Value;
            bool onlyOnTorso = _cfgOnlyOnTorso.Value;
            bool debugLog = _cfgDebugLog.Value;
            bool alarmEnabled = _cfgAlarmEnabled.Value;
            float ecgThreshold = SanitizeThreshold(_cfgEcgAbnormalThreshold.Value, MonitorAlarmRules.DefaultEcgThreshold);
            float spo2Threshold = SanitizeThreshold(_cfgSpo2AlarmThreshold.Value, MonitorAlarmRules.DefaultSpo2Threshold);
            _debugLogEnabled = debugLog;

            int mode = 0;
            bool active = false;
            bool flatline = false;
            bool triggerBeep = false;
            float heartRate = 0f;
            float heartProgress = 0f;
            float fibrillationProgress = 0f;
            float bloodOxygen = 0f;

            if (enabled)
            {
                MinigameBase minigameBase = MinigameBase.main;
                ManualDefibMinigame defib = minigameBase != null
                    ? minigameBase.currentMinigame as ManualDefibMinigame
                    : null;

                if (defib != null)
                {
                    Limb limb = defib.limb;
                    Body body = limb != null ? limb.body : null;
                    bool onTorso = body != null
                        && body.limbs != null
                        && body.limbs.Length > 1
                        && limb == body.limbs[1];

                    if (body != null && (!onlyOnTorso || onTorso))
                    {
                        heartRate = body.heartRate;
                        heartProgress = body.heartProg;
                        fibrillationProgress = body.fibrillationProgress;
                        bloodOxygen = body.bloodOxygen;
                        MonitorDecision decision = _tracker.Update(
                            true,
                            heartRate,
                            heartProgress,
                            Time.unscaledTimeAsDouble,
                            _cfgMinBeepInterval.Value);
                        active = decision.Active;
                        flatline = decision.Flatline;
                        triggerBeep = decision.TriggerBeep;
                        mode = 1;
                    }
                    else
                    {
                        mode = 2;
                    }
                }
            }

            if (!active)
            {
                _tracker.Update(false, 0f, 0f, 0.0, 0f);
            }

            int rawAlarmFlags = 0;
            int alarmFlags = 0;
            if (active && alarmEnabled)
            {
                rawAlarmFlags = MonitorAlarmRules.Evaluate(
                    true,
                    false,
                    fibrillationProgress,
                    bloodOxygen,
                    ecgThreshold,
                    spo2Threshold);
                alarmFlags = flatline ? 0 : rawAlarmFlags;
            }

            if (active)
            {
                _audioActive = true;
                _audioFlatline = flatline;
                _audioAlarmFlags = alarmFlags;
                if (triggerBeep && !flatline)
                {
                    Interlocked.Increment(ref _beepSerial);
                }
            }
            else
            {
                _audioActive = false;
                _audioFlatline = false;
                _audioAlarmFlags = 0;
            }

            if (debugLog && _log != null)
            {
                if (!_loggedUpdateLoop)
                {
                    _loggedUpdateLoop = true;
                    _log.LogInfo(string.Format(
                        "监护驱动运行中：AudioSource.isPlaying={0}，采样率 {1} Hz，输出声道模式 {2}。",
                        _audioSource != null && _audioSource.isPlaying,
                        _sampleRate,
                        AudioSettings.speakerMode));
                }

                if (!_loggedAudioCallback)
                {
                    int callbacks = Volatile.Read(ref _debugAudioCallbacks);
                    if (callbacks > 0)
                    {
                        _loggedAudioCallback = true;
                        _log.LogInfo(string.Format(
                            "音频回调运行正常：采样率 {0} Hz，已渲染 {1} 个缓冲区。",
                            _sampleRate, callbacks));
                    }
                }

                if (mode != _loggedMode)
                {
                    if (mode == 1)
                    {
                        _log.LogInfo(string.Format(
                            "进入手动除颤仪监护（心率 {0:0} BPM，心跳相位 {1:0.00}）。",
                            heartRate, heartProgress));
                    }
                    else if (mode == 2)
                    {
                        _log.LogInfo("检测到手动除颤仪界面，但电极未贴在躯干；OnlyOnTorso=true 时保持静音。");
                    }
                    else if (_loggedMode == 1)
                    {
                        _log.LogInfo("已退出手动除颤仪界面，停止监护音效。");
                    }
                    _loggedMode = mode;
                    _loggedFlatline = false;
                    _loggedAlarmFlags = 0;
                    _loggedFlatlineAlarmFlags = 0;
                    _loggedFirstBeep = false;
                }

                if (mode == 1 && triggerBeep && !flatline && !_loggedFirstBeep)
                {
                    _loggedFirstBeep = true;
                    _log.LogInfo(string.Format(
                        "心跳同步成功：已触发心跳哔声（心率 {0:0} BPM，心跳相位 {1:0.00}）。",
                        heartRate, heartProgress));
                }

                if (mode == 1 && flatline != _loggedFlatline)
                {
                    if (flatline)
                    {
                        _log.LogInfo("心率为 0，开始持续长鸣。");
                    }
                    else
                    {
                        _log.LogInfo(string.Format("心率恢复为 {0:0} BPM，结束长鸣并恢复心跳哔声。", heartRate));
                    }
                    _loggedFlatline = flatline;
                }

                if (mode == 1 && flatline)
                {
                    if (rawAlarmFlags != _loggedFlatlineAlarmFlags)
                    {
                        if (rawAlarmFlags != 0)
                        {
                            _log.LogInfo("心率归零长鸣优先：暂不播放警报（" + DescribeAlarmCauses(
                                rawAlarmFlags, fibrillationProgress, bloodOxygen, ecgThreshold, spo2Threshold) + "）。");
                        }
                        _loggedFlatlineAlarmFlags = rawAlarmFlags;
                    }
                    _loggedAlarmFlags = 0;
                }
                else if (mode == 1)
                {
                    _loggedFlatlineAlarmFlags = 0;
                    if (alarmFlags != _loggedAlarmFlags)
                    {
                        if (alarmFlags != 0)
                        {
                            _log.LogInfo("警报触发：" + DescribeAlarmCauses(
                                alarmFlags, fibrillationProgress, bloodOxygen, ecgThreshold, spo2Threshold) + "。");
                        }
                        else
                        {
                            _log.LogInfo("ECG 波形与血氧恢复正常，停止警报。");
                        }
                        _loggedAlarmFlags = alarmFlags;
                    }
                }
            }
        }

        private static string DescribeAlarmCauses(
            int flags,
            float fibrillationProgress,
            float bloodOxygen,
            float ecgThreshold,
            float spo2Threshold)
        {
            bool ecg = (flags & MonitorAlarmRules.EcgAbnormal) != 0;
            bool lowOxygen = (flags & MonitorAlarmRules.LowBloodOxygen) != 0;
            if (ecg && lowOxygen)
            {
                return string.Format(
                    "ECG 波形异常（颤动进度 {0:0.0}，阈值 {1:0.##}）且血氧低于 {2:0.##}%（当前 {3:0.0}%）",
                    fibrillationProgress, ecgThreshold, spo2Threshold, bloodOxygen);
            }
            if (ecg)
            {
                return string.Format(
                    "ECG 波形异常（颤动进度 {0:0.0}，阈值 {1:0.##}）",
                    fibrillationProgress, ecgThreshold);
            }
            return string.Format(
                "血氧低于 {0:0.##}%（当前 {1:0.0}%）",
                spo2Threshold, bloodOxygen);
        }

        private void ApplyConfigValues()
        {
            _beepVolume = _cfgBeepVolume.Value;
            _beepFrequency = _cfgBeepFrequency.Value;
            int durationMs = _cfgBeepDurationMs.Value;
            if (durationMs < 5)
            {
                durationMs = 5;
            }
            else if (durationMs > 1000)
            {
                durationMs = 1000;
            }
            _beepDurationSeconds = durationMs * 0.001f;
            _flatlineVolume = _cfgFlatlineVolume.Value;
            _flatlineFrequency = _cfgFlatlineFrequency.Value;
            _alarmVolume = _cfgAlarmVolume.Value;
            _ecgAlarmFrequency = _cfgEcgAlarmFrequency.Value;
            _spo2AlarmFrequency = _cfgSpo2AlarmFrequency.Value;
        }

        private static int SanitizeSampleRate(int rate)
        {
            return rate >= 8000 ? rate : 44100;
        }

        private static float SanitizeThreshold(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }
            if (value < 0f)
            {
                return 0f;
            }
            if (value > 100f)
            {
                return 100f;
            }
            return value;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }
            if (!_audioReady || _synth == null)
            {
                System.Array.Clear(data, 0, data.Length);
                return;
            }

            MonitorAudioParams parameters = new MonitorAudioParams
            {
                Active = _audioActive,
                Flatline = _audioFlatline,
                AlarmFlags = _audioAlarmFlags,
                BeepSerial = Volatile.Read(ref _beepSerial),
                BeepVolume = _beepVolume,
                BeepFrequency = _beepFrequency,
                BeepDurationSeconds = _beepDurationSeconds,
                FlatlineVolume = _flatlineVolume,
                FlatlineFrequency = _flatlineFrequency,
                AlarmVolume = _alarmVolume,
                EcgAlarmFrequency = _ecgAlarmFrequency,
                Spo2AlarmFrequency = _spo2AlarmFrequency
            };
            _synth.Render(data, channels, _sampleRate, parameters);
            if (_debugLogEnabled)
            {
                Interlocked.Increment(ref _debugAudioCallbacks);
            }
        }

        private void OnDestroy()
        {
            _audioReady = false;
            _audioActive = false;
            _audioFlatline = false;
            _audioAlarmFlags = 0;
        }
    }
}