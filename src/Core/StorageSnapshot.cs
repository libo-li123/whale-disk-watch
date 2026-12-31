using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace WhaleDiskWatch.Core
{
    public sealed class StorageSnapshot
    {
        public const int CurrentVersion = 1;

        public int FormatVersion { get; set; }
        public string CollectedAtUtc { get; set; }
        public List<DiskSnapshot> Disks { get; set; }
        public List<VolumeSnapshot> Volumes { get; set; }
        public Dictionary<string, string> Issues { get; set; }

        public static StorageSnapshot Create()
        {
            return new StorageSnapshot
            {
                FormatVersion = CurrentVersion,
                CollectedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Disks = new List<DiskSnapshot>(),
                Volumes = new List<VolumeSnapshot>(),
                Issues = new Dictionary<string, string>()
            };
        }
    }

    public abstract class DeviceSnapshot
    {
        protected DeviceSnapshot()
        {
            Sources = new Dictionary<string, string>();
            Issues = new Dictionary<string, string>();
        }

        public string DeviceHash { get; set; }
        public long? CapacityBytes { get; set; }
        public string OperationalStatus { get; set; }

        [ScriptIgnore]
        public HealthStatus? Health { get; set; }

        // JSON 使用有意义的名称，避免混淆应用枚举和 Windows 状态码。
        public string HealthStatus
        {
            get { return Health.HasValue ? Health.Value.ToString() : null; }
            set
            {
                Health = value == null ? (HealthStatus?)null :
                    (HealthStatus)Enum.Parse(typeof(HealthStatus), value);
            }
        }

        public Dictionary<string, string> Sources { get; set; }
        public Dictionary<string, string> Issues { get; set; }
    }
}
