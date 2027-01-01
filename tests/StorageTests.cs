using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using WhaleDiskWatch.Collectors;
using WhaleDiskWatch.Core;
using WhaleDiskWatch.History;

namespace WhaleDiskWatch.Tests
{
    public static partial class TestRunner
    {
        private sealed class FakeSource : IStorageSource
        {
            internal readonly List<StorageRow> Disks = new List<StorageRow>();
            internal readonly List<StorageRow> Volumes = new List<StorageRow>();
            internal Exception DiskError;
            internal Exception VolumeError;

            public IEnumerable<StorageRow> Read(string className)
            {
                if (className == WindowsStorageSource.Disk)
                {
                    if (DiskError != null) throw DiskError;
                    return Disks;
                }
                if (className != WindowsStorageSource.Volume)
                    throw new ArgumentException("Unexpected query.");
                if (VolumeError != null) throw VolumeError;
                return Volumes;
            }

            internal StorageSnapshot Collect()
            {
                return new WindowsDiskCollector(this).Collect();
            }
        }

        private static FakeSource Sample()
        {
            FakeSource source = new FakeSource();
            StorageRow disk = new StorageRow();
            disk.Values["Model"] = "合成磁盘";
            disk.Values["FirmwareVersion"] = "1.2.3";
            disk.Values["SerialNumber"] = "test-serial";
            disk.Values["UniqueId"] = "test-disk-id";
            disk.Values["ObjectId"] = "test-object";
            disk.Values["BusType"] = (ushort)17;
            disk.Values["MediaType"] = (ushort)4;
            disk.Values["HealthStatus"] = (ushort)0;
            disk.Values["OperationalStatus"] = new ushort[] { 2, 3 };
            disk.Values["Size"] = (ulong)6000000000000;
            disk.Counter = new StorageRow();
            disk.Counter.Values["Temperature"] = (byte)37;
            disk.Counter.Values["Wear"] = (byte)4;
            source.Disks.Add(disk);

            StorageRow volume = new StorageRow();
            volume.Values["UniqueId"] = "test-volume-id";
            volume.Values["DriveType"] = (uint)3;
            volume.Values["DriveLetter"] = 'D';
            volume.Values["FileSystem"] = "NTFS";
            volume.Values["Size"] = (ulong)5000000000000;
            volume.Values["SizeRemaining"] = (ulong)42000000000;
            volume.Values["HealthStatus"] = (ushort)1;
            volume.Values["OperationalStatus"] = new ushort[] { 2 };
            source.Volumes.Add(volume);
            return source;
        }

