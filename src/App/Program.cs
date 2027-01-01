using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.Collectors;
using WhaleDiskWatch.History;

namespace WhaleDiskWatch.App
{
    public static class Program
    {
        public const string Version = "0.1.0-pre-alpha";

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0 && !(args.Length == 1 && args[0] == "--tray"))
                InitializeCommandLine();
            int exitCode = Run(args);
            if (exitCode != 0)
            {
                Environment.Exit(exitCode);
            }
            return exitCode;
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        private static void InitializeCommandLine()
        {
            // WinExe 默认无控制台。直接调用时复用父控制台，保留管道和文件重定向。
            if (Console.OpenStandardOutput() == Stream.Null && Console.OpenStandardError() == Stream.Null)
                AttachConsole(-1);
            Encoding utf8 = new UTF8Encoding(false);
            if (Console.IsOutputRedirected)
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
            if (Console.IsErrorRedirected)
                Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
        }

        /// <summary>
        /// 分离命令行分派，便于合成数据测试。
        /// </summary>
        public static int Run(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return RunDesktop(false);
            }

            if (args[0] == "--history")
            {
                int count = 10;
                if (args.Length > 2 || (args.Length == 2 && (!int.TryParse(args[1],
                    NumberStyles.None, CultureInfo.InvariantCulture, out count) || count <= 0)))
                {
                    PrintUsage();
                    return 2;
                }
                return PrintHistory(count);
            }

            if (args.Length != 1)
            {
                PrintUsage();
                return 2;
            }

            if (args[0] == "--tray")
                return RunDesktop(true);

            if (args[0] == "--install-task" || args[0] == "--uninstall-task")
                return DailyTask.Run(args[0] == "--install-task");

            if (args[0] == "--collect")
            {
                return Collect();
            }

            if (args[0] == "--status")
            {
                try
                {
                    StatusText.Write(Console.Out, LoadStatus(false));
                    return 0;
                }
                catch (Exception)
                {
                    Console.Error.WriteLine("无法读取本地采集历史，当前状态无法判定。");
                    return 1;
                }
            }

            if (args[0] == "--self-test")
            {
                return BuiltInSelfTest.Run();
            }

            if (args[0] == "--version")
            {
                Console.WriteLine("whale-disk-watch " + Version);
                return 0;
            }

            PrintUsage();
            return 2;
        }

        private static string CollectJson()
        {
            return new JavaScriptSerializer().Serialize(new WindowsDiskCollector().Collect());
        }

        private static StatusReport LoadStatus(bool refresh)
        {
            HistoryStore history = HistoryStore.ForCurrentUser();
            if (refresh)
                history.Append(CollectJson());
            return StatusAnalyzer.Analyze(history.ReadRecords());
        }

        private static int Collect()
        {
            string json = CollectJson();
            try
            {
                HistoryStore.ForCurrentUser().Append(json);
            }
            catch (Exception)
            {
                Console.WriteLine(json);
                Console.Error.WriteLine("无法追加本地采集历史。");
                return 1;
            }
            DesktopInstance.NotifyAppend(DesktopInstance.Name);
            Console.WriteLine(json);
            return 0;
        }

        private static int PrintHistory(int count)
        {
            try
            {
                Console.WriteLine(new JavaScriptSerializer().Serialize(HistoryStore.ForCurrentUser().ReadRecent(count)));
                return 0;
            }
            catch (Exception)
            {
                Console.Error.WriteLine("无法读取本地采集历史。");
                return 1;
            }
        }

        private static int RunDesktop(bool startInTray)
        {
            try
            {
                using (DesktopInstance instance = new DesktopInstance(DesktopInstance.Name, startInTray))
                {
                    if (!instance.IsPrimary)
                        return 0;
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (DesktopContext context = new DesktopContext(instance, startInTray, LoadStatus))
                        Application.Run(context);
                }
                return 0;
            }
            catch (Exception)
            {
                Console.Error.WriteLine("无法启动小鲸鱼磁盘哨兵桌面界面。");
                return 1;
            }
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("用法：");
            Console.Error.WriteLine("  WhaleDiskWatch.exe");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --tray");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --install-task");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --uninstall-task");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --collect");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --history [N]");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --status");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --self-test");
            Console.Error.WriteLine("  WhaleDiskWatch.exe --version");
        }
    }
}
