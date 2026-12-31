using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.App;
using WhaleDiskWatch.Core;
using WhaleDiskWatch.History;

namespace WhaleDiskWatch.Tests
{
    public static partial class TestRunner
    {
        private static StorageSnapshot Reading(int hour, int? temperature = 35, int? wear = 0, long? free = 3000)
        {
            StorageSnapshot sample = StorageSnapshot.Create();
            sample.CollectedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddHours(hour).ToString("o", CultureInfo.InvariantCulture);
            sample.Disks.Add(new DiskSnapshot {
                DeviceHash = "disk-a", TemperatureCelsius = temperature, Wear = wear, Health = HealthStatus.Normal
            });
            sample.Volumes.Add(new VolumeSnapshot {
                DeviceHash = "volume-a", DriveLetter = 'X', CapacityBytes = 10000, FreeBytes = free, Health = HealthStatus.Normal
            });
            return sample;
        }

        private static StatusReport Analyze(params StorageSnapshot[] samples)
        {
            return StatusAnalyzer.Analyze(samples);
        }

        private static string StatusOutput(StatusReport report)
        {
            StringWriter writer = new StringWriter();
            StatusText.Write(writer, report);
            return writer.ToString();
        }

        private static void TestTrends()
        {
            WithHistory(delegate(HistoryStore history, string path)
            {
                for (int i = 0; i <= 10; i++)
                    history.Append(Json(Reading(i, i == 4 ? null : (int?)(30 + i), i, 5000 - i * 125)));

                StatusReport report = StatusAnalyzer.Analyze(history.ReadRecords());
                DeviceStatus disk = report.Disks[0];
                Assert(disk.Temperature.Count == 9 && disk.Temperature.Delta == 9, "温度窗口或缺失过滤错误。");
                Assert(disk.Wear.Count == 10 && disk.Wear.Delta == 9 && !disk.WearAlert.Active, "缓慢累计磨损被当成跃升。");
                Assert(report.Volumes[0].FreePercent.Delta == -11.25m, "剩余比例净变化错误。");
                string text = StatusOutput(report);
                Assert(text.Contains("上升 9 °C") && text.Contains("下降 11.25 个百分点"), "趋势方向或单位错误。");
                history.Append(Json(Reading(11, null, 2, null)));
                report = StatusAnalyzer.Analyze(history.ReadRecords());
                Assert(report.Disks[0].Temperature.Delta == null && report.Volumes[0].FreePercent.Delta == null,
                    "缺测时仍显示过去的变化。");
                Assert(report.Disks[0].Wear.Delta == 0 && StatusOutput(report).Contains("持平"), "零变化错误。");
            });
        }

        private static void TestAssociation()
        {
            StorageSnapshot a = Reading(0, 70, 1);
            StorageSnapshot b = Reading(1, 72, 2);
            a.Disks.Add(new DiskSnapshot { DeviceHash = "disk-b", TemperatureCelsius = 50, Wear = 50 });
            b.Disks.Insert(0, new DiskSnapshot { DeviceHash = "disk-b", TemperatureCelsius = 47, Wear = 50 });
            b.Volumes[0].DriveLetter = null;
            b.Volumes[0].FreeBytes = 2500;
            StatusReport report = Analyze(a, b);
            Assert(report.Disks[0].Temperature.Delta == -3 && report.Disks[1].Temperature.Delta == 2
                && report.Alerts.Count == 1 && report.Alerts[0].Key == report.Disks[1].Name, "换序导致串盘。");
            Assert(report.Volumes[0].FreePercent.Delta == -5 && StatusOutput(report).Contains("无盘符"), "无盘符卷丢失关联。");

            a.Disks[0].DeviceHash = b.Disks[1].DeviceHash = null;
            b.Disks[1].Health = HealthStatus.Warning;
            b.Volumes[0].DeviceHash = "replacement";
            b.Volumes[0].DriveLetter = 'X';
            b.Volumes[0].FreeBytes = 0;
            report = Analyze(a, b);
            Assert(!report.Disks[1].HeatAlert.Active && report.Disks[1].Temperature.Delta == null
                && report.Disks[1].HealthAlert.Active, "无哈希时应只判断即时异常。");
            Assert(report.Volumes[0].FreePercent.Delta == null && report.Volumes[0].SpaceAlert.Active,
                "不应按盘符拼接不同卷。");
            b.Disks[1].DeviceHash = b.Disks[0].DeviceHash;
            report = Analyze(a, b);
            Assert(report.Disks[0].Wear.Delta == null && report.Disks[1].Wear.Delta == null, "重复哈希无法唯一关联。");
        }

