using System;
using System.IO;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.Collectors;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.App
{
    /// <summary>
    /// --self-test 使用的最小内置断言集。
    /// 测试只使用合成数据，不访问真实磁盘。
    /// </summary>
    public static class BuiltInSelfTest
    {
        public static int Run()
        {
            int passed = 0;

            try
            {
                RunEnumCompleteness(ref passed);
                RunNullSemantics(ref passed);
                RunStorageValues(ref passed);
                RunUnknownArgumentExitCode(ref passed);
                RunAnalysis(ref passed);
                Console.WriteLine("Self-test passed: " + passed);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Self-test failed after " + passed + " passed: " + ex.Message);
                return 1;
            }
        }

        private static void RunEnumCompleteness(ref int passed)
        {
            Array values = Enum.GetValues(typeof(HealthStatus));
            Require(values.Length == 4, "HealthStatus must contain four values.");
            Require(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Normal), "Normal is missing.");
            Require(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Attention), "Attention is missing.");
            Require(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Warning), "Warning is missing.");
            Require(Enum.IsDefined(typeof(HealthStatus), HealthStatus.Unknown), "Unknown is missing.");
            passed++;
        }

        private static void RunNullSemantics(ref int passed)
        {
            DiskSnapshot disk = new DiskSnapshot();
            Require(!disk.CapacityBytes.HasValue, "A missing capacity must remain null.");
            Require(disk.CapacityBytes != 0, "A null capacity must not compare as zero.");
            Require(!disk.Health.HasValue, "A missing health value must remain unknown.");
            passed++;
        }

        private static void RunUnknownArgumentExitCode(ref int passed)
        {
            TextWriter original = Console.Error;
            try
            {
                Console.SetError(TextWriter.Null);
                int exitCode = Program.Run(new string[] { "--unknown-self-test-argument" });
                Require(exitCode == 2, "Unknown arguments must return exit code 2.");
            }
            finally
            {
                Console.SetError(original);
            }
            passed++;
        }

        private static void RunStorageValues(ref int passed)
        {
            Require(StorageValues.Health((ushort)5) == HealthStatus.Unknown, "Unexpected health mapping.");
            Require(StorageValues.Counter((byte)0) == 0, "A reported zero should be retained.");
            Require(StorageValues.Operations(new ushort[0]) == null, "Empty status must remain unknown.");
            Require(WindowsStorageSource.Classify(new UnauthorizedAccessException()) == "AccessDenied",
                "Unexpected access error mapping.");
            passed++;
        }

        private static void RunAnalysis(ref int passed)
        {
            StorageSnapshot first = StorageSnapshot.Create();
            first.CollectedAtUtc = "2026-01-01T00:00:00.0000000Z";
            first.Disks.Add(new DiskSnapshot { DeviceHash = "sample", TemperatureCelsius = 70, Wear = 0 });
            StorageSnapshot second = StorageSnapshot.Create();
            second.CollectedAtUtc = "2026-01-01T01:00:00.0000000Z";
            second.Disks.Add(new DiskSnapshot { DeviceHash = "sample", TemperatureCelsius = 72, Wear = 5 });
            second.Volumes.Add(new VolumeSnapshot { CapacityBytes = 100, FreeBytes = 10 });
            StatusReport report = StatusAnalyzer.Analyze(new[] { first });
            Require(report.Alerts.Count == 0 && !report.Disks[0].Temperature.Delta.HasValue,
                "A single reading cannot confirm heat or a trend.");
            AlertNotifications notifications = new AlertNotifications();
            Require(notifications.Observe(report) == null, "Initial replay must be silent.");
            report = StatusAnalyzer.Analyze(new[] { first, second });
            Require(report.Disks[0].Temperature.Delta == 2 && report.Disks[0].HeatAlert.Active
                && report.Disks[0].WearAlert.Active && report.Volumes[0].SpaceAlert.Level == AlertLevel.Reminder
                && report.HasUnknown, "Unexpected trend or alert evaluation.");
            passed++;
            Require(AlertNotifications.Health(report) == HealthStatus.Warning
                && notifications.Observe(report) != null && notifications.Observe(report) == null,
                "New alerts should update the tray and notify only once.");
            passed++;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
