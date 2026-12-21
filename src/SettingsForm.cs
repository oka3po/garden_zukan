using System.IO;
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
        readonly ListBox lstSites;
        readonly TextBox txtSiteName, txtSiteUrl;
        readonly TextBox txtPlace, txtListFolder;
        readonly ComboBox cmbPlaces;
        readonly CheckBox chkWeather;
        readonly NumericUpDown numHot;
        readonly Label lblPlace;
        double lat, lon;

        public SettingsForm(Settings settings, Func<string, int> countOf)
        {
            this.settings = settings;
            Ui.Setup(this, "設定", new Size(600, 760));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16, 8, 16, 4), AutoScroll = true };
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

            // 天気予報
            lat = settings.Latitude; lon = settings.Longitude;
            p.Controls.Add(Ui.Heading("天気予報（寒さ・暑さの注意）"));
            chkWeather = new CheckBox { Text = "予報で寒さ・暑さが危ない植物に印を付ける", AutoSize = true, Checked = settings.WeatherOn };
            p.Controls.Add(chkWeather);
            var pr = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            txtPlace = new TextBox { Width = 200, Margin = new Padding(3, 4, 6, 3) };
            Ui.SetCue(txtPlace, "市区町村名（例: 八王子）");
            var btnFind = new Button { Text = "探す", AutoSize = true };
            cmbPlaces = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Margin = new Padding(6, 4, 3, 3), Visible = false };
            pr.Controls.AddRange(new Control[] { txtPlace, btnFind, cmbPlaces });
            p.Controls.Add(pr);
            lblPlace = Ui.Note("");
            p.Controls.Add(lblPlace);
            void ShowPlace() => lblPlace.Text = double.IsNaN(lat) ? "場所が未設定です" : "場所: " + (settings.PlaceName != "" && lat == settings.Latitude ? settings.PlaceName : (cmbPlaces.SelectedItem?.ToString() ?? ""))
                + "（緯度 " + lat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "・経度 " + lon.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "）";
            ShowPlace();
            btnFind.Click += (s, e) =>
            {
                if (txtPlace.Text.Trim() == "") { txtPlace.Focus(); return; }
                try
                {
                    UseWaitCursor = true;
                    var found = Weather.Search(txtPlace.Text);
                    cmbPlaces.Items.Clear();
                    cmbPlaces.Items.AddRange(found.Cast<object>().ToArray());
                    cmbPlaces.Visible = found.Count > 0;
                    if (found.Count > 0) cmbPlaces.SelectedIndex = 0;
                    else lblPlace.Text = "見つかりませんでした。別の書き方（ひらがな・市の名前だけなど）で試してください";
                }
                catch (Exception ex) { lblPlace.Text = "探せませんでした（インターネットにつながっていますか？）: " + ex.Message; }
                finally { UseWaitCursor = false; }
            };
            cmbPlaces.SelectedIndexChanged += (s, e) =>
            {
                if (cmbPlaces.SelectedItem is Weather.Place pl) { lat = pl.Lat; lon = pl.Lon; ShowPlace(); }
            };
            var hr = new FlowLayoutPanel { AutoSize = true };
            hr.Controls.Add(new Label { Text = "猛暑の目安（最高気温）", AutoSize = true, Margin = new Padding(3, 7, 8, 3) });
            numHot = new NumericUpDown { Minimum = 25, Maximum = 45, Width = 70, Value = (decimal)Math.Max(25, Math.Min(45, settings.HotDay)) };
            hr.Controls.Add(numHot);
            hr.Controls.Add(new Label { Text = "℃ 以上", AutoSize = true, Margin = new Padding(4, 7, 3, 3) });
            p.Controls.Add(hr);
            var nW = Ui.Note("3 日先までの予報で、最低気温が植物の耐寒温度（+1℃の余裕）を下回るとき、最高気温が上の温度を超えるときに知らせます。場所が「室内」「温室」の植物は除きます。予報は Open-Meteo（登録不要）を使います。");
            nW.MaximumSize = new Size(500, 0);
            p.Controls.Add(nW);

            // 購入リストのフォルダ
            p.Controls.Add(Ui.Heading("購入リストのフォルダ"));
            var lr = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            lr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            txtListFolder = new TextBox { Text = settings.ListFolder, Dock = DockStyle.Fill, Margin = new Padding(3, 4, 6, 3) };
            var btnFolder = new Button { Text = "選ぶ…", AutoSize = true };
            btnFolder.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = txtListFolder.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) txtListFolder.Text = d.SelectedPath;
            };
            lr.Controls.Add(txtListFolder, 0, 0);
            lr.Controls.Add(btnFolder, 1, 0);
            p.Controls.Add(lr);
            var nL = Ui.Note("このフォルダに新しいリスト（.tsv / .csv / .txt）が置かれると、起動したときに取り込みます。取り込み済みの購入は自動で外し、2 回目の購入は「購入の記録」に入れます。Claude が毎月 Google ドライブに作るリストを使うなら、パソコンで同期しているそのフォルダを選びます。");
            nL.MaximumSize = new Size(500, 0);
            p.Controls.Add(nL);

            p.Controls.Add(Ui.Heading("ジャンル"));
            var g = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lstGenres = new ListBox { Height = 200, Dock = DockStyle.Fill, IntegralHeight = false, FormattingEnabled = true };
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

            p.Controls.Add(Ui.Heading("調べるサイト"));
            var sg = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            sg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lstSites = new ListBox { Height = 120, Dock = DockStyle.Fill, IntegralHeight = false };
            foreach (var x in settings.Sites) lstSites.Items.Add(new RefSite(x.Name, x.Url));
            txtSiteName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
            Ui.SetCue(txtSiteName, "サイトの名前（例: おぎはら植物園）");
            txtSiteUrl = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 3, 3) };
            Ui.SetCue(txtSiteUrl, "検索の URL（例: https://www.google.com/search?q={q}）");
            lstSites.SelectedIndexChanged += (s, e) =>
            {
                if (lstSites.SelectedItem is RefSite r) { txtSiteName.Text = r.Name; txtSiteUrl.Text = r.Url; }
            };
            var sb = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown };
            Button SB(string t, EventHandler h) { var b = new Button { Text = t, Width = 110, Height = 30, Margin = new Padding(6, 0, 0, 6) }; b.Click += h; sb.Controls.Add(b); return b; }
            RefSite Typed()
            {
                var r = new RefSite(txtSiteName.Text, txtSiteUrl.Text);
                if (r.Name == "" || r.Url == "") { MessageBox.Show(this, "下の欄に名前と URL を入れてから押してください", Text); return null; }
                return r;
            }
            SB("追加", (s, e) => { var r = Typed(); if (r != null) { lstSites.Items.Add(r); lstSites.SelectedItem = r; } });
            SB("書き換える", (s, e) =>
            {
                var i = lstSites.SelectedIndex;
                if (i < 0) return;
                var r = Typed(); if (r == null) return;
                lstSites.Items[i] = r; lstSites.SelectedIndex = i;
            });
            SB("上へ", (s, e) => MoveIn(lstSites, -1));
            SB("下へ", (s, e) => MoveIn(lstSites, 1));
            SB("削除", (s, e) => { if (lstSites.SelectedIndex >= 0) lstSites.Items.RemoveAt(lstSites.SelectedIndex); });
            SB("最初の状態に戻す", (s, e) =>
            {
                foreach (var d in RefSite.Defaults())
                    if (!lstSites.Items.Cast<RefSite>().Any(x => x.Name == d.Name)) lstSites.Items.Add(d);
            });
            sg.Controls.Add(lstSites, 0, 0);
            sg.Controls.Add(sb, 1, 0);
            sg.Controls.Add(txtSiteName, 0, 1);
            sg.Controls.Add(txtSiteUrl, 0, 2);
            p.Controls.Add(sg);
            var n3 = Ui.Note("詳しい画面の「調べる」にボタンが並びます。URL の中の " + RefSite.Help + " に置き換えて開きます。");
            n3.MaximumSize = new Size(540, 0);
            p.Controls.Add(n3);

            p.Controls.Add(Ui.Heading("データ"));
            var where = Ui.Note((Store.IsShared ? "共有フォルダを使っています（複数の PC で同じデータ）:\n" : "この PC に保存しています:\n") + Store.Dir);
            where.ForeColor = Store.IsShared ? Theme.P.Accent : Theme.P.Sub;
            where.MaximumSize = new Size(520, 0);
            p.Controls.Add(where);
            var dataRow = new FlowLayoutPanel { AutoSize = true };
            var open = new Button { Text = "データのフォルダを開く", AutoSize = true };
            open.Click += (s, e) => { System.IO.Directory.CreateDirectory(Store.Dir); Ui.OpenUrl(Store.Dir); };
            var share = new Button { Text = Store.IsShared ? "共有フォルダを変える…" : "共有フォルダを選ぶ（複数の PC で使う）…", AutoSize = true };
            share.Click += (s, e) => ChooseShared();
            var local = new Button { Text = "この PC だけで使う…", AutoSize = true, Visible = Store.IsShared };
            local.Click += (s, e) => BackToLocal();
            dataRow.Controls.AddRange(new Control[] { open, share, local });
            p.Controls.Add(dataRow);
            var n2 = Ui.Note("植物の一覧（plants.json）・写真（photos フォルダ）・設定を保存しています。このフォルダごとコピーすれば控えになります。\n" +
                "複数の PC で使うときは、OneDrive・Google ドライブ・Dropbox などの同期フォルダを「共有フォルダ」に選び、ほかの PC でも同じフォルダを選んでください。" +
                "2 台で同時に使っても、植物ごと・設定の項目ごとにまとめて保存するので、相手の変更を消しません。窓の位置・テーマ・カードの大きさ・リストのフォルダは PC ごとです。");
            n2.MaximumSize = new Size(520, 0);
            p.Controls.Add(n2);

            var ok = Ui.Button("保存", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                settings.WinterMin = (double)numWinter.Value;
                settings.WeatherOn = chkWeather.Checked;
                settings.HotDay = (double)numHot.Value;
                if (!double.IsNaN(lat) && (lat != settings.Latitude || lon != settings.Longitude))
                {
                    settings.Latitude = lat; settings.Longitude = lon;
                    settings.PlaceName = cmbPlaces.SelectedItem?.ToString() ?? settings.PlaceName;
                }
                settings.ListFolder = txtListFolder.Text.Trim();
                settings.Genres = lstGenres.Items.Cast<string>().ToList();
                if (settings.Genres.Count == 0) settings.Genres = Settings.DefaultGenres.ToList();
                settings.Sites = lstSites.Items.Cast<RefSite>().ToList();
                settings.Save();
                DialogResult = DialogResult.OK;
            };
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(cancel, ok));
        }

        /// <summary>データの場所を変えるとき: 新しい場所（"" ならこの PC）。null なら変えない</summary>
        public string NewDataFolder { get; private set; }
        /// <summary>今のデータを新しい場所へコピーする</summary>
        public bool CopyData { get; private set; }

        Button OkButton => Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<Button>()).FirstOrDefault(b => b.Text == "保存");

        void ChooseShared()
        {
            using (var d = new FolderBrowserDialog { Description = "共有フォルダを選んでください（OneDrive・Google ドライブなどの同期フォルダの中に「ガーデニング図鑑」などのフォルダを作ると分かりやすいです）", ShowNewFolderButton = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var folder = d.SelectedPath;
                if (Store.SamePath(folder, Store.Dir)) return;
                if (Store.SamePath(folder, Store.LocalDir)) { BackToLocal(); return; }
                var n = Store.CountIn(folder);
                string msg;
                if (n >= 0)
                    msg = "このフォルダには、植物 " + n + " 種類のデータがあります（ほかの PC で作ったデータ）。\nこのデータを使いますか？\n\n" +
                        "この PC の今のデータは消さずに残しておきます（「この PC だけで使う」で戻せます）。";
                else
                    msg = "この PC のデータ（植物・写真・設定）を、このフォルダにコピーして使います。\n" + folder + "\n\n" +
                        "ほかの PC では、設定でこのフォルダを選ぶと同じデータを使えます。";
                if (MessageBox.Show(this, msg + "\n\nアプリは起動し直します。", "共有フォルダ", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                NewDataFolder = folder;
                CopyData = n < 0;
                OkButton?.PerformClick();
            }
        }

        void BackToLocal()
        {
            var r = MessageBox.Show(this, "共有フォルダをやめて、この PC だけで使います。\n\n" +
                "はい: 共有フォルダの今のデータを、この PC にコピーして使う\nいいえ: この PC に前から残っているデータに戻す\n\n共有フォルダのデータは消しません。アプリは起動し直します。",
                "この PC だけで使う", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            NewDataFolder = "";
            CopyData = r == DialogResult.Yes;
            OkButton?.PerformClick();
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

        void MoveSel(int d) => MoveIn(lstGenres, d);

        static void MoveIn(ListBox lst, int d)
        {
            var lstGenres = lst;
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