        private static void TestInsufficient()
        {
            StatusReport empty = Analyze();
            Assert(empty.HasUnknown && StatusOutput(empty).Contains("数据不足")
                && StatusOutput(empty).Contains("无法判定"), "空历史不应显示正常。");
            StatusReport report = Analyze(Reading(0, 0, 0, 0));
            string text = StatusOutput(report);
            Assert(report.Disks[0].Temperature.Current == 0 && text.Contains("温度=0 °C") && text.Contains("Wear=0%"),
                "零读数丢失。");
            Assert(report.Disks[0].Wear.Delta == null && text.Contains("数据不足")
                && report.Volumes[0].SpaceAlert.Level == AlertLevel.Warning, "单样本趋势或零剩余判定错误。");
            report = Analyze(Reading(0, null, null, null), Reading(1));
            Assert(report.Disks[0].Temperature.Delta == null && report.Disks[0].WearAlert.Unknown
                && report.Volumes[0].FreePercent.Delta == null, "一个有效读数不足以判断趋势。");
            StorageSnapshot failed = StorageSnapshot.Create();
            failed.Issues["query"] = "Failed";
            report = Analyze(failed);
            Assert(report.HasUnknown && report.Alerts.Count == 0 && StatusOutput(report).Contains("物理磁盘无法判定"),
                "查询失败应显示无法判定。");
        }

        private static void TestHealthAlerts()
        {
            StorageSnapshot first = Reading(0);
            first.Disks[0].Health = HealthStatus.Attention;
            first.Volumes[0].Health = HealthStatus.Warning;
            StatusReport report = Analyze(first);
            Assert(report.Alerts.Count == 2 && report.Disks[0].HealthAlert.Level == AlertLevel.Reminder
                && report.Volumes[0].HealthAlert.Level == AlertLevel.Warning, "健康异常未即时告警。");
            StorageSnapshot next = Reading(1);
            next.Disks[0].Health = HealthStatus.Warning;
            report = Analyze(first, next);
            Assert(report.Alerts.Count == 1 && !report.Disks[0].HealthAlert.Repeated
                && report.Disks[0].HealthAlert.Level == AlertLevel.Warning, "恢复或升级被抑制。");
            Assert(Analyze(first, next, Reading(2)).Alerts.Count == 0, "健康恢复未解除告警。");
        }

        private static void TestSpaceAlerts()
        {
            StorageSnapshot normal = Reading(0, free: 1500);
            StorageSnapshot reminder = Reading(1, free: 1499);
            StorageSnapshot boundary = Reading(2, free: 1000);
            StorageSnapshot warning = Reading(3, free: 999);
            Assert(!Analyze(normal).Volumes[0].SpaceAlert.Active, "15% 不应告警。");
            Assert(Analyze(reminder).Volumes[0].SpaceAlert.Level == AlertLevel.Reminder, "14.99% 应提醒。");
            Alert alert = Analyze(reminder, boundary).Volumes[0].SpaceAlert;
            Assert(alert.Level == AlertLevel.Reminder && alert.Repeated, "10% 应保持提醒。");
            StatusReport report = Analyze(reminder, boundary, warning);
            alert = report.Volumes[0].SpaceAlert;
            Assert(report.Alerts.Count == 1 && alert.Level == AlertLevel.Warning && !alert.Repeated, "9.99% 应升级到警告。");
            report = Analyze(warning, Reading(4, free: 1000));
            Assert(report.Volumes[0].SpaceAlert.Level == AlertLevel.Reminder, "回升至 10% 应降级。");
            Assert(Analyze(warning, Reading(4, free: 1500)).Alerts.Count == 0, "回升至 15% 应恢复。");

            StorageSnapshot large = Reading(0, free: 899999999999999999L);
            large.Volumes[0].CapacityBytes = 9000000000000000000L;
            report = Analyze(large);
            Assert(report.Volumes[0].SpaceAlert.Level == AlertLevel.Warning && StatusOutput(report).Contains("9.99%"),
                "应按未舍入的比例判定，不能溢出。");
            foreach (long? capacity in new long?[] { null, 0, -1, 10 })
            {
                StorageSnapshot invalid = Reading(0);
                invalid.Volumes[0].CapacityBytes = capacity;
                report = Analyze(invalid);
                Assert(report.Volumes[0].SpaceAlert.Unknown && report.Alerts.Count == 0, "无效容量不能视为正常或告警。");
            }
        }

