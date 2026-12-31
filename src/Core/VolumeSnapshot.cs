namespace WhaleDiskWatch.Core
{
    /// <summary>
    /// 卷的最小快照模型。
    /// 可空字段的 null 表示未知，禁止当作 0 或正常状态使用。
    /// </summary>
    public sealed class VolumeSnapshot : DeviceSnapshot
    {
        public int? DriveType { get; set; }

        public char? DriveLetter { get; set; }

        public string FileSystem { get; set; }

        public long? FreeBytes { get; set; }
    }
}
