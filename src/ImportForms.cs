using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>取り込みの候補を確かめて登録する（名前・品種・ジャンルを直せる）</summary>
    public class CandidateForm : Form
    {
        readonly List<Candidate> items;
        readonly DataGridView grid;
        readonly Label lblCount;
        readonly List<Plant> owned;
        readonly CheckBox chkPurchase;
        public List<Candidate> Result = new List<Candidate>();
        /// <summary>登録済みの植物は、新しく登録せず「購入の記録」に入れる</summary>
        public bool AsPurchase => chkPurchase.Checked;

        public CandidateForm(List<Candidate> items, Settings settings, IEnumerable<Plant> owned, string title)
        {
            this.items = items;
            this.owned = owned.ToList();
            Ui.Setup(this, title, new Size(1080, 640));
            var head = new Label
            {
                Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 12, 14, 6), MaximumSize = new Size(1040, 0),
                Text = "登録する植物にチェックを付けてください。名前・品種・ジャンルはここで直せます。図鑑に見つかった植物は、育て方や耐暑性・耐寒性が自動で入ります。",
            };
            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false, EditMode = DataGridViewEditMode.EditOnEnter,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, Margin = new Padding(0),
            };
            grid.RowTemplate.Height = 30;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "登録", Width = 50, Name = "check" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "植物名", Width = 190, Name = "name" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "品種名", Width = 160, Name = "cultivar" });
            var gc = new DataGridViewComboBoxColumn { HeaderText = "ジャンル", Width = 140, Name = "genre", FlatStyle = FlatStyle.Flat };
            gc.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            grid.Columns.Add(gc);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "図鑑", Width = 170, Name = "entry", ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "元の文", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, Name = "orig", ReadOnly = true, MinimumWidth = 160 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "お店・日付", Width = 160, Name = "shop", ReadOnly = true });
            foreach (var c in items)
            {
                var genre = settings.Genres.Contains(c.Genre) ? c.Genre : settings.Genres.Last();
                var have = Dupes.Find(this.owned, c.Name, c.Cultivar);
                var same = have != null && Dupes.HasPurchase(have, c.Date, c.Shop);
                var i = grid.Rows.Add(c.Checked && !same, c.Name, c.Cultivar, genre, "", c.Original, string.Join(" ", new[] { c.Shop, c.Date }.Where(x => x != "")));
                grid.Rows[i].Tag = c;
                UpdateEntry(grid.Rows[i]);
            }
            grid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0) { if (e.ColumnIndex == 1 || e.ColumnIndex == 2) UpdateEntry(grid.Rows[e.RowIndex]); UpdateCount(); } };
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.DataError += (s, e) => e.ThrowException = false;

            lblCount = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(14, 12, 3, 3), ForeColor = Theme.P.Sub };
            var all = Ui.Button("すべて選ぶ");
            var none = Ui.Button("選択を外す");
            all.Click += (s, e) => SetAll(true);
            none.Click += (s, e) => SetAll(false);
            var ok = Ui.Button("登録する", true);
            var cancel = Ui.Button("キャンセル");
            ok.Click += (s, e) => Commit();
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var left = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(8, 8, 0, 8) };
            chkPurchase = new CheckBox { Text = "登録済みの植物は「購入の記録」に入れる（2 つ目を作らない）", AutoSize = true, Checked = true, Margin = new Padding(14, 9, 3, 3) };
            left.Controls.AddRange(new Control[] { all, none, lblCount, chkPurchase });
            bottom.Controls.Add(left, 0, 0);
            bottom.Controls.Add(Ui.ButtonRow(cancel, ok), 1, 0);
            Controls.Add(grid);
            Controls.Add(head);
            Controls.Add(bottom);
            UpdateCount();
        }

        void UpdateEntry(DataGridViewRow row)
        {
            var name = Convert.ToString(row.Cells["name"].Value) + " " + Convert.ToString(row.Cells["cultivar"].Value);
            var e = Catalog.Match(name);
            var c = (Candidate)row.Tag;
            var have = c == null ? null : Dupes.Find(owned, Convert.ToString(row.Cells["name"].Value), Convert.ToString(row.Cells["cultivar"].Value));
            var same = have != null && Dupes.HasPurchase(have, c.Date, c.Shop);
            row.Cells["entry"].Value = (same ? "【取り込み済み】" : have != null ? "【登録済み・" + (have.PurchaseCount + 1) + "回目の購入】" : "") + (e == null ? "（見つかりません）" : e.Name);
            row.Cells["entry"].Style.ForeColor = have != null ? Theme.P.Amber : e == null ? Theme.P.Dim : Theme.P.Accent;
        }

        void SetAll(bool on)
        {
            grid.EndEdit();
            foreach (DataGridViewRow r in grid.Rows) r.Cells["check"].Value = on;
            UpdateCount();
        }

        void UpdateCount()
        {
            var n = grid.Rows.Cast<DataGridViewRow>().Count(r => r.Cells["check"].Value is bool b && b);
            lblCount.Text = grid.Rows.Count + " 件中 " + n + " 件を登録します";
        }

        void Commit()
        {
            grid.EndEdit();
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (!(r.Cells["check"].Value is bool b && b)) continue;
                var c = (Candidate)r.Tag;
                c.Name = Convert.ToString(r.Cells["name"].Value).Trim();
                c.Cultivar = Convert.ToString(r.Cells["cultivar"].Value).Trim();
                c.Genre = Convert.ToString(r.Cells["genre"].Value);
                if (c.Name != "") Result.Add(c);
            }
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>ブラウザのブックマークから取り込む</summary>
    public class BookmarkForm : Form
    {
        readonly Settings settings;
        readonly ComboBox cmbSource;
        readonly TreeView tree;
        readonly CheckBox chkPlantOnly;
        readonly Label lblInfo;
        readonly List<Bookmarks.Source> sources;
        public List<Candidate> Candidates;

        static readonly string[] FolderWords = { "植物", "園芸", "ガーデン", "garden", "庭", "花", "苗", "バラ", "クレマチス", "樹木", "オージー", "多肉", "宿根", "グリーン", "plant", "rose" };

        public BookmarkForm(Settings settings)
        {
            this.settings = settings;
            Ui.Setup(this, "ブックマークから取り込む", new Size(640, 640));
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(14, 12, 14, 4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cmbSource = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 3) };
            sources = Bookmarks.Find();
            foreach (var s in sources) cmbSource.Items.Add(s);
            var btnHtml = new Button { Text = "HTML ファイルを開く…", AutoSize = true };
            btnHtml.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "ブックマーク|*.html;*.htm;*.json;Bookmarks|すべてのファイル|*.*", Title = "ブラウザから書き出したブックマークのファイル" })
                    if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName);
            };
            top.Controls.Add(cmbSource, 0, 0);
            top.Controls.Add(btnHtml, 1, 0);
            var note = Ui.Note("Chrome・Edge・Brave・Vivaldi は自動で見つけます。Firefox や Safari は「ブックマークを HTML に書き出し」したファイルを開いてください。\n取り込むフォルダにチェックを付けてください（植物に関係しそうな名前のフォルダには最初からチェックが付きます）。");
            note.MaximumSize = new Size(600, 0);
            top.Controls.Add(note, 0, 1);
            top.SetColumnSpan(note, 2);
            tree = new TreeView { Dock = DockStyle.Fill, CheckBoxes = true, BorderStyle = BorderStyle.None, Font = Ui.F(10f), ItemHeight = 26, ShowLines = false };
            Theme.SetRole(tree, Role.Panel2);
            tree.AfterCheck += (s, e) =>
            {
                if (e.Action == TreeViewAction.Unknown) return;
                foreach (TreeNode n in e.Node.Nodes) SetChecked(n, e.Node.Checked);
                UpdateInfo();
            };
            var treeHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 6, 14, 6) };
            treeHost.Controls.Add(tree);
            chkPlantOnly = new CheckBox { Text = "植物らしい題名のものだけ候補にする（チェックを外すと、選んだフォルダのすべて）", AutoSize = true, Checked = true, Margin = new Padding(14, 4, 3, 3) };
            lblInfo = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(14, 4, 3, 3) };
            var opts = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, Padding = new Padding(0, 0, 0, 0) };
            opts.Controls.Add(chkPlantOnly);
            opts.Controls.Add(lblInfo);
            var ok = Ui.Button("候補を見る", true);
            var cancel = Ui.Button("キャンセル");
            ok.Click += (s, e) => Commit();
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            Controls.Add(treeHost);
            Controls.Add(top);
            Controls.Add(opts);
            Controls.Add(Ui.ButtonRow(cancel, ok));
            cmbSource.SelectedIndexChanged += (s, e) => { if (cmbSource.SelectedItem is Bookmarks.Source src) LoadFile(src.Path); };
            Shown += (s, e) =>
            {
                if (cmbSource.Items.Count > 0) cmbSource.SelectedIndex = 0;
                else lblInfo.Text = "ブラウザのブックマークが見つかりませんでした。「HTML ファイルを開く…」から選んでください。";
            };
            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) LoadFile(f[0]); };
        }

        static void SetChecked(TreeNode n, bool on)
        {
            n.Checked = on;
            foreach (TreeNode c in n.Nodes) SetChecked(c, on);
        }

        public void LoadFile(string path)
        {
            BookmarkFolder root;
            try { root = Bookmarks.Load(path); }
            catch (Exception ex) { lblInfo.Text = "読めませんでした: " + ex.Message; return; }
            tree.BeginUpdate();
            tree.Nodes.Clear();
            TreeNode Add(TreeNodeCollection parent, BookmarkFolder f, bool parentChecked)
            {
                var n = Catalog.Normalize(f.Name);
                var on = parentChecked || FolderWords.Any(w => n.Contains(Catalog.Normalize(w)));
                var node = new TreeNode(f.Name + "（" + f.TotalCount + "）") { Tag = f, Checked = on };
                parent.Add(node);
                foreach (var sub in f.Folders.Where(x => x.TotalCount > 0)) Add(node.Nodes, sub, on);
                return node;
            }
            // ルート直下のブックマーク（フォルダに入っていないもの）
            var rootNode = Add(tree.Nodes, root, false);
            rootNode.Text = Path.GetFileName(path) == "Bookmarks" ? "すべてのブックマーク（" + root.TotalCount + "）" : rootNode.Text;
            rootNode.Expand();
            foreach (TreeNode n in rootNode.Nodes) n.Expand();
            tree.EndUpdate();
            UpdateInfo();
        }

        IEnumerable<Bookmark> Selected()
        {
            var list = new List<Bookmark>();
            void Walk(TreeNode n)
            {
                if (n.Checked) list.AddRange(((BookmarkFolder)n.Tag).Items);
                foreach (TreeNode c in n.Nodes) Walk(c);
            }
            foreach (TreeNode n in tree.Nodes) Walk(n);
            return list.Where(b => b.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).GroupBy(b => b.Url).Select(g => g.First());
        }

        void UpdateInfo() => lblInfo.Text = "選んだフォルダのブックマーク: " + Selected().Count() + " 件";

        void Commit()
        {
            var list = Selected().Select(b => Extract.FromBookmark(b, settings.Genres)).ToList();
            if (chkPlantOnly.Checked) list = list.Where(c => c.Score >= 1).ToList();
            list = Extract.Dedupe(list);
            if (list.Count == 0) { MessageBox.Show(this, "候補が見つかりませんでした。フォルダを選ぶか、「植物らしい題名のものだけ」のチェックを外してください。", Text); return; }
            Candidates = list;
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>リストでまとめて追加する（貼り付け・ファイル。Claude が Gmail の購入履歴から作ったリストもここで取り込む）</summary>
    public class ListAddForm : Form
    {
        readonly TextBox txt;
        readonly ComboBox cmbGenre;
        public List<Candidate> Candidates;

        public const string Header = "植物名\t品種名\tジャンル\t購入日\tお店\t価格\tURL\tメモ\t取り込み元";

        public ListAddForm(Settings settings, string file = null)
        {
            Ui.Setup(this, "リストから取り込む", new Size(680, 640));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16, 12, 16, 4) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note = Ui.Note("リストを貼り付けるか、ファイル（.txt / .tsv / .csv）を開く・ドロップしてください。\n" +
                "・1 行に 1 つの商品名や植物名（植物名と品種名に分け、品種名は「大苗」「3号」「強香」などを消して品種名だけにします）\n" +
                "・1 行目が見出しの表（タブかカンマ区切り）: " + Header.Replace("\t", "・") + "\n" +
                "  Claude に「Gmail の購入履歴から植物のリストをこの形で作って」と頼むと、そのまま取り込めます。");
            note.MaximumSize = new Size(630, 0);
            p.Controls.Add(note);
            txt = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true, Font = Ui.F(10f) };
            p.Controls.Add(txt);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            var open = new Button { Text = "ファイルを開く…", AutoSize = true, Margin = new Padding(0, 0, 16, 0) };
            open.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "リスト|*.txt;*.tsv;*.csv|すべてのファイル|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName);
            };
            row.Controls.Add(open);
            row.Controls.Add(new Label { Text = "ジャンルが書いていないとき", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 7, 6, 3) });
            cmbGenre = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
            cmbGenre.Items.Add("自動で判定する");
            cmbGenre.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            cmbGenre.SelectedIndex = 0;
            row.Controls.Add(cmbGenre);
            p.Controls.Add(row);
            var ok = Ui.Button("確認へ", true);
            var cancel = Ui.Button("キャンセル");
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                var g = cmbGenre.SelectedIndex == 0 ? null : (string)cmbGenre.SelectedItem;
                Candidates = Extract.FromList(txt.Text, settings.Genres, g);
                if (Candidates.Count == 0) { txt.Focus(); return; }
                DialogResult = DialogResult.OK;
            };
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(cancel, ok));
            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) LoadFile(f[0]); };
            if (file != null) LoadFile(file);
            Shown += (s, e) => txt.Focus();
        }

        void LoadFile(string path)
        {
            try { txt.Text = Mime.Decode(File.ReadAllBytes(path), "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace("\n", "\r\n"); }
            catch (Exception ex) { MessageBox.Show(this, "読めませんでした: " + ex.Message, Text); }
        }
    }
}
