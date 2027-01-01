using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.Core;
using WhaleDiskWatch.History;

namespace WhaleDiskWatch.Tests
{
    public static partial class TestRunner
    {
        private static void TestRotationSize()
        {
            WithHistory(delegate(HistoryStore unused, string path)
            {
                StorageSnapshot first = Reading(0);
                first.Disks[0].Model = "合成测试盘";
                string a = Json(first);
                string b = Json(Reading(1));
                long limit = Encoding.UTF8.GetByteCount(a + Environment.NewLine + b + Environment.NewLine);
                HistoryStore store = new HistoryStore(path, limit);
                store.Append(a);
                store.Append(b);
                Assert(new FileInfo(path).Length == limit && !File.Exists(path + ".1"), "恰好达到上限不应轮换。");
                store.Append(Json(Reading(2)));
                Assert(new FileInfo(path + ".1").Length == limit && store.ReadRecent(10).Count == 3,
                    "下一行超限未完整归档。");
                File.Delete(path + ".1");
                File.WriteAllText(path, a, new UTF8Encoding(false));
                limit = Encoding.UTF8.GetByteCount(a + b + Environment.NewLine);
                store = new HistoryStore(path, limit);
                store.Append(b);
                Assert(File.ReadAllText(path + ".1") == a && File.ReadAllText(path) == b + Environment.NewLine
                    && store.ReadRecent(2).Count == 2, "补换行占用的一个字节应触发轮换，且不能改写归档。");
            });
        }

        private static void TestRotationReplay()
        {
            WithHistory(delegate(HistoryStore unused, string path)
            {
                HistoryStore store = new HistoryStore(path, 1);
                store.Append(Json(Reading(0)));
                Assert(!File.Exists(path + ".1") && store.ReadRecent(1).Count == 1, "超大单条不应拆分或创建空归档。");
                for (int i = 1; i <= 5; i++)
                    store.Append(Json(Reading(i, 66 + i)));
                Assert(File.Exists(path + ".3") && !File.Exists(path + ".4")
                    && store.ReadRecords().Select(r => r.Disks[0].TemperatureCelsius).SequenceEqual(new int?[] { 68, 69, 70, 71 }),
                    "代数、最旧淘汰或回放顺序错误。");
                Assert(store.ReadRecent(2).Select(s => s.MaxTemperatureCelsius).SequenceEqual(new int?[] { 71, 70 }),
                    "最近 N 条应跨文件倒序读取。");
                StatusReport report = StatusAnalyzer.Analyze(store.ReadRecords());
                Assert(report.Disks[0].HeatAlert.Active && report.Disks[0].Temperature.Delta == 3,
                    "代际边界不应切断连续判断及趋势。");
            });
        }

        private static void TestRotationGap()
        {
            WithHistory(delegate(HistoryStore unused, string path)
            {
                HistoryStore store = new HistoryStore(path, 1);
                store.Append(Json(Reading(0, 72)));
                store.Append("{broken");
                store.Append(Json(Reading(1, 73)));
                StatusReport report = StatusAnalyzer.Analyze(store.ReadRecords());
                Assert(report.Alerts.Count == 0 && store.ReadRecent(5).Count == 2,
                    "跨代坏行必须打断连续判断且不影响有效摘要。");
                File.Delete(path);
                report = StatusAnalyzer.Analyze(store.ReadRecords());
                Assert(report.InvalidTail && report.Disks[0].Temperature.Current == 72 && !File.Exists(path),
                    "当前文件缺失时应只读回放已有归档。");
            });
        }

        private static void TestConcurrentRotation()
        {
            WithHistory(delegate(HistoryStore unused, string path)
            {
                Parallel.For(0, 4, i => new HistoryStore(path, 1).Append(Json(Reading(i))));
                Assert(new HistoryStore(path).ReadRecords().Select(r => r.CollectedAtUtc).Distinct().Count() == 4,
                    "并发写入时丢失或重复快照。");
            });
        }
    }
}
