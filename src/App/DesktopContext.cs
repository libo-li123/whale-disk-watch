using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using WhaleDiskWatch.Analysis;

namespace WhaleDiskWatch.App
{
    internal sealed class DesktopContext : ApplicationContext
    {
        private readonly DesktopInstance instance;
        private readonly Func<bool, StatusReport> loadStatus;
        private readonly MainForm window;
        private readonly Timer timer = new Timer { Interval = 400 };
        private readonly AlertNotifications notifications = new AlertNotifications();
        private TrayIcon tray;
        private StatusReport latest;
        private bool busy;
        private bool exiting;

        internal DesktopContext(DesktopInstance instance, bool startInTray, Func<bool, StatusReport> loadStatus)
        {
            this.instance = instance;
            this.loadStatus = loadStatus;
            window = new MainForm(Collect);
            window.FormClosing += OnClosing;
            window.FormClosed += delegate { ExitThread(); };
            if (startInTray)
                EnableTray();
            else
                window.Open(false);
            timer.Tick += CheckSignals;
            Application.Idle += Start;
        }

        private void Start(object sender, EventArgs args)
        {
            Application.Idle -= Start;
            timer.Start();
            Reload(false);
        }

        private void EnableTray()
        {
            if (tray != null)
                return;
            tray = new TrayIcon(() => window.Open(false), Collect, () => window.Open(true), RequestExit);
            tray.SetBusy(busy);
            tray.Update(latest, null);
        }

        private void CheckSignals(object sender, EventArgs args)
        {
            bool enable = instance.TakeTray();
            if (enable)
                EnableTray();
            if (instance.TakeShow() || enable)
                window.Open(false);
            // 忙时留住信号，下一轮再回放。空闲检查只访问内核事件，不轮询磁盘。
            if (!busy && instance.TakeChange())
                Reload(false);
        }

        private void Collect()
        {
            Reload(true);
        }

        private async void Reload(bool collect)
        {
            if (busy || exiting)
                return;
            busy = true;
            window.StartLoad(collect);
            if (tray != null)
                tray.SetBusy(true);
            try
            {
                latest = await Task.Run(() => loadStatus(collect));
            }
            catch (Exception)
            {
                latest = null;
            }
            busy = false;
            if (window.IsDisposed)
                return;
            if (exiting)
            {
                ExitThread();
                return;
            }
            window.FinishLoad(latest, collect);
            string message = latest == null ? null : notifications.Observe(latest);
            if (tray != null)
            {
                tray.SetBusy(false);
                tray.Update(latest, message);
            }
        }

        private void OnClosing(object sender, FormClosingEventArgs args)
        {
            if (args.CloseReason != CloseReason.UserClosing)
                return;
            if (tray != null || busy)
            {
                args.Cancel = true;
                window.Hide();
                if (tray == null)
                    RequestExit();
            }
        }

        private void RequestExit()
        {
            exiting = true;
            timer.Stop();
            window.Hide();
            if (!busy)
                ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Application.Idle -= Start;
                timer.Dispose();
                if (tray != null)
                    tray.Dispose();
                window.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
