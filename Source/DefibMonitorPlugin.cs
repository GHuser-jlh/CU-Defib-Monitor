using BepInEx;
using BepInEx.Configuration;

namespace DefibMonitor
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class DefibMonitorPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.doubao.cu.defibmonitor";
        public const string PluginName = "Defib Monitor Sound";
        public const string PluginVersion = "1.1.0";

        private void Awake()
        {
            ConfigEntry<bool> enabled = Config.Bind(
                "General",
                "Enabled",
                true,
                new ConfigDescription("启用或禁用除颤仪监护音效（含警报声）。"));

            ConfigEntry<bool> onlyOnTorso = Config.Bind(
                "General",
                "OnlyOnTorso",
                true,
                new ConfigDescription("仅在电极贴在躯干时发声（此时界面显示真实心率、血压和血氧，ECG 跟随心跳）。设为 false 后，只要打开手动除颤仪界面就按真实心率、血氧和 ECG 状态发声与报警。"));

            ConfigEntry<bool> debugLog = Config.Bind(
                "General",
                "DebugLog",
                false,
                new ConfigDescription("将进入/退出手动除颤仪界面、心率归零、警报触发/解除等状态写入 BepInEx/LogOutput.log，排查问题时开启。"));

            ConfigEntry<bool> alarmEnabled = Config.Bind(
                "Alarm",
                "AlarmEnabled",
                true,
                new ConfigDescription("启用 ECG 波形异常与低血氧警报声。"));

            ConfigEntry<float> ecgAbnormalThreshold = Config.Bind(
                "Alarm",
                "EcgAbnormalThreshold",
                1f,
                new ConfigDescription(
                    "当颤动进度 fibrillationProgress 超过此值时判定 ECG 波形异常并触发警报（0~100）。0 表示刚开始异常就报警；设为 100 可关闭 ECG 波形警报。",
                    new AcceptableValueRange<float>(0f, 100f)));

            ConfigEntry<float> spo2AlarmThreshold = Config.Bind(
                "Alarm",
                "Spo2AlarmThreshold",
                90f,
                new ConfigDescription(
                    "血氧饱和度低于此值（%）时触发警报（0~100）。设为 0 可关闭血氧警报。",
                    new AcceptableValueRange<float>(0f, 100f)));

            ConfigEntry<float> alarmVolume = Config.Bind(
                "Alarm",
                "AlarmVolume",
                0.36f,
                new ConfigDescription("警报声音量（0~1）。", new AcceptableValueRange<float>(0f, 1f)));

            ConfigEntry<float> ecgAlarmFrequency = Config.Bind(
                "Alarm",
                "EcgAlarmFrequency",
                1500f,
                new ConfigDescription("ECG 波形异常警报声的频率（Hz）。默认三组双响“嘀嘀 嘀嘀 嘀嘀”，每 1.6 秒重复。", new AcceptableValueRange<float>(400f, 3000f)));

            ConfigEntry<float> spo2AlarmFrequency = Config.Bind(
                "Alarm",
                "Spo2AlarmFrequency",
                1200f,
                new ConfigDescription("低血氧警报声的频率（Hz）。默认三连响“嘀 嘀 嘀”，每 2.4 秒重复。", new AcceptableValueRange<float>(400f, 3000f)));

            ConfigEntry<float> beepVolume = Config.Bind(
                "Sound",
                "BeepVolume",
                0.42f,
                new ConfigDescription("每次心跳“嘀”声的音量（0~1）。", new AcceptableValueRange<float>(0f, 1f)));

            ConfigEntry<float> beepFrequency = Config.Bind(
                "Sound",
                "BeepFrequency",
                1000f,
                new ConfigDescription("每次心跳“嘀”声的频率（Hz）。监护仪风格约 850~1100。", new AcceptableValueRange<float>(200f, 3000f)));

            ConfigEntry<int> beepDurationMs = Config.Bind(
                "Sound",
                "BeepDurationMs",
                90,
                new ConfigDescription("每次心跳“嘀”声的持续时间（毫秒）。", new AcceptableValueRange<int>(20, 200)));

            ConfigEntry<float> flatlineVolume = Config.Bind(
                "Sound",
                "FlatlineVolume",
                0.55f,
                new ConfigDescription("心率归零时长鸣“滴——”的音量（0~1），建议略高于哔声音量。", new AcceptableValueRange<float>(0f, 1f)));

            ConfigEntry<float> flatlineFrequency = Config.Bind(
                "Sound",
                "FlatlineFrequency",
                1000f,
                new ConfigDescription("心率归零时长鸣“滴——”的频率（Hz）。", new AcceptableValueRange<float>(200f, 3000f)));

            ConfigEntry<float> minBeepInterval = Config.Bind(
                "Sound",
                "MinBeepInterval",
                0.18f,
                new ConfigDescription("两次心跳哔声之间的最小间隔（秒）。心率极快时防止哔声叠在一起。", new AcceptableValueRange<float>(0.10f, 1.0f)));

            // Attach to BepInEx's own persistent manager object. A fresh GameObject created
            // during plugin Awake is still tied to the loading scene and is discarded when
            // the main menu scene finishes loading.
            DefibMonitorController controller = gameObject.AddComponent<DefibMonitorController>();
            controller.Initialize(
                Logger,
                enabled,
                onlyOnTorso,
                debugLog,
                alarmEnabled,
                ecgAbnormalThreshold,
                spo2AlarmThreshold,
                beepVolume,
                beepFrequency,
                beepDurationMs,
                flatlineVolume,
                flatlineFrequency,
                minBeepInterval,
                alarmVolume,
                ecgAlarmFrequency,
                spo2AlarmFrequency);

            Logger.LogInfo(string.Format(
                "Defib Monitor v{0} 已加载：仅躯干={1}，哔声 {2:0} Hz / 音量 {3:0.00} / 时长 {4} ms，长鸣 {5:0} Hz / 音量 {6:0.00}，最小间隔 {7:0.00} s；警报={8}（ECG 阈值 {9:0.##}，血氧 < {10:0.##}%，音量 {11:0.00}，ECG 警报 {12:0} Hz，血氧警报 {13:0} Hz）。",
                PluginVersion,
                onlyOnTorso.Value,
                beepFrequency.Value,
                beepVolume.Value,
                beepDurationMs.Value,
                flatlineFrequency.Value,
                flatlineVolume.Value,
                minBeepInterval.Value,
                alarmEnabled.Value,
                ecgAbnormalThreshold.Value,
                spo2AlarmThreshold.Value,
                alarmVolume.Value,
                ecgAlarmFrequency.Value,
                spo2AlarmFrequency.Value));
        }
    }
}