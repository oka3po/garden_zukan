using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Contains("--selftest")) { Environment.Exit(SelfTest.Run()); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Contains("--offline")) Images.Offline = true;
            Application.Run(new MainForm(args.Where(a => !a.StartsWith("--")).ToArray()));
        }
    }

    public class MainForm : Form
    {
        readonly Settings settings = Settings.Load();
        List<Plant> plants = Store.Load();
        Plant current;
        int listGen;

        // 左の一覧で選んでいるもの
        string filterKind = "genre";      // genre / cold / heat / month / source
        string filterValue = "";          // "" = すべて
        string searchText = "";

        FlatTabs leftTabs;
        readonly Dictionary<string, ListView> navLists = new Dictionary<string, ListView>();
        CardView cards;
        DetailView detail;
        SplitContainer split1, split2;
        Label lblTitle, lblSub, lblEmpty;
        FlowLayoutPanel titleChips;
        TextBox txtSearch;
        ComboBox cmbSort;
        Segmented segSize, segTheme;
        Button[] toolButtons;
        ToolStripStatusLabel lblStatus;
        readonly ToolTip tips = new ToolTip();
        readonly Timer searchTimer = new Timer { Interval = 250 };
        readonly Dictionary<string, Image> thumbCache = new Dictionary<string, Image>();   // 表紙の写真の縮小（キー: パス）

        static readonly string[] SortNames =
        {
            "名前順", "ジャンル順", "耐暑性が強い順", "耐暑性が弱い順", "耐寒性が強い順", "耐寒性が弱い順",
            "花の時期が近い順", "登録が新しい順", "購入日が新しい順", "写真が多い順",
        };

        public MainForm(string[] files = null)
        {
            Text = "ガーデニング図鑑";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = Ui.F(9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(1080, 640);
            KeyPreview = true;
            Theme.Init(settings.Theme != "light");
            BuildUi();
            Theme.Apply(this);
            RestoreWindow();
            Shown += (s, e) =>
            {
                ApplySplits();
                RefreshAll();
                if (plants.Count == 0) lblStatus.Text = "ようこそ。「追加」か「取り込み」から、持っている植物を登録しましょう";
                // exe に写真・メールなどを渡して起動したとき（「送る」メニューやドロップ）
                if (files != null && files.Length > 0) BeginInvoke((Action)(() => DropFiles(files.Where(File.Exists).ToArray(), null)));
            };
            FormClosing += (s, e) => SaveWindow();
            KeyDown += OnKey;
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); searchText = txtSearch.Text.Trim(); RefreshCards(); };
        }

        // ------------------------------------------------------------ 画面づくり

        void BuildUi()
        {
            // 上のツールバー
            var tools = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(10, 9, 12, 9) };
            Theme.SetRole(tools, Role.Panel);
            tools.Paint += (s, e) => { using (var pen = new Pen(Theme.P.Line)) e.Graphics.DrawLine(pen, 0, tools.Height - 1, tools.Width, tools.Height - 1); };
            var flLeft = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            var flRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var btnAdd = Ui.ToolButton("追加", "add");
            var btnImport = Ui.ToolButton("取り込み", "import");
            var btnPhoto = Ui.ToolButton("写真", "camera");
            var btnSettings = Ui.ToolButton("設定", "settings");
            var btnMore = Ui.ToolButton("", "more");
            tips.SetToolTip(btnAdd, "植物を 1 つ追加 (Ctrl+N)・リストでまとめて追加");
            tips.SetToolTip(btnImport, "リスト（Claude が Gmail の購入履歴から作ったリストなど）・ブラウザのブックマーク・商品タグの写真から取り込みます");
            tips.SetToolTip(btnPhoto, "撮った写真を植物のギャラリーに入れます（選んでいる植物に追加・まとめて振り分け）");
            tips.SetToolTip(btnSettings, "地域の最低気温・ジャンルなどの設定");
            tips.SetToolTip(btnMore, "書き出し・データのフォルダなど");
            toolButtons = new[] { btnAdd, btnImport, btnPhoto, btnSettings, btnMore };

            var addMenu = new ContextMenuStrip();
            ((ToolStripMenuItem)addMenu.Items.Add("植物を 1 つ追加…", null, (s, e) => AddPlant())).ShortcutKeyDisplayString = "Ctrl+N";
            addMenu.Items.Add("リストでまとめて追加…", null, (s, e) => AddList());
            btnAdd.Click += (s, e) => addMenu.Show(btnAdd, 0, btnAdd.Height);
            var importMenu = new ContextMenuStrip();
            importMenu.Items.Add("リストから（Claude が作ったリストなど）…", Theme.GlyphImage("list", 16, Theme.P.Sub), (s, e) => AddList());
            importMenu.Items.Add("ブラウザのブックマークから…", Theme.GlyphImage("bookmark", 16, Theme.P.Sub), (s, e) => ImportBookmarks());
            importMenu.Items.Add("商品タグの写真から…", Theme.GlyphImage("camera", 16, Theme.P.Sub), (s, e) => ImportTags(null, null));
            btnImport.Click += (s, e) => importMenu.Show(btnImport, 0, btnImport.Height);
            var photoMenu = new ContextMenuStrip();
            photoMenu.Items.Add("選んでいる植物に写真を追加…", null, (s, e) => detail.AddPhotosDialog());
            photoMenu.Items.Add("写真をまとめて植物に振り分ける…", null, (s, e) => ImportTags(null, current, sortPhotos: true));
            ((ToolStripMenuItem)photoMenu.Items.Add("クリップボードの画像を貼り付け", null, (s, e) => Paste())).ShortcutKeyDisplayString = "Ctrl+V";
            btnPhoto.Click += (s, e) =>
            {
                photoMenu.Items[0].Enabled = photoMenu.Items[2].Enabled = current != null;
                photoMenu.Items[0].Text = current != null ? "「" + current.DisplayName + "」に写真を追加…" : "選んでいる植物に写真を追加…";
                photoMenu.Show(btnPhoto, 0, btnPhoto.Height);
            };
            btnSettings.Click += (s, e) => OpenSettings();
            var moreMenu = new ContextMenuStrip();
            moreMenu.Items.Add("一覧を CSV に書き出す…", null, (s, e) => ExportCsv());
            moreMenu.Items.Add("データのフォルダを開く", null, (s, e) => { Directory.CreateDirectory(Store.Dir); Ui.OpenUrl(Store.Dir); });
            moreMenu.Items.Add(new ToolStripSeparator());
            moreMenu.Items.Add("図鑑に載っている植物（" + Catalog.Entries.Count + " 種類）", null).Enabled = false;
            btnMore.Click += (s, e) => moreMenu.Show(btnMore, 0, btnMore.Height);
            foreach (var m in new[] { addMenu, importMenu, photoMenu, moreMenu }) Theme.Apply(m);

            txtSearch = new TextBox { Width = 260, Margin = new Padding(16, 4, 10, 0), Font = Ui.F(10f) };
            Ui.SetCue(txtSearch, "植物名・品種・お店・メモを検索 (Ctrl+F)");
            txtSearch.TextChanged += (s, e) => { searchTimer.Stop(); searchTimer.Start(); };
            cmbSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(0, 4, 0, 0) };
            cmbSort.Items.AddRange(SortNames);
            cmbSort.SelectedIndexChanged += (s, e) => { settings.Sort = (string)cmbSort.SelectedItem; RefreshCards(); };
            flLeft.Controls.AddRange(new Control[] { btnAdd, btnImport, btnPhoto, btnSettings, btnMore, txtSearch,
                new Label { Text = "並び順", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(0, 8, 6, 0) }, cmbSort });
            segSize = new Segmented { Items = new[] { "小", "中", "大" }, ToolTips = new[] { "カードを小さく", "カードを普通の大きさに", "カードを大きく" } };
            segSize.SelectedChanged += (s, e) => { cards.SizeIndex = segSize.Selected; settings.CardSize = segSize.Selected; };
            segTheme = new Segmented { Items = new[] { "☀ ライト", "☾ ダーク" }, Margin = new Padding(10, 0, 0, 0) };
            segTheme.SelectedChanged += (s, e) => { if ((segTheme.Selected == 1) != Theme.P.IsDark) ToggleTheme(); };
            flRight.Controls.AddRange(new Control[] { segSize, segTheme });
            tools.Controls.Add(flLeft);
            tools.Controls.Add(flRight);

            // 左: 縦のメニュー（ジャンル / 耐寒性 / 耐暑性 / 花の時期 / 取り込み元）
            leftTabs = new FlatTabs { Dock = DockStyle.Fill, Style = FlatTabs.TabLayout.Sidebar, HeaderSize = 76 };
            Theme.SetRole(leftTabs, Role.Panel);
            AddNav("genre", "ジャンル", "tag");
            AddNav("cold", "耐寒性", "cold");
            AddNav("heat", "耐暑性", "hot");
            AddNav("month", "花の時期", "calendar");
            AddNav("source", "取り込み元", "import");
            leftTabs.SelectedIndexChanged += (s, e) =>
            {
                var kind = navLists.First(kv => kv.Value.Parent?.Parent == leftTabs.SelectedTab || kv.Value.Parent == leftTabs.SelectedTab).Key;
                SelectNav(kind, NavValueOf(navLists[kind]));
            };

            // 中央: 見出しとカード
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var head = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Padding = new Padding(18, 14, 14, 8) };
            lblTitle = new Label { AutoSize = true, Font = Ui.F(20f, FontStyle.Bold), Margin = new Padding(0, 0, 3, 0) };
            lblSub = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(2, 2, 3, 6) };
            titleChips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 2) };
            head.Controls.Add(lblTitle);
            head.Controls.Add(lblSub);
            head.Controls.Add(titleChips);
            cards = new CardView { Dock = DockStyle.Fill, Aspect = 3f / 4f, Widths = new[] { 150, 200, 270 }, TitleLines = 2 };
            Theme.SetRole(cards, Role.Bg);
            cards.SelectedIndexChanged += (s, e) => SelectPlant(cards.SelectedItem?.Tag as Plant);
            cards.ItemActivate += (s, e) => { if (cards.SelectedItem?.Tag is Plant p) OpenDetailWindow(p); };
            cards.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                var item = cards.GetItemAt(e.Location);
                if (item == null) return;
                cards.Select(item);
                CardMenu().Show(cards, e.Location);
            };
            cards.AllowDrop = true;
            cards.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            cards.DragOver += (s, e) =>
            {
                // カードの上に写真を落とすと、その植物のギャラリーに入れる
                var item = cards.GetItemAt(cards.PointToClient(new Point(e.X, e.Y)));
                if (item != null && item != cards.SelectedItem) cards.Select(item);
            };
            cards.DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) DropFiles(files, cards.GetItemAt(cards.PointToClient(new Point(e.X, e.Y)))?.Tag as Plant); };
            lblEmpty = Ui.EmptyLabel();
            var cardHost = new Panel { Dock = DockStyle.Fill };
            cardHost.Controls.Add(cards);
            cardHost.Controls.Add(lblEmpty);
            center.Controls.Add(head, 0, 0);
            center.Controls.Add(cardHost, 0, 1);

            // 右: 詳細
            detail = new DetailView(settings) { Dock = DockStyle.Fill };
            detail.Changed += p => { Save(); UpdateCard(p); RefreshNav(); };
            detail.EditRequested += EditPlant;
            detail.DeleteRequested += DeletePlant;

            split2 = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
            split2.Panel1.Controls.Add(center);
            split2.Panel2.Controls.Add(detail);
            split1 = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            split1.Panel1.Controls.Add(leftTabs);
            split1.Panel2.Controls.Add(split2);

            var status = new StatusStrip();
            lblStatus = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            status.Items.Add(lblStatus);
            status.Padding = new Padding(10, 3, 6, 3);

            Controls.Add(split1);
            Controls.Add(tools);
            Controls.Add(status);

            // ファイルのドロップ（写真 → 選んでいる植物へ / メール → メールの取り込み / ブックマーク → ブックマークの取り込み）
            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) DropFiles(files, current); };
            Theme.Changed += () => { foreach (var b in toolButtons) Ui.SetGlyph(b, (string)b.Tag); RefreshNav(); };
        }

        void AddNav(string kind, string text, string icon)
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.None, Font = Ui.F(10f), SmallImageList = new ImageList { ImageSize = new Size(1, 34) },
            };
            lv.Columns.Add(text, 200);
            ThemedList.CustomRow(lv, DrawNavRow);
            lv.SizeChanged += (s, e) => { if (lv.Columns.Count > 0) lv.Columns[0].Width = Math.Max(80, lv.ClientSize.Width - 2); };
            lv.SelectedIndexChanged += (s, e) => { if (lv.SelectedItems.Count > 0) SelectNav(kind, (string)lv.SelectedItems[0].Name); };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 8, 4, 6) };
            host.Controls.Add(lv);
            var page = new FlatPage(text) { Icon = icon };
            page.Controls.Add(host);
            leftTabs.TabPages.Add(page);
            navLists[kind] = lv;
        }

        static string NavValueOf(ListView lv) => lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Name : "";

        Font navFont, navCountFont;

        void DrawNavRow(Graphics g, ListViewItem item, Rectangle r, bool hot)
        {
            var P = Theme.P;
            navFont = navFont ?? Ui.F(10f);
            navCountFont = navCountFont ?? Ui.F(8.5f, FontStyle.Bold);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var color = item.Tag is Color c ? c : P.Sub;
            var x = r.X + 12;
            using (var b = new SolidBrush(color)) g.FillEllipse(b, x, r.Y + r.Height / 2 - 5, 10, 10);
            x += 20;
            var count = item.SubItems.Count > 1 ? item.SubItems[1].Text : "";
            var cw = 0;
            if (count != "")
            {
                var ps = Theme.PillSize(g, count, navCountFont);
                cw = ps.Width;
                Theme.Pill(g, count, navCountFont, item.Selected ? P.Accent : P.Sub, r.Right - ps.Width - 10, r.Y + (r.Height - ps.Height) / 2f);
            }
            TextRenderer.DrawText(g, item.Text, item.Selected ? new Font(navFont, FontStyle.Bold) : navFont, new Rectangle(x, r.Y, Math.Max(0, r.Right - x - cw - 16), r.Height),
                item.ForeColor == Color.Empty ? P.Text : item.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // ------------------------------------------------------------ 左の一覧

        List<(string value, string text, int count, Color color)> NavItems(string kind)
        {
            var P = Theme.P;
            var list = new List<(string, string, int, Color)> { ("", "すべての植物", plants.Count, P.Accent) };
            switch (kind)
            {
                case "genre":
                    foreach (var g in settings.Genres) list.Add((g, g, plants.Count(p => p.Genre == g), Ui.GenreColor(g, settings.Genres)));
                    foreach (var g in plants.Select(p => p.Genre).Distinct().Where(g => !settings.Genres.Contains(g)))
                        list.Add((g, g == "" ? "（ジャンルなし）" : g, plants.Count(p => p.Genre == g), P.Dim));
                    break;
                case "cold":
                    list.Add(("warn", "冬越しに注意（" + Catalog.Temp(settings.WinterMin) + " より弱い）", plants.Count(p => p.Cold > settings.WinterMin), P.Red));
                    var coldText = new[] { "", "弱い（+4℃より上）", "やや弱い（-2〜+3℃）", "やや強い（-3〜-9℃）", "強い（-10℃以下）" };
                    for (var lv = 4; lv >= 1; lv--) list.Add((lv.ToString(), coldText[lv], plants.Count(p => Catalog.ColdLevel(p.Cold) == lv), Ui.ColdColor(lv)));
                    list.Add(("0", "不明", plants.Count(p => !p.Cold.HasValue), P.Dim));
                    break;
                case "heat":
                    list.Add(("warn", "夏越しに注意（暑さに弱い）", plants.Count(p => p.Heat >= 1 && p.Heat <= 2), P.Amber));
                    for (var h = 5; h >= 1; h--) list.Add((h.ToString(), Catalog.HeatNames[h], plants.Count(p => p.Heat == h), Ui.HeatColor(h)));
                    list.Add(("0", "不明", plants.Count(p => p.Heat == 0), P.Dim));
                    break;
                case "month":
                    var now = DateTime.Now.Month;
                    var next = now % 12 + 1;
                    list.Add(("now", "今月咲く（" + now + "月）", plants.Count(p => p.FlowerMonths.Contains(now)), Theme.Mix(P.Red, P.Amber, 0.3)));
                    list.Add(("next", "来月咲く（" + next + "月）", plants.Count(p => p.FlowerMonths.Contains(next)), Theme.Mix(P.Red, P.Amber, 0.6)));
                    for (var m = 1; m <= 12; m++)
                    {
                        var mm = m;
                        list.Add((m.ToString(), m + "月", plants.Count(p => p.FlowerMonths.Contains(mm)), Theme.Mix(P.Red, P.Accent, m / 12.0)));
                    }
                    list.Add(("0", "不明", plants.Count(p => p.FlowerMonths.Length == 0), P.Dim));
                    break;
                case "source":
                    foreach (var s in new[] { "メール", "ブックマーク", "商品タグ", "手動", "リスト" })
                        list.Add((s, s, plants.Count(p => p.Source == s), P.Sub));
                    break;
            }
            return list;
        }

        bool Matches(Plant p, string kind, string value)
        {
            if (value == "") return true;
            switch (kind)
            {
                case "genre": return p.Genre == value;
                case "cold": return value == "warn" ? p.Cold > settings.WinterMin : value == "0" ? !p.Cold.HasValue : Catalog.ColdLevel(p.Cold).ToString() == value && p.Cold.HasValue;
                case "heat": return value == "warn" ? p.Heat >= 1 && p.Heat <= 2 : p.Heat.ToString() == value;
                case "month":
                    var m = value == "now" ? DateTime.Now.Month : value == "next" ? DateTime.Now.Month % 12 + 1 : int.Parse(value);
                    return m == 0 ? p.FlowerMonths.Length == 0 : p.FlowerMonths.Contains(m);
                case "source": return p.Source == value;
            }
            return true;
        }

        void RefreshNav()
        {
            foreach (var kv in navLists)
            {
                var lv = kv.Value;
                var sel = kv.Key == filterKind ? filterValue : NavValueOf(lv);
                lv.BeginUpdate();
                lv.Items.Clear();
                foreach (var (value, text, count, color) in NavItems(kv.Key))
                {
                    if (kv.Key == "source" && value != "" && count == 0) continue;
                    var it = new ListViewItem(text) { Name = value, Tag = color, ForeColor = count == 0 && value != "" ? Theme.P.Dim : Color.Empty };
                    it.SubItems.Add(count.ToString());
                    lv.Items.Add(it);
                    if (value == sel) it.Selected = true;
                }
                if (lv.SelectedItems.Count == 0 && lv.Items.Count > 0 && kv.Key == filterKind) lv.Items[0].Selected = true;
                lv.EndUpdate();
            }
        }

        void SelectNav(string kind, string value)
        {
            if (kind == filterKind && value == filterValue) return;
            filterKind = kind;
            filterValue = value;
            RefreshCards();
        }

        // ------------------------------------------------------------ カード

        IEnumerable<Plant> ShownPlants()
        {
            var q = Catalog.Normalize(searchText);
            var list = plants.Where(p => Matches(p, filterKind, filterValue));
            if (q != "") list = list.Where(p => Catalog.Normalize(string.Join(" ", p.Name, p.Cultivar, p.Genre, p.Shop, p.Note, p.Location, p.Entry?.Name, p.Entry?.Scientific)).Contains(q));
            return Sort(list);
        }

        IEnumerable<Plant> Sort(IEnumerable<Plant> list)
        {
            var byName = StringComparer.Create(new System.Globalization.CultureInfo("ja-JP"), true);
            var now = DateTime.Now.Month;
            int MonthsUntil(Plant p) => p.FlowerMonths.Length == 0 ? 99 : p.FlowerMonths.Min(m => (m - now + 12) % 12);
            switch (settings.Sort)
            {
                case "ジャンル順": return list.OrderBy(p => settings.Genres.IndexOf(p.Genre) is var i && i < 0 ? 999 : i).ThenBy(p => p.Name, byName);
                case "耐暑性が強い順": return list.OrderBy(p => p.Heat == 0 ? 1 : 0).ThenByDescending(p => p.Heat).ThenBy(p => p.Name, byName);
                case "耐暑性が弱い順": return list.OrderBy(p => p.Heat == 0 ? 1 : 0).ThenBy(p => p.Heat).ThenBy(p => p.Name, byName);
                case "耐寒性が強い順": return list.OrderBy(p => p.Cold.HasValue ? 0 : 1).ThenBy(p => p.Cold ?? 0).ThenBy(p => p.Name, byName);
                case "耐寒性が弱い順": return list.OrderBy(p => p.Cold.HasValue ? 0 : 1).ThenByDescending(p => p.Cold ?? 0).ThenBy(p => p.Name, byName);
                case "花の時期が近い順": return list.OrderBy(MonthsUntil).ThenBy(p => p.Name, byName);
                case "登録が新しい順": return list.OrderByDescending(p => p.Added);
                case "購入日が新しい順": return list.OrderBy(p => p.PurchasedOn == "" ? 1 : 0).ThenByDescending(p => p.PurchasedOn).ThenByDescending(p => p.Added);
                case "写真が多い順": return list.OrderByDescending(p => p.Photos.Count).ThenBy(p => p.Name, byName);
                default: return list.OrderBy(p => p.Name, byName).ThenBy(p => p.Cultivar, byName);
            }
        }

        void RefreshAll()
        {
            RefreshNav();
            RefreshCards();
        }

        void RefreshCards()
        {
            var gen = ++listGen;
            var shown = ShownPlants().ToList();
            var keep = current;
            cards.BeginUpdate();
            cards.Items.Clear();
            foreach (var p in shown) cards.Items.Add(MakeCard(p));
            cards.EndUpdate();
            UpdateHeader(shown);
            lblEmpty.Visible = shown.Count == 0;
            lblEmpty.Text = plants.Count == 0
                ? "まだ植物がありません\n\n上の「追加」から 1 つずつ、「取り込み」からメール・ブックマーク・商品タグの写真で\nまとめて登録できます"
                : "当てはまる植物がありません";
            var again = cards.Items.FirstOrDefault(c => c.Tag == keep) ?? (cards.Items.Count > 0 ? cards.Items[0] : null);
            if (again != null) { cards.Select(again); cards.EnsureVisible(again); }
            else SelectPlant(null);
            LoadCardImages(gen);
        }

        void UpdateHeader(List<Plant> shown)
        {
            var nav = NavItems(filterKind).FirstOrDefault(n => n.value == filterValue);
            var title = filterValue == "" ? "すべての植物" : nav.text ?? filterValue;
            if (filterKind == "cold" && filterValue != "") title = "耐寒性: " + title;
            if (filterKind == "heat" && filterValue != "") title = "耐暑性: " + title;
            if (filterKind == "month" && filterValue != "" && !title.Contains("咲く")) title = title + "に咲く植物";
            if (filterKind == "source" && filterValue != "") title = "取り込み元: " + title;
            lblTitle.Text = title;
            lblSub.Text = shown.Count + " 種類" + (searchText != "" ? "（「" + searchText + "」で検索）" : "") + "  ·  並び順: " + settings.Sort;
            titleChips.Controls.Clear();
            var warn = shown.Count(p => p.Cold > settings.WinterMin);
            var summer = shown.Count(p => p.Heat >= 1 && p.Heat <= 2);
            var blooming = shown.Count(p => p.FlowerMonths.Contains(DateTime.Now.Month));
            var photos = shown.Sum(p => p.Photos.Count);
            if (blooming > 0) titleChips.Controls.Add(new Chip("✿ 今月咲く " + blooming, BadgeKind.Green));
            if (warn > 0) titleChips.Controls.Add(new Chip("❄ 冬越しに注意 " + warn, BadgeKind.Red));
            if (summer > 0) titleChips.Controls.Add(new Chip("☀ 夏越しに注意 " + summer, BadgeKind.Amber));
            if (photos > 0) titleChips.Controls.Add(new Chip("写真 " + photos + " 枚"));
            var unknown = shown.Count(p => p.Entry == null && p.HeatOverride == 0 && !p.ColdOverride.HasValue);
            if (unknown > 0) titleChips.Controls.Add(new Chip("図鑑にない " + unknown));
            Theme.Apply(titleChips);
        }

        CardItem MakeCard(Plant p)
        {
            var c = new CardItem { Title = p.DisplayName, Tag = p, Placeholder = "画像なし" };
            var meta = new List<string> { p.Genre };
            if (p.Location != "") meta.Add(p.Location);
            if (p.FlowerMonths.Length > 0) meta.Add("花 " + Catalog.Months(p.FlowerMonths));
            c.Meta = string.Join("  ·  ", meta.Where(x => x != ""));
            if (p.Heat > 0) c.Badges.Add(new CardBadge("☀ " + Catalog.HeatNames[p.Heat], p.Heat >= 4 ? BadgeKind.Amber : p.Heat <= 2 ? BadgeKind.Red : BadgeKind.Gray));
            if (p.Cold.HasValue) c.Badges.Add(new CardBadge("❄ " + Catalog.Temp(p.Cold.Value), p.Cold > settings.WinterMin ? BadgeKind.Red : BadgeKind.Blue));
            if (p.Photos.Count > 1) c.Corner = "写真 " + p.Photos.Count;
            c.ToolTipText = p.DisplayName + "\n" + p.Genre + "\n耐暑性: " + Catalog.HeatLabel(p.Heat) + "\n耐寒性: " + Catalog.ColdLabel(p.Cold);
            return c;
        }

        void UpdateCard(Plant p)
        {
            var old = cards.Items.FirstOrDefault(c => c.Tag == p);
            if (old == null) return;
            var fresh = MakeCard(p);
            old.Title = fresh.Title; old.Meta = fresh.Meta; old.Corner = fresh.Corner; old.ToolTipText = fresh.ToolTipText;
            old.Badges.Clear(); old.Badges.AddRange(fresh.Badges);
            old.Refresh();
            LoadCardImage(old, listGen);
        }

        void LoadCardImages(int gen)
        {
            foreach (var c in cards.Items.ToList()) LoadCardImage(c, gen);
        }

        void LoadCardImage(CardItem c, int gen)
        {
            var p = (Plant)c.Tag;
            var cover = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists);
            Task<Image> task;
            if (cover != null)
            {
                lock (thumbCache) if (thumbCache.TryGetValue(cover, out var cached)) { c.Image = new Bitmap(cached); return; }
                task = Task.Run(() => (Image)Images.Thumb(cover, 540));
            }
            else
            {
                c.Placeholder = "画像を取得中";
                var title = p.Entry?.Wiki;
                if (string.IsNullOrEmpty(title)) title = p.Name;
                task = Images.Wiki(title).ContinueWith(t => t.Result?.ImageFile == null ? null : (Image)Images.Thumb(t.Result.ImageFile, 540));
            }
            task.ContinueWith(t =>
            {
                if (gen != listGen || !cards.Items.Contains(c)) { t.Result?.Dispose(); return; }
                if (t.Result == null) { c.Placeholder = "画像なし"; c.Refresh(); return; }
                if (cover != null) lock (thumbCache) { if (!thumbCache.ContainsKey(cover)) thumbCache[cover] = new Bitmap(t.Result); }
                c.Image = t.Result;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void SelectPlant(Plant p)
        {
            if (p == current && detail.Plant == p) return;
            current = p;
            detail.ShowPlant(p);
            lblStatus.Text = p == null ? "" : p.DisplayName + "  ·  Enter で別の画面に大きく表示・F2 で編集・写真をドロップするとギャラリーに追加";
        }

        ContextMenuStrip CardMenu()
        {
            var p = current;
            var m = new ContextMenuStrip();
            ((ToolStripMenuItem)m.Items.Add("別の画面で大きく表示", null, (s, e) => OpenDetailWindow(p))).ShortcutKeyDisplayString = "Enter";
            ((ToolStripMenuItem)m.Items.Add("編集…", null, (s, e) => EditPlant(p))).ShortcutKeyDisplayString = "F2";
            m.Items.Add("写真を追加…", null, (s, e) => detail.AddPhotosDialog());
            if (!string.IsNullOrEmpty(p?.Url)) m.Items.Add("購入ページを開く", null, (s, e) => Ui.OpenUrl(p.Url));
            m.Items.Add("ジャンルを変える", null).Enabled = false;
            var genreMenu = (ToolStripMenuItem)m.Items[m.Items.Count - 1];
            genreMenu.Enabled = true;
            foreach (var g in settings.Genres)
            {
                var gg = g;
                var it = new ToolStripMenuItem(g) { Checked = p?.Genre == g };
                it.Click += (s, e) => { p.Genre = gg; Save(); RefreshAll(); };
                genreMenu.DropDownItems.Add(it);
            }
            m.Items.Add(new ToolStripSeparator());
            ((ToolStripMenuItem)m.Items.Add("削除", null, (s, e) => DeletePlant(p))).ShortcutKeyDisplayString = "Delete";
            Theme.Apply(m);
            return m;
        }

        // ------------------------------------------------------------ 操作

        void OnKey(object sender, KeyEventArgs e)
        {
            var typing = ActiveControl is TextBoxBase || ActiveControl is ComboBox;
            if (e.Control && e.KeyCode == Keys.F) { txtSearch.Focus(); txtSearch.SelectAll(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.N) { AddPlant(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.V && !typing) { Paste(); e.Handled = true; }
            else if (e.KeyCode == Keys.F2 && current != null) { EditPlant(current); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete && current != null && !typing) { DeletePlant(current); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && current != null && !typing) { OpenDetailWindow(current); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && txtSearch.Text != "") { txtSearch.Text = ""; e.Handled = true; }
        }

        void Paste()
        {
            if (current == null) { lblStatus.Text = "写真を貼り付ける植物を選んでください"; return; }
            if (detail.PasteFromClipboard()) lblStatus.Text = "「" + current.DisplayName + "」に写真を追加しました";
            else lblStatus.Text = "クリップボードに画像がありません";
        }

        void DropFiles(string[] files, Plant target)
        {
            var images = files.Where(Images.IsImage).ToList();
            var mails = files.Where(f => new[] { ".eml", ".msg" }.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            var others = files.Except(images).Except(mails).ToList();
            if (images.Count > 0)
            {
                if (target != null)
                {
                    if (target != current) { var item = cards.Items.FirstOrDefault(c => c.Tag == target); if (item != null) cards.Select(item); }
                    detail.AddPhotos(images);
                    lblStatus.Text = "「" + target.DisplayName + "」のギャラリーに写真を " + images.Count + " 枚追加しました";
                }
                else ImportTags(images, null);
            }
            if (mails.Count > 0)
            {
                var found = Extract.Dedupe(mails.SelectMany(f => { try { return Extract.FromMail(Mime.ReadFile(f), settings.Genres); } catch { return new List<Candidate>(); } }));
                if (found.Count == 0) MessageBox.Show(this, "メールから植物らしい商品が見つかりませんでした", Text);
                else ReviewAndAdd(found, "メールから取り込む");
            }
            var listFile = others.FirstOrDefault(f => new[] { ".txt", ".tsv", ".csv" }.Contains(Path.GetExtension(f).ToLowerInvariant()));
            if (listFile != null) AddList(listFile);
            var html = others.FirstOrDefault(f => Path.GetFileName(f) == "Bookmarks" || f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
            if (html != null) ImportBookmarks(html);
        }

        void AddPlant()
        {
            var p = new Plant { Source = "手動", Genre = filterKind == "genre" && filterValue != "" ? filterValue : "" };
            using (var f = new PlantEditForm(p, settings, true))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            plants.Add(p);
            current = p;
            Save();
            ShowAfterAdd(new[] { p });
        }

        void ShowAfterAdd(IList<Plant> added)
        {
            // 追加した植物が見えるようにする
            if (added.Count > 0 && !ShownPlants().Contains(added[0]))
            {
                filterKind = "genre"; filterValue = "";
                leftTabs.SelectedIndex = 0;
                txtSearch.Text = ""; searchText = "";
            }
            current = added.FirstOrDefault() ?? current;
            RefreshAll();
            lblStatus.Text = added.Count == 1 ? "「" + added[0].DisplayName + "」を追加しました" : added.Count + " 種類の植物を追加しました";
        }

        void EditPlant(Plant p)
        {
            if (p == null) return;
            using (var f = new PlantEditForm(p, settings, false))
                if (f.ShowDialog(this) != DialogResult.OK) return;
            Save();
            RefreshAll();
            detail.ShowPlant(p);
        }

        void DeletePlant(Plant p)
        {
            if (p == null) return;
            var msg = "「" + p.DisplayName + "」を一覧から削除しますか？" + (p.Photos.Count > 0 ? "\nギャラリーの写真 " + p.Photos.Count + " 枚も削除します。" : "");
            if (MessageBox.Show(this, msg, "削除", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var idx = cards.Items.IndexOf(cards.Items.FirstOrDefault(c => c.Tag == p));
            plants.Remove(p);
            Store.DeleteAllPhotos(p);
            Save();
            var vis = ShownPlants().ToList();
            current = vis.Count == 0 ? null : vis[Math.Max(0, Math.Min(vis.Count - 1, idx))];
            RefreshAll();
        }

        void OpenDetailWindow(Plant p)
        {
            if (p == null) return;
            var f = new Form();
            Ui.Setup(f, p.DisplayName, new Size(720, 900));
            f.ShowInTaskbar = true;
            f.StartPosition = FormStartPosition.CenterParent;
            var dv = new DetailView(settings) { Dock = DockStyle.Fill };
            dv.Changed += x => { Save(); UpdateCard(x); RefreshNav(); if (x == current) detail.ShowPlant(x); };
            dv.EditRequested += x => { EditPlant(x); dv.ShowPlant(x); f.Text = x.DisplayName; };
            dv.DeleteRequested += x => { DeletePlant(x); if (!plants.Contains(x)) f.Close(); };
            f.Controls.Add(dv);
            f.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) f.Close();
                if (e.Control && e.KeyCode == Keys.V) dv.PasteFromClipboard();
            };
            f.Load += (s, e) => dv.ShowPlant(p);
            f.Show(this);
        }

        // ------------------------------------------------------------ 取り込み

        void AddList(string file = null)
        {
            using (var f = new ListAddForm(settings, file))
                if (f.ShowDialog(this) == DialogResult.OK) ReviewAndAdd(f.Candidates, "リストでまとめて追加");
        }

        void ImportBookmarks(string file = null)
        {
            using (var f = new BookmarkForm(settings))
            {
                if (file != null) f.Shown += (s, e) => f.BeginInvoke((Action)(() => f.LoadFile(file)));
                if (f.ShowDialog(this) == DialogResult.OK) ReviewAndAdd(f.Candidates, "ブックマークから取り込む");
            }
        }

        void ImportTags(IEnumerable<string> files, Plant target, bool sortPhotos = false)
        {
            using (var f = new TagImportForm(settings, plants, files, sortPhotos ? target : null))
            {
                if (sortPhotos) f.Text = "写真を植物に振り分ける";
                if (f.ShowDialog(this) != DialogResult.OK || f.Results.Count == 0) return;
                var added = new List<Plant>();
                var attached = 0;
                foreach (var r in f.Results)
                {
                    if (r.Existing != null)
                    {
                        try { r.Existing.Photos.Add(Store.ImportPhoto(r.Existing, r.Photo)); attached++; } catch { }
                        continue;
                    }
                    var p = ToPlant(r.NewPlant);
                    if (r.KeepPhoto) try { p.Photos.Add(Store.ImportPhoto(p, r.Photo)); } catch { }
                    plants.Add(p);
                    added.Add(p);
                }
                Save();
                if (added.Count > 0) ShowAfterAdd(added);
                else { RefreshAll(); detail.ShowPlant(current); }
                if (attached > 0) lblStatus.Text = (added.Count > 0 ? added.Count + " 種類を追加し、" : "") + "写真 " + attached + " 枚をギャラリーに入れました";
            }
        }

        Plant ToPlant(Candidate c)
        {
            return new Plant
            {
                Name = c.Name, Cultivar = c.Cultivar, Genre = c.Genre, Source = c.Source, SourceDetail = c.SourceDetail,
                Shop = c.Shop, Url = c.Url, PurchasedOn = c.Source == "ブックマーク" ? "" : c.Date, Price = c.Price, Note = c.Note, Location = c.Location,
            };
        }

        void ReviewAndAdd(List<Candidate> candidates, string title)
        {
            if (candidates == null || candidates.Count == 0) return;
            using (var f = new CandidateForm(candidates, settings, plants, title))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Result.Count == 0) return;
                var added = f.Result.Select(ToPlant).ToList();
                plants.AddRange(added);
                Save();
                ShowAfterAdd(added);
            }
        }

        // ------------------------------------------------------------ 設定・保存

        void OpenSettings()
        {
            using (var f = new SettingsForm(settings, g => plants.Count(p => p.Genre == g)))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                foreach (var (from, to) in f.Renames)
                    foreach (var p in plants.Where(p => p.Genre == from)) p.Genre = to;
                if (f.Renames.Count > 0) Save();
            }
            if (filterKind == "genre" && filterValue != "" && !settings.Genres.Contains(filterValue) && !plants.Any(p => p.Genre == filterValue)) filterValue = "";
            RefreshAll();
            detail.ShowPlant(current);
        }

        void Save()
        {
            try { Store.Save(plants); }
            catch (Exception ex) { MessageBox.Show(this, "保存できませんでした: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void ExportCsv()
        {
            using (var d = new SaveFileDialog { Filter = "CSV（Excel で開けます）|*.csv", FileName = "ガーデニング図鑑_" + DateTime.Today.ToString("yyyyMMdd") + ".csv" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
                var sb = new StringBuilder();
                sb.AppendLine("植物名,品種名,ジャンル,耐暑性,耐寒温度,花の時期,日当たり,場所,購入日,お店,価格,購入ページ,取り込み元,写真の枚数,メモ");
                foreach (var p in Sort(plants))
                    sb.AppendLine(string.Join(",", new[] { p.Name, p.Cultivar, p.Genre, Catalog.HeatLabel(p.Heat), p.Cold.HasValue ? Catalog.Temp(p.Cold.Value) : "",
                        Catalog.Months(p.FlowerMonths), p.Entry?.Sun, p.Location, p.PurchasedOn, p.Shop, p.Price, p.Url, p.Source, p.Photos.Count.ToString(), p.Note }.Select(Q)));
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
                lblStatus.Text = "書き出しました: " + d.FileName;
            }
        }

        void ToggleTheme()
        {
            Theme.Set(!Theme.P.IsDark);
            settings.Theme = Theme.P.IsDark ? "dark" : "light";
            settings.Save();
            segTheme.Selected = Theme.P.IsDark ? 1 : 0;
            RefreshCards();
        }

        void RestoreWindow()
        {
            Size = new Size(Math.Max(MinimumSize.Width, settings.W), Math.Max(MinimumSize.Height, settings.H));
            var rect = new Rectangle(settings.X, settings.Y, Width, Height);
            if (settings.X >= 0 && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(rect)))
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(settings.X, settings.Y);
            }
            else StartPosition = FormStartPosition.CenterScreen;
            if (settings.Maximized) WindowState = FormWindowState.Maximized;
            var i = Array.IndexOf(SortNames, settings.Sort);
            cmbSort.SelectedIndex = i < 0 ? 0 : i;
            segSize.Selected = Math.Max(0, Math.Min(2, settings.CardSize));
            cards.SizeIndex = segSize.Selected;
            segTheme.Selected = Theme.P.IsDark ? 1 : 0;
        }

        static int Clamp(int v, int min, int max) => Math.Max(min, Math.Min(Math.Max(min, max), v));

        void ApplySplits()
        {
            try
            {
                split1.SplitterDistance = Clamp(settings.Split1, 230, 420);
                split2.SplitterDistance = split2.Width - Clamp(settings.Split2, 320, split2.Width - 360);
            }
            catch { }
        }

        void SaveWindow()
        {
            settings.Maximized = WindowState == FormWindowState.Maximized;
            if (WindowState == FormWindowState.Normal) { settings.X = Left; settings.Y = Top; settings.W = Width; settings.H = Height; }
            settings.Split1 = split1.SplitterDistance;
            settings.Split2 = split2.Width - split2.SplitterDistance;
            settings.Save();
        }
    }
}
