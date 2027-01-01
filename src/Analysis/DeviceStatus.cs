using System;
using System.Collections.Generic;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Analysis
{
    // 只保留窗口内的有效值。末次缺失时不能拿上一次读数冒充当前值。
    internal sealed class Trend
    {
        internal const int Window = 10;
        private readonly Queue<KeyValuePair<int, decimal>> samples = new Queue<KeyValuePair<int, decimal>>();

        internal decimal? Current { get; private set; }
        internal int Count { get { return samples.Count; } }
        internal decimal? Delta
        {
            get { return Count < 2 ? null : Current - samples.Peek().Value; }
        }

        internal void Add(int index, decimal? value)
        {
            while (Count > 0 && index - samples.Peek().Key >= Window)
                samples.Dequeue();
            Current = value;
            if (value.HasValue)
                samples.Enqueue(new KeyValuePair<int, decimal>(index, value.Value));
        }
    }

    internal enum AlertLevel { None, Reminder, Warning }

    // 同一设备每条规则只维护一个活动告警。未知保留上次级别，但不构成恢复或新告警。
    internal sealed class Alert
    {
        internal readonly string Rule;
        internal readonly string Recovery;
        internal AlertLevel Level { get; private set; }
        internal DateTime SinceUtc { get; private set; }
        internal DateTime RaisedUtc { get; private set; }
        internal bool Unknown { get; private set; }
        internal bool Repeated { get; private set; }
        internal bool Active { get { return Level != AlertLevel.None; } }

        internal Alert(string rule, string recovery)
        {
            Rule = rule;
            Recovery = recovery;
        }

        internal void Evaluate(AlertLevel? next, DateTime time)
        {
            Unknown = !next.HasValue;
            Repeated = Active && next == Level;
            if (Unknown || Repeated)
                return;
            // 降级会改变本级别起始时间，但不应当作新触发。保留最近一次触发或升级时间。
            if (next.Value > Level)
                RaisedUtc = time;
            Level = next.Value;
            if (Active)
                SinceUtc = time;
        }
    }

    internal sealed class DeviceStatus
    {
        internal const int HighCelsius = 70;
        internal const int CoolCelsius = 65;
        internal const int WearJump = 5;
        internal const int StableIntervals = 2;
        internal static readonly TimeSpan MaxInterval = TimeSpan.FromHours(24);

        internal readonly Trend Temperature = new Trend();
        internal readonly Trend Wear = new Trend();
        internal readonly Trend FreePercent = new Trend();

        internal readonly Alert HealthAlert = new Alert("健康状态异常", "健康状态恢复正常");
        internal readonly Alert HeatAlert = new Alert("持续高温", "温度降至 " + CoolCelsius + " °C 或以下");
        internal readonly Alert WearAlert = new Alert("Wear 跃升", "连续 " + StableIntervals + " 次增量在 0 至 " + (WearJump - 1) + " 个百分点");
        internal readonly Alert SpaceAlert = new Alert("剩余空间不足", "剩余空间达到 15%");

        internal bool Tracked;
        internal bool IsDisk { get; private set; }
        internal IEnumerable<Alert> Rules
        {
            get
            {
                yield return HealthAlert;
                if (IsDisk)
                {
                    yield return HeatAlert;
                    yield return WearAlert;
                }
                else
                    yield return SpaceAlert;
            }
        }

        internal string Name { get; private set; }
        internal HealthStatus? Health { get; private set; }
        internal long? CapacityBytes { get; private set; }
        internal long? FreeBytes { get; private set; }
        internal bool HeatPending { get; private set; }

        private int lastIndex;
        private DateTime lastTime;
        private int stableWear;

        internal void Observe(DeviceSnapshot device, string name, int index, DateTime time)
        {
            Name = name;
            Health = device.Health;
            CapacityBytes = device.CapacityBytes;
            HealthAlert.Evaluate(HealthLevel(Health), time);

            DiskSnapshot disk = device as DiskSnapshot;
            IsDisk = disk != null;
            if (disk != null)
            {
                bool adjacent = lastIndex > 0 && lastIndex == index - 1 && time - lastTime <= MaxInterval;
                ObserveDisk(disk, index, time, adjacent);
            }
            else
            {
                ObserveVolume((VolumeSnapshot)device, index, time);
            }
            lastIndex = index;
            lastTime = time;
        }

        private static AlertLevel? HealthLevel(HealthStatus? health)
        {
            switch (health)
            {
                case HealthStatus.Normal: return AlertLevel.None;
                case HealthStatus.Attention: return AlertLevel.Reminder;
                case HealthStatus.Warning: return AlertLevel.Warning;
                default: return null;
            }
        }

        private void ObserveVolume(VolumeSnapshot volume, int index, DateTime time)
        {
            FreeBytes = volume.FreeBytes;
            decimal? percent = null;
            if (CapacityBytes > 0 && FreeBytes >= 0 && FreeBytes <= CapacityBytes)
                percent = 100m * FreeBytes.Value / CapacityBytes.Value;
            FreePercent.Add(index, percent);
            AlertLevel? level = null;
            if (percent.HasValue)
                level = percent < 10 ? AlertLevel.Warning : percent < 15 ? AlertLevel.Reminder : AlertLevel.None;
            SpaceAlert.Evaluate(level, time);
        }

        private void ObserveDisk(DiskSnapshot disk, int index, DateTime time, bool adjacent)
        {
            int? temperature = disk.TemperatureCelsius;
            bool confirmed = adjacent && Temperature.Current >= HighCelsius && temperature >= HighCelsius;
            Temperature.Add(index, temperature);
            AlertLevel? heat = null;
            if (temperature.HasValue)
                heat = confirmed || (HeatAlert.Active && temperature > CoolCelsius)
                    ? AlertLevel.Warning : AlertLevel.None;
            HeatAlert.Evaluate(heat, time);
            HeatPending = temperature >= HighCelsius && !HeatAlert.Active;

            decimal? change = adjacent ? disk.Wear - Wear.Current : null;
            Wear.Add(index, disk.Wear);
            // 计数回退或断档时重建基线，不据此清除已发生的跃升。
            AlertLevel? wear = null;
            if (change >= WearJump)
            {
                stableWear = 0;
                wear = AlertLevel.Warning;
            }
            else if (change >= 0)
            {
                if (WearAlert.Active)
                    stableWear++;
                wear = WearAlert.Active && stableWear < StableIntervals ? AlertLevel.Warning : AlertLevel.None;
            }
            else
            {
                stableWear = 0;
            }
            WearAlert.Evaluate(wear, time);
        }
    }
}
