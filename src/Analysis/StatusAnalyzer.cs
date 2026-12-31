using System;
using System.Collections.Generic;
using System.Globalization;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Analysis
{
    internal sealed class StatusReport
    {
        internal DateTime? CollectedAtUtc;
        internal bool InvalidTail;
        internal bool HasUnknown;
        internal readonly List<DeviceStatus> Disks = new List<DeviceStatus>();
        internal readonly List<DeviceStatus> Volumes = new List<DeviceStatus>();
        internal readonly List<KeyValuePair<string, Alert>> Alerts = new List<KeyValuePair<string, Alert>>();

        internal void Include(DeviceStatus device, Alert rule)
        {
            HasUnknown |= rule.Unknown;
            if (rule.Active)
                Alerts.Add(new KeyValuePair<string, Alert>(device.Name, rule));
        }
    }

    internal static class StatusAnalyzer
    {
        internal static StatusReport Analyze(IEnumerable<StorageSnapshot> records)
        {
            StatusReport report = new StatusReport();
            Dictionary<string, DeviceStatus> disks = new Dictionary<string, DeviceStatus>();
            Dictionary<string, DeviceStatus> volumes = new Dictionary<string, DeviceStatus>();
            int index = 0;
            foreach (StorageSnapshot sample in records)
            {
                if (sample == null)
                {
                    report.InvalidTail = true;
                    index++;
                    continue;
                }

                DateTime time = DateTime.ParseExact(sample.CollectedAtUtc, "o",
                    CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                // 重复记录、时钟回拨均不能提供新的连续证据。
                if (time <= report.CollectedAtUtc)
                    continue;

                index++;
                report.CollectedAtUtc = time;
                report.InvalidTail = false;
                report.HasUnknown = sample.Issues.Count != 0 || sample.Disks.Count == 0 || sample.Volumes.Count == 0;
                Observe(sample.Disks, disks, report.Disks, index, time);
                Observe(sample.Volumes, volumes, report.Volumes, index, time);
            }

            report.HasUnknown |= !report.CollectedAtUtc.HasValue || report.InvalidTail;
            foreach (DeviceStatus disk in report.Disks)
            {
                report.Include(disk, disk.HealthAlert);
                report.Include(disk, disk.HeatAlert);
                report.Include(disk, disk.WearAlert);
            }
            foreach (DeviceStatus volume in report.Volumes)
            {
                report.Include(volume, volume.HealthAlert);
                report.Include(volume, volume.SpaceAlert);
            }
            return report;
        }

        private static void Observe<T>(List<T> devices, Dictionary<string, DeviceStatus> history,
            List<DeviceStatus> current, int index, DateTime time) where T : DeviceSnapshot
        {
            current.Clear();
            HashSet<string> seen = new HashSet<string>();
            HashSet<string> duplicates = new HashSet<string>();
            foreach (T device in devices)
                if (!seen.Add(device.DeviceHash))
                    duplicates.Add(device.DeviceHash);

            foreach (T device in devices)
            {
                // 无哈希或同帧哈希冲突时仅判断当前值。不能按枚举顺序、型号或盘符猜测关联。
                string key = device.DeviceHash;
                DeviceStatus status;
                if (string.IsNullOrWhiteSpace(key) || duplicates.Contains(key))
                    status = new DeviceStatus();
                else if (!history.TryGetValue(key, out status))
                {
                    status = new DeviceStatus();
                    history.Add(key, status);
                }

                int number = current.Count + 1;
                VolumeSnapshot volume = device as VolumeSnapshot;
                string name = "磁盘 " + number;
                if (volume != null)
                    name = volume.DriveLetter >= 'A' && volume.DriveLetter <= 'Z'
                        ? volume.DriveLetter + ":" : "卷 " + number + "（无盘符）";
                status.Observe(device, name, index, time);
                current.Add(status);
            }
        }
    }
}
