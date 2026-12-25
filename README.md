# Defib Monitor Sound v1.1.0

为《Casualties: Unknown》的手动除颤仪（`ManualDefibMinigame`）添加监护仪提示音与警报声。

- **正常心律**：每次心跳发出短促的“嘀”声。触发点对齐游戏自身的心跳相位（与 ECG、心音的 QRS 相位一致），所以心率变快/变慢时节奏会立即跟着变化。
- **心率归零**：心率显示为 0（`heartRate < 0.5`）时，立即切换成连续不间断的“滴——”长鸣，直到心率恢复或退出手动除颤仪界面。
- **ECG 波形异常警报**：当游戏的颤动进度 `fibrillationProgress` 超过阈值（默认 `1`，ECG 波形开始偏离正常曲线）时，在心跳哔声之外叠加高频“嘀嘀 嘀嘀 嘀嘀”警报（默认 1500 Hz，每 1.6 秒重复）。
- **低血氧警报**：当血氧 `bloodOxygen` 低于 90% 时，叠加“嘀 嘀 嘀”三连响警报（默认 1200 Hz，每 2.4 秒重复）。
- **警报优先级**：心率归零长鸣 > ECG 异常警报 > 低血氧警报。两种警报条件同时存在时播放 ECG 异常警报；心率归零时长鸣优先、暂不播放周期警报，心率恢复后若条件仍存在会自动恢复警报。
- **界面联动**：进入手动除颤仪界面（且电极贴在躯干）时开始；退出手动除颤仪界面、电极未贴在躯干或禁用模组时静音。长鸣淡出后无缝恢复按心跳哔声。
- **不依赖外部音频文件**：所有声音由音频线程实时合成（正弦波 + 淡入淡出包络），没有循环接缝，也不会因帧率波动产生断音。

## 安装状态

已安装到游戏目录：

```
D:\Game data\steamapps\common\Casualties Unknown\BepInEx\plugins\DefibMonitor.dll
```

