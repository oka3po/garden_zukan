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
        readonly HashSet<string> existing;
        public List<Candidate> Result = new List<Candidate>();

        public CandidateForm(List<Candidate> items, Settings settings, IEnumerable<Plant> owned, string title)
        {
            this.items = items;
            existing = new HashSet<string>(owned.Select(p => Catalog.Normalize(p.Name + p.Cultivar)));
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
                var dup = existing.Contains(Catalog.Normalize(c.Name + c.Cultivar));
                var i = grid.Rows.Add(c.Checked && !dup, c.Name, c.Cultivar, genre, "", c.Original, string.Join(" ", new[] { c.Shop, c.Date }.Where(x => x != "")));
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
            left.Controls.AddRange(new Control[] { all, none, lblCount });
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
            var dup = existing.Contains(Catalog.Normalize(Convert.ToString(row.Cells["name"].Value) + Convert.ToString(row.Cells["cultivar"].Value)));
            row.Cells["entry"].Value = (dup ? "【登録済み】" : "") + (e == null ? "（見つかりません）" : e.Name);
            row.Cells["entry"].Style.ForeColor = dup ? Theme.P.Amber : e == null ? Theme.P.Dim : Theme.P.Accent;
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

    /// <summary>メールの購入履歴から取り込む（メールサーバー / .eml ファイル / 貼り付けた文章）</summary>
    public class MailImportForm : Form
    {
        readonly Settings settings;
        readonly TextBox txtHost, txtUser, txtPass, txtWords, txtPaste;
        readonly NumericUpDown numYears, numPort;
        readonly Label lblStatus;
        readonly ThinBar bar;
        readonly Button btnSearch;
        readonly DropHint drop;
        CancellationTokenSource cts;
        public List<Candidate> Candidates;

        public MailImportForm(Settings settings)
        {
            this.settings = settings;
            Ui.Setup(this, "メールの購入履歴から取り込む", new Size(760, 640));
            var tabs = new FlatTabs { Dock = DockStyle.Fill };

            // メールサーバー
            var server = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 14, 16, 8) };
            server.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            server.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            void Row(string label, Control c)
            {
                server.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.P.Sub, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) });
                c.Dock = DockStyle.Fill; c.Margin = new Padding(3, 4, 3, 4);
                server.Controls.Add(c);
            }
            var intro = Ui.Note("メールボックスから、植物を買ったときのメール（注文確認・発送のお知らせ）を探して、商品名を拾います。\n" +
                "Gmail の場合は、Google アカウントで 2 段階認証を有効にして「アプリ パスワード」を作り、それをパスワード欄に入れてください（通常のパスワードでは入れません）。\n" +
                "パスワードはこの PC の Windows の機能で暗号化して保存します。メールの中身はこの PC の外には送りません。");
            intro.MaximumSize = new Size(690, 0);
            server.Controls.Add(intro);
            server.SetColumnSpan(intro, 2);
            txtHost = new TextBox { Text = settings.ImapHost };
            numPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = settings.ImapPort };
            txtUser = new TextBox { Text = settings.ImapUser };
            Ui.SetCue(txtUser, "例: name@gmail.com");
            txtPass = new TextBox { Text = settings.ImapPassword, UseSystemPasswordChar = true };
            numYears = new NumericUpDown { Minimum = 1, Maximum = 20, Value = Math.Max(1, Math.Min(20, settings.MailYears)) };
            txtWords = new TextBox { Text = settings.MailWords };
            Row("IMAP サーバー", txtHost);
            Row("ポート（SSL）", numPort);
            Row("メールアドレス", txtUser);
            Row("アプリ パスワード", txtPass);
            Row("さかのぼる年数", numYears);
            Row("探す言葉", txtWords);
            server.Controls.Add(new Label());
            server.Controls.Add(Ui.Note("「,」で区切ります。Gmail ではこの言葉と「注文・購入・発送」を含むメールを探します。ほかのメールでは期間内のメールを順に調べます。"));
            btnSearch = Ui.Button("メールを探す", true);
            btnSearch.Margin = new Padding(3, 10, 3, 3);
            btnSearch.Click += (s, e) => SearchServer();
            server.Controls.Add(new Label());
            server.Controls.Add(btnSearch);
            var pageServer = new FlatPage("メールサーバー（Gmail など）");
            pageServer.Controls.Add(server);

            // ファイル・貼り付け
            var files = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16, 14, 16, 8) };
            files.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
            files.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            files.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            files.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            files.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            drop = new DropHint("ここにメールのファイル（.eml / .txt / .html）をドロップ　または　クリックして選ぶ") { Dock = DockStyle.Fill, Cursor = Cursors.Hand };
            drop.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Filter = "メール|*.eml;*.txt;*.html;*.htm;*.msg|すべてのファイル|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) FromFiles(d.FileNames);
            };
            var tip = Ui.Note("Gmail では、メールを開いて「︙」→「メールをダウンロード」で .eml を保存できます。Outlook はメールをデスクトップにドラッグすると保存できます。");
            tip.MaximumSize = new Size(690, 0);
            files.Controls.Add(drop, 0, 0);
            files.Controls.Add(tip, 0, 1);
            files.Controls.Add(Ui.Heading("または、メールの本文を貼り付け"), 0, 2);
            txtPaste = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
            files.Controls.Add(txtPaste, 0, 3);
            var btnPaste = Ui.Button("この文章から探す", true);
            btnPaste.Margin = new Padding(0, 8, 0, 0);
            btnPaste.Click += (s, e) =>
            {
                if (txtPaste.Text.Trim() == "") return;
                Finish(Extract.FromMail(new MailMessage { Subject = "貼り付けた文章", Body = txtPaste.Text, Date = DateTime.Today }, settings.Genres));
            };
            files.Controls.Add(btnPaste, 0, 4);
            var pageFiles = new FlatPage("メールのファイル・文章");
            pageFiles.Controls.Add(files);

            tabs.TabPages.Add(pageServer);
            tabs.TabPages.Add(pageFiles);
            var status = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(14, 6, 14, 12) };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblStatus = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Anchor = AnchorStyles.Left };
            bar = new ThinBar { Size = new Size(200, 6), Visible = false, Anchor = AnchorStyles.Right };
            status.Controls.Add(lblStatus, 0, 0);
            status.Controls.Add(bar, 1, 0);
            Controls.Add(tabs);
            Controls.Add(status);

            AllowDrop = true;
            DragEnter += (s, e) => { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; drop.Active = true; drop.Invalidate(); };
            DragLeave += (s, e) => { drop.Active = false; drop.Invalidate(); };
            DragDrop += (s, e) => { drop.Active = false; if (e.Data.GetData(DataFormats.FileDrop) is string[] f) { tabs.SelectedTab = pageFiles; FromFiles(f); } };
            FormClosing += (s, e) => cts?.Cancel();
        }

        void FromFiles(string[] paths)
        {
            var all = new List<Candidate>();
            var read = 0;
            foreach (var p in paths)
            {
                try { all.AddRange(Extract.FromMail(Mime.ReadFile(p), settings.Genres)); read++; }
                catch (Exception ex) { lblStatus.Text = Path.GetFileName(p) + " を読めませんでした: " + ex.Message; }
            }
            lblStatus.Text = read + " 通のメールを読みました";
            Finish(Extract.Dedupe(all));
        }

        void SearchServer()
        {
            if (cts != null) { cts.Cancel(); return; }
            settings.ImapHost = txtHost.Text.Trim();
            settings.ImapPort = (int)numPort.Value;
            settings.ImapUser = txtUser.Text.Trim();
            settings.ImapPassword = txtPass.Text;
            settings.MailYears = (int)numYears.Value;
            settings.MailWords = txtWords.Text.Trim();
            settings.Save();
            if (settings.ImapUser == "" || settings.ImapPassword == "") { lblStatus.Text = "メールアドレスとパスワードを入れてください"; return; }
            cts = new CancellationTokenSource();
            var token = cts.Token;
            btnSearch.Text = "止める";
            bar.Visible = true; bar.Value = 0;
            var words = settings.MailWords.Split(',', '、').Select(w => w.Trim()).Where(w => w != "").ToList();
            void Status(string s, int done = -1, int total = 0) => BeginInvoke((Action)(() =>
            {
                lblStatus.Text = s;
                if (total > 0) { bar.Maximum = total; bar.Value = done; }
            }));
            Task.Run(() =>
            {
                var all = new List<Candidate>();
                using (var imap = new Imap())
                {
                    Status("メールサーバーに接続しています…");
                    imap.Connect(settings.ImapHost, settings.ImapPort, settings.ImapUser, settings.ImapPassword);
                    Status("メールを探しています…");
                    var ids = imap.Search(settings.MailYears, words);
                    var normWords = words.Select(Catalog.Normalize).ToList();
                    var buyWords = new[] { "注文", "購入", "発送", "出荷", "お買い上げ", "order", "受付" }.Select(Catalog.Normalize).ToList();
                    var checkedCount = 0;
                    var limit = imap.IsGmail ? 500 : 3000;
                    foreach (var id in ids.Take(limit))
                    {
                        if (token.IsCancellationRequested) break;
                        checkedCount++;
                        Status("メールを調べています… " + checkedCount + " / " + Math.Min(limit, ids.Count) + " 通（候補 " + all.Count + " 件）", checkedCount, Math.Min(limit, ids.Count));
                        MailMessage m;
                        if (!imap.IsGmail)
                        {
                            // 件名で絞ってから本文を読む
                            var h = imap.FetchHeader(id);
                            var subj = Catalog.Normalize(h?.Subject + " " + h?.From);
                            if (!buyWords.Any(subj.Contains)) continue;
                        }
                        m = imap.Fetch(id);
                        if (m == null) continue;
                        var found = Extract.FromMail(m, settings.Genres);
                        if (!imap.IsGmail && found.Count == 0) continue;
                        all.AddRange(found);
                    }
                }
                return Extract.Dedupe(all);
            }, token).ContinueWith(t =>
            {
                cts = null;
                btnSearch.Text = "メールを探す";
                bar.Visible = false;
                if (t.IsFaulted) { lblStatus.Text = "うまくいきませんでした: " + t.Exception.GetBaseException().Message; return; }
                if (t.IsCanceled) { lblStatus.Text = "止めました"; return; }
                Finish(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Finish(List<Candidate> found)
        {
            if (found.Count == 0)
            {
                MessageBox.Show(this, "植物らしい商品が見つかりませんでした。\n探す言葉や期間を変えるか、メールの本文を貼り付けてお試しください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Candidates = found;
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

    /// <summary>改行区切りのリストでまとめて追加する</summary>
    public class ListAddForm : Form
    {
        readonly TextBox txt;
        readonly ComboBox cmbGenre;
        public List<Candidate> Candidates;

        public ListAddForm(Settings settings)
        {
            Ui.Setup(this, "リストでまとめて追加", new Size(600, 580));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16, 12, 16, 4) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note = Ui.Note("1 行に 1 つずつ書いてください。商品名をそのまま貼り付けても、植物名と品種名に分けます。\n「名前, ジャンル」や、表計算ソフトからコピーした「名前<タブ>ジャンル<タブ>品種」の形でも入れられます。");
            note.MaximumSize = new Size(550, 0);
            p.Controls.Add(note);
            txt = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Font = Ui.F(10.5f) };
            txt.Text = "";
            p.Controls.Add(txt);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            row.Controls.Add(new Label { Text = "ジャンル", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 7, 6, 3) });
            cmbGenre = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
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
            Shown += (s, e) => txt.Focus();
        }
    }
}
