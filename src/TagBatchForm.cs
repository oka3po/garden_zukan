using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>商品タグの写真を何枚でも一度に読み、一覧で確かめて、まとめて登録する（1 枚に 1 つのタグ）</summary>
    public class TagBatchForm : Form
    {
        class Row { public string Photo; public DateTime Taken; public Extract.TagText Tag; public bool Touched; }

        readonly Settings settings;
        readonly List<Plant> owned;
        readonly DataGridView grid;
        readonly PictureBox pic;
        readonly ListBox lstLines;
        readonly Label lblInfo, lblLines;
        readonly Button btnAdd;
        readonly CheckBox chkKeep;
        readonly DropHint drop;
        readonly Queue<DataGridViewRow> waiting = new Queue<DataGridViewRow>();
        readonly Func<string, System.Threading.Tasks.Task<string>> read;
        readonly bool canRead;
        bool reading, filling;
        DataGridViewRow shown;
        public readonly List<Candidate> Result = new List<Candidate>();

        /// <param name="read">写真の文字を読む（省けば Windows の文字認識。確かめ用に差し替えられる）</param>
        public TagBatchForm(Settings settings, IEnumerable<Plant> owned, IEnumerable<string> initial = null, Func<string, System.Threading.Tasks.Task<string>> read = null)
        {
            this.settings = settings;
            this.owned = owned.ToList();
            this.read = read ?? Ocr.ReadAsync;
            canRead = read != null || Ocr.Available;
            Ui.Setup(this, "商品タグをまとめて登録", new Size(1120, 700));
            ShowInTaskbar = true;

            var head = Ui.Note("タグの写真（1 枚に 1 つ）を何枚でもまとめて入れると、順に文字を読んで一覧に並べます。間違いだけ直して「登録する」を押してください。");
            head.Dock = DockStyle.Top; head.Padding = new Padding(12, 10, 12, 4); head.MaximumSize = new Size(1080, 0);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, Margin = new Padding(0),
            };
            grid.RowTemplate.Height = 64;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "登録", Width = 50, Name = "check" });
            grid.Columns.Add(new DataGridViewImageColumn { HeaderText = "写真", Width = 76, Name = "photo", ImageLayout = DataGridViewImageCellLayout.Zoom, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "植物名", Width = 150, Name = "name" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "品種名", Width = 170, Name = "cultivar" });
            var gc = new DataGridViewComboBoxColumn { HeaderText = "ジャンル", Width = 130, Name = "genre", FlatStyle = FlatStyle.Flat };
            gc.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            grid.Columns.Add(gc);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状態", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, Name = "entry", ReadOnly = true, MinimumWidth = 120 });
            grid.Columns["entry"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            grid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex < 0 || filling) return;
                var r = grid.Rows[e.RowIndex];
                var col = grid.Columns[e.ColumnIndex].Name;
                if (col == "name" || col == "cultivar")
                {
                    ((Row)r.Tag).Touched = true;
                    filling = true;
                    r.Cells["genre"].Value = Genre(Cell(r, "name") + " " + Cell(r, "cultivar"));
                    if (Cell(r, "name") != "") r.Cells["check"].Value = true;
                    filling = false;
                    UpdateEntry(r);
                }
                UpdateState();
            };
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.DataError += (s, e) => e.ThrowException = false;
            grid.SelectionChanged += (s, e) => ShowRow();

            drop = new DropHint("ここに商品タグの写真をドロップ（何枚でも）\nまたはクリックして選ぶ") { Dock = DockStyle.Fill, Cursor = Cursors.Hand };
            drop.Click += (s, e) => PickFiles();

            // 右: 選んだ行の写真と、読んだ文字
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 8, 12, 8) };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
            Theme.SetRole(pic, Role.Image);
            lblLines = Ui.Note("写真の文字（クリックすると植物名・品種名に入ります）");
            lblLines.MaximumSize = new Size(270, 0);
            lstLines = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            lstLines.Click += (s, e) => { if (lstLines.SelectedItem is string line && shown != null) UseLine(shown, line); };
            right.Controls.Add(pic);
            right.Controls.Add(lblLines);
            right.Controls.Add(lstLines);

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
            split.Panel1.Controls.Add(grid);
            split.Panel1.Controls.Add(drop);
            split.Panel2.Controls.Add(right);
            Shown += (s, e) => { try { split.SplitterDistance = Math.Max(300, split.Width - 310); } catch { } };

            var more = Ui.Button("＋ 写真を追加");
            more.Click += (s, e) => PickFiles();
            chkKeep = new CheckBox { Text = "タグの写真を植物のギャラリーにも入れる", AutoSize = true, Checked = true, Margin = new Padding(14, 9, 3, 3) };
            lblInfo = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(14, 11, 3, 3) };
            btnAdd = Ui.Button("登録する", true);
            btnAdd.Click += (s, e) => Commit();
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var left = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(8, 8, 0, 8) };
            left.Controls.AddRange(new Control[] { more, chkKeep, lblInfo });
            bottom.Controls.Add(left, 0, 0);
            bottom.Controls.Add(Ui.ButtonRow(cancel, btnAdd), 1, 0);
            Controls.Add(split);
            Controls.Add(head);
            Controls.Add(bottom);

            AllowDrop = true;
            DragEnter += (s, e) => { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; drop.Active = true; drop.Invalidate(); };
            DragLeave += (s, e) => { drop.Active = false; drop.Invalidate(); };
            DragDrop += (s, e) => { drop.Active = false; if (e.Data.GetData(DataFormats.FileDrop) is string[] f) AddFiles(f); };
            FormClosed += (s, e) =>
            {
                pic.Image?.Dispose();
                foreach (DataGridViewRow r in grid.Rows) (r.Cells["photo"].Value as Image)?.Dispose();
            };
            Load += (s, e) => AddFiles(initial ?? new string[0]);
            UpdateState();
        }

        static string Cell(DataGridViewRow r, string col) => (Convert.ToString(r.Cells[col].Value) ?? "").Trim();
        static bool On(DataGridViewRow r) => r.Cells["check"].Value is bool b && b;
        IEnumerable<DataGridViewRow> Rows => grid.Rows.Cast<DataGridViewRow>();
        string Genre(string text) { var g = Catalog.GuessGenre(text, settings.Genres); return settings.Genres.Contains(g) ? g : settings.Genres.Last(); }

        void PickFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Filter = "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|すべてのファイル|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
        }

        void AddFiles(IEnumerable<string> files)
        {
            var have = new HashSet<string>(Rows.Select(r => ((Row)r.Tag).Photo), StringComparer.OrdinalIgnoreCase);
            var list = files.Where(f => Images.IsImage(f) && have.Add(f)).Select(f => new Row { Photo = f, Taken = Images.TakenAt(f) }).OrderBy(r => r.Taken).ThenBy(r => r.Photo).ToList();
            filling = true;
            foreach (var x in list)
            {
                var i = grid.Rows.Add(false, null, "", "", settings.Genres.Last(), canRead ? "順番待ち…" : "植物名を入れてください");
                var r = grid.Rows[i];
                r.Tag = x;
                r.Cells["photo"].Value = new Bitmap(1, 1);
                r.Cells["check"].Value = false;
                waiting.Enqueue(r);
            }
            filling = false;
            UpdateState();
            ShowRow();
            ReadNext();
        }

        /// <summary>1 枚ずつ、縮小画像を作って文字を読む（読んでいる間も一覧を直せる）</summary>
        async void ReadNext()
        {
            if (reading) return;
            reading = true;
            UpdateState();
            while (waiting.Count > 0 && !IsDisposed)
            {
                var r = waiting.Dequeue();
                var x = (Row)r.Tag;
                if (canRead) r.Cells["entry"].Value = "読んでいます…";
                Bitmap thumb = null;
                string text = null;
                try
                {
                    thumb = await System.Threading.Tasks.Task.Run(() => Images.Thumb(x.Photo, 160));
                    if (canRead) text = await read(x.Photo);
                }
                catch { }
                if (IsDisposed || Disposing) { thumb?.Dispose(); return; }
                if (thumb != null)
                {
                    var old = r.Cells["photo"].Value as Image;
                    r.Cells["photo"].Value = thumb;
                    old?.Dispose();
                }
                x.Tag = Extract.FromTag(text, settings.Genres);
                // 読んでいる間に自分で直した行は、そのままにする
                if (!x.Touched && !(grid.IsCurrentCellInEditMode && grid.CurrentRow == r) && x.Tag.Name != "") Fill(r, x.Tag.Name, x.Tag.Cultivar);
                else UpdateEntry(r);
                if (shown == r) ShowLines(x);
                UpdateState();
            }
            reading = false;
            UpdateState();
        }

        void Fill(DataGridViewRow r, string name, string cultivar)
        {
            filling = true;
            r.Cells["name"].Value = name;
            r.Cells["cultivar"].Value = cultivar;
            r.Cells["genre"].Value = Genre(name + " " + cultivar);
            var have = Dupes.Find(owned, name, cultivar);
            // 同じ日の購入がもう記録されていれば、取り込み済みとみなして外しておく
            r.Cells["check"].Value = have == null || !Dupes.HasPurchase(have, Date((Row)r.Tag), "");
            filling = false;
            UpdateEntry(r);
        }

        static string Date(Row x) => x.Taken.ToString("yyyy-MM-dd");

        void UseLine(DataGridViewRow r, string line)
        {
            var (name, cultivar) = Extract.PickLine(line, Cell(r, "name"), settings.Genres);
            ((Row)r.Tag).Touched = true;
            Fill(r, name, cultivar);
            r.Cells["check"].Value = true;
            UpdateState();
        }

        void UpdateEntry(DataGridViewRow r)
        {
            string name = Cell(r, "name"), cultivar = Cell(r, "cultivar");
            var x = (Row)r.Tag;
            var cell = r.Cells["entry"];
            if (name == "")
            {
                cell.Value = canRead && x.Tag != null && x.Tag.Lines.Count > 0 ? "植物名が分かりません。右の文字から選ぶか、入れてください" : canRead ? "文字を読めませんでした。植物名を入れてください" : "植物名を入れてください";
                cell.Style.ForeColor = Theme.P.Amber;
                return;
            }
            var e = Catalog.Match(name + " " + cultivar);
            var have = Dupes.Find(owned, name, cultivar);
            var same = have != null && Dupes.HasPurchase(have, Date(x), "");
            cell.Value = (same ? "【取り込み済み？】" : have != null ? "【登録済み】写真と購入の記録を追加\n" : "") + (e == null ? "図鑑にありません" : "図鑑: " + e.Name);
            cell.Style.ForeColor = have != null ? Theme.P.Amber : e == null ? Theme.P.Dim : Theme.P.Accent;
        }

        void ShowRow()
        {
            var r = grid.CurrentRow;
            if (r == shown || r?.Tag == null) return;
            shown = r;
            var x = (Row)r.Tag;
            var old = pic.Image;
            pic.Image = Images.Load(x.Photo);
            old?.Dispose();
            ShowLines(x);
        }

        void ShowLines(Row x)
        {
            lstLines.Items.Clear();
            if (x.Tag != null) lstLines.Items.AddRange(x.Tag.Lines.Cast<object>().ToArray());
        }

        void UpdateState()
        {
            drop.Visible = grid.Rows.Count == 0;
            grid.Visible = grid.Rows.Count > 0;
            var n = Rows.Count(r => On(r) && Cell(r, "name") != "");
            var left = waiting.Count + (reading ? 1 : 0);
            btnAdd.Text = n > 0 ? n + " 件を登録する" : "登録する";
            btnAdd.Enabled = n > 0 && !reading;
            var blank = Rows.Count(r => Cell(r, "name") == "");
            lblInfo.Text = grid.Rows.Count == 0 ? "" : reading ? "読み取り中…（残り " + left + " 枚）" : grid.Rows.Count + " 枚" + (blank > 0 ? "（植物名が空の " + blank + " 枚は登録しません）" : "");
        }

        void Commit()
        {
            grid.EndEdit();
            foreach (var r in Rows.Where(r => On(r) && Cell(r, "name") != ""))
            {
                var x = (Row)r.Tag;
                Result.Add(new Candidate
                {
                    Name = Cell(r, "name"), Cultivar = Cell(r, "cultivar"), Genre = Cell(r, "genre"), Source = "商品タグ", SourceDetail = Path.GetFileName(x.Photo),
                    Date = Date(x), Checked = true, Photo = chkKeep.Checked ? x.Photo : null, PhotoTaken = x.Taken,
                });
            }
            if (Result.Count > 0) DialogResult = DialogResult.OK;
        }
    }
}
