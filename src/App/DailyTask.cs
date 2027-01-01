using System;
using System.Diagnostics;
using System.IO;

namespace WhaleDiskWatch.App
{
    internal static class DailyTask
    {
        internal const string Name = "WhaleDiskWatch-DailyCollect";
        internal const string Time = "09:00";

        internal static ProcessStartInfo Command(bool install, string executable)
        {
            string target = "/TN \"" + Name + "\"";
            string arguments = "/Delete " + target + " /F";
            if (install)
            {
                // 直接启动 schtasks。外层引号将 /TR 保持为一个参数，内层引号留给任务动作。
                string action = "\\\"" + Path.GetFullPath(executable) + "\\\" --collect";
                arguments = "/Create " + target + " /SC DAILY /ST " + Time
                    + " /RL LIMITED /IT /F /TR \"" + action + "\"";
            }
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
        }

        internal static int Run(bool install)
        {
            try
            {
                using (Process process = Process.Start(Command(install, System.Windows.Forms.Application.ExecutablePath)))
                {
                    // 不向调用方转发可能含本地路径和账户信息的系统输出。
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    if (process.ExitCode == 0)
                    {
                        Console.WriteLine(install ? "已安装或更新 " + Name + "，每日 " + Time + " 采集。"
                            : "已注销 " + Name + "。");
                        return 0;
                    }
                }
            }
            catch (Exception)
            {
                // 启动失败与非零退出码使用相同的脱敏提示。
            }
            Console.Error.WriteLine(install ? "无法安装每日采集任务，请检查任务计划程序和当前用户权限。"
                : "无法注销每日采集任务，请检查任务是否存在及当前用户权限。");
            return 1;
        }
    }
}
