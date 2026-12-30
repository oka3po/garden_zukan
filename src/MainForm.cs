using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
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
            Updater.CleanUp();
            var form = new MainForm(args.Where(a => !a.StartsWith("--")).ToArray()) { JustUpdated = args.Contains("--updated") };
            Application.Run(form);
            if (Updater.RestartPending) Updater.StartNew();
        }
    }

    public class MainForm : Form
    {
        readonly Settings settings = Settings.Load();
        List<Plant> plants = Store.Load();
        Plant current;
        int listGen;
        bool fillingCards;   // カードを並べ直している間は、選択の変化で詳細を作り直さない
        public bool JustUpdated;   // 更新して起動し直したところ
        Button btnUpdate;          // 新しい版があるときだけ出る
        ReleaseInfo newRelease;
        PhoneServer phoneServer;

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
        Control emptyBox, emptyButtons;
        FlowLayoutPanel titleChips;
        TextBox txtSearch;
        ComboBox cmbSort;
        Segmented segSize, segTheme;
        Button[] toolButtons;
        ToolStripStatusLabel lblStatus;
        readonly ToolTip tips = new ToolTip();
        readonly Timer searchTimer = new Timer { Interval = 250 };
        readonly Dictionary<string, Image> thumbCache = new Dictionary<string, Image>();   // 表紙の写真の縮小（キー: パス）
        Weather.Forecast forecast;
        readonly Timer weatherTimer = new Timer { Interval = 2 * 60 * 60 * 1000 };
        CalendarForm calendarForm;
        MapForm mapForm;

        static readonly string[] SortNames =
        {
            "名前順", "ジャンル順", "耐暑性が強い順", "耐暑性が弱い順", "耐寒性が強い順", "耐寒性が弱い順",
            "花の時期が近い順", "登録が新しい順", "購入日が新しい順", "写真が多い順", "水やりが古い順", "購入回数が多い順", "場所順",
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
            // 以前の 1 枚だけの庭マップを、名前付きのマップ（「庭」）に移す
            if (GardenMap.Migrate(settings, plants)) { settings.Save(); try { Store.Save(plants); } catch { } }
            BuildUi();
            Theme.Apply(this);
            RestoreWindow();
            Shown += (s, e) =>
            {
                ApplySplits();
                var fixedNames = Extract.FixNames(plants);
                if (fixedNames > 0) Save();
                RefreshAll();
                if (fixedNames > 0) lblStatus.Text = "植物名・品種名から、ウェブページの題名の余計な文字を消しました（" + fixedNames + " 件）";
                if (JustUpdated) lblStatus.Text = "ガーデニング図鑑 " + Updater.Text(Updater.Current) + " に更新しました";
                if (Store.MissingShared != null)
                    MessageBox.Show(this, "データの場所（共有フォルダ）が見つかりません:\n" + Store.MissingShared + "\n\nこの PC のデータで開きます。OneDrive などの同期が済んでいるか、フォルダの場所が変わっていないか確かめてください（設定 → データ）。",
                        "データの場所", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                // ほかの PC の変更を取り込む（窓を前に出したとき・1 分ごと）
                Store.Merged += () => BeginInvoke((Action)AfterOtherPc);
                Activated += (s2, e2) => PullOtherPc();
                var syncTimer = new Timer { Interval = 60_000 };
                syncTimer.Tick += (s2, e2) => { if (WindowState != FormWindowState.Minimized) PullOtherPc(); };
                syncTimer.Start();
                if (Store.LoadProblem != null) MessageBox.Show(this, Store.LoadProblem, "植物のデータ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (settings.PhoneOn && StartPhone() is string phoneErr) lblStatus.Text = "スマホからの登録を始められませんでした: " + phoneErr;
                if (settings.UpdateCheck && !Images.Offline) BeginInvoke((Action)(() => CheckUpdate(false)));   // 起動するたびに確かめる
                if (plants.Count == 0) lblStatus.Text = "ようこそ。「追加」か「取り込み」から、持っている植物を登録しましょう";
                // exe に写真・メールなどを渡して起動したとき（「送る」メニューやドロップ）
                if (files != null && files.Length > 0) BeginInvoke((Action)(() => DropFiles(files.Where(File.Exists).ToArray(), null)));
                else BeginInvoke((Action)(() => CheckListFolder(false)));
                LoadWeather();
            };
            weatherTimer.Tick += (s, e) => LoadWeather();
            weatherTimer.Start();
            FormClosing += (s, e) => SaveWindow();
            FormClosed += (s, e) => StopPhone();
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
            var btnCalendar = Ui.ToolButton("作業", "calendar");
            var btnMap = Ui.ToolButton("庭マップ", "pin");
            var btnSettings = Ui.ToolButton("設定", "settings");
            var btnMore = Ui.ToolButton("", "more");
            tips.SetToolTip(btnAdd, "植物を 1 つ追加 (Ctrl+N)・話して登録 (Ctrl+Shift+N)・品種名で登録 (Ctrl+Shift+K)・リストでまとめて追加");
            tips.SetToolTip(btnImport, "リスト（Claude が Gmail の購入履歴から作ったリストなど）・ブラウザのブックマーク・商品タグの写真から取り込みます");
            tips.SetToolTip(btnPhoto, "撮った写真を植物のギャラリーに入れます（選んでいる植物に追加・まとめて振り分け）");
            tips.SetToolTip(btnSettings, "地域の最低気温・天気予報の場所・ジャンルなどの設定");
            tips.SetToolTip(btnCalendar, "作業カレンダー（今月やること。剪定・肥料・植え替えなど）");
            tips.SetToolTip(btnMap, "庭の写真や見取り図に、植物のピンを置きます");
            btnCalendar.Click += (s, e) => OpenCalendar();
            btnMap.Click += (s, e) => OpenMap(current);
            tips.SetToolTip(btnMore, "書き出し・データのフォルダなど");
            toolButtons = new[] { btnAdd, btnImport, btnPhoto, btnCalendar, btnMap, btnSettings, btnMore };
            btnUpdate = Ui.Button("⬆ 更新があります", true);
            btnUpdate.Visible = false;
            btnUpdate.Margin = new Padding(8, 0, 2, 0);
            btnUpdate.Click += (s, e) => { if (newRelease != null) ShowUpdate(newRelease); };

            var addMenu = new ContextMenuStrip();
            ((ToolStripMenuItem)addMenu.Items.Add("植物を 1 つ追加…", null, (s, e) => AddPlant())).ShortcutKeyDisplayString = "Ctrl+N";
            ((ToolStripMenuItem)addMenu.Items.Add("話して登録（いくつでもまとめて）…", null, (s, e) => AddByVoice())).ShortcutKeyDisplayString = "Ctrl+Shift+N";
            ((ToolStripMenuItem)addMenu.Items.Add("品種名で登録（候補から選ぶ）…", null, (s, e) => AddByCultivar())).ShortcutKeyDisplayString = "Ctrl+Shift+K";
            addMenu.Items.Add("スマホで使う（話して登録・水やり・写真）…", null, (s, e) => OpenPhone());
            addMenu.Items.Add("リストでまとめて追加…", null, (s, e) => AddList());
            btnAdd.Click += (s, e) => addMenu.Show(btnAdd, 0, btnAdd.Height);
            var importMenu = new ContextMenuStrip();
            importMenu.Items.Add("リストから（Claude が作ったリストなど）…", Theme.GlyphImage("list", 16, Theme.P.Sub), (s, e) => AddList());
            importMenu.Items.Add("ブラウザのブックマークから…", Theme.GlyphImage("bookmark", 16, Theme.P.Sub), (s, e) => ImportBookmarks());
            importMenu.Items.Add("商品タグの写真から（何枚でもまとめて）…", Theme.GlyphImage("camera", 16, Theme.P.Sub), (s, e) => ImportTagBatch());
            importMenu.Items.Add(new ToolStripSeparator());
            importMenu.Items.Add("リストのフォルダに新しいリストがないか確かめる", Theme.GlyphImage("folder", 16, Theme.P.Sub), (s, e) => CheckListFolder(true));
            btnImport.Click += (s, e) => importMenu.Show(btnImport, 0, btnImport.Height);
            var photoMenu = new ContextMenuStrip();
            photoMenu.Items.Add("選んでいる植物に写真を追加…", null, (s, e) => detail.AddPhotosDialog());
            photoMenu.Items.Add("写真をまとめて植物に振り分ける（名札を読む）…", null, (s, e) => ImportTags(null, current, sortPhotos: true));
            photoMenu.Items.Add("写真フォルダから自動で振り分ける（撮影日・位置）…", null, (s, e) => SortPhotosByPlace());
            ((ToolStripMenuItem)photoMenu.Items.Add("クリップボードの画像を貼り付け", null, (s, e) => Paste())).ShortcutKeyDisplayString = "Ctrl+V";
            btnPhoto.Click += (s, e) =>
            {
                photoMenu.Items[0].Enabled = photoMenu.Items[3].Enabled = current != null;
                photoMenu.Items[0].Text = current != null ? "「" + current.DisplayName + "」に写真を追加…" : "選んでいる植物に写真を追加…";
                photoMenu.Show(btnPhoto, 0, btnPhoto.Height);
            };
            btnSettings.Click += (s, e) => OpenSettings();
            var moreMenu = new ContextMenuStrip();
            moreMenu.Items.Add("スマホで見る HTML に書き出す…", null, (s, e) => ExportHtml());
            moreMenu.Items.Add("一覧を CSV に書き出す…", null, (s, e) => ExportCsv());
            moreMenu.Items.Add(new ToolStripSeparator());
            moreMenu.Items.Add("同じ植物（2 回買った植物）をまとめる…", null, (s, e) => MergeDupes());
            moreMenu.Items.Add("すべての画像を探し直す…", null, (s, e) => RefetchAllImages());
            moreMenu.Items.Add("植物名・品種名を整える", null, (s, e) =>
            {
                var n = Extract.FixNames(plants);
                if (n > 0) { Save(); RefreshAll(); }
                lblStatus.Text = n > 0 ? n + " 件の植物名・品種名を整えました" : "整える植物名はありませんでした";
            });
            moreMenu.Items.Add("データのフォルダを開く", null, (s, e) => { Directory.CreateDirectory(Store.Dir); Ui.OpenUrl(Store.Dir); });
            moreMenu.Items.Add(new ToolStripSeparator());
            moreMenu.Items.Add("新しい版を確認する…", null, (s, e) => CheckUpdate(true));
            var autoUpdate = new ToolStripMenuItem("起動時に新しい版を確認する") { Checked = settings.UpdateCheck, CheckOnClick = true };
            autoUpdate.CheckedChanged += (s, e) => { settings.UpdateCheck = autoUpdate.Checked; settings.Save(); };
            moreMenu.Items.Add(autoUpdate);
            moreMenu.Items.Add("この版: " + Updater.Text(Updater.Current), null).Enabled = false;
            moreMenu.Items.Add(new ToolStripSeparator());
            moreMenu.Items.Add("図鑑に載っている植物（" + Catalog.Entries.Count + " 種類）", null).Enabled = false;
            btnMore.Click += (s, e) => moreMenu.Show(btnMore, 0, btnMore.Height);
            foreach (var m in new[] { addMenu, importMenu, photoMenu, moreMenu }) Theme.Apply(m);

            txtSearch = new TextBox { Width = 220, Margin = new Padding(16, 4, 10, 0), Font = Ui.F(10f) };
            Ui.SetCue(txtSearch, "植物名・品種・お店・メモを検索 (Ctrl+F)");
            txtSearch.TextChanged += (s, e) => { searchTimer.Stop(); searchTimer.Start(); };
            cmbSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(0, 4, 0, 0) };
            cmbSort.Items.AddRange(SortNames);
            cmbSort.SelectedIndexChanged += (s, e) => { settings.Sort = (string)cmbSort.SelectedItem; RefreshCards(); };
            flLeft.Controls.AddRange(new Control[] { btnAdd, btnImport, btnPhoto, btnCalendar, btnMap, btnSettings, btnMore, btnUpdate, txtSearch,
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
            AddNav("place", "場所", "pin");
            AddNav("cold", "耐寒性", "cold");
            AddNav("heat", "耐暑性", "hot");
            AddNav("month", "花の時期", "calendar");
            AddNav("status", "状態", "check");
            AddNav("source", "取り込み元", "import");
            leftTabs.SelectedIndexChanged += (s, e) =>
            {
                var kind = navLists.First(kv => kv.Value.Parent?.Parent == leftTabs.SelectedTab || kv.Value.Parent == leftTabs.SelectedTab).Key;
                SelectNav(kind, NavValueOf(navLists[kind]), true);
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
            cards.SelectedIndexChanged += (s, e) => { if (!fillingCards) SelectPlant(cards.SelectedItem?.Tag as Plant); };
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
            lblEmpty.Dock = DockStyle.None; lblEmpty.AutoSize = true; lblEmpty.Visible = true; lblEmpty.Anchor = AnchorStyles.None; lblEmpty.Margin = new Padding(0, 0, 0, 14); lblEmpty.MaximumSize = new Size(520, 0);
            // 植物がないとき・当てはまらないときの案内（カードの一覧の代わりに出す）
            var firstSteps = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None, WrapContents = false, Margin = new Padding(0) };
            Button Step(string text, Action a, bool primary = false) { var b = Ui.Button(text, primary); b.Margin = new Padding(6, 0, 6, 0); b.Click += (s2, e2) => a(); return b; }
            firstSteps.Controls.Add(Step("🎤 話して登録", AddByVoice, true));
            firstSteps.Controls.Add(Step("品種名で登録", AddByCultivar));
            firstSteps.Controls.Add(Step("📱 スマホで登録", OpenPhone));
            firstSteps.Controls.Add(Step("リストから取り込む", () => AddList()));
            firstSteps.Controls.Add(Step("1 つ追加", AddPlant));
            emptyButtons = firstSteps;
            var emptyTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Visible = false };
            emptyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            emptyTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            emptyTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            emptyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            emptyTable.Controls.Add(lblEmpty, 0, 1);
            emptyTable.Controls.Add(firstSteps, 0, 2);
            emptyBox = emptyTable;
            var cardHost = new Panel { Dock = DockStyle.Fill };
            cardHost.Controls.Add(emptyTable);
            cardHost.Controls.Add(cards);
            center.Controls.Add(head, 0, 0);
            center.Controls.Add(cardHost, 0, 1);

            // 右: 詳細
            detail = new DetailView(settings) { Dock = DockStyle.Fill };
            detail.Changed += p => { Save(); UpdateCard(p); RefreshNav(); };
            detail.EditRequested += EditPlant;
            detail.DeleteRequested += DeletePlant;
            detail.ListChanged += p => RefreshAll();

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

        IEnumerable<Plant> Living => plants.Where(p => p.Alive);

        List<(string value, string text, int count, Color color)> NavItems(string kind)
        {
            var P = Theme.P;
            var live = Living.ToList();
            var list = new List<(string, string, int, Color)>();
            if (kind != "status") list.Add(("", "すべての植物", live.Count, P.Accent));
            switch (kind)
            {
                case "genre":
                    foreach (var g in settings.Genres) list.Add((g, g, live.Count(p => p.Genre == g), Ui.GenreColor(g, settings.Genres)));
                    foreach (var g in live.Select(p => p.Genre).Distinct().Where(g => !settings.Genres.Contains(g)))
                        list.Add((g, g == "" ? "（ジャンルなし）" : g, live.Count(p => p.Genre == g), P.Dim));
                    break;
                case "place":
                    var byName = StringComparer.Create(new System.Globalization.CultureInfo("ja-JP"), true);
                    var places = live.Select(p => p.Location).Where(x => x != "").Distinct().OrderBy(x => x, byName).ToList();
                    for (var i = 0; i < places.Count; i++)
                    {
                        var pl = places[i];
                        list.Add((pl, pl, live.Count(p => p.Location == pl), Theme.Mix(P.Accent, Ui.Blue, places.Count <= 1 ? 0 : (double)i / (places.Count - 1))));
                    }
                    list.Add(("-", "（場所が未登録）", live.Count(p => p.Location == ""), P.Dim));
                    foreach (var m in settings.Maps)
                        list.Add(("map:" + m.Id, "🗺 " + m.Name, live.Count(p => p.IsOn(m)), P.Green));
                    if (settings.Maps.Count == 0) list.Add(("map", "庭マップに置いた植物", live.Count(p => p.OnMap), P.Green));
                    list.Add(("nomap", "庭マップにまだない植物", live.Count(p => !p.OnMap), P.Dim));
                    break;
                case "cold":
                    list.Add(("warn", "冬越しに注意（" + Catalog.Temp(settings.WinterMin) + " より弱い）", live.Count(p => p.Cold > settings.WinterMin), P.Red));
                    var coldText = new[] { "", "弱い（+4℃より上）", "やや弱い（-2〜+3℃）", "やや強い（-3〜-9℃）", "強い（-10℃以下）" };
                    for (var lv = 4; lv >= 1; lv--) list.Add((lv.ToString(), coldText[lv], live.Count(p => Catalog.ColdLevel(p.Cold) == lv), Ui.ColdColor(lv)));
                    list.Add(("0", "不明", live.Count(p => !p.Cold.HasValue), P.Dim));
                    break;
                case "heat":
                    list.Add(("warn", "夏越しに注意（暑さに弱い）", live.Count(p => p.Heat >= 1 && p.Heat <= 2), P.Amber));
                    for (var h = 5; h >= 1; h--) list.Add((h.ToString(), Catalog.HeatNames[h], live.Count(p => p.Heat == h), Ui.HeatColor(h)));
                    list.Add(("0", "不明", live.Count(p => p.Heat == 0), P.Dim));
                    break;
                case "month":
                    var now = DateTime.Now.Month;
                    var next = now % 12 + 1;
                    list.Add(("now", "今月咲く（" + now + "月）", live.Count(p => p.FlowerMonths.Contains(now)), Theme.Mix(P.Red, P.Amber, 0.3)));
                    list.Add(("next", "来月咲く（" + next + "月）", live.Count(p => p.FlowerMonths.Contains(next)), Theme.Mix(P.Red, P.Amber, 0.6)));
                    list.Add(("mine", "わたしの庭で咲いた記録あり", live.Count(p => p.MyBloomMonths().Length > 0), P.Green));
                    for (var m = 1; m <= 12; m++)
                    {
                        var mm = m;
                        list.Add((m.ToString(), m + "月", live.Count(p => p.FlowerMonths.Contains(mm)), Theme.Mix(P.Red, P.Accent, m / 12.0)));
                    }
                    list.Add(("0", "不明", live.Count(p => p.FlowerMonths.Length == 0), P.Dim));
                    break;
                case "status":
                    list.Add(("", "育てている", live.Count, P.Accent));
                    list.Add((Plant.Dead, "枯れた", plants.Count(p => p.Status == Plant.Dead), P.Red));
                    list.Add((Plant.GaveAway, "手放した", plants.Count(p => p.Status == Plant.GaveAway), P.Amber));
                    list.Add(("all", "すべて（枯れた・手放したも）", plants.Count, P.Sub));
                    list.Add(("dup", "2 回以上買った植物", live.Count(p => p.PurchaseCount > 1), P.Amber));
                    break;
                case "source":
                    foreach (var s in new[] { "メール", "ブックマーク", "商品タグ", "手動", "リスト" })
                        list.Add((s, s, live.Count(p => p.Source == s), P.Sub));
                    break;
            }
            return list;
        }

        List<Plant> coldRisk = new List<Plant>(), heatRisk = new List<Plant>();

        bool Matches(Plant p, string kind, string value)
        {
            if (kind == "status")
            {
                if (value == "all") return true;
                if (value == "dup") return p.Alive && p.PurchaseCount > 1;
                return value == "" ? p.Alive : p.Status == value;
            }
            if (!p.Alive) return false;
            if (value == "") return true;
            switch (kind)
            {
                case "genre": return p.Genre == value;
                case "place": return value == "-" ? p.Location == "" : value == "map" ? p.OnMap : value == "nomap" ? !p.OnMap
                    : value.StartsWith("map:") ? p.OnMap && p.MapId == value.Substring(4) : p.Location == value;
                case "cold": return value == "warn" ? p.Cold > settings.WinterMin : value == "0" ? !p.Cold.HasValue : Catalog.ColdLevel(p.Cold).ToString() == value && p.Cold.HasValue;
                case "heat": return value == "warn" ? p.Heat >= 1 && p.Heat <= 2 : p.Heat.ToString() == value;
                case "month":
                    if (value == "mine") return p.MyBloomMonths().Length > 0;
                    var m = value == "now" ? DateTime.Now.Month : value == "next" ? DateTime.Now.Month % 12 + 1 : int.Parse(value);
                    return m == 0 ? p.FlowerMonths.Length == 0 : p.FlowerMonths.Contains(m) || p.MyBloomMonths().Contains(m);
                case "source": return p.Source == value;
                case "weather": return value == "cold" ? coldRisk.Contains(p) : heatRisk.Contains(p);
                case "task":
                    var t = DateTime.Today;
                    return Calendar.InMonth(p, t.Month, settings).Any(x => !Calendar.Done(p, x, t.Year, t.Month));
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
                    if ((kv.Key == "source" || kv.Key == "place" && value != "-" && value != "map" && value != "nomap" && !value.StartsWith("map:")) && value != "" && count == 0) continue;
                    var it = new ListViewItem(text) { Name = value, Tag = color, ForeColor = count == 0 && value != "" ? Theme.P.Dim : Color.Empty };
                    it.SubItems.Add(count.ToString());
                    lv.Items.Add(it);
                    if (value == sel) it.Selected = true;
                }
                if (lv.SelectedItems.Count == 0 && lv.Items.Count > 0 && kv.Key == filterKind) lv.Items[0].Selected = true;
                lv.EndUpdate();
            }
        }

        void SelectNav(string kind, string value, bool fromTab = false)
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
                case "水やりが古い順": return list.OrderBy(p => p.LastLog("水やり")?.Date ?? "").ThenBy(p => p.Name, byName);
                case "購入回数が多い順": return list.OrderByDescending(p => p.PurchaseCount).ThenBy(p => p.Name, byName);
                case "場所順": return list.OrderBy(p => p.Location == "" ? 1 : 0).ThenBy(p => p.Location, byName).ThenBy(p => p.Name, byName);
                default: return list.OrderBy(p => p.Name, byName).ThenBy(p => p.Cultivar, byName);
            }
        }

        void RefreshAll()
        {
            RefreshNav();
            RefreshCards(true);
        }

        /// <summary>カードを並べ直す。reshowDetail: 中身が変わったので右の詳細も作り直す（絞り込み・並び替えだけなら不要）</summary>
        void RefreshCards(bool reshowDetail = false)
        {
            var gen = ++listGen;
            var shown = ShownPlants().ToList();
            var keep = current;
            // 並べ直しの途中で一度「選択なし」になっても、右の詳細は作り直さない（最後に 1 回だけ）
            fillingCards = true;
            cards.BeginUpdate();
            cards.Items.Clear();
            foreach (var p in shown) cards.Items.Add(MakeCard(p));
            cards.EndUpdate();
            UpdateHeader(shown);
            emptyBox.Visible = shown.Count == 0;
            cards.Visible = shown.Count > 0;
            emptyButtons.Visible = plants.Count == 0;
            lblEmpty.Text = plants.Count == 0
                ? "まだ植物がありません\n\n「アジサイのアナベルと、バラのアイスバーグ」のように話すと、いくつでもまとめて登録できます。購入履歴のリストや、ブックマーク・商品タグの写真からも取り込めます。"
                : searchText != "" ? "「" + searchText + "」に当てはまる植物がありません" : "当てはまる植物がありません";
            var again = cards.Items.FirstOrDefault(c => c.Tag == keep) ?? (cards.Items.Count > 0 ? cards.Items[0] : null);
            if (again != null) { cards.Select(again); cards.EnsureVisible(again); }
            fillingCards = false;
            LoadCardImages(gen);
            var next = again?.Tag as Plant;
            if (reshowDetail && next == current && next != null && IsHandleCreated) BeginInvoke((Action)(() => { if (gen == listGen) detail.ShowPlant(current); }));
            else if (next != current || detail.Plant != next)
            {
                // 先にカードを描いてから、右の詳細を作る（一覧がすぐ切り替わって見える）
                if (IsHandleCreated) { cards.Update(); BeginInvoke((Action)(() => { if (gen == listGen) SelectPlant(cards.SelectedItem?.Tag as Plant); })); }
                else SelectPlant(next);
            }
        }

        void UpdateHeader(List<Plant> shown)
        {
            var nav = NavItems(filterKind).FirstOrDefault(n => n.value == filterValue);
            var title = filterValue == "" ? "すべての植物" : nav.text ?? filterValue;
            if (filterKind == "cold" && filterValue != "") title = "耐寒性: " + title;
            if (filterKind == "heat" && filterValue != "") title = "耐暑性: " + title;
            if (filterKind == "month" && filterValue != "" && !title.Contains("咲く")) title = title + "に咲く植物";
            if (filterKind == "source" && filterValue != "") title = "取り込み元: " + title;
            if (filterKind == "place" && filterValue != "" && filterValue != "map" && filterValue != "nomap" && filterValue != "-" && !filterValue.StartsWith("map:")) title = "📍 " + title;
            if (filterKind == "place" && filterValue.StartsWith("map:")) title = "庭マップ: " + title.Replace("🗺 ", "");
            if (filterKind == "status" && filterValue == "") title = "育てている植物";
            if (filterKind == "weather") title = filterValue == "cold" ? "❄ 予報の寒さで危ない植物" : "☀ 予報の暑さで危ない植物";
            if (filterKind == "task") title = DateTime.Today.Month + "月の作業がまだの植物";
            lblTitle.Text = title;
            lblSub.Text = shown.Count + " 種類" + (searchText != "" ? "（「" + searchText + "」で検索）" : "") + "  ·  並び順: " + settings.Sort;
            titleChips.Controls.Clear();
            var warn = shown.Count(p => p.Alive && p.Cold > settings.WinterMin);
            var summer = shown.Count(p => p.Alive && p.Heat >= 1 && p.Heat <= 2);
            AddWeatherChips();
            var pending = Calendar.Pending(plants, settings, DateTime.Today);
            if (pending > 0)
            {
                var c = new Chip("▦ " + DateTime.Today.Month + "月の作業 " + pending + " 株", BadgeKind.Blue) { Cursor = Cursors.Hand };
                tips.SetToolTip(c, "クリックで作業カレンダーを開きます（右クリックで作業がまだの植物だけを表示）");
                c.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) SelectSpecial("task", "now"); else OpenCalendar(); };
                titleChips.Controls.Add(c);
            }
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
            if (p.FlowerMonths.Length > 0) meta.Add("花 " + Catalog.Months(p.FlowerMonths) + (p.MyBloomMonths().Length > 0 ? " ✿" : ""));
            c.Meta = string.Join("  ·  ", meta.Where(x => x != ""));
            if (p.Heat > 0) c.Badges.Add(new CardBadge("☀ " + Catalog.HeatNames[p.Heat], p.Heat >= 4 ? BadgeKind.Amber : p.Heat <= 2 ? BadgeKind.Red : BadgeKind.Gray));
            if (p.Cold.HasValue) c.Badges.Add(new CardBadge("❄ " + Catalog.Temp(p.Cold.Value), p.Cold > settings.WinterMin ? BadgeKind.Red : BadgeKind.Blue));
            if (p.Photos.Count > 1) c.Corner = "写真 " + p.Photos.Count;
            if (p.PurchaseCount > 1) c.Badges.Add(new CardBadge(p.PurchaseCount + "回購入", BadgeKind.Gray));
            if (!p.Alive) { c.Badges.Insert(0, new CardBadge(p.Status, BadgeKind.Red)); c.Meta = (p.StatusDate != "" ? p.StatusDate + "  ·  " : "") + c.Meta; }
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
            // 画像の準備（ファイルの確認・縮小・複製）はすべて裏で行い、一覧の切り替えを待たせない
            c.Placeholder = "";
            var fileTask = Task.Run(() =>
            {
                var cover = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists);
                if (cover != null || gen != listGen) return Task.FromResult(cover);
                return Images.Auto(p).ContinueWith(t => t.IsFaulted ? null : t.Result?.File);
            });
            fileTask.ContinueWith(ft =>
            {
                var f = ft.IsFaulted ? null : ft.Result;
                if (f == null) return (f, (Image)null);
                lock (thumbCache) if (thumbCache.TryGetValue(f, out var ci)) return (f, (Image)new Bitmap(ci));
                return (f, (Image)Images.Thumb(f, 540));
            }, TaskScheduler.Default).ContinueWith(t =>
            {
                var (file, img) = t.IsFaulted ? (null, null) : t.Result;
                if (gen != listGen || !cards.Items.Contains(c)) { img?.Dispose(); return; }
                if (img == null) { c.Placeholder = file == null && gen == listGen ? "画像なし" : ""; c.Refresh(); return; }
                lock (thumbCache) { if (!thumbCache.ContainsKey(file)) thumbCache[file] = new Bitmap(img); }
                c.Image = img;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>すべての植物の画像を、品種の画像を優先して探し直す（自分の写真はそのまま）</summary>
        void RefetchAllImages()
        {
            var targets = plants.Where(p => p.Photos.Count == 0).ToList();
            if (MessageBox.Show(this, "自分の写真がない " + targets.Count + " 種類の植物の画像を、はじめから探し直しますか？\n" +
                "品種名がある植物は、品種そのものの画像（購入ページ・楽天市場の商品・Wikipedia）を優先して探します。自分で入れた写真は変わりません。\n" +
                "インターネットから取り直すので、数分かかることがあります。", "画像を探し直す", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Images.ForgetAll();
            lock (thumbCache) { foreach (var i in thumbCache.Values) i.Dispose(); thumbCache.Clear(); }
            RefreshCards();
            detail.ShowPlant(current);
            var done = 0; var found = 0;
            lblStatus.Text = "画像を探しています… 0 / " + targets.Count;
            foreach (var p in targets)
                Images.Auto(p).ContinueWith(t =>
                {
                    done++;
                    if (!t.IsFaulted && t.Result != null) found++;
                    lblStatus.Text = done < targets.Count ? "画像を探しています… " + done + " / " + targets.Count
                        : "画像を探し直しました: " + found + " / " + targets.Count + " 種類で見つかりました（見つからない植物は、写真を入れるか、カードの右クリック →「画像を探し直す」）";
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
            m.Items.Add("💬 AI に質問…", null, (s, e) => detail.AskAi());
            m.Items.Add("写真を追加…", null, (s, e) => detail.AddPhotosDialog());
            if (p != null && p.Photos.Count >= 2) m.Items.Add("成長を比べる…", null, (s, e) => detail.Compare(null));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("💧 今日水やりした", null, (s, e) => detail.QuickLog("水やり"));
            m.Items.Add("✿ 今日咲いた", null, (s, e) => detail.AddBloom(DateTime.Today));
            m.Items.Add("手入れを記録…", null, (s, e) => detail.LogDialog());
            m.Items.Add("庭マップで見る", null, (s, e) => OpenMap(p));
            var statusMenu = new ToolStripMenuItem("状態");
            foreach (var st in Plant.Statuses)
            {
                var stt = st;
                statusMenu.DropDownItems.Add(new ToolStripMenuItem(st, null, (s, e) => detail.ChangeStatus(stt)) { Checked = p?.StatusText == st });
            }
            m.Items.Add(statusMenu);
            m.Items.Add(new ToolStripSeparator());
            if (p != null && p.Photos.Count == 0) m.Items.Add("画像を探し直す", null, (s, e) => detail.RefetchImage());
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
            else if (e.Control && e.Shift && e.KeyCode == Keys.N) { AddByVoice(); e.Handled = true; }
            else if (e.Control && e.Shift && e.KeyCode == Keys.K) { AddByCultivar(); e.Handled = true; }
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
            dv.ListChanged += x => RefreshAll();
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

        /// <summary>話して（打って）まとめて登録。登録してもこの画面は閉じず、続けて次を話せる</summary>
        void AddByVoice()
        {
            using (var f = new VoiceAddForm(settings, () => plants, AddNow)) f.ShowDialog(this);
        }

        /// <summary>品種名を打って、候補から選んで続けて登録</summary>
        void AddByCultivar()
        {
            using (var f = new CultivarAddForm(settings, () => plants, AddNow)) f.ShowDialog(this);
        }

        /// <summary>候補をすぐに登録して、結果の文を返す</summary>
        string AddNow(List<Candidate> list)
        {
            var had = plants.ToDictionary(p => p, p => p.Photos.Count);
            var (added, again) = AddCandidates(list, true);
            var photos = had.Sum(x => x.Key.Photos.Count - x.Value);   // 登録済みの植物に入れた写真
            if (added.Count > 0) ShowAfterAdd(added); else { RefreshAll(); detail.ShowPlant(current); }
            var parts = new List<string>();
            if (added.Count > 0) parts.Add(string.Join("・", added.Take(3).Select(p => "「" + p.DisplayName + "」")) + (added.Count > 3 ? " ほか " + (added.Count - 3) + " 件" : "") + " を登録しました");
            if (again > 0) parts.Add(again + " 件は登録済みの植物の「購入の記録」に入れました");
            if (photos > 0) parts.Add("写真 " + photos + " 枚を登録済みの植物のギャラリーに入れました");
            lblStatus.Text = string.Join("。", parts);
            return lblStatus.Text;
        }

        // ------------------------------------------------------------ スマホから話して登録

        void OpenPhone()
        {
            using (var f = new PhoneForm(settings, StartPhone, StopPhone, () => phoneServer)) f.ShowDialog(this);
        }

        /// <summary>スマホからの登録の受け付けを始める。だめなら理由を返す</summary>
        string StartPhone()
        {
            StopPhone();
            if (string.IsNullOrEmpty(settings.PhoneToken)) { settings.PhoneToken = PhoneServer.NewToken(); settings.Save(); }
            var srv = new PhoneServer(settings.PhonePort, settings.PhoneToken)
            {
                Genres = () => settings.Genres,
                Preview = text => (List<Dictionary<string, object>>)Invoke((Func<List<Dictionary<string, object>>>)(() =>
                    Extract.FromSpoken(text, settings.Genres).Select(c => new Dictionary<string, object>
                    {
                        ["name"] = c.Name, ["cultivar"] = c.Cultivar,
                        ["genre"] = settings.Genres.Contains(c.Genre) ? c.Genre : settings.Genres.Last(),
                        ["entry"] = Catalog.Match(c.Name + " " + c.Cultivar)?.Name ?? "",
                        ["dup"] = Dupes.Find(plants, c.Name, c.Cultivar) != null,
                    }).ToList())),
                Suggest = (text, last) => (List<Dictionary<string, object>>)Invoke((Func<List<Dictionary<string, object>>>)(() =>
                    CultivarSearch.Find(text, plants, settings.Genres, last).Select(h => new Dictionary<string, object>
                    {
                        ["name"] = h.Name, ["cultivar"] = h.Cultivar, ["key"] = h.CatalogKey,
                        ["genre"] = settings.Genres.Contains(h.Genre) ? h.Genre : settings.Genres.Last(),
                        ["entry"] = h.Entry?.Name ?? "", ["dup"] = h.Owned, ["guess"] = h.Guess,
                    }).ToList())),
                ReadTag = (text, when) => (Dictionary<string, object>)Invoke((Func<Dictionary<string, object>>)(() =>
                {
                    var t = Extract.FromTag(text, settings.Genres);
                    var d = PhoneItem(t.Name, t.Cultivar, when);
                    d["lines"] = t.Lines.Take(6).Cast<object>().ToList();
                    return d;
                })),
                PickLine = (line, now) => (Dictionary<string, object>)Invoke((Func<Dictionary<string, object>>)(() =>
                {
                    var (name, cultivar) = Extract.PickLine(line, now, settings.Genres);
                    return PhoneItem(name, cultivar, DateTime.Today);
                })),
                Add = list => (string)Invoke((Func<string>)(() =>
                {
                    foreach (var c in list) if (!settings.Genres.Contains(c.Genre)) c.Genre = Catalog.GuessGenre(c.Name + " " + c.Cultivar, settings.Genres);
                    var msg = AddNow(list);
                    if (msg == "") msg = "登録済みの植物だけでした";
                    lblStatus.Text = "スマホから: " + msg;
                    return msg;
                })),
                Plants = () => (Dictionary<string, object>)Invoke((Func<Dictionary<string, object>>)PhoneList),
                Cover = id =>
                {
                    var p = (Plant)Invoke((Func<Plant>)(() => plants.FirstOrDefault(x => x.Id == id)));
                    if (p == null) return null;
                    var own = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists);
                    if (own != null) return own;
                    try { var t = Images.Auto(p); return t.Wait(8000) ? t.Result?.File : null; } catch { return null; }
                },
                Log = (ids, kind) => (string)Invoke((Func<string>)(() => PhoneLog(ids, kind))),
                SyncState = () => (Dictionary<string, object>)Invoke((Func<Dictionary<string, object>>)(() =>
                {
                    if (Store.IsShared) PullOtherPc();
                    return PhoneSync.State(plants, settings);
                })),
                SyncApply = changes => (Dictionary<string, object>)Invoke((Func<Dictionary<string, object>>)(() => PhoneSyncApply(changes))),
                AddPhoto = (id, file, when) => (string)Invoke((Func<string>)(() =>
                {
                    var p = plants.FirstOrDefault(x => x.Id == id);
                    if (p == null) return PhoneServer.NotFound;
                    p.Photos.Add(Store.ImportPhoto(p, file, when));
                    Save();
                    UpdateCard(p);
                    if (current == p) detail.ShowPlant(p);
                    lblStatus.Text = "スマホから: " + Quoted(p) + "に写真を入れました";
                    return Quoted(p) + "に写真を入れました（" + p.Photos.Count + " 枚目）";
                })),
            };
            try { srv.Start(); }
            catch (SocketException ex)
            {
                srv.Dispose();
                return ex.SocketErrorCode == SocketError.AddressAlreadyInUse ? "ポート " + settings.PhonePort + " がほかのアプリで使われています" : ex.Message;
            }
            phoneServer = srv;
            return null;
        }

        /// <summary>Android アプリからの変更を入れて保存する</summary>
        Dictionary<string, object> PhoneSyncApply(List<Dictionary<string, object>> changes)
        {
            var ok = PhoneSync.Apply(plants, changes);
            if (ok.Count > 0)
            {
                Save();
                if (current != null) current = plants.FirstOrDefault(p => p.Id == current.Id);
                RefreshAll();
                detail.ShowPlant(current);
                lblStatus.Text = "Android アプリと同期しました（" + ok.Count + " 件の変更・" + DateTime.Now.ToString("HH:mm") + "）";
            }
            var revs = plants.Where(p => ok.Contains(p.Id)).ToDictionary(p => p.Id, p => (object)PhoneSync.Rev(p));
            foreach (var id in ok) if (!revs.ContainsKey(id)) revs[id] = "";
            return new Dictionary<string, object> { ["ok"] = revs };
        }

        /// <summary>スマホの登録の一覧に出す 1 件（名札の写真から）</summary>
        Dictionary<string, object> PhoneItem(string name, string cultivar, DateTime when)
        {
            var genre = Catalog.GuessGenre(name + " " + cultivar, settings.Genres);
            var have = name == "" ? null : Dupes.Find(plants, name, cultivar);
            return new Dictionary<string, object>
            {
                ["name"] = name, ["cultivar"] = cultivar, ["genre"] = settings.Genres.Contains(genre) ? genre : settings.Genres.Last(),
                ["entry"] = name == "" ? "" : Catalog.Match(name + " " + cultivar)?.Name ?? "",
                ["dup"] = have != null, ["same"] = have != null && Dupes.HasPurchase(have, when.ToString("yyyy-MM-dd"), ""),
            };
        }

        /// <summary>スマホの一覧に出す内容</summary>
        Dictionary<string, object> PhoneList()
        {
            var today = DateTime.Today;
            var todayKey = today.ToString("yyyy-MM-dd");
            string Loc(Plant p) => p.Location != "" ? p.Location : p.OnMap ? settings.Maps.FirstOrDefault(m => m.Id == p.MapId)?.Name ?? "" : "";
            var list = plants.OrderBy(p => p.Alive ? 0 : 1).ThenBy(p => p.Name, StringComparer.CurrentCulture).ThenBy(p => p.Cultivar, StringComparer.CurrentCulture).Select(p =>
            {
                var water = p.LastLog("水やり")?.When ?? DateTime.MinValue;
                var warn = !p.Alive ? p.Status : p.Cold.HasValue && p.Cold.Value > settings.WinterMin ? "冬越しに注意" : p.Heat >= 1 && p.Heat <= 2 ? "夏越しに注意" : "";
                return (object)new Dictionary<string, object>
                {
                    ["id"] = p.Id, ["name"] = p.Name, ["cultivar"] = p.Cultivar, ["genre"] = p.Genre, ["location"] = Loc(p), ["alive"] = p.Alive,
                    ["photos"] = p.Photos.Count,
                    ["water"] = water == DateTime.MinValue ? "" : water == today ? "今日" : water == today.AddDays(-1) ? "昨日" : (today - water).TotalDays < 300 ? water.ToString("M/d") : water.ToString("yyyy/M/d"),
                    ["waterToday"] = water == today,
                    ["feedToday"] = p.Logs.Any(l => l.Kind == "肥料" && l.When == today),
                    ["bloomToday"] = p.Blooms.Contains(todayKey),
                    ["warn"] = warn,
                };
            }).ToList();
            var locs = plants.Where(p => p.Alive).Select(Loc).Where(x => x != "").GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => (object)g.Key).ToList();
            return new Dictionary<string, object> { ["plants"] = list, ["locations"] = locs };
        }

        /// <summary>文の中で植物を示す（品種名があれば アジサイ「アナベル」、なければ「ミモザ」）</summary>
        static string Quoted(Plant p) => p.Cultivar == "" ? "「" + p.Name + "」" : p.DisplayName;

        /// <summary>スマホから水やりなどをまとめて記録する</summary>
        string PhoneLog(List<string> ids, string kind)
        {
            var today = DateTime.Today;
            var hit = plants.Where(p => ids.Contains(p.Id)).ToList();
            if (hit.Count == 0) return PhoneServer.NotFound;
            foreach (var p in hit)
            {
                if (kind == "咲いた") { var k = today.ToString("yyyy-MM-dd"); if (!p.Blooms.Contains(k)) p.Blooms.Add(k); }
                else if (!p.Logs.Any(l => l.Kind == kind && l.When == today)) p.AddLog(kind, today);
            }
            Save();
            foreach (var p in hit) UpdateCard(p);
            if (current != null && hit.Contains(current)) detail.ShowPlant(current);
            RefreshNav();
            var what = kind == "咲いた" ? "咲いたこと" : kind;
            var msg = (hit.Count == 1 ? Quoted(hit[0]) : hit.Count + " 件") + "の" + what + "を記録しました";
            lblStatus.Text = "スマホから: " + msg;
            return msg;
        }

        void StopPhone()
        {
            phoneServer?.Dispose();
            phoneServer = null;
        }

        void ImportBookmarks(string file = null)
        {
            using (var f = new BookmarkForm(settings))
            {
                if (file != null) f.Shown += (s, e) => f.BeginInvoke((Action)(() => f.LoadFile(file)));
                if (f.ShowDialog(this) == DialogResult.OK) ReviewAndAdd(f.Candidates, "ブックマークから取り込む");
            }
        }

        /// <summary>商品タグの写真をまとめて読み、一覧で確かめて一度に登録する</summary>
        void ImportTagBatch()
        {
            using (var f = new TagBatchForm(settings, plants))
                if (f.ShowDialog(this) == DialogResult.OK) AddNow(f.Result);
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
                Name = c.Name, Cultivar = c.Cultivar, Genre = c.Genre, Source = c.Source, SourceDetail = c.SourceDetail, CatalogKey = c.CatalogKey,
                Shop = c.Shop, Url = c.Url, PurchasedOn = c.Source == "ブックマーク" ? "" : c.Date, Price = c.Price, Note = c.Note, Location = c.Location,
            };
        }

        /// <summary>候補の写真（商品タグなど）をギャラリーに入れる。写真が読めなくても登録は続ける</summary>
        static void AttachPhoto(Plant p, Candidate c)
        {
            if (string.IsNullOrEmpty(c.Photo)) return;
            try { p.Photos.Add(Store.ImportPhoto(p, c.Photo, c.PhotoTaken)); } catch { }
        }

        /// <summary>候補を登録する。登録済みの植物は「もう一度買った記録」に入れる（同じ買い物ならなにもしない）</summary>
        (List<Plant> added, int again) AddCandidates(IEnumerable<Candidate> list, bool asPurchase)
        {
            var added = new List<Plant>();
            var again = 0;
            foreach (var c in list)
            {
                var have = asPurchase ? Dupes.Find(plants.Concat(added), c.Name, c.Cultivar) : null;
                if (have != null)
                {
                    if (!Dupes.HasPurchase(have, c.Date, c.Shop)) { Dupes.AddPurchase(have, new Purchase { Date = c.Date, Shop = c.Shop, Price = c.Price, Url = c.Url, Note = c.Note }); again++; }
                    AttachPhoto(have, c);
                    continue;
                }
                var p = ToPlant(c);
                AttachPhoto(p, c);
                added.Add(p);
            }
            plants.AddRange(added);
            Save();
            return (added, again);
        }

        bool ReviewAndAdd(List<Candidate> candidates, string title)
        {
            if (candidates == null || candidates.Count == 0) return false;
            using (var f = new CandidateForm(candidates, settings, plants, title))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                if (f.Result.Count == 0) return true;
                var (added, again) = AddCandidates(f.Result, f.AsPurchase);
                if (added.Count > 0) ShowAfterAdd(added); else RefreshAll();
                if (again > 0) lblStatus.Text = (added.Count > 0 ? added.Count + " 種類を追加し、" : "") + again + " 件を登録済みの植物の「購入の記録」に入れました";
                return true;
            }
        }

        /// <summary>
        /// リストのフォルダ（Google ドライブで同期しているフォルダなど）に、まだ取り込んでいないリストがあれば取り込む。
        /// 登録済みで同じ日・同じお店の購入は、最初から外しておく
        /// </summary>
        void CheckListFolder(bool manual)
        {
            if (string.IsNullOrEmpty(settings.ListFolder) || !Directory.Exists(settings.ListFolder))
            {
                if (!manual) return;
                using (var d = new FolderBrowserDialog { Description = "購入リスト（.tsv / .csv / .txt）を置くフォルダを選んでください。Claude が毎月作るリストを Google ドライブに保存するなら、パソコンで同期しているそのフォルダを選びます。" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    settings.ListFolder = d.SelectedPath;
                    settings.Save();
                }
            }
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(settings.ListFolder)
                    .Where(f => new[] { ".tsv", ".csv", ".txt" }.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(File.GetLastWriteTime).ToList();
            }
            catch (Exception ex) { if (manual) MessageBox.Show(this, "リストのフォルダを読めませんでした: " + ex.Message, Text); return; }
            string Key(string f) => Path.GetFileName(f) + "|" + File.GetLastWriteTimeUtc(f).Ticks;
            var fresh = files.Where(f => !settings.ImportedLists.Contains(Key(f))).ToList();
            if (fresh.Count == 0) { if (manual) lblStatus.Text = "新しいリストはありません（" + settings.ListFolder + "）"; return; }
            foreach (var f in fresh)
            {
                List<Candidate> found;
                try { found = Extract.FromList(Mime.Decode(File.ReadAllBytes(f), "").TrimStart('\uFEFF'), settings.Genres, null); }
                catch { continue; }
                var todo = found.Where(c => !(Dupes.Find(plants, c.Name, c.Cultivar) is Plant have && Dupes.HasPurchase(have, c.Date, c.Shop))).ToList();
                var ok = todo.Count == 0 || ReviewAndAdd(todo, "新しいリストを取り込む（" + Path.GetFileName(f) + "）");
                if (!ok) continue;
                settings.ImportedLists.Add(Key(f));
                if (settings.ImportedLists.Count > 300) settings.ImportedLists.RemoveRange(0, settings.ImportedLists.Count - 300);
                settings.Save();
                if (todo.Count == 0) lblStatus.Text = "「" + Path.GetFileName(f) + "」は、すべて取り込み済みでした";
            }
        }

        // ------------------------------------------------------------ 天気・作業・庭マップ・写真

        void LoadWeather()
        {
            if (!settings.WeatherOn || !settings.HasPlace) { forecast = null; coldRisk.Clear(); heatRisk.Clear(); return; }
            Weather.Get(settings).ContinueWith(t =>
            {
                if (IsDisposed) return;
                forecast = t.Result;
                coldRisk = Weather.ColdRisk(plants, forecast);
                heatRisk = Weather.HeatRisk(plants, forecast, settings);
                UpdateHeader(ShownPlants().ToList());
                if (coldRisk.Count > 0 && filterKind != "weather")
                {
                    var d = forecast.Coldest(Weather.WatchDays);
                    lblStatus.Text = "❄ " + Weather.DayName(d.Date) + "の最低気温は " + Catalog.Temp(Math.Round(d.Min, 1)) + " の予報です。寒さで危ない植物が " + coldRisk.Count + " 種類あります（上の札をクリック）";
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void AddWeatherChips()
        {
            if (forecast == null) return;
            var cold = forecast.Coldest(Weather.WatchDays);
            var hot = forecast.Hottest(Weather.WatchDays);
            if (cold == null) return;
            coldRisk = Weather.ColdRisk(plants, forecast);
            heatRisk = Weather.HeatRisk(plants, forecast, settings);
            var info = new Chip("予報 " + Catalog.Temp(Math.Round(cold.Min)) + " 〜 " + Catalog.Temp(Math.Round(hot.Max)) + "（" + (settings.PlaceName == "" ? "設定の場所" : settings.PlaceName.Split('・')[0]) + "）");
            tips.SetToolTip(info, string.Join("\n", forecast.Upcoming(7).Select(d => Weather.DayName(d.Date) + "  最低 " + Catalog.Temp(Math.Round(d.Min, 1)) + " / 最高 " + Catalog.Temp(Math.Round(d.Max, 1)))) + "\n（Open-Meteo の予報）");
            titleChips.Controls.Add(info);
            if (coldRisk.Count > 0)
            {
                var c = new Chip("❄ " + Weather.DayName(cold.Date) + " " + Catalog.Temp(Math.Round(cold.Min)) + "：寒さで危ない " + coldRisk.Count, BadgeKind.Red) { Cursor = Cursors.Hand };
                tips.SetToolTip(c, "予報の最低気温が、耐寒温度（+1℃の余裕）を下回る植物です。室内・温室の植物は除いています。クリックで一覧を表示");
                c.Click += (s, e) => SelectSpecial("weather", "cold");
                titleChips.Controls.Add(c);
            }
            if (heatRisk.Count > 0)
            {
                var c = new Chip("☀ " + Weather.DayName(hot.Date) + " " + Catalog.Temp(Math.Round(hot.Max)) + "：暑さで危ない " + heatRisk.Count, BadgeKind.Amber) { Cursor = Cursors.Hand };
                tips.SetToolTip(c, "最高気温 " + Catalog.Temp(settings.HotDay) + " 以上の予報の日、暑さに弱い植物です。クリックで一覧を表示");
                c.Click += (s, e) => SelectSpecial("weather", "heat");
                titleChips.Controls.Add(c);
            }
        }

        void SelectSpecial(string kind, string value)
        {
            filterKind = kind;
            filterValue = value;
            foreach (var lv in navLists.Values) lv.SelectedItems.Clear();
            RefreshCards();
        }

        void OpenCalendar()
        {
            if (calendarForm != null && !calendarForm.IsDisposed) { calendarForm.Activate(); return; }
            calendarForm = new CalendarForm(plants, settings);
            calendarForm.Changed += p => { Save(); UpdateCard(p); if (p == current) detail.ShowPlant(p); };
            calendarForm.PlantClicked += p => ShowPlantInList(p);
            calendarForm.FormClosed += (s, e) => RefreshAll();
            calendarForm.Show(this);
        }

        void OpenMap(Plant select)
        {
            if (mapForm == null || mapForm.IsDisposed)
            {
                mapForm = new MapForm(plants, settings);
                mapForm.Changed += p => { Save(); RefreshNav(); };
                mapForm.MapsChanged += () => { settings.Save(); Save(); RefreshAll(); };
                mapForm.PlantClicked += p => ShowPlantInList(p);
                mapForm.Show(this);
            }
            else mapForm.Activate();
            if (select != null && select.Alive) mapForm.Select(select);
        }

        /// <summary>植物を一覧で選んで見せる（絞り込みで見えなければ「すべて」に戻す）</summary>
        void ShowPlantInList(Plant p)
        {
            if (!ShownPlants().Contains(p))
            {
                filterKind = p.Alive ? "genre" : "status"; filterValue = p.Alive ? "" : "all";
                leftTabs.SelectedIndex = p.Alive ? 0 : 5;
                txtSearch.Text = ""; searchText = "";
            }
            current = p;
            RefreshAll();
            Activate();
        }

        void SortPhotosByPlace()
        {
            using (var f = new PhotoSortForm(plants))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Result.Count == 0) return;
                var n = 0;
                foreach (var (file, p) in f.Result)
                    try { p.Photos.Add(Store.ImportPhoto(p, file)); n++; } catch { }
                Save();
                RefreshAll();
                detail.ShowPlant(current);
                lblStatus.Text = n + " 枚の写真を " + f.Result.Select(x => x.plant).Distinct().Count() + " 種類の植物のギャラリーに入れました";
            }
        }

        void MergeDupes()
        {
            var groups = Dupes.Groups(plants);
            if (groups.Count == 0) { MessageBox.Show(this, "同じ名前・品種の植物はありません", Text); return; }
            using (var f = new MergeForm(groups))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Selected.Count == 0) return;
                foreach (var g in f.Selected)
                {
                    Dupes.Merge(g[0], g.Skip(1));
                    foreach (var o in g.Skip(1)) plants.Remove(o);
                }
                Save();
                thumbCache.Clear();
                RefreshAll();
                lblStatus.Text = f.Selected.Count + " 組をまとめました（2 回目以降の購入は「購入の記録」に入れました）";
            }
        }

        void ExportHtml()
        {
            using (var d = new SaveFileDialog { Filter = "HTML（スマホのブラウザで開けます）|*.html", FileName = "ガーデニング図鑑.html" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                UseWaitCursor = true;
                var list = plants.ToList();
                var file = d.FileName;
                Task.Run(() => HtmlExport.Write(file, list, settings, true, p => Images.Auto(p).Wait(4000) ? Images.Auto(p).Result?.File : null))
                    .ContinueWith(t =>
                    {
                        UseWaitCursor = false;
                        if (t.IsFaulted) { MessageBox.Show(this, "書き出せませんでした: " + t.Exception?.InnerException?.Message, Text); return; }
                        lblStatus.Text = "書き出しました: " + file + "（OneDrive や Google ドライブに置くと、スマホで開けます）";
                    }, TaskScheduler.FromCurrentSynchronizationContext());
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
                if (f.NewDataFolder != null) { ChangeDataFolder(f.NewDataFolder, f.CopyData); return; }
            }
            LoadWeather();
            if (filterKind == "genre" && filterValue != "" && !settings.Genres.Contains(filterValue) && !plants.Any(p => p.Genre == filterValue)) filterValue = "";
            RefreshAll();
            detail.ShowPlant(current);
        }

        /// <summary>データの場所を変えて起動し直す（folder が "" ならこの PC に戻す）</summary>
        void ChangeDataFolder(string folder, bool copy)
        {
            Save();
            settings.Save();
            try
            {
                Cursor = Cursors.WaitCursor;
                var to = folder == "" ? Store.LocalDir : folder;
                if (copy) Store.CopyData(Store.Dir, to);
                Store.UseFolder(folder == "" ? null : folder);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "データの場所を変えられませんでした: " + ex.Message, "データの場所", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Cursor = Cursors.Default; }
            Application.Restart();
        }

        /// <summary>共有フォルダでほかの PC が書き換えていたら読み直す</summary>
        void PullOtherPc()
        {
            if (!Store.IsShared || fillingCards) return;
            var st = settings.Sync();
            var pl = Store.Reload(plants);
            if (st || pl) AfterOtherPc();
        }

        void AfterOtherPc()
        {
            // 同じ植物でも、ほかの PC で変わったものは新しい物に入れ替わっている
            if (current != null) current = plants.FirstOrDefault(p => p.Id == current.Id);
            RefreshAll();
            detail.ShowPlant(current);
            lblStatus.Text = "ほかの PC での変更を読み込みました（" + DateTime.Now.ToString("HH:mm") + "）";
        }

        /// <summary>新しい版を確かめる。manual: メニューから（結果を必ず知らせる・とばした版も出す）</summary>
        async void CheckUpdate(bool manual)
        {
            if (manual) lblStatus.Text = "新しい版を確認しています…";
            ReleaseInfo r;
            try { r = await Updater.Latest(); }
            catch (Exception ex)
            {
                if (manual) { lblStatus.Text = ""; MessageBox.Show(this, "確認できませんでした: " + ex.Message, "新しい版を確認", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                else lblStatus.Text = "新しい版を確認できませんでした（" + ex.Message + "）。「…」→「新しい版を確認する」でもう一度確かめられます";
                return;
            }
            settings.UpdateChecked = DateTime.Today.ToString("yyyy-MM-dd");
            settings.Save();
            if (r == null || !Updater.IsNewer(r.Version, Updater.Current))
            {
                if (manual) { lblStatus.Text = ""; MessageBox.Show(this, "今の版（" + Updater.Text(Updater.Current) + "）がいちばん新しい版です。", "新しい版を確認"); }
                return;
            }
            newRelease = r;
            btnUpdate.Text = "⬆ " + r.VersionText + " に更新";
            btnUpdate.Visible = true;
            tips.SetToolTip(btnUpdate, "新しい版 " + r.VersionText + " があります。クリックで変更点を見て更新できます");
            if (manual) ShowUpdate(r);
            else if (r.Tag == settings.SkipVersion) btnUpdate.Visible = false;
            else
            {
                // 起動時に見つけたら、更新の画面をすぐ出す（「この版はとばす」「あとで」も選べる）
                lblStatus.Text = "新しい版 " + r.VersionText + " があります";
                if (Visible && !IsDisposed && OwnedForms.Length == 0) ShowUpdate(r);
            }
        }

        void ShowUpdate(ReleaseInfo r)
        {
            using (var f = new UpdateForm(r, settings))
            {
                Theme.Apply(f);
                f.ShowDialog(this);
                if (f.Restart) { Save(); settings.Save(); Close(); return; }
                if (settings.SkipVersion == r.Tag) btnUpdate.Visible = false;
            }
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
                // Excel が式として実行しないように、= + @ で始まる値は ' を付ける
                string Q(string s) { s = s ?? ""; if (s.Length > 0 && "=+@".IndexOf(s[0]) >= 0) s = "'" + s; return "\"" + s.Replace("\"", "\"\"") + "\""; }
                var sb = new StringBuilder();
                sb.AppendLine("植物名,品種名,ジャンル,状態,耐暑性,耐寒温度,花の時期,咲いた月,日当たり,場所,購入日,お店,価格,購入回数,購入ページ,取り込み元,写真の枚数,最後の水やり,メモ");
                foreach (var p in Sort(plants))
                    sb.AppendLine(string.Join(",", new[] { p.Name, p.Cultivar, p.Genre, p.StatusText, Catalog.HeatLabel(p.Heat), p.Cold.HasValue ? Catalog.Temp(p.Cold.Value) : "",
                        Catalog.Months(p.FlowerMonths), Catalog.Months(p.MyBloomMonths()), p.Entry?.Sun, p.Location, p.PurchasedOn, p.Shop, p.Price, p.PurchaseCount.ToString(), p.Url, p.Source,
                        p.Photos.Count.ToString(), p.LastLog("水やり")?.Date, p.Note }.Select(Q)));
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
            RefreshCards(true);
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
