using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using WhaleDiskWatch.Analysis;

namespace WhaleDiskWatch.App
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(25, 52, 76);
        private static readonly Color Ocean = Color.FromArgb(0, 97, 143);
        private readonly Func<bool, StatusReport> loadStatus;
        private readonly Button refresh = new Button();
        private readonly Label summary = new Label();
        private readonly Section disks;
        private readonly Section volumes;
        private readonly Section alerts;

        internal MainForm(Func<bool, StatusReport> loadStatus)
        {
            this.loadStatus = loadStatus;
            Text = "小鲸鱼磁盘哨兵";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1120, 700);
            MinimumSize = new Size(900, 570);
            Font = new Font("Microsoft YaHei UI", 9F);
            ForeColor = Ink;
            BackColor = Color.FromArgb(242, 247, 251);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(20, 12, 20, 16);
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 32));

            Panel header = new Panel { Dock = DockStyle.Fill };
            Label title = new Label {
                Text = Text, Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft
            };
            refresh.Text = "手动刷新 (F5)";
            refresh.Width = 144;
            refresh.Dock = DockStyle.Right;
            refresh.BackColor = Ocean;
            refresh.ForeColor = Color.White;
            refresh.FlatStyle = FlatStyle.Flat;
            refresh.FlatAppearance.BorderSize = 0;
            refresh.Click += delegate { Reload(true); };
            header.Controls.Add(title);
            header.Controls.Add(refresh);
            layout.Controls.Add(header, 0, 0);

            summary.Dock = DockStyle.Fill;
            summary.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(summary, 0, 1);
            string hint = "    最近 " + Trend.Window + " 次采样净变化，括号内为有效样本数";
            disks = new Section("物理磁盘" + hint, StatusText.DiskColumns, 11, 11, 10, 15, 19, 9, 25);
            volumes = new Section("固定卷" + hint, StatusText.VolumeColumns, 17, 15, 12, 15, 14, 27);
            alerts = new Section("当前告警", StatusText.AlertColumns, 8, 15, 14, 15, 20, 28);
            layout.Controls.Add(disks, 0, 2);
            layout.Controls.Add(volumes, 0, 3);
            layout.Controls.Add(alerts, 0, 4);
            Controls.Add(layout);

            Shown += delegate { Reload(false); };
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F5)
                {
                    e.Handled = true;
                    refresh.PerformClick();
                }
            };
        }

        private async void Reload(bool collect)
        {
            if (!refresh.Enabled)
                return;
            refresh.Enabled = false;
            summary.ForeColor = Ink;
            summary.Text = collect ? "正在采集并更新历史…" : "正在读取本地历史…";
            try
            {
                StatusReport report = await Task.Run(() => loadStatus(collect));
                if (IsDisposed || Disposing)
                    return;
                summary.Text = StatusText.Summary(report);
                disks.Reset("物理磁盘无法判定，请点击手动刷新采集。");
                volumes.Reset("固定卷无法判定，请点击手动刷新采集。");
                alerts.Reset(!report.CollectedAtUtc.HasValue ? "当前告警无法判定" :
                    report.HasUnknown ? "已知指标未触发告警，部分指标无法判定。" : "当前没有告警");
                foreach (DeviceStatus disk in report.Disks)
                    disks.Add(StatusText.DiskRow(disk), 2);
                foreach (DeviceStatus volume in report.Volumes)
                    volumes.Add(StatusText.VolumeRow(volume), 2);
                foreach (KeyValuePair<string, Alert> alert in report.Alerts)
                    alerts.Add(StatusText.AlertRow(alert), 0);
            }
            catch (Exception)
            {
                if (IsDisposed || Disposing)
                    return;
                if (!collect)
                {
                    disks.Reset("物理磁盘无法判定");
                    volumes.Reset("固定卷无法判定");
                    alerts.Reset("当前告警无法判定");
                }
                summary.ForeColor = Color.Firebrick;
                summary.Text = collect ? "刷新失败，请检查采集权限及本地历史。表格仍为上次结果。"
                    : "无法读取本地采集历史，当前状态无法判定。";
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    refresh.Enabled = true;
            }
        }

        private sealed class Section : Panel
        {
            private readonly DataGridView table = new DataGridView();
            private readonly Label empty = new Label();

            internal Section(string caption, string[] columns, params int[] weights)
            {
                Dock = DockStyle.Fill;
                Label heading = new Label {
                    Text = caption, Dock = DockStyle.Top, Height = 32,
                    TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ocean
                };
                empty.Dock = DockStyle.Fill;
                empty.TextAlign = ContentAlignment.MiddleCenter;
                empty.BackColor = Color.White;

                table.Dock = DockStyle.Fill;
                table.AccessibleName = caption;
                table.ReadOnly = true;
                table.AllowUserToAddRows = false;
                table.AllowUserToDeleteRows = false;
                table.AllowUserToResizeRows = false;
                table.RowHeadersVisible = false;
                table.MultiSelect = false;
                table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
                table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                table.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
                table.BackgroundColor = Color.White;
                table.BorderStyle = BorderStyle.None;
                table.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
                table.GridColor = BackColor;
                table.EnableHeadersVisualStyles = false;
                table.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                table.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
                table.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(220, 235, 245);
                table.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
                table.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                table.DefaultCellStyle.Padding = new Padding(5, 6, 3, 6);
                table.DefaultCellStyle.SelectionBackColor = Ocean;
                table.DefaultCellStyle.SelectionForeColor = Color.White;
                for (int i = 0; i < columns.Length; i++)
                {
                    table.Columns.Add(new DataGridViewTextBoxColumn {
                        HeaderText = columns[i], FillWeight = weights[i], MinimumWidth = 62,
                        SortMode = DataGridViewColumnSortMode.NotSortable
                    });
                }
                Controls.Add(table);
                Controls.Add(empty);
                Controls.Add(heading);
                Reset("正在读取…");
            }

            internal void Reset(string message)
            {
                table.Rows.Clear();
                table.Visible = false;
                empty.Text = message;
                empty.Visible = true;
            }

            internal void Add(string[] values, int levelColumn)
            {
                empty.Visible = false;
                table.Visible = true;
                int index = table.Rows.Add(values);
                DataGridViewCell level = table.Rows[index].Cells[levelColumn];
                if (values[levelColumn] == "警告")
                    level.Style.ForeColor = Color.Firebrick;
                if (values[levelColumn] == "提醒" || values[levelColumn] == "注意")
                    level.Style.ForeColor = Color.FromArgb(153, 81, 0);
                table.ClearSelection();
            }
        }
    }
}