        private static void TestHeatAlerts()
        {
            StorageSnapshot spike = Reading(0, 85);
            StorageSnapshot below = Reading(1, 69);
            StorageSnapshot hot = Reading(2, 70);
            StorageSnapshot confirmed = Reading(3, 70);
            Assert(Analyze(spike).Disks[0].HeatPending && Analyze(spike, below, hot).Alerts.Count == 0,
                "单次高温或不连续高温不能触发。");
            StatusReport report = Analyze(hot, confirmed);
            Alert first = report.Disks[0].HeatAlert;
            Assert(first.Level == AlertLevel.Warning && !first.Repeated && !report.Disks[0].HeatPending,
                "连续达到 70 °C 应触发一次。");
            report = Analyze(hot, confirmed, Reading(4, 80), Reading(5, 66));
            Alert active = report.Disks[0].HeatAlert;
            Assert(report.Alerts.Count == 1 && active.Repeated && active.SinceUtc == first.SinceUtc,
                "高温告警重复或提前解除。");
            Assert(Analyze(hot, confirmed, Reading(4, 65)).Alerts.Count == 0, "65 °C 应恢复。");
            report = Analyze(hot, confirmed, Reading(4, 65), Reading(5, 70), Reading(6, 71));
            Assert(report.Alerts.Count == 1 && !report.Disks[0].HeatAlert.Repeated
                && report.Disks[0].HeatAlert.SinceUtc > first.SinceUtc, "恢复后再次确认应新建告警。");
        }

        private static void TestInterrupted()
        {
            StorageSnapshot a = Reading(0, 73, 0);
            StorageSnapshot b = Reading(2, 75, 5);
            StorageSnapshot missing = Reading(1, null, null);
            Assert(Analyze(a, missing, b).Alerts.Count == 0, "空读数应中断连续确认。");
            missing.Disks.Clear();
            Assert(Analyze(a, missing, b).Alerts.Count == 0, "整盘缺席应中断连续确认。");
            Assert(Analyze(a, a).Alerts.Count == 0 && Analyze(a, a).Disks[0].Wear.Delta == null,
                "重复时间不应增加样本数。");
            Assert(Analyze(b, a).Alerts.Count == 0 && Analyze(b, a).Disks[0].Wear.Current == 5, "乱序旧样本覆盖最新状态。");
            Assert(Analyze(a, Reading(24, 72, 5)).Alerts.Count == 2 && Analyze(a, Reading(25, 72, 5)).Alerts.Count == 0,
                "超过 24 小时不能判断持续或跃升。");
            WithHistory(delegate(HistoryStore history, string path)
            {
                history.Append(Json(a));
                history.Append("{broken");
                StatusReport report = StatusAnalyzer.Analyze(history.ReadRecords());
                Assert(report.InvalidTail && report.Disks.Count == 1 && report.HasUnknown, "坏尾行应提示保留上次有效状态。");
                history.Append(Json(b));
                report = StatusAnalyzer.Analyze(history.ReadRecords());
                Assert(!report.InvalidTail && report.Alerts.Count == 0 && report.Disks[0].Temperature.Delta == 2,
                    "损坏行不应连接高温或跃升。");
            });
        }