        private static void TestDisk()
        {
            StorageSnapshot snapshot = Sample().Collect();
            DateTime timestamp;
            Assert(snapshot.FormatVersion == 1 && DateTime.TryParseExact(snapshot.CollectedAtUtc,
                "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out timestamp)
                && timestamp.Kind == DateTimeKind.Utc, "快照版本或 UTC 时间错误。");
            Assert(snapshot.Disks.Count == 1 && snapshot.Issues.Count == 0, "磁盘查询失败。");
            DiskSnapshot disk = snapshot.Disks[0];
            Assert(disk.Model == "合成磁盘" && disk.CapacityBytes == 6000000000000, "型号或 64 位容量错误。");
            Assert(disk.Health == HealthStatus.Normal && disk.OperationalStatus == "OK, Degraded", "状态错误。");
            Assert(disk.MediaType == "SSD" && disk.BusType == "NVMe", "介质或总线类型错误。");
            Assert(disk.TemperatureCelsius == 37 && disk.Wear == 4, "可靠性计数器错误。");
            Assert(disk.Sources["TemperatureCelsius"] == "MSFT_StorageReliabilityCounter.Temperature"
                && disk.Sources["CapacityBytes"] == "MSFT_PhysicalDisk.Size", "来源错误。");
            Assert(disk.Issues.Count == 0, "完整数据不应有异常。");
        }

        private static void TestVolumes()
        {
            FakeSource source = Sample();
            foreach (uint driveType in new uint[] { 2, 3, 4, 5 })
            {
                StorageRow row = new StorageRow();
                row.Values["DriveType"] = driveType;
                row.Values["DriveLetter"] = '\0';
                row.Values["SizeRemaining"] = (ulong)0;
                source.Volumes.Add(row);
            }
            source.Volumes.Add(new StorageRow());
            StorageSnapshot snapshot = source.Collect();
            Assert(snapshot.Volumes.Count == 2, "固定卷筛选错误。");
            VolumeSnapshot volume = snapshot.Volumes[0];
            Assert(volume.DriveLetter == 'D' && volume.FileSystem == "NTFS", "卷信息错误。");
            Assert(volume.FreeBytes == 42000000000 && volume.CapacityBytes == 5000000000000, "卷容量错误。");
            Assert(volume.Health == HealthStatus.Attention && volume.OperationalStatus == "OK", "卷状态错误。");
            Assert(snapshot.Volumes[1].DriveLetter == null && snapshot.Volumes[1].FreeBytes == 0,
                "无盘符卷或显式的 0 被丢弃。");
            Assert(snapshot.Issues["MSFT_Volume.DriveType"] == "Missing", "卷类型缺失未记录。");
        }

        private static void TestMissingValues()
        {
            FakeSource source = Sample();
            StorageRow row = source.Disks[0];
            row.Values.Remove("HealthStatus");
            row.Values["OperationalStatus"] = new ushort[0];
            row.Values["Size"] = null;
            row.Counter.Values["Temperature"] = null;
            row.Counter.Values.Remove("Wear");
            DiskSnapshot disk = source.Collect().Disks[0];
            Assert(disk.TemperatureCelsius == null && disk.Wear == null && disk.CapacityBytes == null,
                "缺失数据被赋值。");
            Assert(disk.Issues["TemperatureCelsius"] == "Missing" && disk.Issues["Wear"] == "Missing",
                "缺失状态错误。");
            Assert(disk.Health == null && disk.OperationalStatus == null, "缺失状态被当作正常。");
            row.Values["HealthStatus"] = (ushort)5;
            row.Counter.Values["Temperature"] = (byte)0;
            row.Counter.Values["Wear"] = (byte)0;
            disk = source.Collect().Disks[0];
            Assert(disk.Health == HealthStatus.Unknown && disk.TemperatureCelsius == 0 && disk.Wear == 0,
                "未知健康或显式零值映射错误。");
            row.Counter = null;
            Assert(source.Collect().Disks[0].Issues["Wear"] == "Missing", "空关联没有标记缺失。");
        }

        private static void TestFailures()
        {
            FakeSource source = Sample();
            source.DiskError = new UnauthorizedAccessException("test-serial");
            StorageSnapshot snapshot = source.Collect();
            Assert(snapshot.Issues["MSFT_PhysicalDisk"] == "AccessDenied" && snapshot.Volumes.Count == 1,
                "查询权限不足影响了独立卷数据。");
            Assert(!Json(snapshot).Contains("test-serial"), "泄漏异常详情。");

            source.DiskError = null;
            source.VolumeError = new InvalidOperationException();
            source.Disks[0].Values["Size"] = ulong.MaxValue;
            source.Disks[0].Counter.Errors["Wear"] = "AccessDenied";
            source.Disks.Add(new StorageRow { CounterError = "Unsupported" });
            snapshot = source.Collect();
            Assert(snapshot.Issues["MSFT_Volume"] == "Failed" && snapshot.Disks.Count == 2, "查询失败未隔离。");
            DiskSnapshot disk = snapshot.Disks[0];
            Assert(disk.CapacityBytes == null && disk.Issues["CapacityBytes"] == "Failed", "错误容量未隔离。");
            Assert(disk.Wear == null && disk.Issues["Wear"] == "AccessDenied" && disk.TemperatureCelsius == 37,
                "单字段错误影响了其他值。");
            disk = snapshot.Disks[1];
            Assert(disk.TemperatureCelsius == null && disk.Wear == null &&
                disk.Issues["TemperatureCelsius"] == "Unsupported" && disk.Issues["Wear"] == "Unsupported",
                "关联错误没有传递给可靠性字段。");
        }

        private static void TestErrorCodes()
        {
            Assert(WindowsStorageSource.Classify(new COMException("", (int)ManagementStatus.AccessDenied))
                == "AccessDenied", "WMI 权限错误分类错误。");
            Assert(WindowsStorageSource.Classify(new COMException("", unchecked((int)0x80070005)))
                == "AccessDenied", "COM 权限错误分类错误。");
            Assert(WindowsStorageSource.Classify(new COMException("", (int)ManagementStatus.InvalidClass))
                == "Unsupported", "WMI 不支持分类错误。");
            Assert(WindowsStorageSource.Classify(new NotSupportedException()) == "Unsupported", "驱动不支持分类错误。");
            Assert(WindowsStorageSource.Classify(new System.ComponentModel.Win32Exception(50))
                == "Unsupported", "原生驱动不支持错误分类错误。");
            Assert(WindowsStorageSource.Classify(new TimeoutException()) == "Failed", "超时分类错误。");
        }

        private static void TestPrivacy()
        {
            FakeSource source = Sample();
            StorageSnapshot snapshot = source.Collect();
            DiskSnapshot disk = snapshot.Disks[0];
            Assert(disk.SerialNumberReadable == true && disk.UniqueIdReadable == true, "可读性错误。");
            Assert(disk.DeviceHash.Length == 64 && disk.DeviceHash == source.Collect().Disks[0].DeviceHash
                && disk.DeviceHash != snapshot.Volumes[0].DeviceHash, "设备哈希不稳定或串用。");
            Assert(!Json(snapshot).Contains("test-"), "原始标识进入 JSON。");
            StorageRow row = source.Disks[0];
            row.Values["Model"] = "device TEST-SERIAL";
            row.Values["FirmwareVersion"] = "test-object";
            row.Values.Remove("UniqueId");
            DiskSnapshot fallback = source.Collect().Disks[0];
            Assert(fallback.DeviceHash != null && fallback.DeviceHash != disk.DeviceHash
                && fallback.Model == null && fallback.FirmwareVersion == null, "备用哈希或文本脱敏错误。");
            row.Values.Clear();
            Assert(source.Collect().Disks[0].DeviceHash == null, "无标识时不应创建虚构哈希。");
        }

        private static string Json(StorageSnapshot snapshot)
        {
            return new JavaScriptSerializer().Serialize(snapshot);
        }

        private static void WithHistory(Action<HistoryStore, string> test)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                test(new HistoryStore(path), path);
            }
            finally
            {
                File.Delete(path);
                for (int i = 1; i <= HistoryStore.Archives; i++)
                    File.Delete(path + "." + i);
            }
        }

