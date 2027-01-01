using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.History
{
    internal sealed class HistoryStore
    {
        internal const int Archives = 3;
        private const long DefaultLimit = 4 * 1024 * 1024;
        private readonly string path;
        private readonly string mutexName;
        private readonly long limit;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        internal HistoryStore(string path, long limit = DefaultLimit)
        {
            if (limit <= 0)
                throw new ArgumentOutOfRangeException("limit");
            this.limit = limit;
            this.path = Path.GetFullPath(path);
            using (SHA256 sha = SHA256.Create())
                mutexName = @"Global\WhaleDiskWatch.History." +
                    BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(this.path.ToUpperInvariant())));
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
            byte[] line = Utf8.GetBytes(json + Environment.NewLine);
            using (Mutex mutex = new Mutex(false, mutexName))
            {
                Enter(mutex);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (FileStream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                    {
                        bool separate = false;
                        if (stream.Length != 0)
                        {
                            stream.Seek(-1, SeekOrigin.End);
                            separate = stream.ReadByte() != '\n';
                        }
                        // 单条超限也保留完整一行，不产生空归档。只在同一文件内补分隔符。
                        if (stream.Length == 0 || stream.Length + line.Length + (separate ? 1 : 0) <= limit)
                        {
                            if (separate)
                                stream.WriteByte((byte)'\n');
                            stream.Write(line, 0, line.Length);
                            return;
                        }
                    }
                    File.Delete(Generation(Archives));
                    for (int i = Archives - 1; i >= 0; i--)
                        if (File.Exists(Generation(i)))
                            File.Move(Generation(i), Generation(i + 1));
                    using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                        stream.Write(line, 0, line.Length);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private string Generation(int number)
        {
            return number == 0 ? path : path + "." + number.ToString(CultureInfo.InvariantCulture);
        }

        // 采集进程与回放进程共享同一个锁，避免跨文件读取时发生改名、重复或漏读。
        private static void Enter(Mutex mutex)
        {
            try { mutex.WaitOne(); }
            catch (AbandonedMutexException) { } // 已取得锁，上一进程留下的半行按坏行处理。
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
            using (Mutex mutex = new Mutex(false, mutexName))
            {
                Enter(mutex);
                try
                {
                    for (int i = Archives; i >= 0; i--)
                        foreach (StorageSnapshot record in ReadFile(Generation(i)))
                            yield return record;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static IEnumerable<StorageSnapshot> ReadFile(string path)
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
