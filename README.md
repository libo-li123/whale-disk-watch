# whale-disk-watch（小鲸鱼磁盘哨兵）

Windows 磁盘健康监控小程序，开源、免费、MIT 许可，计划通过 GitHub 分发。

## 定位

- 目标平台：Windows 10/11。
- 技术栈：.NET Framework 4.8、WinForms、纯 C# 代码界面。
- 依赖：只使用 Framework 自带程序集，不使用 NuGet 或第三方运行时。
- 分发形态：单 exe、多模式入口。
- 隐私：纯本地运行，零遥测，不联网上传数据。
- 标识保护：序列号和 UniqueId 只报告可读性，快照使用本地计算的设备哈希做关联。
- 数据缺失：读不到的字段显示“无法判定”，内部保持 `null`，不把 `null` 当作 0。

当前版本为 **0.1.0-pre-alpha**。T0、T1、T2 均已完成。

- **T0** 建立了项目结构、构建脚本、独立测试运行器和 CI 工作流。
- **T1** 实现了 Windows 真实磁盘采集和本地 JSONL 历史记录。
- **T2** 实现了趋势分析、告警、WinForms 主窗口和 `--status` 文本摘要。

## 查看磁盘状态

双击 `bin\WhaleDiskWatch.exe` 查看最近一次有效采集的 UTC 时间、物理盘健康与温度、Wear、各固定卷的剩余空间及当前告警。首次使用请点击**手动刷新**或按 **F5**。每次刷新在后台采集一次并追加历史，刷新期间不能重复启动。打开窗口和查看状态都不会自动采集。

趋势显示最近 10 次采样窗口内，当前值相对最早有效值的净变化。温度以 °C 表示，Wear 和卷剩余比例以百分点表示。括号内是有效样本数。当前读数缺失显示“无法判定”，有效样本少于两次显示“数据不足”。只按本机设备哈希关联，同名设备、相同盘符或枚举顺序不能用于推断趋势。

| 监测项 | 触发条件 | 恢复条件 |
| --- | --- | --- |
| 磁盘或卷健康 | 注意时立即提醒，警告时立即告警 | 明确返回正常 |
| 固定卷剩余 | 低于 15% 提醒，低于 10% 警告 | 回到 10% 降为提醒，达到 15% 解除 |
| 温度 | 连续两次达到 70 °C，首次仅显示待确认 | 降至 65 °C 或以下 |
| Wear | 相邻两次升高至少 5 个百分点 | 连续两次增量均为 0 至 4 个百分点 |

温度确认、Wear 比较和 Wear 恢复要求相邻采样间隔不超过 24 小时。缺测或损坏行中断连续判断。已触发的同一设备、同一规则只列一条，级别改变时更新。读数缺失时保留已有告警并标记“无法判定”，不会因此解除告警。没有已确认的告警也可能有缺失指标。

## 命令行模式

```text
WhaleDiskWatch.exe
WhaleDiskWatch.exe --collect
WhaleDiskWatch.exe --history
WhaleDiskWatch.exe --history 5
WhaleDiskWatch.exe --status
WhaleDiskWatch.exe --self-test
WhaleDiskWatch.exe --version
```

- 无参数启动 WinForms 主窗口。
- `--collect` 只读查询物理盘、可靠性计数器和固定卷，输出一行 JSON，并将同一份快照追加到本地历史。
- `--history [N]` 按追加顺序从新到旧输出最近 N 条有效摘要的 JSON 数组。N 为正整数，默认 10。没有历史时返回空数组。
- `--status` 只读历史，按 UTF-8 输出采集时间、计数、设备读数、趋势和当前告警。设备和告警行由制表符分隔各个 `字段=值`。需要新读数时先运行一次 `--collect`。
- `--self-test` 使用合成数据执行内置断言。
- `--version`：输出版本号。
- 正常完成返回 0，包括有告警、部分字段未知或没有历史的情况。无效参数返回 2。历史读写失败返回 1，追加失败时仍输出本次快照。采集接口的局部失败在快照内记录。

PowerShell 可用管道等待图形子系统程序完成并解析 JSON。

```powershell
$snapshot = .\bin\WhaleDiskWatch.exe --collect | ConvertFrom-Json
$snapshot.Disks | Select-Object HealthStatus, OperationalStatus, MediaType, BusType, CapacityBytes, TemperatureCelsius, Wear
$snapshot.Volumes | Select-Object DriveLetter, FileSystem, CapacityBytes, FreeBytes
.\bin\WhaleDiskWatch.exe --history 5 | ConvertFrom-Json
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
.\bin\WhaleDiskWatch.exe --status | Out-String
```

## 快照和历史

格式版本 1 的快照包含 UTC 采集时间、物理盘数组、固定卷数组和查询异常。容量和可用空间以字节计，温度以摄氏度计，Wear 保留 Windows 返回的磨损百分比。没有盘符的固定卷也会保留。

每个设备的 `Sources` 列出字段来源。`Issues` 中的 `Missing` 表示没有值，`AccessDenied` 表示权限不足，`Unsupported` 表示接口或驱动不支持，`Failed` 表示其他采集或转换失败。缺失值为 `null`，明确返回的 0 会保留。没有盘符也会计入缺失字段。

历史文件位于 `%LOCALAPPDATA%\WhaleDiskWatch\history.jsonl`，每次手动采集追加一行 UTF-8 快照。摘要包含 UTC 时间、盘和卷数量、当次已知的最高温度与最大 Wear，以及查询和字段异常总数。读取会跳过损坏记录，末行写入中断后仍可继续追加。历史目前不会自动清理。

设备哈希可以关联本机多次采集。历史仍含型号、容量和盘符等设备信息，请将文件保留在本地。

## 免安装构建

构建机需要已经存在 .NET Framework 4.8 自带的 Framework 64 位 C# 编译器：

```text
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
```

源码使用 UTF-8 编码，构建脚本固定传入 `/platform:x64 /codepage:65001`，并限制 C# 5 语法。项目不安装 SDK、不还原 NuGet、不联网下载依赖。

在项目根目录运行：

```bat
build.bat
```

或：

```powershell
powershell.exe -NoProfile -File .\build.ps1
```

输出文件：

```text
bin\WhaleDiskWatch.exe
bin\WhaleDiskWatch.Tests.exe
```

运行测试：

```bat
bin\WhaleDiskWatch.Tests.exe
```

独立测试覆盖 T1 采集与历史，以及 T2 趋势、告警边界、缺测、恢复、重复抑制和文本脱敏。两套测试都不查询真实磁盘。

## 当前限制

状态分析按需回放本地历史，没有定时采集或后台通知。温度和 Wear 取决于系统权限、设备以及驱动支持。阈值用于提示人工检查，不能预测磁盘剩余寿命。当前不执行测速、全盘扫描、写入测试、`chkdsk`、碎片整理、分区操作、固件更新或电源配置修改。

本仓库不保存真实机器的序列号、UniqueId、探针原始报告或本地日志。
