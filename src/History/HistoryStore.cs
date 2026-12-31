using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.History
{
    internal sealed class HistoryStore
    {
        private readonly string path;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        internal HistoryStore(string path)
        {
            this.path = path;
        }

        internal static HistoryStore ForCurrentUser()
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(folder))
                throw new DirectoryNotFoundException();
            return new HistoryStore(Path.Combine(folder, "WhaleDiskWatch", "history.jsonl"));
        }

        internal void Append(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                // 上次可能停在半行，也可能仅缺换行。保留原字节，并隔开新快照。
                if (stream.Length > 0)
                {
                    stream.Seek(-1, SeekOrigin.End);
                    if (stream.ReadByte() != '\n')
                        stream.WriteByte((byte)'\n');
                }
                using (StreamWriter writer = new StreamWriter(stream, Utf8))
                    writer.WriteLine(json);
            }
        }

        internal List<HistorySummary> ReadRecent(int count)
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException("count");
            Queue<HistorySummary> recent = new Queue<HistorySummary>();
            foreach (StorageSnapshot snapshot in ReadRecords())
            {
                if (snapshot == null)
                    continue;
                if (recent.Count == count)
                    recent.Dequeue();
                recent.Enqueue(Summarize(snapshot));
            }
            List<HistorySummary> result = new List<HistorySummary>(recent);
            result.Reverse();
            return result;
        }

        // 按追加顺序逐行读取。坏行保留为间断，不能用它两侧的样本确认连续异常。
        internal IEnumerable<StorageSnapshot> ReadRecords()
        {
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            }
            catch (FileNotFoundException) { yield break; }
            catch (DirectoryNotFoundException) { yield break; }

            using (stream)
            using (StreamReader reader = new StreamReader(stream, Utf8))
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string line;
                while ((line = reader.ReadLine()) != null)
                    yield return ParseLine(serializer, line);
            }
        }

        private static StorageSnapshot ParseLine(JavaScriptSerializer serializer, string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return null;
            StorageSnapshot snapshot;
            try
            {
                snapshot = serializer.Deserialize<StorageSnapshot>(line);
            }
            catch (Exception ex)
            {
                // Framework 的类型转换器也可能抛出普通 Exception。仅隔离本行反序列化，
                // 文件访问错误仍由调用者处理。
                if (ex is OutOfMemoryException)
                    throw;
                return null;
            }

            DateTime timestamp;
            if (snapshot == null || snapshot.FormatVersion != StorageSnapshot.CurrentVersion ||
                snapshot.Disks == null || snapshot.Volumes == null || snapshot.Issues == null ||
                !DateTime.TryParseExact(snapshot.CollectedAtUtc, "o", CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out timestamp) || timestamp.Kind != DateTimeKind.Utc)
                return null;

            foreach (DiskSnapshot disk in snapshot.Disks)
                if (disk == null || disk.Issues == null)
                    return null;
            foreach (VolumeSnapshot volume in snapshot.Volumes)
                if (volume == null || volume.Issues == null)
                    return null;
            return snapshot;
        }

        private static HistorySummary Summarize(StorageSnapshot snapshot)
        {
            HistorySummary summary = new HistorySummary
            {
                CollectedAtUtc = snapshot.CollectedAtUtc,
                DiskCount = snapshot.Disks.Count,
                VolumeCount = snapshot.Volumes.Count,
                IssueCount = snapshot.Issues.Count
            };
            foreach (DiskSnapshot disk in snapshot.Disks)
            {
                summary.IssueCount += disk.Issues.Count;
                if (disk.TemperatureCelsius > summary.MaxTemperatureCelsius || !summary.MaxTemperatureCelsius.HasValue)
                    summary.MaxTemperatureCelsius = disk.TemperatureCelsius;
                if (disk.Wear > summary.MaxWear || !summary.MaxWear.HasValue)
                    summary.MaxWear = disk.Wear;
            }
            foreach (VolumeSnapshot volume in snapshot.Volumes)
            {
                summary.IssueCount += volume.Issues.Count;
            }
            return summary;
        }
    }

    internal sealed class HistorySummary
    {
        public string CollectedAtUtc { get; set; }
        public int DiskCount { get; set; }
        public int VolumeCount { get; set; }
        public int? MaxTemperatureCelsius { get; set; }
        public int? MaxWear { get; set; }
        public int IssueCount { get; set; }
    }
}
