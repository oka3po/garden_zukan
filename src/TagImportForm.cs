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
    /// <summary>
    /// 商品タグ（ラベル）やカメラで撮った写真から取り込む。
    /// 写真の文字を読んで植物名の候補を出し、新しい植物として登録するか、登録済みの植物のギャラリーに入れる。
    /// </summary>
    public class TagImportForm : Form
    {
        public class Result
        {
            public string Photo;
            public Candidate NewPlant;      // 新しく登録する
            public Plant Existing;          // 登録済みの植物の写真にする
            public bool KeepPhoto = true;
        }

        readonly Settings settings;
        readonly List<Plant> owned;
        readonly List<string> photos = new List<string>();
        int index;
        public readonly List<Result> Results = new List<Result>();

        readonly PictureBox pic;
        readonly Label lblPos, lblOcr;
        readonly ListBox lstLines;
        readonly RadioButton rbNew, rbExisting;
        readonly TextBox txtName, txtCultivar, txtSearchOwned;
        readonly ComboBox cmbGenre;
        readonly ListBox lstOwned;
        readonly CheckBox chkKeep;
        readonly Label lblMatch;
        readonly Button btnNext, btnSkip;
        readonly DropHint drop;
        readonly TableLayoutPanel newPanel, existingPanel;
        int ocrGen;

        public TagImportForm(Settings settings, List<Plant> owned, IEnumerable<string> initial, Plant target = null)
        {
            this.settings = settings;
            this.owned = owned;
            Ui.Setup(this, "商品タグ・写真から取り込む", new Size(1040, 700));
            ShowInTaskbar = true;

            // 左: 写真
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(12, 12, 6, 12) };
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
            Theme.SetRole(pic, Role.Image);
            drop = new DropHint("ここに写真をドロップ（商品タグ・植物の写真。何枚でも）\nまたはクリックして選ぶ") { Dock = DockStyle.Fill, Cursor = Cursors.Hand };
            drop.Click += (s, e) => PickFiles();
            var picHost = new Panel { Dock = DockStyle.Fill };
            picHost.Controls.Add(pic);
            picHost.Controls.Add(drop);
            lblPos = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 8, 3, 3) };
            var addMore = new LinkLabel { Text = "＋ 写真を追加", AutoSize = true, Margin = new Padding(3, 4, 3, 3), LinkBehavior = LinkBehavior.HoverUnderline };
            addMore.LinkClicked += (s, e) => PickFiles();
            left.Controls.Add(picHost, 0, 0);
            left.Controls.Add(lblPos, 0, 1);
            left.Controls.Add(addMore, 0, 2);

            // 右: 何として取り込むか
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10, 12, 14, 8), AutoScroll = true };
            Theme.SetRole(right, Role.Panel);
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rbNew = new RadioButton { Text = "新しい植物として登録する（商品タグの写真）", AutoSize = true, Checked = target == null, Margin = new Padding(3, 3, 3, 3) };
            rbExisting = new RadioButton { Text = "登録済みの植物のギャラリーに入れる（育てている様子の写真など）", AutoSize = true, Checked = target != null, Margin = new Padding(3, 3, 3, 8) };

            newPanel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(18, 0, 0, 6) };
            newPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            newPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lblOcr = Ui.Note("写真の文字");
            lstLines = new ListBox { Height = 110, IntegralHeight = false, Dock = DockStyle.Fill };
            lstLines.Click += (s, e) => { if (lstLines.SelectedItem is string line) UseLine(line); };
            txtName = new TextBox { Dock = DockStyle.Fill, Font = Ui.F(11f) };
            txtCultivar = new TextBox { Dock = DockStyle.Fill };
            cmbGenre = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            cmbGenre.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            cmbGenre.SelectedIndex = cmbGenre.Items.Count - 1;
            lblMatch = new Label { AutoSize = true, ForeColor = Theme.P.Accent, Margin = new Padding(3, 0, 3, 4) };
            txtName.TextChanged += (s, e) => UpdateMatch(true);
            txtCultivar.TextChanged += (s, e) => UpdateMatch(false);
            void NRow(string label, Control c)
            {
                newPanel.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 8, 3, 3) });
                c.Margin = new Padding(3, 4, 3, 4);
                newPanel.Controls.Add(c);
            }
            newPanel.Controls.Add(lblOcr);
            newPanel.SetColumnSpan(lblOcr, 2);
            newPanel.Controls.Add(lstLines);
            newPanel.SetColumnSpan(lstLines, 2);
            NRow("植物名", txtName);
            NRow("品種名", txtCultivar);
            NRow("ジャンル", cmbGenre);
            newPanel.Controls.Add(new Label());
            newPanel.Controls.Add(lblMatch);

            existingPanel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(18, 0, 0, 6) };
            existingPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            txtSearchOwned = new TextBox { Dock = DockStyle.Fill };
            Ui.SetCue(txtSearchOwned, "植物を検索");
            lstOwned = new ListBox { Height = 170, IntegralHeight = false, Dock = DockStyle.Fill, FormattingEnabled = true };
            lstOwned.Format += (s, e) => { if (e.ListItem is Plant p) e.Value = p.DisplayName + "  （" + p.Genre + "・写真 " + p.Photos.Count + " 枚）"; };
            txtSearchOwned.TextChanged += (s, e) => FillOwned();
            existingPanel.Controls.Add(txtSearchOwned);
            existingPanel.Controls.Add(lstOwned);

            chkKeep = new CheckBox { Text = "この写真を植物のギャラリーにも入れる", AutoSize = true, Checked = true, Margin = new Padding(3, 6, 3, 3) };
            btnNext = Ui.Button("登録して次へ", true);
            btnSkip = Ui.Button("この写真は飛ばす");
            btnNext.Click += (s, e) => Commit();
            btnSkip.Click += (s, e) => { index++; ShowCurrent(); };
            var done = Ui.Button("終わる");
            done.Click += (s, e) => { DialogResult = Results.Count > 0 ? DialogResult.OK : DialogResult.Cancel; };
            var btns = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
            btnNext.Margin = new Padding(0, 0, 6, 0);
            btns.Controls.AddRange(new Control[] { btnNext, btnSkip, done });

            right.Controls.Add(rbNew);
            right.Controls.Add(newPanel);
            right.Controls.Add(rbExisting);
            right.Controls.Add(existingPanel);
            right.Controls.Add(chkKeep);
            right.Controls.Add(btns);
            rbNew.CheckedChanged += (s, e) => UpdateMode();

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(right);
            Controls.Add(split);
            Shown += (s, e) => { try { split.SplitterDistance = Math.Max(300, split.Width - 470); } catch { } };

            AllowDrop = true;
            DragEnter += (s, e) => { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; drop.Active = true; drop.Invalidate(); };
            DragLeave += (s, e) => { drop.Active = false; drop.Invalidate(); };
            DragDrop += (s, e) => { drop.Active = false; if (e.Data.GetData(DataFormats.FileDrop) is string[] f) AddFiles(f); };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.V) { PasteImage(); e.Handled = true; } };
            FormClosed += (s, e) => pic.Image?.Dispose();

            FillOwned();
            if (target != null) lstOwned.SelectedItem = target;
            AddFiles(initial ?? new string[0]);
            UpdateMode();
            if (photos.Count == 0) ShowCurrent();
        }

        void PickFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Filter = "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|すべてのファイル|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
        }

        void PasteImage()
        {
            try
            {
                if (!Clipboard.ContainsImage()) return;
                var tmp = Path.Combine(Path.GetTempPath(), "garden_paste_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                using (var img = Clipboard.GetImage()) img.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
                AddFiles(new[] { tmp });
            }
            catch { }
        }

        void AddFiles(IEnumerable<string> files)
        {
            var was = photos.Count;
            photos.AddRange(files.Where(Images.IsImage).OrderBy(Images.TakenAt));
            if (photos.Count > was && index >= was) ShowCurrent();
            else UpdatePos();
        }

        void FillOwned()
        {
            var q = Catalog.Normalize(txtSearchOwned.Text);
            var sel = lstOwned.SelectedItem;
            lstOwned.BeginUpdate();
            lstOwned.Items.Clear();
            foreach (var p in owned.Where(p => q == "" || Catalog.Normalize(p.Name + p.Cultivar + p.Genre).Contains(q)).OrderBy(p => p.Name))
                lstOwned.Items.Add(p);
            if (sel != null && lstOwned.Items.Contains(sel)) lstOwned.SelectedItem = sel;
            lstOwned.EndUpdate();
        }

        void UpdateMode()
        {
            newPanel.Enabled = rbNew.Checked;
            existingPanel.Enabled = rbExisting.Checked;
            chkKeep.Visible = rbNew.Checked;
            btnNext.Text = rbNew.Checked ? "登録して次へ" : "ギャラリーに入れて次へ";
        }

        void UpdatePos()
        {
            var has = index < photos.Count;
            lblPos.Text = photos.Count == 0 ? "写真がありません" : has ? (index + 1) + " / " + photos.Count + " 枚目  ·  " + Path.GetFileName(photos[index]) : "すべての写真を見ました（" + Results.Count + " 件を取り込みます）";
            btnNext.Enabled = btnSkip.Enabled = has;
        }

        void ShowCurrent()
        {
            var has = index < photos.Count;
            drop.Visible = !has;
            pic.Visible = has;
            UpdatePos();
            var old = pic.Image;
            pic.Image = has ? Images.Load(photos[index]) : null;
            old?.Dispose();
            lstLines.Items.Clear();
            txtName.Text = txtCultivar.Text = "";
            if (!has) { lblOcr.Text = "写真の文字"; return; }
            var myGen = ++ocrGen;
            lblOcr.Text = Ocr.Available ? "写真の文字を読んでいます…" : "この PC では写真の文字を読めません。植物名を入れてください";
            if (!Ocr.Available) return;
            var path = photos[index];
            Ocr.ReadAsync(path).ContinueWith(t =>
            {
                if (myGen != ocrGen || IsDisposed) return;
                var lines = Extract.TagLines(t.Result);
                lblOcr.Text = t.Result == null ? "文字を読めませんでした。植物名を入れてください"
                    : lines.Count == 0 ? "文字が見つかりませんでした。植物名を入れてください"
                    : "写真の文字（クリックすると植物名に入ります）";
                foreach (var l in lines) lstLines.Items.Add(l);
                if (lines.Count > 0 && txtName.Text == "") UseLine(lines[0]);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void UseLine(string line)
        {
            var (name, cultivar) = Extract.SplitName(line);
            txtName.Text = name;
            if (cultivar != "") txtCultivar.Text = cultivar;
        }

        void UpdateMatch(bool setGenre)
        {
            var text = txtName.Text + " " + txtCultivar.Text;
            var e = Catalog.Match(text);
            lblMatch.Text = e == null ? (txtName.Text.Trim() == "" ? "" : "図鑑に見つかりません") : "図鑑: " + e.Name + "（耐暑性 " + Catalog.HeatLabel(e.Heat) + "・耐寒性 " + Catalog.ColdLabel(e.Cold) + "）";
            lblMatch.ForeColor = e == null ? Theme.P.Sub : Theme.P.Accent;
            cmbGenre.SelectedItem = Catalog.GuessGenre(text, settings.Genres);
            // 同じ名前の植物が登録済みなら、そちらを選んでおく
            var same = owned.FirstOrDefault(p => Catalog.Normalize(p.Name + p.Cultivar) == Catalog.Normalize(txtName.Text + txtCultivar.Text));
            if (same != null) lstOwned.SelectedItem = same;
        }

        void Commit()
        {
            if (index >= photos.Count) return;
            var photo = photos[index];
            if (rbNew.Checked)
            {
                var name = txtName.Text.Trim();
                if (name == "") { txtName.Focus(); return; }
                Results.Add(new Result
                {
                    Photo = photo, KeepPhoto = chkKeep.Checked,
                    NewPlant = new Candidate
                    {
                        Name = name, Cultivar = txtCultivar.Text.Trim(), Genre = cmbGenre.SelectedItem as string ?? "",
                        Source = "商品タグ", SourceDetail = Path.GetFileName(photo), Date = Images.TakenAt(photo).ToString("yyyy-MM-dd"), Checked = true,
                    },
                });
            }
            else
            {
                if (!(lstOwned.SelectedItem is Plant p)) { lstOwned.Focus(); return; }
                Results.Add(new Result { Photo = photo, Existing = p });
            }
            index++;
            ShowCurrent();
            if (index >= photos.Count) DialogResult = DialogResult.OK;
        }
    }
}
