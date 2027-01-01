using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.App;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Tests
{
    public static partial class TestRunner
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr CommandLineToArgvW(string command, out int count);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr block);

        private static string[] ParseArguments(string arguments)
        {
            int count;
            IntPtr block = CommandLineToArgvW("schtasks.exe " + arguments, out count);
            Assert(block != IntPtr.Zero, "无法解析任务命令。");
            try
            {
                string[] result = new string[count - 1];
                for (int i = 1; i < count; i++)
                    result[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(block, i * IntPtr.Size));
                return result;
            }
            finally { LocalFree(block); }
        }

        private static void TestTaskCommands()
        {
            const string name = "WhaleDiskWatch-DailyCollect";
            const string app = @"C:\磁盘 工具 & 维护\WhaleDiskWatch.exe";
            ProcessStartInfo install = DailyTask.Command(true, app);
            ProcessStartInfo remove = DailyTask.Command(false, null);
            Assert(install.FileName == Path.Combine(Environment.SystemDirectory, "schtasks.exe")
                && remove.FileName == install.FileName && !install.UseShellExecute && !remove.UseShellExecute,
                "任务应直接调用系统工具。");
            Assert(install.Arguments == DailyTask.Command(true, app).Arguments, "重复安装命令不一致。");
            Assert(ParseArguments(install.Arguments).SequenceEqual(new[] {
                "/Create", "/TN", name, "/SC", "DAILY", "/ST", "09:00", "/RL", "LIMITED",
                "/IT", "/F", "/TR", "\"" + app + "\" --collect"
            }), "日程、普通权限、覆盖或动作路径引号错误。");
            Assert(ParseArguments(remove.Arguments).SequenceEqual(new[] { "/Delete", "/TN", name, "/F" }),
                "注销范围必须仅限本任务。");
        }

        private static void TestDesktopInstance()
        {
            string name = @"Local\WhaleDiskWatch.Test." + Guid.NewGuid().ToString("N");
            DesktopInstance.NotifyAppend(name);
            using (DesktopInstance first = new DesktopInstance(name, false))
            {
                Assert(first.IsPrimary && !first.TakeShow() && !first.TakeChange(), "首次启动未取得实例。");
                using (DesktopInstance again = new DesktopInstance(name, false))
                    Assert(!again.IsPrimary && first.TakeShow() && !first.TakeShow(), "重复打开应唤起一次。");
                using (DesktopInstance tray = new DesktopInstance(name, true))
                    Assert(!tray.IsPrimary && first.TakeTray() && !first.TakeTray(), "托盘应复用已有窗口。");
                DesktopInstance.NotifyAppend(name);
                Assert(first.TakeChange() && !first.TakeChange() && !first.TakeShow(), "后台采集不应打开窗口。");
            }
            using (DesktopInstance next = new DesktopInstance(name, true))
            using (DesktopInstance again = new DesktopInstance(name, true))
                Assert(next.IsPrimary && !again.IsPrimary && next.TakeTray(), "退出后重启或托盘重复启动失败。");
        }

        private static void TestTrayHealth()
        {
            StorageSnapshot first = Reading(0);
            StorageSnapshot next = Reading(1);
            Assert(AlertNotifications.Health(null) == HealthStatus.Unknown
                && AlertNotifications.Health(Analyze()) == HealthStatus.Unknown
                && AlertNotifications.Health(Analyze(first, Reading(1, null))) == HealthStatus.Unknown,
                "读失败、无历史或缺测不能标绿。");
            Assert(AlertNotifications.Health(Analyze(first, next)) == HealthStatus.Normal, "完整正常状态错误。");
            next.Volumes[0].FreeBytes = 1000;
            Assert(AlertNotifications.Health(Analyze(first, next)) == HealthStatus.Attention, "应显示提醒。");
            next.Disks[0].Health = HealthStatus.Warning;
            next.Disks[0].Wear = null;
            Assert(AlertNotifications.Health(Analyze(first, next)) == HealthStatus.Warning, "最高级别告警应优先。");
        }

        private static void TestNotifications()
        {
            AlertNotifications policy = new AlertNotifications();
            StorageSnapshot a = Reading(0, free: 1400);
            StorageSnapshot b = Reading(1, free: 1100);
            StorageSnapshot c = Reading(2, free: 999);
            StorageSnapshot d = Reading(3, free: null);
            StorageSnapshot e = Reading(4, free: 200);
            StorageSnapshot f = Reading(5, free: 1200);
            StorageSnapshot g = Reading(6, free: 1500);
            StorageSnapshot h = Reading(7, free: 1200);
            Assert(policy.Observe(Analyze(a)) == null && policy.Observe(Analyze(a, b)) == null,
                "启动和持续提醒应静默。");
            StatusReport upgraded = Analyze(a, b, c);
            Assert(policy.Observe(upgraded) != null && policy.Observe(upgraded) == null
                && policy.Observe(Analyze(a, b)) == null, "升级应通知一次，重读和旧样本静默。");
            Assert(policy.Observe(Analyze(a, b, c, d)) == null && policy.Observe(Analyze(a, b, c, d, e)) == null,
                "未知值不代表解除，再次读到相同级别不应弹窗。");
            Assert(policy.Observe(Analyze(e, f)) == null && policy.Observe(Analyze(e, f, g)) == null,
                "降级与恢复应静默。");
            Assert(policy.Observe(Analyze(e, f, g, h)) != null, "恢复后再次触发应通知。");
            policy = new AlertNotifications();
            Assert(policy.Observe(Analyze()) == null && policy.Observe(Analyze(Reading(0))) == null
                && policy.Observe(Analyze(Reading(0), b)) != null, "空历史和首次新触发处理错误。");
        }

        private static void TestNotificationIdentity()
        {
            AlertNotifications policy = new AlertNotifications();
            StorageSnapshot a = Reading(0, 70);
            StorageSnapshot b = Reading(1, 70, 5);
            StorageSnapshot c = Reading(2, 72, 6);
            c.Disks[0].Model = "private-text";
            c.Disks.Insert(0, new DiskSnapshot { DeviceHash = "disk-b", Health = HealthStatus.Normal });
            policy.Observe(Analyze(a));
            string text = policy.Observe(Analyze(a, b, c));
            Assert(text != null && text.Contains("磁盘 2") && text.Contains("2 项")
                && !text.Contains("disk-a") && !text.Contains("private-text"), "持续中的新告警漏报或内容未脱敏。");
            StorageSnapshot missing = Reading(3);
            missing.Disks.Clear();
            StorageSnapshot back = Reading(4, 71, 6);
            Assert(policy.Observe(Analyze(a, b, c, missing)) == null
                && policy.Observe(Analyze(a, b, c, missing, back)) == null, "换序或短暂缺席导致重复通知。");
            StorageSnapshot replacement = Reading(5, 73, 6, 0);
            replacement.Volumes[0].DeviceHash = "volume-b";
            Assert(policy.Observe(Analyze(a, b, c, missing, back, replacement)) == "X: 剩余空间不足",
                "新告警被已有告警抑制。");
        }

        private static void TestAnonymousNotifications()
        {
            AlertNotifications policy = new AlertNotifications();
            policy.Observe(Analyze());
            for (int i = 0; i < 7; i++)
            {
                StorageSnapshot sample = Reading(i);
                sample.Disks[0].DeviceHash = i < 2 ? null : "duplicate";
                sample.Disks[0].Health = i == 3 ? HealthStatus.Unknown :
                    i == 5 ? HealthStatus.Normal : HealthStatus.Warning;
                if (i >= 2)
                    sample.Disks.Add(new DiskSnapshot { DeviceHash = "duplicate", Health = HealthStatus.Normal });
                string text = policy.Observe(Analyze(sample));
                Assert((text != null) == (i == 0 || i == 6), "未关联的异常应合并、去重并在确认恢复后允许重新触发。");
            }
        }
    }
}
