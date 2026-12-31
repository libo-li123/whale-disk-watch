using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Collectors
{
    public sealed class WindowsDiskCollector : IDiskCollector
    {
        private readonly IStorageSource source;

        public WindowsDiskCollector() : this(new WindowsStorageSource()) { }

        internal WindowsDiskCollector(IStorageSource source)
        {
            this.source = source;
        }

        public StorageSnapshot Collect()
        {
            StorageSnapshot snapshot = StorageSnapshot.Create();
            try
            {
                foreach (StorageRow row in source.Read(WindowsStorageSource.Disk))
                    snapshot.Disks.Add(ParseDisk(row));
            }
            catch (Exception ex)
            {
                snapshot.Issues[WindowsStorageSource.Disk] = WindowsStorageSource.Classify(ex);
            }

            try
            {
                foreach (StorageRow row in source.Read(WindowsStorageSource.Volume))
                {
                    VolumeSnapshot volume = new VolumeSnapshot();
                    FieldReader fields = new FieldReader(volume, WindowsStorageSource.Volume, row);
                    int? type = fields.Read<int?>("DriveType", "DriveType", StorageValues.Code);
                    if (!type.HasValue)
                        snapshot.Issues[WindowsStorageSource.Volume + ".DriveType"] = volume.Issues["DriveType"];
                    if (type != 3)
                        continue;

                    volume.DriveType = type;
                    fields.ReadCommon();
                    volume.DriveLetter = fields.Read<char?>("DriveLetter", "DriveLetter", StorageValues.Letter);
                    volume.FileSystem = fields.Text("FileSystem");
                    volume.FreeBytes = fields.Read<long?>("FreeBytes", "SizeRemaining", StorageValues.Bytes);
                    snapshot.Volumes.Add(volume);
                }
            }
            catch (Exception ex)
            {
                snapshot.Issues[WindowsStorageSource.Volume] = WindowsStorageSource.Classify(ex);
            }
            return snapshot;
        }

        private static DiskSnapshot ParseDisk(StorageRow row)
        {
            DiskSnapshot disk = new DiskSnapshot();
            FieldReader fields = new FieldReader(disk, WindowsStorageSource.Disk, row);
            fields.ReadCommon();
            disk.Model = fields.Text("Model");
            disk.FirmwareVersion = fields.Text("FirmwareVersion");
            disk.BusType = fields.Read("BusType", "BusType", StorageValues.Bus);
            disk.MediaType = fields.Read("MediaType", "MediaType", StorageValues.Media);
            disk.SerialNumberReadable = fields.Read<bool?>("SerialNumberReadable", "SerialNumber", StorageValues.Readable);
            disk.UniqueIdReadable = fields.Read<bool?>("UniqueIdReadable", "UniqueId", StorageValues.Readable);

            FieldReader counter = new FieldReader(disk, WindowsStorageSource.Counter, row.Counter, row.CounterError);
            disk.TemperatureCelsius = counter.Read<int?>("TemperatureCelsius", "Temperature", StorageValues.Counter);
            disk.Wear = counter.Read<int?>("Wear", "Wear", StorageValues.Counter);
            return disk;
        }

        private sealed class FieldReader
        {
            private readonly DeviceSnapshot device;
            private readonly string source;
            private readonly StorageRow row;
            private readonly string error;
            private static readonly string[] Identifiers = { "UniqueId", "SerialNumber", "ObjectId" };

            internal FieldReader(DeviceSnapshot device, string source, StorageRow row, string error = null)
            {
                this.device = device;
                this.source = source;
                this.row = row;
                this.error = error;
            }

            internal void ReadCommon()
            {
                device.DeviceHash = HashIdentifier();
                device.CapacityBytes = Read<long?>("CapacityBytes", "Size", StorageValues.Bytes);
                device.Health = Read<HealthStatus?>("HealthStatus", "HealthStatus", StorageValues.Health);
                device.OperationalStatus = Read("OperationalStatus", "OperationalStatus", StorageValues.Operations);
            }

            // T 是引用类型或 Nullable<T>。只有提供程序确实返回 0 才能得到 0。
            internal T Read<T>(string field, string property, Func<object, T> convert)
            {
                device.Sources[field] = source + "." + property;
                string status = error;
                object raw;
                if (row != null && !row.Errors.TryGetValue(property, out status) &&
                    row.Values.TryGetValue(property, out raw) && raw != null && raw != DBNull.Value)
                {
                    try
                    {
                        T value = convert(raw);
                        if (value != null)
                            return value;
                    }
                    catch (FormatException)
                    {
                        status = "Failed";
                    }
                }
                device.Issues[field] = status ?? "Missing";
                return default(T);
            }

            internal string Text(string property)
            {
                return Read<string>(property, property, delegate(object value)
                {
                    string text = (value as string ?? "").Trim();
                    if (text.Length == 0)
                        return null;
                    foreach (string name in Identifiers)
                    {
                        string id = Identifier(name);
                        if (id != null && text.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0)
                            throw new FormatException();
                    }
                    return text;
                });
            }

            private string Identifier(string name)
            {
                object value;
                if (!row.Values.TryGetValue(name, out value))
                    return null;
                string text = value as string;
                return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            }

            private string HashIdentifier()
            {
                string reason = "Missing";
                foreach (string name in Identifiers)
                {
                    string failure;
                    if (row.Errors.TryGetValue(name, out failure))
                        reason = failure;
                    string id = Identifier(name);
                    if (id == null)
                        continue;

                    string origin = source + "." + name;
                    device.Sources["DeviceHash"] = origin;
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] data = Encoding.UTF8.GetBytes(Environment.MachineName + "\0" + origin + "\0" + id);
                        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                    }
                }
                device.Sources["DeviceHash"] = source;
                device.Issues["DeviceHash"] = reason;
                return null;
            }
        }
    }
}
