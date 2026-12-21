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
        readonly Button btnRename, btnDelete, btnImage;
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
            var note = Ui.Note("植物を選んでから地図をクリックすると、そこにピンを置きます。ピンはドラッグで動かせます。右クリックで外せます。\n● このマップにある  ◐ 別のマップにある  ○ まだ置いていない");
            note.MaximumSize = new Size(265, 0);
            txtFilter = new TextBox { Dock = DockStyle.Top, Margin = new Padding(3, 4, 3, 6) };
            Ui.SetCue(txtFilter, "絞り込み");
            txtFilter.TextChanged += (s, e) => FillList();
            lst = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = Ui.F(10f), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26 };
            lst.DrawItem += DrawItem;
            lst.SelectedIndexChanged += (s, e) => { canvas.Selected = lst.SelectedItem as Plant; canvas.Invalidate(); };
            left.Controls.Add(note, 0, 0);
            left.Controls.Add(txtFilter, 0, 1);
            left.Controls.Add(lst, 0, 2);

            canvas = new MapCanvas(settings) { Dock = DockStyle.Fill };
            canvas.Plants = plants;
            canvas.Placed += p => { if (p.OnMap && map != null) p.MapId = map.Id; FillList(); Changed?.Invoke(p); };
            canvas.PinClicked += p => { Select(p); };
            canvas.PinOpen += p => PlantClicked?.Invoke(p);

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
            chkLabels = new CheckBox { Text = "名前を出す", AutoSize = true, Checked = true, Margin = new Padding(14, 8, 6, 0) };
            chkLabels.CheckedChanged += (s, e) => { canvas.ShowLabels = chkLabels.Checked; canvas.Invalidate(); };
            var size = new TrackBar { Minimum = 6, Maximum = 20, Value = (int)Math.Round(Math.Max(0.6, Math.Min(2, settings.PinScale)) * 10), TickStyle = TickStyle.None, Width = 120, Margin = new Padding(6, 4, 0, 0) };
            size.ValueChanged += (s, e) => { settings.PinScale = size.Value / 10.0; canvas.Invalidate(); };
            bar.Controls.AddRange(new Control[] { cmbMap, btnAdd, btnRename, btnDelete, btnImage, chkLabels, new Label { Text = "ピンの大きさ", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(14, 8, 0, 0) }, size });

            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(canvas);
            right.Controls.Add(bar);
            Controls.Add(right);
            Controls.Add(left);
            if (settings.Maps.Count == 0) { settings.Maps.Add(GardenMap.New("庭")); settings.Save(); }
            FillMaps(settings.Maps[0]);
            FormClosed += (s, e) => { settings.Save(); canvas.Dispose(); };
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

    /// <summary>庭マップの絵（画像とピン）</summary>
    public class MapCanvas : Control
    {
        readonly Settings settings;
        Image image;
        public List<Plant> Plants = new List<Plant>();
        public GardenMap Map;      // このマップに置いた植物だけを描く
        public Plant Selected;
        public bool ShowLabels = true;
        Plant dragging, hot;
        bool moved;

        public event Action<Plant> Placed, PinClicked, PinOpen;

        public MapCanvas(Settings settings)
        {
            this.settings = settings;
            DoubleBuffered = true; ResizeRedraw = true;
            Font = Ui.F(8.5f, FontStyle.Bold);
        }

        IEnumerable<Plant> Here => Plants.Where(p => p.Alive && p.IsOn(Map));

        public void SetImage(Image img) { image?.Dispose(); image = img; Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) image?.Dispose(); base.Dispose(disposing); }

        RectangleF Area()
        {
            var pad = 12f;
            var w = Width - pad * 2; var h = Height - pad * 2;
            if (image == null || w <= 0 || h <= 0) return new RectangleF(pad, pad, Math.Max(1, w), Math.Max(1, h));
            var s = Math.Min(w / image.Width, h / image.Height);
            return new RectangleF(pad + (w - image.Width * s) / 2, pad + (h - image.Height * s) / 2, image.Width * s, image.Height * s);
        }

        PointF At(Plant p) { var a = Area(); return new PointF(a.X + (float)p.MapX * a.Width, a.Y + (float)p.MapY * a.Height); }
        float Radius => 9f * (float)settings.PinScale;

        Plant HitTest(Point pt) => Here
            .Select(p => (p, d: Dist(At(p), pt))).Where(x => x.d <= Radius + 3).OrderBy(x => x.d).Select(x => x.p).FirstOrDefault();

        static float Dist(PointF a, Point b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var a = Area();
            if (image != null) g.DrawImage(image, a);
            else
            {
                Theme.FillRound(g, P.Panel, a, 12);
                using (var pen = new Pen(Theme.Alpha(P.Line, 160)))
                {
                    for (var x = a.X + 40; x < a.Right; x += 40) g.DrawLine(pen, x, a.Y, x, a.Bottom);
                    for (var y = a.Y + 40; y < a.Bottom; y += 40) g.DrawLine(pen, a.X, y, a.Right, y);
                }
                TextRenderer.DrawText(g, "上の「地図の画像を選ぶ」で、庭の写真や見取り図を選んでください\n（画像がなくてもピンは置けます）", Ui.F(11f), Rectangle.Round(a), P.Sub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
            var r = Radius;
            foreach (var p in Here.OrderBy(p => p == Selected ? 1 : 0))
            {
                var c = At(p);
                var color = Ui.GenreColor(p.Genre, settings.Genres);
                var sel = p == Selected || p == hot;
                using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(shadow, c.X - r + 1.5f, c.Y - r + 2.5f, r * 2, r * 2);
                using (var b = new SolidBrush(color)) g.FillEllipse(b, c.X - r, c.Y - r, r * 2, r * 2);
                using (var pen = new Pen(sel ? Color.White : Color.FromArgb(220, 255, 255, 255), sel ? 3f : 1.5f)) g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2, r * 2);
                if (ShowLabels || sel)
                {
                    var text = p.Cultivar != "" ? p.Cultivar : p.Name;
                    var sz = TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding);
                    var lr = new RectangleF(c.X - sz.Width / 2f - 5, c.Y + r + 3, sz.Width + 10, sz.Height + 4);
                    Theme.FillRound(g, Color.FromArgb(sel ? 235 : 190, 20, 24, 21), lr, 5);
                    TextRenderer.DrawText(g, text, Font, Rectangle.Round(lr), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var hit = HitTest(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (hit == null) return;
                var m = new ContextMenuStrip();
                m.Items.Add("「" + hit.DisplayName + "」を開く", null, (s, a) => PinOpen?.Invoke(hit));
                m.Items.Add("地図から外す", null, (s, a) => { hit.TakeOffMap(); Invalidate(); Placed?.Invoke(hit); });
                Theme.Apply(m);
                m.Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (hit != null) { dragging = hit; moved = false; Selected = hit; PinClicked?.Invoke(hit); Invalidate(); return; }
            if (Selected != null && Area().Contains(e.Location)) { Put(Selected, e.Location); Placed?.Invoke(Selected); }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            var hit = HitTest(e.Location);
            if (hit != null) PinOpen?.Invoke(hit);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging != null && e.Button == MouseButtons.Left) { Put(dragging, e.Location); moved = true; return; }
            var h = HitTest(e.Location);
            if (h != hot) { hot = h; Cursor = h != null ? Cursors.Hand : Selected != null ? Cursors.Cross : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging != null && moved) Placed?.Invoke(dragging);
            dragging = null;
        }

        void Put(Plant p, Point pt)
        {
            var a = Area();
            p.MapX = Math.Max(0, Math.Min(1, (pt.X - a.X) / a.Width));
            p.MapY = Math.Max(0, Math.Min(1, (pt.Y - a.Y) / a.Height));
            if (Map != null) p.MapId = Map.Id;   // 別のマップにあった植物は、このマップへ移る
            Invalidate();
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
