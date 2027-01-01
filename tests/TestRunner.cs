using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using WhaleDiskWatch.App;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Tests
{
    /// <summary>
    /// 无第三方依赖的自写测试运行器。
    /// </summary>
    public static partial class TestRunner
    {
        public static int Main(string[] args)
        {
            int passed = 0;
            int failed = 0;

            RunCase("HealthStatus 四档枚举完整性", TestHealthStatusCompleteness, ref passed, ref failed);
            RunCase("null 字段不被当作 0", TestNullIsNotZero, ref passed, ref failed);
            RunCase("未知参数返回非零退出码", TestUnknownArgumentExitCode, ref passed, ref failed);
            RunCase("历史条数参数校验", TestHistoryArguments, ref passed, ref failed);
            RunCase("物理盘与可靠性计数器解析", TestDisk, ref passed, ref failed);
            RunCase("固定卷筛选与无盘符卷", TestVolumes, ref passed, ref failed);
            RunCase("缺失值、显式零与未知状态", TestMissingValues, ref passed, ref failed);
            RunCase("查询、字段与关联错误隔离", TestFailures, ref passed, ref failed);
            RunCase("Windows 异常分类", TestErrorCodes, ref passed, ref failed);
            RunCase("设备哈希与 JSON 脱敏", TestPrivacy, ref passed, ref failed);
            RunCase("JSONL 追加、回读和最近 N 条", TestHistory, ref passed, ref failed);
            RunCase("损坏末行与继续追加", TestBrokenTail, ref passed, ref failed);

            RunCase("JSONL 趋势窗口与有效样本数", TestTrends, ref passed, ref failed);
            RunCase("设备顺序、缺失哈希与冲突", TestAssociation, ref passed, ref failed);
            RunCase("空历史、数据不足与显式零", TestInsufficient, ref passed, ref failed);
            RunCase("磁盘和卷健康即时告警与恢复", TestHealthAlerts, ref passed, ref failed);
            RunCase("卷剩余精确阈值、升级与恢复", TestSpaceAlerts, ref passed, ref failed);
            RunCase("连续高温、重复抑制与降温恢复", TestHeatAlerts, ref passed, ref failed);
            RunCase("时间间隔、缺测与损坏行中断确认", TestInterrupted, ref passed, ref failed);
            RunCase("Wear 跃升、重建基线与连续恢复", TestWearAlerts, ref passed, ref failed);
            RunCase("缺测保留告警且不误报正常", TestUnknownAlerts, ref passed, ref failed);
            RunCase("状态摘要、脱敏与只读回放", TestStatusOutput, ref passed, ref failed);

            RunCase("每日任务安装与定向注销命令", TestTaskCommands, ref passed, ref failed);
            RunCase("桌面单实例、唤起和采集完成信号", TestDesktopInstance, ref passed, ref failed);
            RunCase("托盘四档状态和优先级", TestTrayHealth, ref passed, ref failed);
            RunCase("通知基线、升级、去重和恢复后重触发", TestNotifications, ref passed, ref failed);
            RunCase("合并采集、设备换序和通知脱敏", TestNotificationIdentity, ref passed, ref failed);
            RunCase("无哈希与哈希冲突时的通知抑制", TestAnonymousNotifications, ref passed, ref failed);
            RunCase("轮换 UTF-8 字节上限与缺失换行", TestRotationSize, ref passed, ref failed);
            RunCase("超大单行、归档代数与跨代回放", TestRotationReplay, ref passed, ref failed);
            RunCase("轮换坏行与当前文件缺失", TestRotationGap, ref passed, ref failed);
            RunCase("并发追加与轮换隔离", TestConcurrentRotation, ref passed, ref failed);

            Console.WriteLine("Tests passed: " + passed + "; failed: " + failed);
            return failed == 0 ? 0 : 1;
        }

        private static void TestHealthStatusCompleteness()
        {
            Assert(Enum.GetValues(typeof(HealthStatus)).Length == 4, "枚举值数量不是 4。");
            Assert(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Normal), "缺少 Normal。");
            Assert(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Attention), "缺少 Attention。");
            Assert(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Warning), "缺少 Warning。");
            Assert(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Unknown), "缺少 Unknown。");
        }

        private static void TestNullIsNotZero()
        {
            DiskSnapshot disk = new DiskSnapshot();
            VolumeSnapshot volume = new VolumeSnapshot();

            Assert(!disk.CapacityBytes.HasValue, "缺失磁盘容量没有保持 null。");
            Assert(disk.CapacityBytes != 0, "null 磁盘容量被当作 0。");
            Assert(!volume.FreeBytes.HasValue, "缺失卷剩余空间没有保持 null。");
            Assert(volume.FreeBytes != 0, "null 卷剩余空间被当作 0。");
        }

        private static void TestUnknownArgumentExitCode()
        {
            CheckUsage("--not-a-real-mode");
        }

        private static void TestHistoryArguments()
        {
            CheckUsage("--history 0");
            CheckUsage("--history -5");
            CheckUsage("--history x");
            CheckUsage("--history 3 4");
            CheckUsage("--collect 2");
            CheckUsage("--status 2");
            CheckUsage("--tray extra");
        }

        private static void CheckUsage(string arguments)
        {
            string appPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WhaleDiskWatch.exe");
            Assert(File.Exists(appPath), "找不到待测试的 WhaleDiskWatch.exe。");

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = appPath;
            startInfo.Arguments = arguments;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            startInfo.RedirectStandardError = true;
            startInfo.StandardErrorEncoding = Encoding.UTF8;

            using (Process process = Process.Start(startInfo))
            {
                string errorText = process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert(process.ExitCode == 2, "无效参数没有返回约定的 2。");
                Assert(errorText.Contains("用法") && errorText.Contains("--history") && errorText.Contains("--status")
                    && errorText.Contains("--tray") && errorText.Contains("--install-task")
                    && errorText.Contains("--uninstall-task"), "没有打印完整用法。");
            }
        }

        private static void RunCase(string name, Action test, ref int passed, ref int failed)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine("FAIL " + name + ": " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
