using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    public class SettingsForm : Form
    {
        readonly Settings settings;
        readonly NumericUpDown numWinter;
        readonly ListBox lstGenres;
        readonly TextBox txtGenre;

        public SettingsForm(Settings settings, Func<string, int> countOf)
        {
            this.settings = settings;
            Ui.Setup(this, "設定", new Size(560, 620));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16, 8, 16, 4) };
            p.Controls.Add(Ui.Heading("お住まいの地域"));
            var row = new FlowLayoutPanel { AutoSize = true };
            row.Controls.Add(new Label { Text = "冬の最低気温", AutoSize = true, Margin = new Padding(3, 7, 8, 3) });
            numWinter = new NumericUpDown { Minimum = -40, Maximum = 20, DecimalPlaces = 0, Width = 70, Value = (decimal)Math.Max(-40, Math.Min(20, settings.WinterMin)) };
            row.Controls.Add(numWinter);
            row.Controls.Add(new Label { Text = "℃", AutoSize = true, Margin = new Padding(4, 7, 3, 3) });
            p.Controls.Add(row);
            var n1 = Ui.Note("これより寒さに弱い植物に「冬越しに注意」の印を付けます。目安: 東京・大阪の平地 -2〜-3℃、関東内陸 -5〜-8℃、東北・寒冷地 -10℃以下。");
            n1.MaximumSize = new Size(500, 0);
            p.Controls.Add(n1);

            p.Controls.Add(Ui.Heading("ジャンル"));
            var g = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lstGenres = new ListBox { Height = 260, Dock = DockStyle.Fill, IntegralHeight = false, FormattingEnabled = true };
            lstGenres.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            lstGenres.Format += (s, e) => { var n = countOf((string)e.ListItem); e.Value = e.ListItem + (n > 0 ? "（" + n + "）" : ""); };
            var btns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown };
            Button B(string t, EventHandler h) { var b = new Button { Text = t, Width = 110, Height = 30, Margin = new Padding(6, 0, 0, 6) }; b.Click += h; btns.Controls.Add(b); return b; }
            txtGenre = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
            Ui.SetCue(txtGenre, "新しいジャンルの名前");
            B("追加", (s, e) => { var t = txtGenre.Text.Trim(); if (t != "" && !lstGenres.Items.Contains(t)) { lstGenres.Items.Add(t); txtGenre.Text = ""; } });
            B("名前を変える", (s, e) => Rename());
            B("上へ", (s, e) => MoveSel(-1));
            B("下へ", (s, e) => MoveSel(1));
            B("削除", (s, e) =>
            {
                if (lstGenres.SelectedItem is string sel)
                {
                    if (countOf(sel) > 0) { MessageBox.Show(this, "このジャンルの植物があるので削除できません。先に植物のジャンルを変えてください。", Text); return; }
                    lstGenres.Items.Remove(sel);
                }
            });
            B("最初の状態に戻す", (s, e) =>
            {
                foreach (var d in Settings.DefaultGenres) if (!lstGenres.Items.Contains(d)) lstGenres.Items.Add(d);
            });
            g.Controls.Add(lstGenres, 0, 0);
            g.Controls.Add(btns, 1, 0);
            g.Controls.Add(txtGenre, 0, 1);
            p.Controls.Add(g);

            p.Controls.Add(Ui.Heading("データ"));
            var dataRow = new FlowLayoutPanel { AutoSize = true };
            var open = new Button { Text = "データのフォルダを開く", AutoSize = true };
            open.Click += (s, e) => { System.IO.Directory.CreateDirectory(Store.Dir); Ui.OpenUrl(Store.Dir); };
            dataRow.Controls.Add(open);
            p.Controls.Add(dataRow);
            var n2 = Ui.Note("植物の一覧（plants.json）と写真（photos フォルダ）を保存しています。このフォルダごとコピーすれば控えになります。\n" +
                "exe と同じ場所に「data」フォルダを作ると、そちらに保存します（USB メモリなどで持ち運ぶとき）。");
            n2.MaximumSize = new Size(500, 0);
            p.Controls.Add(n2);

            var ok = Ui.Button("保存", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                settings.WinterMin = (double)numWinter.Value;
                settings.Genres = lstGenres.Items.Cast<string>().ToList();
                if (settings.Genres.Count == 0) settings.Genres = Settings.DefaultGenres.ToList();
                settings.Save();
                DialogResult = DialogResult.OK;
            };
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(cancel, ok));
        }

        public readonly System.Collections.Generic.List<(string from, string to)> Renames = new System.Collections.Generic.List<(string from, string to)>();

        void Rename()
        {
            if (!(lstGenres.SelectedItem is string sel)) return;
            var t = txtGenre.Text.Trim();
            if (t == "") { MessageBox.Show(this, "下の欄に新しい名前を入れてから押してください", Text); txtGenre.Focus(); return; }
            if (lstGenres.Items.Contains(t)) return;
            var i = lstGenres.SelectedIndex;
            lstGenres.Items[i] = t;
            Renames.Add((sel, t));   // 植物のジャンルも変える
            txtGenre.Text = "";
        }

        void MoveSel(int d)
        {
            var i = lstGenres.SelectedIndex;
            var j = i + d;
            if (i < 0 || j < 0 || j >= lstGenres.Items.Count) return;
            var item = lstGenres.Items[i];
            lstGenres.Items.RemoveAt(i);
            lstGenres.Items.Insert(j, item);
            lstGenres.SelectedIndex = j;
        }
    }
}
