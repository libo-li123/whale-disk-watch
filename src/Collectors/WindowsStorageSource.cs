using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Management;
using System.Security;

namespace WhaleDiskWatch.Collectors
{
    // 原始属性只在采集器内部短暂存在，不参与快照序列化。
    internal sealed class StorageRow
    {
        internal readonly Dictionary<string, object> Values = new Dictionary<string, object>();
        internal readonly Dictionary<string, string> Errors = new Dictionary<string, string>();
        internal StorageRow Counter;
        internal string CounterError;
    }

    internal interface IStorageSource
    {
        IEnumerable<StorageRow> Read(string className);
    }

    internal sealed class WindowsStorageSource : IStorageSource
    {
        internal const string Disk = "MSFT_PhysicalDisk";
        internal const string Volume = "MSFT_Volume";
        internal const string Counter = "MSFT_StorageReliabilityCounter";
        private const string StorageNamespace = @"root\Microsoft\Windows\Storage";

        private static readonly string[] DiskFields = {
            "Model", "FirmwareVersion", "BusType", "MediaType", "HealthStatus",
            "OperationalStatus", "Size", "UniqueId", "SerialNumber", "ObjectId"
        };
        private static readonly string[] VolumeFields = {
            "DriveType", "DriveLetter", "FileSystem", "HealthStatus", "OperationalStatus",
            "Size", "SizeRemaining", "UniqueId", "ObjectId"
        };
        private static readonly string[] CounterFields = { "Temperature", "Wear" };

        public IEnumerable<StorageRow> Read(string className)
        {
            if (className != Disk && className != Volume)
                throw new ArgumentException("Unknown storage class.");

            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                StorageNamespace, "SELECT * FROM " + className))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        StorageRow row = ReadFields(item, className == Disk ? DiskFields : VolumeFields);
                        if (className == Disk)
                            ReadCounter(item, row);
                        yield return row;
                    }
                }
            }
        }

        private static StorageRow ReadFields(ManagementBaseObject item, string[] properties)
        {
            StorageRow row = new StorageRow();
            foreach (string name in properties)
            {
                try
                {
                    row.Values[name] = item[name];
                }
                catch (ManagementException ex)
                {
                    row.Errors[name] = ex.ErrorCode == ManagementStatus.NotFound
                        ? "Unsupported" : Classify(ex);
                }
                catch (Exception ex)
                {
                    row.Errors[name] = Classify(ex);
                }
            }
            return row;
        }

        private static void ReadCounter(ManagementObject disk, StorageRow row)
        {
            try
            {
                // 由提供程序解析关联。磁盘编号和计数器的枚举顺序均不用于匹配。
                using (ManagementObjectCollection counters = disk.GetRelated(
                    Counter, "MSFT_PhysicalDiskToStorageReliabilityCounter",
                    null, null, null, null, false, null))
                {
                    foreach (ManagementObject item in counters)
                    {
                        using (item)
                        {
                            if (row.Counter != null)
                            {
                                row.Counter = null;
                                row.CounterError = "Failed";
                                return;
                            }
                            row.Counter = ReadFields(item, CounterFields);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                row.Counter = null;
                row.CounterError = Classify(ex);
            }
        }

        // 不传递可能含设备路径、标识符等内容的异常消息。
        internal static string Classify(Exception error)
        {
            ManagementException wmi = error as ManagementException;
            int code = wmi == null ? error.HResult : (int)wmi.ErrorCode;
            Win32Exception native = error as Win32Exception;
            if (native != null && native.NativeErrorCode > 0 && native.NativeErrorCode <= ushort.MaxValue)
                code = unchecked((int)0x80070000) | native.NativeErrorCode;
            if (error is UnauthorizedAccessException || error is SecurityException ||
                code == (int)ManagementStatus.AccessDenied || code == (int)ManagementStatus.PrivilegeNotHeld ||
                code == unchecked((int)0x80070005) || code == unchecked((int)0x80070522))
                return "AccessDenied";

            if (error is NotSupportedException || code == unchecked((int)0x80070032) ||
                code == unchecked((int)0x80070001) || code == unchecked((int)0x80004001))
                return "Unsupported";

            switch ((ManagementStatus)code)
            {
                case ManagementStatus.InvalidNamespace:
                case ManagementStatus.InvalidClass:
                case ManagementStatus.InvalidProperty:
                case ManagementStatus.ProviderNotFound:
                case ManagementStatus.ProviderNotCapable:
                case ManagementStatus.NotSupported:
                case ManagementStatus.QueryNotImplemented:
                case ManagementStatus.MethodNotImplemented:
                    return "Unsupported";
                default:
                    return "Failed";
            }
        }
    }
}