手动安装：把项目根目录的 `DefibMonitor.dll` 复制到游戏的 `BepInEx\plugins\` 文件夹即可。不需要额外依赖或资源文件。

GitHub 仓库中的 DLL 以 `DefibMonitor.dll.gz.b64`（GZip + Base64）形式备份；运行仓库根目录的 `Restore-Dll.ps1` 即可还原并自动校验 SHA256（`766CFC898ECB8B84C782D7094E0475300F74786A58FC3B9D144BF1B16D26FC00`），也可以直接用 `Source\build.ps1` 从源码重新编译。

## 配置

首次进入游戏后会自动生成：

```
BepInEx\config\com.doubao.cu.defibmonitor.cfg
```

| 分组 | 配置项 | 默认值 | 说明 |
| --- | --- | --- | --- |
| General | `Enabled` | `true` | 总开关（含警报声） |
| General | `OnlyOnTorso` | `true` | 仅在电极贴在躯干、界面显示真实心率/血氧时发声与报警。`false` 表示只要打开手动除颤仪界面就按真实心率、血氧和 ECG 状态发声与报警（即使界面心率一栏显示 `0`、血氧显示 `n/a`） |
| General | `DebugLog` | `false` | 把音频回调、进入/退出除颤仪界面、首次心跳哔声、心率归零/恢复、警报触发/解除写入 `BepInEx\LogOutput.log` |
| Alarm | `AlarmEnabled` | `true` | 启用 ECG 波形异常与低血氧警报声 |
| Alarm | `EcgAbnormalThreshold` | `1` | 颤动进度超过此值判定 ECG 波形异常（0~100）。`0` 表示刚开始异常就报警；设为 `100` 可关闭 ECG 波形警报 |
| Alarm | `Spo2AlarmThreshold` | `90` | 血氧低于此值（%）触发警报（0~100）。设为 `0` 可关闭血氧警报 |
| Alarm | `AlarmVolume` | `0.36` | 警报声音量（0~1） |
| Alarm | `EcgAlarmFrequency` | `1500` | ECG 异常警报频率（Hz，400~3000），默认节奏为三组双响“嘀嘀 嘀嘀 嘀嘀” |
| Alarm | `Spo2AlarmFrequency` | `1200` | 低血氧警报频率（Hz，400~3000），默认节奏为三连响“嘀 嘀 嘀” |
| Sound | `BeepVolume` | `0.42` | 每次心跳“嘀”声的音量（0~1） |
| Sound | `BeepFrequency` | `1000` | “嘀”声频率（Hz，200~3000） |
| Sound | `BeepDurationMs` | `90` | 每次“嘀”声的持续时间（毫秒，20~200） |
| Sound | `FlatlineVolume` | `0.55` | 心率归零时“滴——”长鸣的音量（0~1） |
| Sound | `FlatlineFrequency` | `1000` | 长鸣频率（Hz，200~3000） |
| Sound | `MinBeepInterval` | `0.18` | 两次哔声的最小间隔（秒），防止极快心率时糊成一片 |

调参建议：

- 觉得哔声太吵：降低 `BeepVolume`（如 `0.30`）或缩短 `BeepDurationMs`（如 `70`）。
- 觉得警报太吵或太轻：调整 `AlarmVolume`（如 `0.28`~`0.45`）。
- 想单独关闭某一类警报：把 `EcgAbnormalThreshold` 设为 `100`（关闭 ECG 异常警报），或把 `Spo2AlarmThreshold` 设为 `0`（关闭低血氧警报）；关闭全部警报则把 `AlarmEnabled` 设为 `false`。
- 想更早/更晚收到 ECG 异常警报：降低或提高 `EcgAbnormalThreshold`（例如 `0.1` 更敏感，`10` 更保守）。
- 想要更接近常见床旁监护仪的心跳音色：`BeepFrequency` 可试 `950`~`1050`。
- 长鸣太刺耳：降低 `FlatlineVolume` 或把 `FlatlineFrequency` 调到 `850`~`950`。
- 排查问题时把 `DebugLog` 设为 `true`，进入一次除颤界面后查看 `BepInEx\LogOutput.log` 中 `Defib Monitor Sound` 的日志。

## 兼容性与实现说明

- 运行环境：BepInEx 5.4.23.3（x64），Unity 2022.3.62。
- 仅监听 `MinigameBase.main.currentMinigame` 是否为 `ManualDefibMinigame`，并只读 `Body.heartRate`、`Body.heartProg`、`Body.fibrillationProgress`、`Body.bloodOxygen`，不修改游戏逻辑、存档或物品数据，也不使用 Harmony 补丁，避免与其他模组抢占补丁点。
- 只影响玩家手动使用的除颤仪（`ManualDefibMinigame`），不会给 AED 自动除颤器加音效。
- 音频通过一个常驻的 2D `AudioSource` 与 `OnAudioFilterRead` 输出；不经过游戏的 3D 混响区域，但受游戏总音量/系统音量控制。
- 警报声与心跳哔声可同时播放，总音量限幅在 [-1, 1] 内；警报节奏由采样时钟驱动，不受帧率影响。
- 通过 BepInEx 配置管理器修改音效参数可即时生效；直接手动编辑 `.cfg` 文件后需重启游戏。`Enabled` 可随时开关。

## 验证记录

- 心跳节拍跟踪、警报规则与音频合成自动化测试：3135 项检查全部通过，覆盖 72 BPM 节拍/间隔、界面中途打开、极快心率限频、心率归零与恢复、长鸣连续性、ECG 异常警报 1500 Hz 三组双响节奏、低血氧警报 1200 Hz 三连响节奏、两种警报同时触发时的优先级、警报切换/淡出、长鸣压制警报、心跳与警报同时输出的限幅、41.1/48/96 kHz 采样率、1/2/4/6 声道以及回调块大小无关性。
- 实际启动游戏验证：BepInEx 成功加载 `Defib Monitor Sound 1.1.0`；驱动 `Update` 正常运行；`OnAudioFilterRead` 在 48 kHz 立体声下持续渲染（测试时已渲染 43 个缓冲区）；日志无异常。
- 游戏进程内模拟截图中的手动除颤仪躯干界面验证（临时探针驱动真实 `MinigameBase`/`ManualDefibMinigame` 与 `Body` 字段）：79 BPM、血氧 100% 时仅心跳哔声；颤动进度 25 时触发 ECG 异常警报；血氧 88% 时切换为低血氧警报；颤动进度 20 且血氧 88% 时同时判定并优先 ECG 警报；恢复正常后停止警报；心率归零时长鸣优先、暂不播放警报；心率恢复 72 BPM 后恢复心跳哔声；血氧降至 85% 时再次触发警报；关闭界面后全部停止。全程无异常。
- 测试完成后已关闭游戏、移除临时探针，`DebugLog` 已恢复默认 `false`，存档未改动。

## 源码

`Source/` 目录：

- `DefibMonitorPlugin.cs`：BepInEx 入口与配置项定义
- `DefibMonitorController.cs`：界面/心率/颤动进度/血氧读取、线程安全状态发布、`OnAudioFilterRead`
- `MonitorBeatTracker.cs`：与心跳相位同步的节拍判定
- `MonitorAlarmRules.cs`：ECG 异常与低血氧警报规则、优先级选择
- `MonitorSynth.cs`：实时音效与警报波形合成（纯 C#，可单独测试）
- `build.ps1`：使用 Windows 自带 .NET Framework 编译器重新编译（重新编译后的文件哈希可能与随附 DLL 略有不同，功能相同）

重新编译示例：

```powershell
.\Source\build.ps1
```
