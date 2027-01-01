using System;
using System.Threading;

namespace WhaleDiskWatch.App
{
    // Local 命名对象只在当前 Windows 会话中可见。事件不携带设备或路径数据。
    internal sealed class DesktopInstance : IDisposable
    {
        internal const string Name = @"Local\WhaleDiskWatch.Desktop";
        private readonly EventWaitHandle show;
        private readonly EventWaitHandle tray;
        private readonly EventWaitHandle changed;

        internal bool IsPrimary { get; private set; }

        internal DesktopInstance(string name, bool startInTray)
        {
            // 先准备其他事件，最后原子创建唤起事件。首个实例保持其句柄直到退出。
            tray = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Tray");
            changed = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Changed");
            bool created;
            show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show", out created);
            IsPrimary = created;
            if (!created)
                (startInTray ? tray : show).Set();
        }

        internal bool TakeShow() { return show.WaitOne(0); }
        internal bool TakeTray() { return tray.WaitOne(0); }
        internal bool TakeChange() { return changed.WaitOne(0); }

        internal static void NotifyAppend(string name)
        {
            // 历史已写入，桌面进程退出或无法访问不影响命令行的采集结果。
            try
            {
                EventWaitHandle signal;
                if (EventWaitHandle.TryOpenExisting(name + ".Changed", out signal))
                    using (signal)
                        signal.Set();
            }
            catch (UnauthorizedAccessException) { }
            catch (System.IO.IOException) { }
        }

        public void Dispose()
        {
            show.Dispose();
            tray.Dispose();
            changed.Dispose();
        }
    }
}
