using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WhaleDiskWatch.Analysis;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.App
{
    internal sealed class TrayIcon : IDisposable
    {
        private const string Title = "小鲸鱼磁盘哨兵";
        private readonly NotifyIcon notify = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripItem collectItem;
        private HealthStatus? current;
        private Icon icon;

        internal TrayIcon(Action open, Action collect, Action alerts, Action exit)
        {
            menu.Items.Add("打开主窗口", null, delegate { open(); });
            collectItem = menu.Items.Add("立即采集", null, delegate { collect(); });
            menu.Items.Add("查看告警", null, delegate { alerts(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { exit(); });
            notify.ContextMenuStrip = menu;
            notify.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                    open();
            };
            notify.BalloonTipClicked += delegate { alerts(); };
            Update(null, null);
            notify.Visible = true;
        }

        internal void SetBusy(bool busy)
        {
            collectItem.Enabled = !busy;
        }

        internal void Update(StatusReport report, string message)
        {
            HealthStatus health = AlertNotifications.Health(report);
            if (health != current)
            {
                Icon previous = icon;
                icon = Draw(health);
                notify.Icon = icon;
                current = health;
                if (previous != null)
                    previous.Dispose();
            }
            string label = health == HealthStatus.Warning ? "警告" :
                health == HealthStatus.Attention ? "提醒" :
                health == HealthStatus.Normal ? "正常" : "无法判定";
            notify.Text = Title + " · " + label + (report == null ? "" : " · 当前告警 " + report.Alerts.Count);
            if (message != null)
                notify.ShowBalloonTip(5000, Title, message, ToolTipIcon.Warning);
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private static Icon Draw(HealthStatus health)
        {
            Color color = health == HealthStatus.Warning ? Color.FromArgb(203, 48, 56) :
                health == HealthStatus.Attention ? Color.FromArgb(217, 134, 0) :
                health == HealthStatus.Normal ? Color.FromArgb(0, 142, 95) : Color.SlateGray;
            using (Bitmap bitmap = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                using (Brush fill = new SolidBrush(color))
                using (Pen stroke = new Pen(Color.White, 3.5F))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillEllipse(fill, 1, 1, 30, 30);
                    g.DrawEllipse(Pens.White, 1, 1, 30, 30);
                    if (health == HealthStatus.Normal)
                        g.DrawLines(stroke, new[] { new Point(8, 16), new Point(14, 22), new Point(24, 10) });
                    else if (health == HealthStatus.Unknown)
                        g.DrawLine(stroke, 8, 16, 24, 16);
                    else
                    {
                        g.DrawLine(stroke, 16, 7, 16, 18);
                        g.FillEllipse(Brushes.White, 14, 21, 4, 4);
                    }
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(handle))
                        return (Icon)temporary.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        public void Dispose()
        {
            notify.Visible = false;
            notify.Dispose();
            menu.Dispose();
            icon.Dispose();
        }
    }
}
