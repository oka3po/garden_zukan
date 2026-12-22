using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>成長の比べ表示（同じ植物の写真 2 枚を左右に並べる）</summary>
    public class CompareForm : Form
    {
        readonly Plant plant;
        readonly List<int> order;       // 撮影日の順の写真の番号
        readonly Side left, right;

        class Side
        {
            public ComboBox Combo;
            public PictureBox Pic;
            public Label Caption;
            public int Pos = -1;
        }

        public CompareForm(Plant plant, int? rightIndex = null)
        {
            this.plant = plant;
            Ui.Setup(this, "成長を比べる — " + plant.DisplayName, new Size(1240, 760));
            ShowInTaskbar = true;
            MinimumSize = new Size(800, 500);
            order = Enumerable.Range(0, plant.Photos.Count).OrderBy(i => Store.PhotoDate(plant.Photos[i])).ToList();

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(10) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            left = MakeSide(table, 0);
            right = MakeSide(table, 1);
            Controls.Add(table);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(12, 6, 12, 10) };
            var yearAgo = Ui.Button("1 年前と比べる");
            yearAgo.Click += (s, e) => { SetPos(left, ClosestTo(Date(right.Pos).AddYears(-1))); };
            var first = Ui.Button("いちばん古い写真と比べる");
            first.Click += (s, e) => SetPos(left, 0);
            var close = Ui.Button("閉じる", true);
            close.Click += (s, e) => Close();
            CancelButton = close;
            bar.Controls.AddRange(new Control[] { yearAgo, first, new Label { Text = "← → で右の写真を送る", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(14, 9, 14, 0) }, close });
            Controls.Add(bar);

            var r = rightIndex.HasValue ? order.IndexOf(rightIndex.Value) : order.Count - 1;
            SetPos(right, Math.Max(0, r));
            var l = ClosestTo(Date(right.Pos).AddYears(-1));
            if (l == right.Pos) l = 0;
            SetPos(left, l);
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Right) { SetPos(right, Math.Min(order.Count - 1, right.Pos + 1)); e.Handled = true; }
                if (e.KeyCode == Keys.Left) { SetPos(right, Math.Max(0, right.Pos - 1)); e.Handled = true; }
            };
            FormClosed += (s, e) => { left.Pic.Image?.Dispose(); right.Pic.Image?.Dispose(); };
        }

        DateTime Date(int pos) => pos < 0 ? DateTime.Today : Store.PhotoDate(plant.Photos[order[pos]]);

        int ClosestTo(DateTime d) => order.Count == 0 ? -1 :
            Enumerable.Range(0, order.Count).OrderBy(i => Math.Abs((Date(i) - d).TotalDays)).First();

        Side MakeSide(TableLayoutPanel table, int col)
        {
            var side = new Side();
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Margin = new Padding(col == 0 ? 0 : 6, 0, col == 0 ? 6 : 0, 0) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            side.Combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Font = Ui.F(11f) };
            for (var i = 0; i < order.Count; i++)
            {
                var rel = plant.Photos[order[i]];
                var d = Store.PhotoDate(rel);
                side.Combo.Items.Add((d == DateTime.MinValue ? "撮影日不明" : d.ToString("yyyy年M月d日")) + (plant.BloomPhotos.Contains(rel) ? "  ✿ 開花" : ""));
            }
            side.Combo.SelectedIndexChanged += (s, e) => { if (side.Combo.SelectedIndex != side.Pos) SetPos(side, side.Combo.SelectedIndex); };
            side.Pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 6, 0, 4) };
            Theme.SetRole(side.Pic, Role.Image);
            side.Caption = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Font = Ui.F(10f) };
            p.Controls.Add(side.Combo, 0, 0);
            p.Controls.Add(side.Pic, 0, 1);
            p.Controls.Add(side.Caption, 0, 2);
            table.Controls.Add(p, col, 0);
            return side;
        }

        void SetPos(Side side, int pos)
        {
            if (pos < 0 || pos >= order.Count) return;
            side.Pos = pos;
            if (side.Combo.SelectedIndex != pos) side.Combo.SelectedIndex = pos;
            var path = Store.PhotoPath(plant.Photos[order[pos]]);
            Task.Run(() => Images.Load(path)).ContinueWith(t =>
            {
                if (IsDisposed || side.Pos != pos) { t.Result?.Dispose(); return; }
                var old = side.Pic.Image;
                side.Pic.Image = t.Result;
                old?.Dispose();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            var other = side == left ? right : left;
            UpdateCaptions();
            if (other.Pos >= 0) UpdateCaptions();
        }

        void UpdateCaptions()
        {
            foreach (var s in new[] { left, right })
            {
                if (s == null || s.Pos < 0) continue;
                var d = Date(s.Pos);
                s.Caption.Text = d == DateTime.MinValue ? "" : d.ToString("yyyy/M/d") + "（" + CareLog.Ago(d) + "）";
            }
            if (left != null && right != null && left.Pos >= 0 && right.Pos >= 0)
            {
                var days = (Date(right.Pos) - Date(left.Pos)).Days;
                if (days != 0) right.Caption.Text += "   左の写真から " + Span(Math.Abs(days)) + (days > 0 ? "後" : "前");
            }
        }

        static string Span(int days)
        {
            if (days >= 365) { var y = days / 365; var m = (days % 365) / 30; return y + " 年" + (m > 0 ? " " + m + " か月" : ""); }
            if (days >= 30) return days / 30 + " か月";
            return days + " 日";
        }
    }

    /// <summary>写真フォルダの写真を、撮影場所（GPS）と撮影時刻で植物に振り分ける</summary>
    public class PhotoSortForm : Form
    {
        readonly List<Plant> plants;
        readonly DataGridView grid;
        readonly Label lblInfo;
        readonly DateTimePicker dtFrom;
        readonly List<(int id, string name)> choices = new List<(int, string)>();
        List<string> files = new List<string>();
        int loadGen;

        /// <summary>振り分けた結果（写真と植物）</summary>
        public List<(string file, Plant plant)> Result = new List<(string, Plant)>();

        public PhotoSortForm(List<Plant> plants)
        {
            this.plants = plants.Where(p => p.Alive).OrderBy(p => p.DisplayName, StringComparer.Create(new System.Globalization.CultureInfo("ja-JP"), true)).ToList();
            Ui.Setup(this, "写真を自動で振り分ける（撮影日・位置）", new Size(1000, 720));
            var head = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(14, 10, 14, 4) };
            var note = Ui.Note("スマホの写真フォルダなどを選ぶと、撮影した場所（GPS）がギャラリーの写真に近いものから植物の候補を出します。" +
                "位置がわからない写真は、前後 2 分以内に撮った写真と同じ植物にします。候補は表で直せます。\n" +
                "位置で振り分けるには、植物ごとに 1 枚以上、スマホで撮った（位置情報付きの）写真をギャラリーに入れておいてください。");
            note.MaximumSize = new Size(960, 0);
            head.Controls.Add(note);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
            var btnFolder = Ui.Button("フォルダを選ぶ…", true); btnFolder.Margin = new Padding(0, 0, 6, 0);
            var btnFiles = Ui.Button("写真を選ぶ…");
            row.Controls.Add(btnFolder);
            row.Controls.Add(btnFiles);
            row.Controls.Add(new Label { Text = "この日より後に撮った写真", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(18, 8, 6, 0) });
            dtFrom = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 130, Value = DateTime.Today.AddDays(-30), Margin = new Padding(0, 3, 0, 0) };
            dtFrom.ValueChanged += (s, e) => Reload();
            row.Controls.Add(dtFrom);
            head.Controls.Add(row);
            lblInfo = Ui.Note("");
            head.Controls.Add(lblInfo);

            choices.Add((-1, "（入れない）"));
            for (var i = 0; i < this.plants.Count; i++) choices.Add((i, this.plants[i].DisplayName));
            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoGenerateColumns = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, EditMode = DataGridViewEditMode.EditOnEnter,
            };
            grid.RowTemplate.Height = 84;
            grid.Columns.Add(new DataGridViewImageColumn { HeaderText = "写真", Width = 110, Name = "img", ImageLayout = DataGridViewImageCellLayout.Zoom });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "撮影日時", Width = 140, Name = "date", ReadOnly = true });
            var cc = new DataGridViewComboBoxColumn { HeaderText = "入れる植物", Width = 300, Name = "plant", FlatStyle = FlatStyle.Flat, DisplayMember = "Name", ValueMember = "Id" };
            cc.DataSource = choices.Select(c => new Choice { Id = c.id, Name = c.name }).ToList();
            grid.Columns.Add(cc);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "理由", Width = 150, Name = "why", ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ファイル", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, Name = "file", ReadOnly = true });
            grid.DataError += (s, e) => e.ThrowException = false;
            grid.CellValueChanged += (s, e) => UpdateCount();
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };

            btnFolder.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "写真のフォルダ（中のフォルダも探します）" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        files = Directory.EnumerateFiles(d.SelectedPath, "*.*", SearchOption.AllDirectories).Where(Images.IsImage).ToList();
                    }
                    catch (Exception ex) { MessageBox.Show(this, "読めませんでした: " + ex.Message, Text); return; }
                    Reload();
                }
            };
            btnFiles.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Filter = "画像|*.jpg;*.jpeg;*.png;*.heic;*.webp|すべてのファイル|*.*" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    files = d.FileNames.ToList();
                    dtFrom.Value = files.Select(Images.TakenAt).DefaultIfEmpty(DateTime.Today).Min().Date.AddDays(-1);
                    Reload();
                }
            };

            var ok = Ui.Button("ギャラリーに入れる", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                grid.EndEdit();
                foreach (DataGridViewRow r in grid.Rows)
                    if (r.Cells["plant"].Value is int id && id >= 0) Result.Add(((string)r.Tag, this.plants[id]));
                DialogResult = DialogResult.OK;
            };
            Controls.Add(grid);
            Controls.Add(head);
            Controls.Add(Ui.ButtonRow(cancel, ok));
            FormClosed += (s, e) => { loadGen++; foreach (DataGridViewRow r in grid.Rows) (r.Cells["img"].Value as Image)?.Dispose(); };
        }

        class Choice { public int Id { get; set; } public string Name { get; set; } }

        void Reload()
        {
            var gen = ++loadGen;
            foreach (DataGridViewRow r in grid.Rows) (r.Cells["img"].Value as Image)?.Dispose();
            grid.Rows.Clear();
            if (files.Count == 0) return;
            var from = dtFrom.Value.Date;
            lblInfo.Text = "写真を調べています…";
            UseWaitCursor = true;
            var all = files;
            Task.Run(() =>
            {
                var picked = all.Where(f => Images.TakenAt(f) >= from).Take(400).ToList();
                return PhotoPlace.Suggest(picked, plants);
            }).ContinueWith(t =>
            {
                UseWaitCursor = false;
                if (gen != loadGen || IsDisposed) return;
                var list = t.Result;
                foreach (var g in list)
                {
                    var id = g.Plant == null ? -1 : plants.IndexOf(g.Plant);
                    var i = grid.Rows.Add(null, g.Taken.ToString("yyyy/MM/dd HH:mm"), id, g.Reason + (g.Gps.HasValue ? "" : (g.Reason == "" ? "位置情報なし" : "")), g.File);
                    grid.Rows[i].Tag = g.File;
                    var row = grid.Rows[i];
                    var file = g.File;
                    Task.Run(() => (Image)Images.Thumb(file, 160)).ContinueWith(tt =>
                    {
                        if (gen != loadGen || IsDisposed || row.Index < 0) { tt.Result?.Dispose(); return; }
                        row.Cells["img"].Value = tt.Result;
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                }
                lblInfo.Text = list.Count + " 枚（" + from.ToString("yyyy/M/d") + " より後）" + (list.Count >= 400 ? "。多いので最初の 400 枚だけ出しています" : "");
                UpdateCount();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void UpdateCount()
        {
            var n = grid.Rows.Cast<DataGridViewRow>().Count(r => r.Cells["plant"].Value is int id && id >= 0);
            Text = "写真を自動で振り分ける（撮影日・位置）" + (grid.Rows.Count > 0 ? " — " + n + " 枚を入れます" : "");
        }
    }

    /// <summary>庭マップ（庭の写真や見取り図の上に、植物のピンを置く）</summary>
    public class MapForm : Form
    {
        readonly List<Plant> plants;
        readonly Settings settings;
        readonly ListBox lst;
        readonly TextBox txtFilter;
        readonly MapCanvas canvas;
        readonly CheckBox chkLabels;
        readonly ComboBox cmbMap;
        readonly Button btnRename, btnDelete, btnImage, btnUndo;
        readonly Swatch btnColor;
        readonly Segmented segTool;
        readonly TrackBar trkPlant;
        readonly Label lblZoom, lblPlantSize;
        static readonly string[] ToolKeys = { MapCanvas.PlantTool, MapShape.Line, MapShape.Curve, MapShape.Pen, MapShape.Rect, MapShape.Ellipse, MapShape.Text };
        GardenMap map;   // いま開いているマップ

        public event Action<Plant> Changed;
        public event Action<Plant> PlantClicked;
        public event Action MapsChanged;

        public MapForm(List<Plant> plants, Settings settings)
        {
            this.plants = plants;
            this.settings = settings;
            Ui.Setup(this, "庭マップ", new Size(1280, 820));
            ShowInTaskbar = true;
            MinimumSize = new Size(900, 560);

            var left = new TableLayoutPanel { Dock = DockStyle.Left, Width = 290, RowCount = 3, ColumnCount = 1, Padding = new Padding(12, 10, 6, 10) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Theme.SetRole(left, Role.Panel);
            var note = Ui.Note("植物を選んでから地図をクリックすると、そこに置きます（花壇などの図形の上にも置けます）。ドラッグで動かせます。右クリックで大きさ・外す。Esc で選ぶのをやめる。\n" +
                "写真で表示しているときは、置く前に Shift+ホイールで大きさを変えられます。ホイールで地図の拡大・縮小。\n● このマップにある  ◐ 別のマップにある  ○ まだ置いていない");
            note.MaximumSize = new Size(265, 0);
            txtFilter = new TextBox { Dock = DockStyle.Top, Margin = new Padding(3, 4, 3, 6) };
            Ui.SetCue(txtFilter, "絞り込み");
            txtFilter.TextChanged += (s, e) => FillList();
            lst = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = Ui.F(10f), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26 };
            lst.DrawItem += DrawItem;
            lst.SelectedIndexChanged += (s, e) =>
            {
                canvas.Selected = lst.SelectedItem as Plant;
                // 植物を選んだら「植物・選ぶ」に戻す（置けるように）
                if (canvas.Selected != null && segTool.Selected != 0) segTool.Selected = 0;
                SyncPlantSize();
                canvas.Invalidate();
            };
            left.Controls.Add(note, 0, 0);
            left.Controls.Add(txtFilter, 0, 1);
            left.Controls.Add(lst, 0, 2);

            canvas = new MapCanvas(settings) { Dock = DockStyle.Fill };
            canvas.Plants = plants;
            canvas.Placed += p => { if (p.OnMap && map != null) p.MapId = map.Id; FillList(); Changed?.Invoke(p); };
            canvas.PinClicked += p => { Select(p); };
            canvas.PinOpen += p => PlantClicked?.Invoke(p);
            canvas.PinResized += p => { SyncPlantSize(); Changed?.Invoke(p); };
            canvas.ShapesChanged += () => { settings.Save(); btnUndo.Enabled = canvas.CanUndo; };
            canvas.ShapeSelected += () => btnUndo.Enabled = canvas.CanUndo;
            canvas.PlantCleared += () => lst.ClearSelected();
            canvas.ZoomChanged += () => lblZoom.Text = (int)Math.Round(canvas.Zoom * 100) + "%";

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 8, 10, 6) };
            cmbMap = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Font = Ui.F(10.5f, FontStyle.Bold), Margin = new Padding(0, 2, 6, 0) };
            cmbMap.SelectedIndexChanged += (s, e) => ShowMap(cmbMap.SelectedItem as GardenMap);
            var btnAdd = Ui.Button("＋ マップを追加…"); btnAdd.Margin = new Padding(0, 0, 6, 0);
            btnAdd.Click += (s, e) => AddMap();
            btnRename = Ui.Button("名前を変える…"); btnRename.Margin = new Padding(0, 0, 6, 0);
            btnRename.Click += (s, e) => RenameMap();
            btnDelete = Ui.Button("削除…"); btnDelete.Margin = new Padding(0, 0, 18, 0);
            btnDelete.Click += (s, e) => DeleteMap();
            btnImage = Ui.Button("地図の画像を選ぶ…", true); btnImage.Margin = new Padding(0, 0, 6, 0);
            btnImage.Click += (s, e) => ChooseImage();
            bar.Controls.AddRange(new Control[] { cmbMap, btnAdd, btnRename, btnDelete, btnImage });

            Button Small(string text, int w) { var b = Ui.Button(text); b.MinimumSize = Size.Empty; b.AutoSize = false; b.Size = new Size(w, 30); return b; }
            // 描く道具
            var draw = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 0, 10, 6) };
            segTool = new Segmented
            {
                Items = new[] { "✋ 植物・選ぶ", "／ 線", "〜 曲線", "✎ 手書き", "□ 四角", "○ 円", "A 文字" },
                ToolTips = new[]
                {
                    "植物を置く・ピンや図形を選んで動かす（空いているところをドラッグすると地図が動きます）",
                    "ドラッグで直線", "クリックした点を通る曲線（ダブルクリック・Enter・右クリックで終わり）", "ドラッグで自由に描く",
                    "ドラッグで四角（Shift で正方形）", "ドラッグで円（Shift で真円）", "クリックしたところに文字を書く",
                },
                Margin = new Padding(0, 2, 12, 0),
            };
            segTool.SelectedChanged += (s, e) =>
            {
                canvas.FinishCurve();
                canvas.Tool = ToolKeys[Math.Max(0, segTool.Selected)];
                canvas.Focus();
            };
            draw.Controls.Add(segTool);
            Color[] palette =
            {
                Color.White, Color.FromArgb(40, 40, 40), Color.FromArgb(232, 76, 61), Color.FromArgb(243, 156, 18), Color.FromArgb(241, 196, 15),
                Color.FromArgb(76, 175, 80), Color.FromArgb(52, 152, 219), Color.FromArgb(141, 110, 99),
            };
            btnColor = new Swatch(canvas.PenColor, 28) { Current = true, Margin = new Padding(0, 3, 6, 0) };
            tips.SetToolTip(btnColor, "今の色（押すと好きな色を選べます）");
            void SetColor(Color c)
            {
                canvas.PenColor = c; btnColor.Color = c;
                if (canvas.SelectedShape != null) canvas.ApplyStyle();
            }
            btnColor.Click += (s, e) =>
            {
                using (var d = new ColorDialog { Color = canvas.PenColor, FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) SetColor(d.Color);
            };
            draw.Controls.Add(btnColor);
            foreach (var c in palette)
            {
                var sw = new Swatch(c, 20) { Margin = new Padding(0, 7, 3, 0) };
                sw.Click += (s, e) => SetColor(c);
                draw.Controls.Add(sw);
            }
            var widths = new[] { ("細い", 2.0), ("ふつう", 4.0), ("太い", 8.0), ("とても太い", 14.0) };
            var cmbWidth = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 96, Margin = new Padding(12, 3, 6, 0) };
            foreach (var w in widths) cmbWidth.Items.Add(w.Item1);
            cmbWidth.SelectedIndex = 1;
            cmbWidth.SelectedIndexChanged += (s, e) => { canvas.PenWidth = widths[cmbWidth.SelectedIndex].Item2; if (canvas.SelectedShape != null) canvas.ApplyStyle(); };
            tips.SetToolTip(cmbWidth, "線の太さ");
            var chkFill = new CheckBox { Text = "塗る", AutoSize = true, Margin = new Padding(4, 6, 6, 0) };
            chkFill.CheckedChanged += (s, e) => { canvas.PenFill = chkFill.Checked; if (canvas.SelectedShape != null) canvas.ApplyStyle(); };
            tips.SetToolTip(chkFill, "四角・円の中を色で塗る（少し透ける）");
            var sizes = new[] { ("文字 小", 14.0), ("文字 中", 20.0), ("文字 大", 30.0), ("文字 特大", 44.0) };
            var cmbText = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 92, Margin = new Padding(6, 3, 6, 0) };
            foreach (var t in sizes) cmbText.Items.Add(t.Item1);
            cmbText.SelectedIndex = 1;
            cmbText.SelectedIndexChanged += (s, e) => { canvas.TextSize = sizes[cmbText.SelectedIndex].Item2; if (canvas.SelectedShape?.Kind == MapShape.Text) canvas.ApplyStyle(); };
            btnUndo = Small("元に戻す", 84); btnUndo.Margin = new Padding(10, 0, 4, 0); btnUndo.Enabled = false;
            btnUndo.Click += (s, e) => { canvas.Undo(); btnUndo.Enabled = canvas.CanUndo; };
            tips.SetToolTip(btnUndo, "線・図形・文字の変更を 1 つ戻す (Ctrl+Z)");
            var btnDelShape = Small("図形を削除", 92); btnDelShape.Margin = new Padding(0, 0, 4, 0);
            btnDelShape.Click += (s, e) => canvas.DeleteShape();
            tips.SetToolTip(btnDelShape, "選んでいる線・図形・文字を消す (Delete)");
            draw.Controls.AddRange(new Control[] { cmbWidth, chkFill, cmbText, btnUndo, btnDelShape });

            // 表示
            var view = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 0, 10, 6) };
            var chkPhotos = new CheckBox { Text = "植物を写真で表示", AutoSize = true, Checked = settings.PinPhotos, Margin = new Padding(0, 8, 10, 0) };
            chkPhotos.CheckedChanged += (s, e) => { settings.PinPhotos = chkPhotos.Checked; settings.Save(); canvas.Invalidate(); };
            tips.SetToolTip(chkPhotos, "ピンの代わりに植物の写真を丸く表示します。写真は地図の拡大に合わせて大きくなります");
            chkLabels = new CheckBox { Text = "名前を出す", AutoSize = true, Checked = true, Margin = new Padding(0, 8, 10, 0) };
            chkLabels.CheckedChanged += (s, e) => { canvas.ShowLabels = chkLabels.Checked; canvas.Invalidate(); };
            var size = new TrackBar { Minimum = 4, Maximum = 30, Value = (int)Math.Round(Math.Max(0.4, Math.Min(3, settings.PinScale)) * 10), TickStyle = TickStyle.None, Width = 110, Margin = new Padding(2, 4, 8, 0) };
            size.ValueChanged += (s, e) => { settings.PinScale = size.Value / 10.0; canvas.Invalidate(); };
            tips.SetToolTip(size, "すべてのピン・写真の大きさ");
            lblPlantSize = new Label { Text = "選んだ植物の大きさ", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(8, 8, 0, 0) };
            trkPlant = new TrackBar { Minimum = 3, Maximum = 50, Value = 10, TickStyle = TickStyle.None, Width = 130, Margin = new Padding(2, 4, 8, 0), Enabled = false };
            trkPlant.ValueChanged += (s, e) => { if (lst.SelectedItem is Plant p && !syncing) canvas.ResizePin(p, trkPlant.Value / 10.0); };
            tips.SetToolTip(trkPlant, "選んだ植物の大きさ（地図の上で Shift+ホイールでも変えられます。置く前にも変えられます）");
            var btnOut = Small("－", 34); btnOut.Margin = new Padding(14, 0, 2, 0); btnOut.Click += (s, e) => canvas.ZoomBy(1 / 1.25f);
            lblZoom = new Label { Text = "100%", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(2, 8, 2, 0) };
            var btnIn = Small("＋", 34); btnIn.Margin = new Padding(2, 0, 2, 0); btnIn.Click += (s, e) => canvas.ZoomBy(1.25f);
            var btnFit = Small("全体", 52); btnFit.Margin = new Padding(2, 0, 2, 0); btnFit.Click += (s, e) => canvas.FitAll();
            tips.SetToolTip(btnFit, "地図の全体を表示（ホイールで拡大・縮小、空いているところのドラッグで移動）");
            view.Controls.AddRange(new Control[] { chkPhotos, chkLabels, new Label { Text = "ピン・写真の大きさ", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(4, 8, 0, 0) }, size,
                lblPlantSize, trkPlant, btnOut, lblZoom, btnIn, btnFit });

            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(canvas);
            right.Controls.Add(view);
            right.Controls.Add(draw);
            right.Controls.Add(bar);
            Controls.Add(right);
            Controls.Add(left);
            if (settings.Maps.Count == 0) { settings.Maps.Add(GardenMap.New("庭")); settings.Save(); }
            FillMaps(settings.Maps[0]);
            ActiveControl = canvas;   // 一覧に先に入ると、先頭の植物が選ばれてしまう（クリックで置いてしまう）
            FormClosed += (s, e) => { settings.Save(); canvas.Dispose(); };
        }

        readonly ToolTip tips = new ToolTip();
        bool syncing;

        void SyncPlantSize()
        {
            var p = lst.SelectedItem as Plant;
            syncing = true;
            trkPlant.Enabled = p != null;
            trkPlant.Value = Math.Max(trkPlant.Minimum, Math.Min(trkPlant.Maximum, (int)Math.Round((p?.MapSize ?? 1) * 10)));
            tips.SetToolTip(trkPlant, p == null ? "植物を選ぶと、その大きさを変えられます" : "「" + p.DisplayName + "」の大きさ（地図の上で Shift+ホイールでも変えられます。置く前にも変えられます）");
            syncing = false;
        }

        public void Select(Plant p)
        {
            // 別のマップに置いてある植物なら、そのマップを開く
            if (p.OnMap && map != null && p.MapId != map.Id)
            {
                var m = settings.Maps.FirstOrDefault(x => x.Id == p.MapId);
                if (m != null) cmbMap.SelectedItem = m;
            }
            if (!lst.Items.Contains(p)) { txtFilter.Text = ""; FillList(); }
            lst.SelectedItem = p;
        }

        void FillMaps(GardenMap select)
        {
            cmbMap.BeginUpdate();
            cmbMap.Items.Clear();
            foreach (var m in settings.Maps) cmbMap.Items.Add(m);
            cmbMap.EndUpdate();
            btnDelete.Enabled = settings.Maps.Count > 1;
            cmbMap.SelectedItem = select ?? settings.Maps.FirstOrDefault();
            if (cmbMap.SelectedItem == map) ShowMap(map);   // 名前だけ変えたときも表示を直す
        }

        void ShowMap(GardenMap m)
        {
            if (m == null) return;
            map = m;
            Text = "庭マップ: " + m.Name;
            canvas.Map = m;
            canvas.ClearUndo();
            btnUndo.Enabled = false;
            var path = m.ImagePath;
            canvas.SetImage(path != null && File.Exists(path) ? Images.Load(path) : null);
            FillList();
        }

        void AddMap()
        {
            var name = MapNameForm.Ask(this, "マップを追加", "", settings.Maps.Select(x => x.Name));
            if (name == null) return;
            var m = GardenMap.New(name);
            settings.Maps.Add(m);
            settings.Save();
            FillMaps(m);
            MapsChanged?.Invoke();
        }

        void RenameMap()
        {
            if (map == null) return;
            var name = MapNameForm.Ask(this, "マップの名前を変える", map.Name, settings.Maps.Where(x => x != map).Select(x => x.Name));
            if (name == null || name == map.Name) return;
            map.Name = name;
            settings.Save();
            FillMaps(map);
            MapsChanged?.Invoke();
        }

        void DeleteMap()
        {
            if (map == null || settings.Maps.Count <= 1) return;
            var on = plants.Count(p => p.IsOn(map));
            if (MessageBox.Show(this, "マップ「" + map.Name + "」を削除しますか？" + (on > 0 ? "\nこのマップに置いた " + on + " 個のピンも外れます（植物は消えません）。" : ""),
                "マップを削除", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            var old = map;
            foreach (var p in plants.Where(p => p.IsOn(old))) p.TakeOffMap();
            canvas.SetImage(null);
            try { if (old.ImagePath != null && File.Exists(old.ImagePath) && !settings.Maps.Any(x => x != old && x.Image == old.Image)) File.Delete(old.ImagePath); } catch { }
            settings.Maps.Remove(old);
            settings.Save();
            map = null;
            FillMaps(settings.Maps[0]);
            MapsChanged?.Invoke();
        }

        void FillList()
        {
            var sel = lst.SelectedItem;
            var q = Catalog.Normalize(txtFilter.Text);
            lst.BeginUpdate();
            lst.Items.Clear();
            var byName = StringComparer.Create(new System.Globalization.CultureInfo("ja-JP"), true);
            foreach (var p in plants.Where(p => p.Alive && (q == "" || Catalog.Normalize(p.DisplayName + p.Location + p.Genre).Contains(q)))
                .OrderBy(p => p.IsOn(map) ? 2 : p.OnMap ? 1 : 0).ThenBy(p => p.DisplayName, byName))
                lst.Items.Add(p);
            if (sel != null && lst.Items.Contains(sel)) lst.SelectedItem = sel;
            else lst.SelectedIndex = -1;   // 勝手に先頭を選ばない（クリックで置いてしまうので）
            lst.EndUpdate();
        }

        void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var p = (Plant)lst.Items[e.Index];
            var P = Theme.P;
            var sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Theme.Mix(P.Panel, P.Accent, 0.25) : lst.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var c = Ui.GenreColor(p.Genre, settings.Genres);
            var r = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + e.Bounds.Height / 2 - 5, 10, 10);
            var here = p.IsOn(map);
            if (here) using (var b = new SolidBrush(c)) e.Graphics.FillEllipse(b, r);
            else
            {
                if (p.OnMap) using (var b = new SolidBrush(c)) e.Graphics.FillPie(b, r, 90, 180);   // 別のマップにある: 半分
                using (var pen = new Pen(c, 1.5f)) e.Graphics.DrawEllipse(pen, r);
            }
            var other = p.OnMap && !here ? settings.Maps.FirstOrDefault(x => x.Id == p.MapId)?.Name : null;
            var tr = new Rectangle(e.Bounds.X + 26, e.Bounds.Y, e.Bounds.Width - 30, e.Bounds.Height);
            if (other != null)
            {
                var w = TextRenderer.MeasureText(other, Ui.F(8f), Size.Empty, TextFormatFlags.NoPadding).Width + 4;
                TextRenderer.DrawText(e.Graphics, other, Ui.F(8f), new Rectangle(tr.Right - w, tr.Y, w, tr.Height), P.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                tr.Width -= w + 4;
            }
            TextRenderer.DrawText(e.Graphics, p.DisplayName, lst.Font, tr,
                here ? P.Text : P.Sub, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void ChooseImage()
        {
            using (var d = new OpenFileDialog { Filter = "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif", Title = "庭の写真・見取り図を選ぶ" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (map == null) return;
                    Directory.CreateDirectory(Store.Dir);
                    var name = "map_" + map.Id + Path.GetExtension(d.FileName).ToLowerInvariant();
                    var old = map.ImagePath;
                    canvas.SetImage(null);
                    if (old != null && File.Exists(old) && !settings.Maps.Any(x => x != map && x.Image == map.Image)) File.Delete(old);
                    File.Copy(d.FileName, Path.Combine(Store.Dir, name), true);
                    map.Image = name;
                    settings.Save();
                    canvas.SetImage(Images.Load(map.ImagePath));
                }
                catch (Exception ex) { MessageBox.Show(this, "読めませんでした: " + ex.Message, Text); }
            }
        }
    }

    /// <summary>庭マップの名前を聞く（よく使う名前を押して入れられる）</summary>
    public class MapNameForm : Form
    {
        static readonly string[] Suggestions = { "南側", "北側", "東側", "西側", "玄関", "裏庭", "ベランダ", "駐車場", "花壇", "鉢置き場" };
        readonly TextBox txt;

        MapNameForm(string title, string current, IEnumerable<string> taken)
        {
            Ui.Setup(this, title, new Size(460, 260));
            var used = new HashSet<string>(taken);
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 14, 18, 4) };
            panel.Controls.Add(new Label { Text = "マップの名前（自由に入れられます）", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 0, 3, 4) });
            txt = new TextBox { Text = current, Dock = DockStyle.Top, Font = Ui.F(11f) };
            panel.Controls.Add(txt);
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0, 10, 0, 0) };
            foreach (var sname in Suggestions.Where(x => !used.Contains(x)))
            {
                var c = new Chip(sname) { Cursor = Cursors.Hand };
                c.Click += (s, e) => { txt.Text = sname; txt.SelectAll(); txt.Focus(); };
                row.Controls.Add(c);
            }
            panel.Controls.Add(row);
            var ok = Ui.Button("OK", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) =>
            {
                var n = txt.Text.Trim();
                if (n == "") { txt.Focus(); return; }
                if (used.Contains(n)) { MessageBox.Show(this, "「" + n + "」という名前のマップはもうあります。", Text); return; }
                DialogResult = DialogResult.OK;
            };
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(panel);
            Controls.Add(Ui.ButtonRow(cancel, ok));
            Shown += (s, e) => { txt.Focus(); txt.SelectAll(); };
        }

        /// <summary>名前を聞く（キャンセルなら null）</summary>
        public static string Ask(IWin32Window owner, string title, string current, IEnumerable<string> taken)
        {
            using (var f = new MapNameForm(title, current, taken))
            {
                Theme.Apply(f);
                return f.ShowDialog(owner) == DialogResult.OK ? f.txt.Text.Trim() : null;
            }
        }
    }
}