        private static void TestWearAlerts()
        {
            StorageSnapshot a = Reading(0, wear: 1);
            StorageSnapshot b = Reading(1, wear: 5);
            StorageSnapshot c = Reading(2, wear: 10);
            StorageSnapshot d = Reading(3, wear: 14);
            Assert(Analyze(a, b).Alerts.Count == 0 && Analyze(a, b, c).Disks[0].WearAlert.Active,
                "跃升应按相邻样本和 5 个百分点边界判断。");
            Assert(Analyze(b, c, d).Disks[0].WearAlert.Repeated && Analyze(b, c, d, Reading(4, wear: 14)).Alerts.Count == 0,
                "应连续两次稳定后恢复。");
            StatusReport report = Analyze(b, c, d, Reading(4, wear: 20), Reading(5, wear: 20));
            Assert(report.Alerts.Count == 1 && report.Disks[0].WearAlert.Repeated, "再次跃升应重置恢复计数并抑制重复。");
            report = Analyze(b, c, d, Reading(4, wear: 2));
            Assert(report.Disks[0].WearAlert.Unknown && report.Alerts.Count == 1, "计数回退不能当作恢复。");
            report = Analyze(b, c, d, Reading(4, wear: null), Reading(5, wear: 14), Reading(6, wear: 14));
            Assert(report.Disks[0].WearAlert.Active, "缺测前后的稳定次数不应拼接。");
        }

        private static void TestUnknownAlerts()
        {
            StorageSnapshot missing = Reading(2, null, null, null);
            missing.Disks[0].Health = HealthStatus.Unknown;
            missing.Volumes[0].Health = null;
            StatusReport report = Analyze(missing);
            string text = StatusOutput(report);
            Assert(report.HasUnknown && report.Alerts.Count == 0 && !text.Contains("正常")
                && text.Contains("温度=无法判定") && text.Contains("数据不足"),
                "缺测不能误报正常。");
            StorageSnapshot bad = Reading(1, 76, 5, 0);
            bad.Disks[0].Health = HealthStatus.Warning;
            bad.Volumes[0].Health = HealthStatus.Attention;
            report = Analyze(Reading(0, 75), bad, missing);
            Assert(report.Alerts.Count == 5 && StatusOutput(report).Contains("无法判定（保留）"), "缺失数据不能清除活动告警。");
            foreach (KeyValuePair<string, Alert> alert in report.Alerts)
                Assert(alert.Value.Unknown && !alert.Value.Repeated, "未知状态不应标记为已确认持续。");
            report = Analyze(Reading(0, 75), bad, missing, Reading(3, 65, 5), Reading(4, 60, 5), Reading(5, 60, 5));
            Assert(!report.HasUnknown && report.Alerts.Count == 0, "补齐数据并满足恢复条件后应解除。");
        }

        private static void TestStatusOutput()
        {
            WithHistory(delegate(HistoryStore history, string path)
            {
                StatusOutput(StatusAnalyzer.Analyze(history.ReadRecords()));
                Assert(!File.Exists(path), "读取状态不应创建文件。");
                for (int i = 0; i < 15; i++)
                {
                    StorageSnapshot sample = Reading(i, 75, 0, 100);
                    sample.Disks[0].Model = "private-text";
                    history.Append(Json(sample));
                }
                string before = File.ReadAllText(path);
                StatusReport report = StatusAnalyzer.Analyze(history.ReadRecords());
                string text = StatusOutput(report);
                Assert(report.Alerts.Count == 2 && text.Contains("当前告警 2") && text.Contains("恢复条件=")
                    && text.Contains("2026-01-01 01:00:00"), "窗口外触发时间或告警摘要丢失。");
                Assert(!text.Contains("private-text") && !text.Contains("disk-a") && !text.Contains("volume-a"),
                    "摘要不应包含历史中的任意文本或设备哈希。");
                Assert(StatusOutput(StatusAnalyzer.Analyze(history.ReadRecords())) == text && File.ReadAllText(path) == before,
                    "重复查看状态不应写历史或改变结果。");
            });
        }
    }
}
