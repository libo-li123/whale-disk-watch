namespace WhaleDiskWatch.Core
{
    /// <summary>
    /// 物理磁盘及关联可靠性计数器。
    /// 所有可空数值的 null 都表示未知或接口没有返回，禁止当作 0 使用。
    /// 序列号和 UniqueId 只保留可读性，不在模型中保存原值。
    /// </summary>
    public sealed class DiskSnapshot : DeviceSnapshot
    {
        public string Model { get; set; }

        public string BusType { get; set; }

        public string MediaType { get; set; }

        public int? TemperatureCelsius { get; set; }

        public int? Wear { get; set; }

        public string FirmwareVersion { get; set; }

        public bool? SerialNumberReadable { get; set; }

        public bool? UniqueIdReadable { get; set; }
    }
}