        private static void TestHistory()
        {
            WithHistory(delegate(HistoryStore history, string path)
            {
                Assert(history.ReadRecent(10).Count == 0 && !File.Exists(path), "空历史读取不应创建文件。");
                StorageSnapshot snapshot = Sample().Collect();
                string first = Json(snapshot);
                history.Append(first);
                snapshot.Disks[0].Wear = 0;
                history.Append(Json(snapshot));
                snapshot.Disks[0].Wear = null;
                snapshot.Disks[0].TemperatureCelsius = null;
                snapshot.Disks[0].Issues["Wear"] = "Missing";
                history.Append(Json(snapshot));
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                Assert(lines.Length == 3 && lines[0] == first && !File.ReadAllText(path).Contains("test-"),
                    "JSONL 未完整保存或包含原始标识。");
                StorageSnapshot record = new JavaScriptSerializer().Deserialize<StorageSnapshot>(lines[0]);
                Assert(record.Disks[0].Health == HealthStatus.Normal && record.Volumes[0].Health == HealthStatus.Attention
                    && record.Disks[0].TemperatureCelsius == 37 && record.Volumes[0].FreeBytes == 42000000000,
                    "完整快照回读时丢失了数据。");
                List<HistorySummary> recent = history.ReadRecent(2);
                Assert(recent.Count == 2 && recent[0].MaxWear == null && recent[0].MaxTemperatureCelsius == null
                    && recent[0].IssueCount == 1 && recent[1].MaxWear == 0, "摘要顺序、数量或空值错误。");
                Assert(recent[1].DiskCount == 1 && recent[1].VolumeCount == 1 && recent[1].MaxTemperatureCelsius == 37,
                    "摘要数值错误。");
            });
        }

        private static void TestBrokenTail()
        {
            WithHistory(delegate(HistoryStore history, string path)
            {
                StorageSnapshot snapshot = Sample().Collect();
                history.Append(Json(snapshot));
                File.AppendAllText(path, "{}\n{\"FormatVersion\":\"invalid\"}\n"
                    + "{\"Disks\":[{\"Wear\":{}}]}\n{\"FormatVersion\":1,\"Disks\":[");
                Assert(history.ReadRecent(5).Count == 1, "损坏末行影响有效记录。");
                string prefix = File.ReadAllText(path);
                snapshot.Disks[0].Wear = 6;
                history.Append(Json(snapshot));
                List<HistorySummary> recent = history.ReadRecent(5);
                Assert(recent.Count == 2 && recent[0].MaxWear == 6 && recent[1].MaxWear == 4,
                    "损坏末行与新记录粘连。");
                Assert(File.ReadAllText(path).StartsWith(prefix, StringComparison.Ordinal), "原历史被改写。");
            });
        }
    }
}
