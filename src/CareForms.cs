using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>作業カレンダー（その月にやることを、同じ作業ごとにまとめて出す）</summary>
    public class CalendarForm : Form
    {
        readonly List<Plant> plants;
        readonly Settings settings;
        readonly FlowLayoutPanel list;
        readonly Label lblMonth, lblSummary;
        readonly ToolTip tips = new ToolTip();
        DateTime month;

        public event Action<Plant> Changed;
        public event Action<Plant> PlantClicked;

        public CalendarForm(List<Plant> plants, Settings settings, DateTime? start = null)
        {
            this.plants = plants;
            this.settings = settings;
            var t = start ?? DateTime.Today;
            month = new DateTime(t.Year, t.Month, 1);
            Ui.Setup(this, "作業カレンダー", new Size(760, 820));
            ShowInTaskbar = true;

            var head = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 5, Padding = new Padding(16, 12, 16, 6) };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var prev = Ui.Button("◀"); prev.MinimumSize = new Size(40, 32); prev.Margin = new Padding(0, 4, 6, 0);
            var next = Ui.Button("▶"); next.MinimumSize = new Size(40, 32); next.Margin = new Padding(6, 4, 0, 0);
            lblMonth = new Label { AutoSize = true, Font = Ui.F(18f, FontStyle.Bold), Margin = new Padding(4, 0, 4, 0), MinimumSize = new Size(150, 0), TextAlign = ContentAlignment.MiddleCenter };
            var today = Ui.Button("今月"); today.Margin = new Padding(0, 4, 0, 0);
            prev.Click += (s, e) => { month = month.AddMonths(-1); Build(); };
            next.Click += (s, e) => { month = month.AddMonths(1); Build(); };
            today.Click += (s, e) => { month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Build(); };
            head.Controls.Add(prev, 0, 0);
            head.Controls.Add(lblMonth, 1, 0);
            head.Controls.Add(next, 2, 0);
            head.Controls.Add(new Label(), 3, 0);
            head.Controls.Add(today, 4, 0);
            lblSummary = Ui.Note("");
            lblSummary.Padding = new Padding(18, 0, 16, 6);
            lblSummary.Dock = DockStyle.Top;

            list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16, 4, 16, 16) };
            Theme.SetRole(list, Role.Bg);
            list.Resize += (s, e) => FitWidths();
            Controls.Add(list);
            Controls.Add(lblSummary);
            Controls.Add(head);
            var close = Ui.Button("閉じる", true);
            close.Click += (s, e) => Close();
            CancelButton = close;
            Controls.Add(Ui.ButtonRow(close));
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Left) { month = month.AddMonths(-1); Build(); e.Handled = true; }
                if (e.KeyCode == Keys.Right) { month = month.AddMonths(1); Build(); e.Handled = true; }
            };
            Load += (s, e) => Build();
        }

        DateTime LogDate => month.Year == DateTime.Today.Year && month.Month == DateTime.Today.Month ? DateTime.Today : new DateTime(month.Year, month.Month, Math.Min(15, DateTime.DaysInMonth(month.Year, month.Month)));

        void Build()
        {
            var keep = list.VerticalScroll.Value;
            list.SuspendLayout();
            foreach (Control c in list.Controls.Cast<Control>().ToList()) { list.Controls.Remove(c); c.Dispose(); }
            lblMonth.Text = (month.Year != DateTime.Today.Year ? month.Year + "年 " : "") + month.Month + "月";
            var groups = Calendar.Groups(plants, month.Month, settings);
            var total = groups.Sum(g => g.plants.Count);
            var done = groups.Sum(g => g.plants.Count(p => Calendar.Done(p, g.task, month.Year, month.Month)));
            lblSummary.Text = groups.Count == 0 ? "この月の作業はありません"
                : groups.Count + " 種類の作業・のべ " + total + " 株（済み " + done + "）。植物の名前を押すと「済み」になります（手入れの記録に残ります）。";
            foreach (var (task, ps) in groups) list.Controls.Add(Card(task, ps));
            list.ResumeLayout(true);
            FitWidths();
            Theme.Apply(list);
            try { list.VerticalScroll.Value = Math.Min(keep, list.VerticalScroll.Maximum); } catch { }
        }

        void FitWidths()
        {
            var w = Math.Max(200, list.ClientSize.Width - list.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
            foreach (Control c in list.Controls)
            {
                c.MinimumSize = new Size(w, 0);
                c.MaximumSize = new Size(w, 0);
                foreach (Control x in c.Controls) if (x is Label l) l.MaximumSize = new Size(w - 30, 0);
                if (c.Controls.Count > 0 && c.Controls[c.Controls.Count - 1] is FlowLayoutPanel f) f.MaximumSize = new Size(w - 24, 0);
            }
        }

        Control Card(PlantTask task, List<Plant> ps)
        {
            var P = Theme.P;
            var card = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(14, 10, 10, 10), Margin = new Padding(0, 0, 0, 10) };
            Theme.SetRole(card, Role.Panel);
            var allDone = ps.All(p => Calendar.Done(p, task, month.Year, month.Month));
            var top = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            top.Controls.Add(new Chip(task.Kind, KindColor(task.Kind)) { Margin = new Padding(0, 2, 8, 0) });
            top.Controls.Add(new Label { Text = task.Label + (allDone ? "  ✓ 済み" : ""), AutoSize = true, Font = Ui.F(11f, FontStyle.Bold), ForeColor = allDone ? P.Sub : P.Text, Margin = new Padding(0, 0, 8, 0) });
            var all = new LinkLabel { Text = allDone ? "まとめて取り消す" : "まとめて済みにする", AutoSize = true, Margin = new Padding(6, 3, 0, 0), LinkColor = P.Accent, ActiveLinkColor = P.Accent };
            all.Click += (s, e) =>
            {
                foreach (var p in ps) SetDone(p, task, !allDone);
                Build();
            };
            top.Controls.Add(all);
            card.Controls.Add(top);
            card.Controls.Add(new Label { Text = task.Text, AutoSize = true, ForeColor = P.Text, Margin = new Padding(2, 6, 3, 6) });
            var names = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            foreach (var p in ps)
            {
                var isDone = Calendar.Done(p, task, month.Year, month.Month);
                var chip = new Chip((isDone ? "✓ " : "") + p.DisplayName, isDone ? BadgeKind.Green : (BadgeKind?)null) { Cursor = Cursors.Hand, Margin = new Padding(0, 0, 6, 6) };
                tips.SetToolTip(chip, isDone ? "押すと「済み」を取り消します（右クリックでこの植物を開く）" : "押すと「済み」にします（右クリックでこの植物を開く）");
                var pp = p;
                chip.MouseUp += (s, e) =>
                {
                    if (e.Button == MouseButtons.Right) { PlantClicked?.Invoke(pp); return; }
                    SetDone(pp, task, !Calendar.Done(pp, task, month.Year, month.Month));
                    Build();
                };
                names.Controls.Add(chip);
            }
            card.Controls.Add(names);
            return card;
        }

        void SetDone(Plant p, PlantTask task, bool done)
        {
            if (done == Calendar.Done(p, task, month.Year, month.Month)) return;
            if (done) p.AddLog(task.Kind, LogDate, "作業カレンダー: " + task.Label);
            else p.Logs.RemoveAll(l => l.Kind == task.Kind && l.When.Year == month.Year && l.When.Month == month.Month);
            Changed?.Invoke(p);
        }

        public static BadgeKind KindColor(string kind)
        {
            switch (kind)
            {
                case "水やり": return BadgeKind.Blue;
                case "肥料": return BadgeKind.Green;
                case "剪定": case "花がら摘み": case "誘引": return BadgeKind.Amber;
                case "防寒": return BadgeKind.Blue;
                case "夏の対策": case "消毒": return BadgeKind.Red;
                default: return BadgeKind.Gray;
            }
        }
    }

    /// <summary>手入れの記録を 1 件入れる</summary>
    public class CareLogForm : Form
    {
        readonly ComboBox cmbKind;
        readonly DateTimePicker dt;
        readonly TextBox txtNote;
        public CareLog Result;

        public CareLogForm(string title, string kind = "水やり")
        {
            Ui.Setup(this, title, new Size(460, 280));
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 14, 16, 4) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            cmbKind = new ComboBox { Dock = DockStyle.Fill };
            cmbKind.Items.AddRange(CareLog.Kinds);
            cmbKind.Text = kind;
            dt = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Dock = DockStyle.Fill, Value = DateTime.Today };
            txtNote = new TextBox { Dock = DockStyle.Fill };
            foreach (var (l, c) in new (string, Control)[] { ("種類", cmbKind), ("日付", dt), ("メモ", txtNote) })
            {
                grid.Controls.Add(new Label { Text = l, AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 8, 3, 3) });
                c.Margin = new Padding(3, 4, 3, 4);
                grid.Controls.Add(c);
            }
            var ok = Ui.Button("記録する", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) =>
            {
                var k = cmbKind.Text.Trim();
                if (k == "") { cmbKind.Focus(); return; }
                Result = new CareLog { Kind = k, Date = dt.Value.ToString("yyyy-MM-dd"), Note = txtNote.Text.Trim() };
                DialogResult = DialogResult.OK;
            };
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(grid);
            Controls.Add(Ui.ButtonRow(cancel, ok));
        }
    }

    /// <summary>育てている／枯れた／手放したを変える</summary>
    public class StatusForm : Form
    {
        readonly RadioButton[] radios;
        readonly DateTimePicker dt;
        readonly TextBox txtNote;

        public StatusForm(Plant p, string preset = null)
        {
            Ui.Setup(this, "「" + p.DisplayName + "」の状態", new Size(480, 360));
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 14, 18, 4) };
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            var cur = preset ?? p.StatusText;
            radios = Plant.Statuses.Select(st => new RadioButton { Text = st, AutoSize = true, Checked = st == cur, Margin = new Padding(0, 0, 18, 0) }).ToArray();
            row.Controls.AddRange(radios);
            panel.Controls.Add(row);
            panel.Controls.Add(new Label { Text = "日付", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 6, 3, 2) });
            dt = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 160 };
            if (DateTime.TryParseExact(p.StatusDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) dt.Value = d;
            panel.Controls.Add(dt);
            panel.Controls.Add(new Label { Text = "理由・メモ（例: 梅雨に蒸れた、冬の寒さ、友だちに株分け）", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 10, 3, 2) });
            txtNote = new TextBox { Text = p.StatusNote, Multiline = true, Height = 70, Dock = DockStyle.Top, ScrollBars = ScrollBars.Vertical };
            panel.Controls.Add(txtNote);
            void Sync() { dt.Enabled = txtNote.Enabled = !radios[0].Checked; }
            foreach (var r in radios) r.CheckedChanged += (s, e) => Sync();
            Sync();
            var ok = Ui.Button("保存", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) =>
            {
                if (radios[0].Checked) { p.Status = ""; p.StatusDate = ""; }
                else
                {
                    p.Status = radios.First(r => r.Checked).Text;
                    p.StatusDate = dt.Value.ToString("yyyy-MM-dd");
                    p.StatusNote = txtNote.Text.Replace("\r\n", "\n").Trim();
                }
                DialogResult = DialogResult.OK;
            };
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(panel);
            Controls.Add(Ui.ButtonRow(cancel, ok));
        }
    }

    /// <summary>同じ植物の重なりを確かめて 1 つにまとめる</summary>
    public class MergeForm : Form
    {
        readonly List<List<Plant>> groups;
        readonly CheckedListBox box;
        public List<List<Plant>> Selected = new List<List<Plant>>();

        public MergeForm(List<List<Plant>> groups)
        {
            this.groups = groups;
            Ui.Setup(this, "同じ植物をまとめる", new Size(640, 520));
            var note = Ui.Note("同じ名前・品種の植物が " + groups.Count + " 組あります。チェックした組は 1 つにまとめ、2 回目以降の購入は「購入の記録」に入れます。写真・手入れの記録・メモも引き継ぎます。\n品種名のない「おまかせ」など、別の植物のものはチェックを外してください。");
            note.Dock = DockStyle.Top; note.Padding = new Padding(14, 10, 14, 6); note.MaximumSize = new Size(600, 0);
            box = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, Font = Ui.F(10f) };
            foreach (var g in groups)
            {
                var text = g[0].DisplayName + "  ×" + g.Count + "  （" + string.Join(" / ", g.Select(p => string.Join(" ", new[] { p.PurchasedOn, p.Shop }.Where(x => x != "")) is var t && t != "" ? t : "日付なし")) + "）";
                box.Items.Add(text, g[0].Cultivar != "");
            }
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 0) };
            host.Controls.Add(box);
            var ok = Ui.Button("まとめる", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) =>
            {
                Selected = box.CheckedIndices.Cast<int>().Select(i => groups[i]).ToList();
                DialogResult = DialogResult.OK;
            };
            CancelButton = cancel;
            Controls.Add(host);
            Controls.Add(note);
            Controls.Add(Ui.ButtonRow(cancel, ok));
        }
    }
}
