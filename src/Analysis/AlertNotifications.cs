using System;
using System.Collections.Generic;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Analysis
{
    internal sealed class AlertNotifications
    {
        private bool initialized;
        private DateTime through;
        private readonly Dictionary<string, AlertLevel> anonymous = new Dictionary<string, AlertLevel>();

        internal static HealthStatus Health(StatusReport report)
        {
            if (report == null)
                return HealthStatus.Unknown;
            foreach (KeyValuePair<string, Alert> entry in report.Alerts)
                if (entry.Value.Level == AlertLevel.Warning)
                    return HealthStatus.Warning;
            if (report.Alerts.Count != 0)
                return HealthStatus.Attention;
            return report.HasUnknown ? HealthStatus.Unknown : HealthStatus.Normal;
        }

        // 首次回放只建立基线。多次写入可能合并为一次刷新，以触发时间判断仍在持续的新告警。
        internal string Observe(StatusReport report)
        {
            if (report.CollectedAtUtc <= through)
                return null;
            List<string> raised = new List<string>();
            Dictionary<string, AlertLevel> groups = new Dictionary<string, AlertLevel>();
            HashSet<string> uncertain = new HashSet<string>();
            foreach (DeviceStatus device in report.Devices)
            {
                foreach (Alert alert in device.Rules)
                {
                    if (device.Tracked)
                    {
                        if (alert.Active && !alert.Unknown && alert.RaisedUtc > through)
                            raised.Add(device.Name + " " + alert.Rule);
                    }
                    else
                    {
                        // 无法跨样本关联时仅按设备种类和规则合并，不按序号或盘符猜测身份。
                        string key = (device.IsDisk ? "物理磁盘 " : "固定卷 ") + alert.Rule;
                        if (alert.Unknown)
                        {
                            uncertain.Add(key);
                            continue;
                        }
                        AlertLevel level;
                        if (!groups.TryGetValue(key, out level) || alert.Level > level)
                            groups[key] = alert.Level;
                    }
                }
            }
            foreach (KeyValuePair<string, AlertLevel> group in groups)
            {
                AlertLevel previous;
                anonymous.TryGetValue(group.Key, out previous);
                if (group.Value > previous)
                    raised.Add(group.Key);
                // 同组另一设备正常不能证明缺测设备已经恢复。
                if (group.Value > previous || !uncertain.Contains(group.Key))
                    anonymous[group.Key] = group.Value;
            }
            bool notify = initialized && raised.Count != 0;
            initialized = true;
            if (report.CollectedAtUtc.HasValue)
                through = report.CollectedAtUtc.Value;
            if (!notify)
                return null;
            return raised.Count == 1 ? raised[0] : raised[0] + " 等 " + raised.Count + " 项告警";
        }
    }
}
