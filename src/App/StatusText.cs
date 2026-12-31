using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.App
{
    // GUI 与命令行只展示数值、盘符和固定文案，不回显历史中的自由文本或设备哈希。
    internal static class StatusText
    {
        internal const string Unknown = "无法判定";
        internal const string Insufficient = "数据不足";
        internal static readonly string[] DiskColumns = { "物理磁盘", "容量", "健康", "温度", "温度变化", "Wear", "Wear 变化" };
        internal static readonly string[] VolumeColumns = { "固定卷", "容量", "健康", "剩余空间", "剩余比例", "比例变化" };
        internal static readonly string[] AlertColumns = { "级别", "设备", "告警", "状态", "本级别起始时间 (UTC)", "恢复条件" };

        internal static string Summary(StatusReport report)
        {
            if (!report.CollectedAtUtc.HasValue)
                return "暂无有效历史，当前状态无法判定。";
            return "最近采集 " + Timestamp(report.CollectedAtUtc.Value) + " UTC    磁盘 " + report.Disks.Count
                + "    固定卷 " + report.Volumes.Count + "    当前告警 " + report.Alerts.Count
                + (report.InvalidTail ? "    历史末行损坏，显示上次有效数据" : "")
                + (report.HasUnknown ? "    部分指标无法判定" : "");
        }

        internal static string[] DiskRow(DeviceStatus disk)
        {
            string temperature = Number(disk.Temperature.Current, " °C");
            if (disk.HeatPending)
                temperature += "（待确认）";
            string wearTrend = Change(disk.Wear, " 个百分点");
            if (disk.WearAlert.Unknown && disk.Wear.Current.HasValue)
                wearTrend += "（跃升无法判定）";
            return new[] { disk.Name, Size(disk.CapacityBytes), Health(disk.Health), temperature,
                Change(disk.Temperature, " °C"), Number(disk.Wear.Current, "%"), wearTrend };
        }

        internal static string[] VolumeRow(DeviceStatus volume)
        {
            return new[] { volume.Name, Size(volume.CapacityBytes), Health(volume.Health), Size(volume.FreeBytes),
                Number(volume.FreePercent.Current, "%"), Change(volume.FreePercent, " 个百分点") };
        }

        internal static string[] AlertRow(KeyValuePair<string, Alert> entry)
        {
            Alert alert = entry.Value;
            return new[] { alert.Level == AlertLevel.Warning ? "警告" : "提醒", entry.Key, alert.Rule,
                alert.Unknown ? "无法判定（保留）" : alert.Repeated ? "持续" : "触发",
                Timestamp(alert.SinceUtc), alert.Recovery };
        }

        internal static void Write(TextWriter output, StatusReport report)
        {
            output.WriteLine(Summary(report));
            if (!report.CollectedAtUtc.HasValue)
            {
                output.WriteLine("趋势数据不足，请先运行 --collect。");
                return;
            }
            output.WriteLine("最近 " + Trend.Window + " 次采样净变化（括号内为有效样本数）");
            if (report.Disks.Count == 0)
                output.WriteLine("物理磁盘无法判定");
            foreach (DeviceStatus disk in report.Disks)
                WriteRow(output, DiskColumns, DiskRow(disk));
            if (report.Volumes.Count == 0)
                output.WriteLine("固定卷无法判定");
            foreach (DeviceStatus volume in report.Volumes)
                WriteRow(output, VolumeColumns, VolumeRow(volume));
            foreach (KeyValuePair<string, Alert> alert in report.Alerts)
                WriteRow(output, AlertColumns, AlertRow(alert));
        }

        private static void WriteRow(TextWriter output, string[] columns, string[] values)
        {
            for (int i = 0; i < columns.Length; i++)
            {
                if (i > 0)
                    output.Write('\t');
                output.Write(columns[i] + "=" + values[i]);
            }
            output.WriteLine();
        }

        private static string Timestamp(DateTime time)
        {
            return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static string Health(HealthStatus? health)
        {
            switch (health)
            {
                case HealthStatus.Normal: return "正常";
                case HealthStatus.Attention: return "注意";
                case HealthStatus.Warning: return "警告";
                default: return Unknown;
            }
        }

        private static string Size(long? bytes)
        {
            if (!bytes.HasValue || bytes < 0)
                return Unknown;
            return Number(bytes.Value / 1073741824m, " GiB");
        }

        private static string Number(decimal? value, string unit)
        {
            if (!value.HasValue)
                return Unknown;
            // 不把略低于阈值的剩余比例四舍五入到更高一级。
            decimal truncated = Math.Truncate(value.Value * 100m) / 100m;
            if (value > 0 && truncated == 0)
                return "<0.01" + unit;
            return truncated.ToString("0.##", CultureInfo.InvariantCulture) + unit;
        }

        private static string Change(Trend trend, string unit)
        {
            if (!trend.Current.HasValue)
                return trend.Count < 2 ? Unknown + "（" + Insufficient + "）" : Unknown;
            if (!trend.Delta.HasValue)
                return Insufficient;
            decimal delta = trend.Delta.Value;
            string direction = delta == 0 ? "持平" :
                (delta > 0 ? "上升 " : "下降 ") + Number(Math.Abs(delta), unit);
            return direction + "（" + trend.Count + " 次）";
        }
    }
}
