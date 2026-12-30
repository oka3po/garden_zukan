using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>植物の詳細（画像・ギャラリー・耐暑性/耐寒性・花の時期・育て方・自分の記録）</summary>
    public class DetailView : Panel
    {
        readonly Settings settings;
        Plant plant;
        int gen;
        readonly ToolTip tips = new ToolTip();

        readonly TableLayoutPanel body;
        readonly PictureBox picHero;
        readonly Label lblHeroCredit, lblName, lblSub, lblDesc, lblDescCredit, lblRecord, lblGallery, lblEmpty;
        readonly FlowLayoutPanel chips, gallery, buttons;
        readonly MeterRow meterHeat, meterCold;
        readonly MonthBar months;
        readonly Label lblMonths;
        readonly TableLayoutPanel care;
        readonly Button btnEdit, btnUrl, btnDelete, btnStatus;
        readonly FlowLayoutPanel careButtons, logList, taskList;
        readonly Label lblCareSummary;
        readonly Button btnCompare;
        readonly FlowLayoutPanel siteButtons;
        readonly Label lblSites;
        readonly List<Label> wrapLabels = new List<Label>();
        string wikiUrl;
        Image heroImage;

        /// <summary>植物の内容（写真を含む）が変わった</summary>
        public event Action<Plant> Changed;
        public event Action<Plant> EditRequested;
        public event Action<Plant> DeleteRequested;
        /// <summary>一覧の出方が変わる変更（状態など）</summary>
        public event Action<Plant> ListChanged;

        public Plant Plant => plant;

        public DetailView(Settings settings)
        {
            this.settings = settings;
            AutoScroll = true;
            Theme.SetRole(this, Role.Panel);
            Padding = new Padding(16, 14, 12, 16);

            body = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            picHero = new PictureBox { Height = 250, Dock = DockStyle.Top, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 0, 2), Cursor = Cursors.Hand };
            Theme.SetRole(picHero, Role.Image);
            picHero.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenViewer(0); };
            var heroMenu = new ContextMenuStrip();
            heroMenu.Items.Add("画像を探し直す", null, (s, e) => RefetchImage());
            heroMenu.Items.Add("写真を追加…", null, (s, e) => AddPhotosDialog());
            heroMenu.Opening += (s, e) => Theme.Apply(heroMenu);
            picHero.ContextMenuStrip = heroMenu;
            tips.SetToolTip(picHero, "クリックで大きく表示");
            lblHeroCredit = Ui.Note("");
            lblHeroCredit.ContextMenuStrip = heroMenu;
            lblHeroCredit.Margin = new Padding(2, 0, 3, 8);
            lblHeroCredit.Font = Ui.F(8f);

            lblName = new Label { AutoSize = true, Font = Ui.F(18f, FontStyle.Bold), Margin = new Padding(0, 4, 3, 0) };
            lblSub = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(2, 2, 3, 8) };
            chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 6) };

            meterHeat = new MeterRow { Label = "耐暑性", Dock = DockStyle.Top };
            meterCold = new MeterRow { Label = "耐寒性", Max = 4, Dock = DockStyle.Top };
            lblMonths = Ui.Heading("花の時期");
            months = new MonthBar { Dock = DockStyle.Top };

            lblGallery = Ui.Heading("写真");
            gallery = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 0) };

            lblDesc = new Label { AutoSize = true, Margin = new Padding(2, 6, 3, 2) };
            lblDescCredit = Ui.Note("");
            lblDescCredit.Font = Ui.F(8f);
            care = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top, Margin = new Padding(0) };
            care.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lblRecord = new Label { AutoSize = true, Margin = new Padding(2, 2, 3, 8) };

            btnEdit = Ui.Button("編集", true);
            btnEdit.Margin = new Padding(0, 0, 6, 0);
            btnEdit.Click += (s, e) => { if (plant != null) EditRequested?.Invoke(plant); };
            btnUrl = Ui.Button("購入ページ");
            btnUrl.Click += (s, e) => Ui.OpenUrl(plant?.Url);
            btnDelete = Ui.Button("削除");
            btnDelete.Click += (s, e) => { if (plant != null) DeleteRequested?.Invoke(plant); };
            btnStatus = Ui.Button("状態…");
            btnStatus.Click += (s, e) => ChangeStatus(null);
            tips.SetToolTip(btnStatus, "育てている・枯れた・手放したを変えます");
            buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 12, 0, 0) };
            buttons.Controls.AddRange(new Control[] { btnEdit, btnStatus, btnUrl, btnDelete });
            foreach (Control b in buttons.Controls) b.Margin = new Padding(0, 0, 6, 6);

            btnCompare = Ui.Button("成長を比べる");
            btnCompare.Margin = new Padding(0, 2, 0, 4);
            btnCompare.Click += (s, e) => Compare(null);
            tips.SetToolTip(btnCompare, "同じ植物の写真 2 枚を左右に並べます（1 年前と今など）");

            // 手入れの記録
            lblCareSummary = new Label { AutoSize = true, Margin = new Padding(2, 0, 3, 6) };
            careButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 2) };
            Button Quick(string text, string tip, Action a)
            {
                var b = Ui.Button(text);
                b.Margin = new Padding(0, 0, 6, 6);
                b.Click += (s, e) => a();
                tips.SetToolTip(b, tip);
                careButtons.Controls.Add(b);
                return b;
            }
            Quick("💧 水やり", "今日、水やりしたことを記録します", () => QuickLog("水やり"));
            Quick("肥料", "今日、肥料をあげたことを記録します", () => QuickLog("肥料"));
            Quick("✿ 今日咲いた", "今日咲いたことを記録します（わたしの庭で咲いた月に入ります）", () => AddBloom(DateTime.Today));
            Quick("記録…", "剪定・植え替え・防寒などを、日付とメモ付きで記録します", () => LogDialog());
            logList = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Top, Margin = new Padding(0) };
            taskList = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Top, Margin = new Padding(0) };
            lblSites = Ui.Heading("調べる");
            siteButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 4) };
            carePool = new LabelPool(care, tips);
            taskPool = new LabelPool(taskList, tips);

            var btnAi = Ui.Button("💬 この植物について AI に質問");
            btnAi.Margin = new Padding(0, 0, 0, 8);
            btnAi.Click += (s, e) => AskAi();
            tips.SetToolTip(btnAi, "育て方や困りごとを、文字か声で聞けます");
            foreach (var c in new Control[] { picHero, lblHeroCredit, lblName, lblSub, chips, btnAi, meterHeat, meterCold, lblMonths, months,
                lblGallery, gallery, btnCompare, Ui.Heading("手入れの記録"), lblCareSummary, careButtons, logList,
                Ui.Heading("作業の時期"), taskList,
                Ui.Heading("説明"), lblDesc, lblDescCredit, Ui.Heading("育て方"), care, lblSites, siteButtons, Ui.Heading("わたしの記録"), lblRecord, buttons })
                body.Controls.Add(c);
            wrapLabels.AddRange(new[] { lblDesc, lblRecord, lblSub, lblName, lblCareSummary });

            lblEmpty = Ui.EmptyLabel("植物を選ぶと、ここに詳しい情報が出ます");
            Controls.Add(body);
            Controls.Add(lblEmpty);
            lblEmpty.Visible = true; body.Visible = false;

            // 写真をドロップ・貼り付けでギャラリーに追加
            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = plant != null && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap)) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddPhotos(files);
                else if (e.Data.GetData(DataFormats.Bitmap) is Image img) AddPhoto(img);
            };
            Resize += (s, e) => Relayout();
            Theme.Changed += () => { if (plant != null) ShowPlant(plant); };
        }

        /// <summary>選んでいる植物について AI に質問する</summary>
        public void AskAi()
        {
            var p = plant;
            if (p == null) return;
            using (var f = new AiForm(p, settings, () => { Changed?.Invoke(p); if (plant == p) ShowPlant(p); })) f.ShowDialog(FindForm());
        }

        void Relayout()
        {
            var w = Math.Max(160, ClientSize.Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4);
            body.Width = w;
            foreach (var l in wrapLabels) l.MaximumSize = new Size(w - 6, 0);
            foreach (Control c in care.Controls) if (c is Label l) l.MaximumSize = new Size(w - 6, 0);
            foreach (Control c in logList.Controls.Cast<Control>().Concat(taskList.Controls.Cast<Control>())) if (c is Label l) l.MaximumSize = new Size(w - 6, 0);
            picHero.Height = Math.Max(160, Math.Min(360, (int)(w * 0.68)));
            picHero.Width = w;
            foreach (Control c in new Control[] { chips, meterHeat, meterCold, months, gallery, care, siteButtons, careButtons }) c.Width = w;
            foreach (Control c in gallery.Controls) if (c is Label) c.Width = w - 6;
        }

        public void ShowPlant(Plant p)
        {
            plant = p;
            gen++;
            lblEmpty.Visible = p == null;
            body.Visible = p != null;
            if (p == null) return;
            SuspendLayout();
            // 中の枠もまとめて止めて、最後に 1 回だけ並べる（ラベルを足すたびに並べ直すと遅い）
            var frozen = new List<Control> { body };
            foreach (Control c in body.Controls) if (c is Panel) frozen.Add(c);
            foreach (var c in frozen) c.SuspendLayout();
            var e = p.Entry;
            var P = Theme.P;
            lblName.Text = p.DisplayName;
            var sub = new List<string>();
            if (e != null)
            {
                if (!string.IsNullOrEmpty(e.Scientific)) sub.Add(e.Scientific);
                if (!string.IsNullOrEmpty(e.Family) && e.Family != "—") sub.Add(e.Family);
                if (!string.IsNullOrEmpty(e.Kind)) sub.Add(e.Kind);
                if (!string.IsNullOrEmpty(e.Height)) sub.Add("高さ " + e.Height);
            }
            else sub.Add("図鑑に載っていない植物です（「編集」で耐暑性・耐寒性を入れられます）");
            lblSub.Text = string.Join("  ·  ", sub);
            lblSub.ForeColor = P.Sub;

            // 札
            chips.Controls.Clear();
            if (!p.Alive) chips.Controls.Add(new Chip(p.Status + (p.StatusDate != "" ? "  " + p.StatusDate : ""), BadgeKind.Red));
            chips.Controls.Add(new Chip(p.Genre == "" ? "ジャンルなし" : p.Genre, BadgeKind.Green));
            if (p.PurchaseCount > 1) chips.Controls.Add(new Chip(p.PurchaseCount + " 回購入", BadgeKind.Amber));
            if (e != null && e.Name.Split('（')[0] != p.Name) chips.Controls.Add(new Chip("図鑑: " + e.Name));
            if (e != null && !string.IsNullOrEmpty(e.Sun)) chips.Controls.Add(new Chip("☀ " + e.Sun));
            if (e != null && !string.IsNullOrEmpty(e.Water)) chips.Controls.Add(new Chip("💧 水やり " + e.Water));
            if (!string.IsNullOrEmpty(p.Location)) chips.Controls.Add(new Chip(p.Location));
            var onMap = p.OnMap ? settings.Maps.FirstOrDefault(m => m.Id == p.MapId) : null;
            if (onMap != null) chips.Controls.Add(new Chip("🗺 " + onMap.Name));
            if (p.Cold.HasValue && p.Cold.Value > settings.WinterMin && p.Alive) chips.Controls.Add(new Chip("冬越しに注意", BadgeKind.Red));
            if (p.Heat >= 1 && p.Heat <= 2) chips.Controls.Add(new Chip("夏越しに注意", BadgeKind.Amber));

            meterHeat.Value = p.Heat;
            meterHeat.ValueText = Catalog.HeatLabel(p.Heat) + (p.HeatOverride > 0 ? "（自分で設定）" : "");
            meterHeat.BarColor = Ui.HeatColor(p.Heat);
            var cl = Catalog.ColdLevel(p.Cold);
            meterCold.Value = cl;
            meterCold.ValueText = p.Cold.HasValue ? Catalog.ColdNames[cl] + "  " + Catalog.Temp(p.Cold.Value) + " くらいまで" + (p.ColdOverride.HasValue ? "（自分で設定）" : "") : "不明";
            meterCold.BarColor = Ui.ColdColor(cl);
            meterHeat.Invalidate(); meterCold.Invalidate();

            months.Months = p.FlowerMonths;
            var mine = p.MyBloomMonths();
            months.Mine = mine;
            months.OnColor = Theme.Mix(Ui.GenreColor("バラ", Settings.DefaultGenres), P.Panel, 0.15);
            lblMonths.Text = (p.FlowerMonths.Length > 0 ? "花の時期  " + Catalog.Months(p.FlowerMonths) : "花の時期（図鑑にありません）")
                + (mine.Length > 0 ? "   ✿ わたしの庭: " + string.Join("・", mine.Select(m => m + "月")) : "");
            months.Visible = p.FlowerMonths.Length > 0 || mine.Length > 0;
            months.Invalidate();

            lblDesc.Text = e?.Description ?? "";
            lblDescCredit.Text = "";
            lblDesc.ForeColor = P.Text;
            BuildCare(p, e);

            // 記録
            var rec = new List<string>();
            if (!p.Alive) rec.Add(p.Status + (p.StatusDate != "" ? ": " + p.StatusDate : "") + (p.StatusNote != "" ? "（" + p.StatusNote + "）" : "") + "\n");
            if (p.PurchaseCount > 1)
            {
                rec.Add("購入 " + p.PurchaseCount + " 回:");
                foreach (var x in p.AllPurchases()) rec.Add("・" + x + (x.Note != "" ? "（" + x.Note + "）" : ""));
            }
            else
            {
                if (p.PurchasedOn != "") rec.Add("購入日: " + p.PurchasedOn);
                if (p.Shop != "") rec.Add("お店: " + p.Shop);
                if (p.Price != "") rec.Add("価格: " + p.Price);
            }
            if (p.Location != "") rec.Add("植えている場所: " + p.Location);
            rec.Add("登録: " + p.Added.ToString("yyyy-MM-dd") + "（" + p.Source + (p.SourceDetail != "" ? "：" + p.SourceDetail : "") + "）");
            if (p.Note != "") rec.Add("\nメモ:\n" + p.Note);
            lblRecord.Text = string.Join("\n", rec);
            btnUrl.Visible = !string.IsNullOrEmpty(p.Url);

            BuildSites(p);
            BuildGallery();
            BuildLogs();
            BuildTasks();
            btnStatus.Text = p.Alive ? "状態…" : "状態: " + p.Status;
            ShowHero();
            LoadWiki(p);
            Relayout();
            for (var i = frozen.Count - 1; i >= 0; i--) frozen[i].ResumeLayout(false);
            body.PerformLayout();
            ResumeLayout(true);
            AutoScrollPosition = new Point(0, 0);
        }

        string sitesKey;
        LabelPool carePool, taskPool;

        /// <summary>植物を切り替えるたびにラベルを作り直すと遅いので、作ったラベルを使い回す</summary>
        sealed class LabelPool
        {
            readonly Control host; readonly ToolTip tips;
            readonly List<Label> labels = new List<Label>();
            int used;
            public LabelPool(Control host, ToolTip tips) { this.host = host; this.tips = tips; }
            public void Begin() => used = 0;
            public Label Next(string text, Font font, Color color, Padding margin)
            {
                Label l;
                if (used < labels.Count) l = labels[used];
                else
                {
                    l = new Label { AutoSize = true };
                    l.Click += (s, e) => ((s as Control)?.Tag as Action)?.Invoke();
                    labels.Add(l);
                    host.Controls.Add(l);
                }
                used++;
                l.Text = text; l.Font = font ?? host.Font; l.ForeColor = color; l.Margin = margin;
                if (l.Tag != null) { l.Tag = null; l.Cursor = Cursors.Default; tips.SetToolTip(l, null); }
                l.Visible = true;
                return l;
            }
            public void End() { for (var i = used; i < labels.Count; i++) labels[i].Visible = false; }
        }

        void BuildCare(Plant p, Catalog.Entry e)
        {
            care.SuspendLayout();
            carePool.Begin();
            void Section(string head, string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                carePool.Next(head, Ui.F(9f, FontStyle.Bold), Theme.P.Accent, new Padding(2, 8, 3, 2));
                carePool.Next(text, null, Theme.P.Text, new Padding(2, 0, 3, 2));
            }
            Section("この植物のこつ", e?.Tips);
            var genre = e?.Genre ?? p.Genre;
            if (Catalog.Care.TryGetValue(genre, out var g) || Catalog.Care.TryGetValue("その他", out g))
            {
                Section("植え付け", g.Planting);
                Section("水やり", g.Water);
                Section("肥料", g.Fertilizer);
                Section("剪定・手入れ", g.Pruning);
                Section("病害虫", g.Pests);
            }
            if (p.Cold.HasValue && p.Cold.Value > settings.WinterMin)
                Section("冬越し", "お住まいの地域の最低気温（設定: " + Catalog.Temp(settings.WinterMin) + "）より寒さに弱い植物です。鉢植えなら軒下や室内へ、地植えなら不織布やマルチングで防寒しましょう。");
            if (p.Heat >= 1 && p.Heat <= 2)
                Section("夏越し", "暑さが苦手な植物です。夏は西日を避けた風通しのよい半日陰で、鉢植えは地面からの照り返しを避けて管理しましょう。");
            carePool.End();
            care.ResumeLayout(true);
        }

        // ------------------------------------------------------------ 画像

        void ShowHero()
        {
            var myGen = gen;
            var p = plant;
            var cover = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists);
            if (cover != null)
            {
                lblHeroCredit.Text = "表紙の写真（" + p.Photos.Count + " 枚中）";
                // 大きな写真をそのまま読むと遅いので、画面に合う大きさの縮小（保存済みならそれ）を使う
                Task.Run(() => (Image)Images.Thumb(cover, 1280)).ContinueWith(t => SetHero(t.Result, myGen), TaskScheduler.FromCurrentSynchronizationContext());
            }
            else
            {
                SetHero(null, myGen);
                lblHeroCredit.Text = "写真はまだありません。写真をこの欄にドロップするか、Ctrl+V で貼り付けると追加できます";
            }
        }

        void SetHero(Image img, int myGen)
        {
            if (myGen != gen) { img?.Dispose(); return; }
            var old = heroImage;
            heroImage = img;
            picHero.Image = img;
            picHero.Visible = img != null;   // 画像がないときは大きな空の枠を出さない
            old?.Dispose();
        }

        void LoadAutoImage(Plant p, int myGen)
        {
            lblHeroCredit.Text = "画像を探しています…";
            Images.Auto(p).ContinueWith(t => t.Result?.File == null ? (null, null) : ((Image)Images.Thumb(t.Result.File, 1280), t.Result), TaskScheduler.Default)
                .ContinueWith(t =>
                {
                    var (img, info) = t.Result;
                    if (myGen != gen || p.Photos.Count > 0) { img?.Dispose(); return; }
                    if (img == null)
                    {
                        lblHeroCredit.Text = "画像が見つかりませんでした。写真をこの欄にドロップするか、Ctrl+V で貼り付けると追加できます（右クリック →「画像を探し直す」）";
                        return;
                    }
                    SetHero(img, myGen);
                    lblHeroCredit.Text = info.Credit + "（自分の写真を追加すると、そちらを表示します）";
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>覚えている画像を捨てて、もう一度探す</summary>
        public void RefetchImage()
        {
            if (plant == null) return;
            Images.Forget(plant);
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        void LoadWiki(Plant p)
        {
            var myGen = gen;
            var title = p.Entry?.Wiki;
            if (string.IsNullOrEmpty(title)) title = p.Name;
            wikiUrl = "https://ja.wikipedia.org/wiki/" + Uri.EscapeDataString(title);
            Images.Wiki(title).ContinueWith(t =>
            {
                if (myGen != gen || t.Result == null) return;
                var info = t.Result;
                wikiUrl = info.PageUrl;
                if (p.Entry == null && !string.IsNullOrEmpty(info.Extract))
                {
                    lblDesc.Text = info.Extract;
                    lblDescCredit.Text = "説明: Wikipedia（CC BY-SA）";
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
            if (p.Photos.Count == 0) LoadAutoImage(p, myGen);
        }

        // ------------------------------------------------------------ ギャラリー

        void BuildSites(Plant p)
        {
            // ボタンはサイトの一覧が変わったときだけ作り直す（押したときに表示中の植物で調べる）
            var key = string.Join("\n", settings.Sites.Select(x => x.Name + "\t" + x.Url));
            if (key != sitesKey)
            {
                sitesKey = key;
                foreach (Control c in siteButtons.Controls.Cast<Control>().ToList()) { siteButtons.Controls.Remove(c); c.Dispose(); }
                foreach (var site in settings.Sites)
                {
                    var b = Ui.Button(site.Name);
                    b.Margin = new Padding(0, 0, 6, 6);
                    var isWiki = site.Url.Contains("wikipedia.org/wiki/{wiki}");
                    var st = site;
                    b.Click += (s, e) => { if (plant != null) Ui.OpenUrl(isWiki && wikiUrl != null ? wikiUrl : st.For(plant)); };
                    tips.SetToolTip(b, "この植物を" + site.Name + "で調べる");
                    siteButtons.Controls.Add(b);
                }
            }
            lblSites.Visible = siteButtons.Visible = settings.Sites.Count > 0;
        }

        /// <summary>写真の撮影年月の見出し（年月で分けるとき）</summary>
        public static string MonthTitle(DateTime d) => d == DateTime.MinValue ? "撮影日不明" : d.ToString("yyyy年M月");

        void BuildGallery()
        {
            var p = plant;
            var myGen = gen;
            gallery.SuspendLayout();
            foreach (Control c in gallery.Controls.Cast<Control>().ToList()) { gallery.Controls.Remove(c); c.Dispose(); }
            lblGallery.Text = p.Photos.Count == 0 ? "写真" : "写真  " + p.Photos.Count + " 枚";
            btnCompare.Visible = p.Photos.Count >= 2;

            PhotoTile Tile(int index, DateTime date)
            {
                var cap = settings.GalleryByMonth ? (date == DateTime.MinValue ? "" : date.ToString("M/d")) : (date == DateTime.MinValue ? "" : date.ToString("yyyy/MM/dd"));
                var bloom = p.BloomPhotos.Contains(p.Photos[index]) ? "✿ " : "";
                var tile = new PhotoTile(84) { IsCover = index == 0, Caption = bloom + (index == 0 ? ("表紙 " + cap).Trim() : cap) };
                tile.Click += (s, e) => OpenViewer(index);
                tile.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) PhotoMenu(index).Show(tile, e.Location); };
                tips.SetToolTip(tile, "クリックで大きく表示・右クリックで表紙にする／撮影月を変える／削除");
                var path = Store.PhotoPath(p.Photos[index]);
                Task.Run(() => Images.Thumb(path, 200)).ContinueWith(t =>
                {
                    if (myGen != gen || tile.IsDisposed) { t.Result?.Dispose(); return; }
                    tile.Image = t.Result;
                    tile.Invalidate();
                }, TaskScheduler.FromCurrentSynchronizationContext());
                return tile;
            }

            var dates = p.Photos.Select(Store.PhotoDate).ToList();
            var add = new PhotoTile(84) { IsAdd = true, Caption = "追加" };
            add.Click += (s, e) => AddPhotosDialog();
            tips.SetToolTip(add, "写真を追加（ファイルを選ぶ・ドロップ・Ctrl+V で貼り付け）");

            if (!settings.GalleryByMonth || p.Photos.Count == 0)
            {
                for (var i = 0; i < p.Photos.Count; i++) gallery.Controls.Add(Tile(i, dates[i]));
                gallery.Controls.Add(add);
            }
            else
            {
                // 新しい月から順に、月の中は撮影日の順
                var groups = Enumerable.Range(0, p.Photos.Count)
                    .GroupBy(i => dates[i] == DateTime.MinValue ? DateTime.MinValue : new DateTime(dates[i].Year, dates[i].Month, 1))
                    .OrderByDescending(g => g.Key);
                var first = true;
                foreach (var g in groups)
                {
                    var head = new Label
                    {
                        Text = MonthTitle(g.Key) + "  " + g.Count() + " 枚",
                        AutoSize = false, Height = 26, Width = Math.Max(100, gallery.Width - 6),
                        Font = Ui.F(9f, FontStyle.Bold), ForeColor = Theme.P.Sub, TextAlign = ContentAlignment.BottomLeft,
                        Margin = new Padding(2, first ? 0 : 6, 3, 2),
                    };
                    first = false;
                    gallery.Controls.Add(head);
                    gallery.SetFlowBreak(head, true);
                    Control last = null;
                    foreach (var i in g.OrderBy(i => dates[i])) { last = Tile(i, dates[i]); gallery.Controls.Add(last); }
                    if (last != null) gallery.SetFlowBreak(last, true);
                }
                gallery.Controls.Add(add);
            }
            gallery.ResumeLayout(true);
        }

        ContextMenuStrip PhotoMenu(int index)
        {
            var m = new ContextMenuStrip();
            m.Items.Add("大きく表示", null, (s, e) => OpenViewer(index));
            m.Items.Add("表紙にする", null, (s, e) => SetCover(index)).Enabled = index > 0;
            m.Items.Add("撮影月を変える…", null, (s, e) => ChangeMonth(index));
            var isBloom = plant.BloomPhotos.Contains(plant.Photos[index]);
            m.Items.Add(new ToolStripMenuItem("✿ 開花の写真", null, (s, e) => ToggleBloom(index)) { Checked = isBloom, ToolTipText = "花が咲いている写真に印を付けます（わたしの庭で咲いた月に入ります）" });
            if (plant.Photos.Count >= 2) m.Items.Add("この写真で成長を比べる…", null, (s, e) => Compare(index));
            var byMonth = new ToolStripMenuItem("年月ごとに分けて表示") { Checked = settings.GalleryByMonth };
            byMonth.Click += (s, e) => { settings.GalleryByMonth = !settings.GalleryByMonth; settings.Save(); BuildGallery(); Relayout(); };
            m.Items.Add(byMonth);
            m.Items.Add("ファイルの場所を開く", null, (s, e) =>
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + Store.PhotoPath(plant.Photos[index]) + "\""); } catch { }
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("この写真を削除", null, (s, e) => DeletePhoto(index));
            Theme.Apply(m);
            return m;
        }

        void ChangeMonth(int index)
        {
            if (plant == null || index < 0 || index >= plant.Photos.Count) return;
            var d = Store.PhotoDate(plant.Photos[index]);
            using (var f = new Form())
            {
                Ui.Setup(f, "撮影月を変える", new Size(340, 170));
                var pick = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy年 M月", ShowUpDown = true, Width = 160, Location = new Point(20, 24),
                    Value = d == DateTime.MinValue || d.Year < 1900 ? DateTime.Today : d };
                f.Controls.Add(pick);
                var ok = Ui.Button("変える", true); ok.DialogResult = DialogResult.OK;
                var cancel = Ui.Button("キャンセル"); cancel.DialogResult = DialogResult.Cancel;
                f.AcceptButton = ok; f.CancelButton = cancel;
                f.Controls.Add(Ui.ButtonRow(cancel, ok));
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    var oldRel = plant.Photos[index];
                    var newRel = Store.SetPhotoMonth(oldRel, pick.Value.Year, pick.Value.Month);
                    plant.Photos[index] = newRel;
                    var bi = plant.BloomPhotos.IndexOf(oldRel);
                    if (bi >= 0) plant.BloomPhotos[bi] = newRel;
                }
                catch (Exception ex) { MessageBox.Show(this, "変えられませんでした: " + ex.Message, "撮影月"); return; }
            }
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        public void SetCover(int index)
        {
            if (plant == null || index <= 0 || index >= plant.Photos.Count) return;
            var rel = plant.Photos[index];
            plant.Photos.RemoveAt(index);
            plant.Photos.Insert(0, rel);
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        public void DeletePhoto(int index)
        {
            if (plant == null || index < 0 || index >= plant.Photos.Count) return;
            if (MessageBox.Show(this, "この写真を削除しますか？（アプリに取り込んだ写真のコピーを消します。元の写真は消えません）", "写真の削除",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Store.DeletePhoto(plant.Photos[index]);
            plant.BloomPhotos.Remove(plant.Photos[index]);
            plant.Photos.RemoveAt(index);
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        void OpenViewer(int index)
        {
            if (plant == null) return;
            if (plant.Photos.Count == 0) { AddPhotosDialog(); return; }
            using (var f = new PhotoViewerForm(plant, index))
            {
                f.Changed += () => Changed?.Invoke(plant);
                f.ShowDialog(FindForm());
            }
            ShowPlant(plant);
        }

        public void AddPhotosDialog()
        {
            if (plant == null) return;
            using (var d = new OpenFileDialog { Multiselect = true, Title = "「" + plant.DisplayName + "」の写真を選ぶ", Filter = "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|すべてのファイル|*.*" })
                if (d.ShowDialog(FindForm()) == DialogResult.OK) AddPhotos(d.FileNames);
        }

        public void AddPhotos(IEnumerable<string> files)
        {
            if (plant == null) return;
            var added = 0;
            // 撮影日の古い順に並べて追加する
            foreach (var f in files.Where(Images.IsImage).OrderBy(Images.TakenAt))
            {
                try { plant.Photos.Add(Store.ImportPhoto(plant, f)); added++; } catch { }
            }
            if (added == 0) return;
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        public void AddPhoto(Image img)
        {
            if (plant == null || img == null) return;
            try { plant.Photos.Add(Store.SavePhoto(plant, img)); } catch { return; }
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        // ------------------------------------------------------------ 手入れ・開花・状態

        void ToggleBloom(int index)
        {
            var rel = plant.Photos[index];
            if (!plant.BloomPhotos.Remove(rel)) plant.BloomPhotos.Add(rel);
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        public void AddBloom(DateTime d)
        {
            if (plant == null) return;
            var k = d.ToString("yyyy-MM-dd");
            if (!plant.Blooms.Contains(k)) plant.Blooms.Add(k);
            Changed?.Invoke(plant);
            ShowPlant(plant);
        }

        public void QuickLog(string kind)
        {
            if (plant == null) return;
            if (!plant.Logs.Any(l => l.Kind == kind && l.When == DateTime.Today)) plant.AddLog(kind, DateTime.Today);
            Changed?.Invoke(plant);
            BuildLogs();
            BuildTasks();
            Relayout();
        }

        public void LogDialog(string kind = "剪定")
        {
            if (plant == null) return;
            using (var f = new CareLogForm("「" + plant.DisplayName + "」の手入れを記録", kind))
            {
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                plant.Logs.Add(f.Result);
            }
            Changed?.Invoke(plant);
            BuildLogs();
            BuildTasks();
            Relayout();
        }

        void BuildLogs()
        {
            var p = plant;
            foreach (Control c in logList.Controls.Cast<Control>().ToList()) { logList.Controls.Remove(c); c.Dispose(); }
            var parts = new List<string>();
            foreach (var k in new[] { "水やり", "肥料" })
            {
                var l = p.LastLog(k);
                parts.Add(k + ": " + (l == null ? "記録なし" : CareLog.Ago(l.When)));
            }
            var bloom = p.BloomDates().LastOrDefault();
            if (bloom != DateTime.MinValue) parts.Add("最後に咲いた日: " + bloom.ToString("yyyy/M/d"));
            lblCareSummary.Text = string.Join("   ·   ", parts);
            lblCareSummary.ForeColor = Theme.P.Sub;
            var items = p.Logs.Select(l => (date: l.When, text: l.Kind + (l.Note != "" ? "  " + l.Note : ""), log: l, bloom: (string)null))
                .Concat(p.Blooms.Select(b => (date: DateTime.TryParse(b, out var d) ? d : DateTime.MinValue, text: "✿ 咲いた", log: (CareLog)null, bloom: b)))
                .OrderByDescending(x => x.date).Take(8).ToList();
            foreach (var x in items)
            {
                var l = new Label { Text = x.date.ToString("yyyy/M/d") + "   " + x.text, AutoSize = true, Margin = new Padding(2, 1, 3, 1), ForeColor = Theme.P.Text, Cursor = Cursors.Hand };
                var menu = new ContextMenuStrip();
                var log = x.log; var bl = x.bloom;
                menu.Items.Add("この記録を消す", null, (s, e) =>
                {
                    if (log != null) plant.Logs.Remove(log); else plant.Blooms.Remove(bl);
                    Changed?.Invoke(plant);
                    ShowPlant(plant);
                });
                menu.Opening += (s, e) => Theme.Apply(menu);
                l.ContextMenuStrip = menu;
                tips.SetToolTip(l, "右クリックで消せます");
                logList.Controls.Add(l);
            }
            if (p.Logs.Count + p.Blooms.Count > items.Count)
                logList.Controls.Add(new Label { Text = "ほか " + (p.Logs.Count + p.Blooms.Count - items.Count) + " 件", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(2, 1, 3, 1) });
        }

        void BuildTasks()
        {
            var p = plant;
            taskPool.Begin();
            try { FillTasks(p); } finally { taskPool.End(); }
        }

        void FillTasks(Plant p)
        {
            var now = DateTime.Today;
            if (!p.Alive)
            {
                taskPool.Next(p.Status + "植物なので、作業は出しません", null, Theme.P.Sub, new Padding(2, 0, 3, 4));
                return;
            }
            var tasks = Calendar.For(p, settings)
                .OrderBy(t => t.Months.Select(m => (m - now.Month + 12) % 12).DefaultIfEmpty(99).Min()).ToList();
            if (tasks.Count == 0)
            {
                taskPool.Next("図鑑に作業の時期がありません", null, Theme.P.Sub, new Padding(2, 0, 3, 4));
                return;
            }
            foreach (var t in tasks)
            {
                var thisMonth = t.Months.Contains(now.Month);
                var done = thisMonth && Calendar.Done(p, t, now.Year, now.Month);
                var head = taskPool.Next((thisMonth ? (done ? "✓ 今月済み  " : "● 今月  ") : "") + Catalog.Months(t.Months) + "  " + t.Kind,
                    Ui.F(9f, FontStyle.Bold), thisMonth ? (done ? Theme.P.Sub : Theme.P.Accent) : Theme.P.Text, new Padding(2, 6, 3, 0));
                if (thisMonth && !done)
                {
                    var kind = t.Kind;
                    head.Cursor = Cursors.Hand;
                    head.Tag = (Action)(() => QuickLog(kind));
                    tips.SetToolTip(head, "クリックで「" + t.Kind + "」を今日の記録に入れます");
                }
                taskPool.Next(t.Text, null, Theme.P.Sub, new Padding(2, 0, 3, 2));
            }
        }

        public void ChangeStatus(string preset)
        {
            if (plant == null) return;
            using (var f = new StatusForm(plant, preset))
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
            Changed?.Invoke(plant);
            ListChanged?.Invoke(plant);
            ShowPlant(plant);
        }

        public void Compare(int? index)
        {
            if (plant == null || plant.Photos.Count < 2) return;
            var f = new CompareForm(plant, index);
            f.Show(FindForm());
        }

        /// <summary>クリップボードの画像（またはコピーしたファイル）を追加する。追加したら true</summary>
        public bool PasteFromClipboard()
        {
            if (plant == null) return false;
            try
            {
                if (Clipboard.ContainsImage()) { AddPhoto(Clipboard.GetImage()); return true; }
                if (Clipboard.ContainsFileDropList())
                {
                    var files = Clipboard.GetFileDropList().Cast<string>().Where(Images.IsImage).ToList();
                    if (files.Count > 0) { AddPhotos(files); return true; }
                }
            }
            catch { }
            return false;
        }
    }
}
