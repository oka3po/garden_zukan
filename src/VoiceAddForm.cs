using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>
    /// 話して（または打って）植物をまとめて登録する。
    /// 「アジサイのアナベルとバラのアイスバーグとミモザ」と言うと 3 つ。登録したら空になるので、続けて次を話せる
    /// </summary>
    public class VoiceAddForm : Form
    {
        readonly TextBox txt;
        readonly DataGridView grid;
        readonly Label lblInfo, lblDone;
        readonly Button btnAdd, btnMic;
        readonly Settings settings;
        readonly Func<IEnumerable<Plant>> owned;
        readonly Func<List<Candidate>, string> add;
        readonly System.Windows.Forms.Timer parseTimer = new System.Windows.Forms.Timer { Interval = 350 };
        int total;

        /// <param name="add">登録する。結果の文（「3 種類を追加しました」など）を返す</param>
        public VoiceAddForm(Settings settings, Func<IEnumerable<Plant>> owned, Func<List<Candidate>, string> add)
        {
            this.settings = settings;
            this.owned = owned;
            this.add = add;
            Ui.Setup(this, "話して登録（まとめて登録）", new Size(860, 620));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16, 12, 16, 4) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note = Ui.Note("「🎤 話す」を押して、「アジサイのアナベルと、バラのアイスバーグと、ミモザ」のように続けて話してください。" +
                "「と」「、」「それから」で区切ると、いくつでもまとめて登録できます。植物名・品種名・ジャンル・図鑑の情報は自動で入ります。\n" +
                "話し終わったら Enter（または「登録する」）。入力欄が空になるので、そのまま次を話せます。キーボードで打っても同じです。\n" +
                "音声入力は Windows の機能（Win+H）を使います。初めてのときは、Windows の設定で音声入力を許可してください。");
            note.MaximumSize = new Size(810, 0);
            p.Controls.Add(note);

            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            btnMic = Ui.Button("🎤 話す", true);
            btnMic.MinimumSize = new Size(110, 64);
            btnMic.Font = Ui.F(12f, FontStyle.Bold);
            btnMic.Margin = new Padding(0, 0, 10, 0);
            btnMic.Click += (s, e) => StartVoice();
            row.Controls.Add(btnMic, 0, 0);
            txt = new TextBox { Multiline = true, AcceptsReturn = false, WordWrap = true, Dock = DockStyle.Fill, Height = 64, Font = Ui.F(13f), ScrollBars = ScrollBars.Vertical };
            txt.TextChanged += (s, e) => { parseTimer.Stop(); parseTimer.Start(); };
            txt.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; e.Handled = true; Commit(); }
            };
            row.Controls.Add(txt, 1, 0);
            p.Controls.Add(row);

            lblInfo = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(0, 10, 0, 4), Text = "登録する植物がここに出ます。名前・品種・ジャンルは直せます。" };
            p.Controls.Add(lblInfo);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = true, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, Margin = new Padding(0),
            };
            grid.RowTemplate.Height = 30;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "登録", Width = 50, Name = "check" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "植物名", Width = 180, Name = "name" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "品種名", Width = 180, Name = "cultivar" });
            var gc = new DataGridViewComboBoxColumn { HeaderText = "ジャンル", Width = 140, Name = "genre", FlatStyle = FlatStyle.Flat };
            gc.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            grid.Columns.Add(gc);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "図鑑", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, Name = "entry", ReadOnly = true });
            grid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && (e.ColumnIndex == 1 || e.ColumnIndex == 2)) UpdateEntry(grid.Rows[e.RowIndex]); UpdateButton(); };
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.DataError += (s, e) => e.ThrowException = false;
            grid.CellContentClick += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var cell = grid.Rows[e.RowIndex].Cells[0];
                if (!grid.IsCurrentCellInEditMode) { cell.Value = !(cell.Value is bool b && b); UpdateButton(); }
            };
            p.Controls.Add(grid);

            lblDone = new Label { AutoSize = true, MaximumSize = new Size(810, 0), ForeColor = Theme.P.Accent, Margin = new Padding(0, 8, 0, 0), Text = "" };
            p.Controls.Add(lblDone);

            btnAdd = Ui.Button("登録する", true);
            btnAdd.Click += (s, e) => Commit();
            var close = Ui.Button("閉じる");
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            AcceptButton = btnAdd;
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(close, btnAdd));

            parseTimer.Tick += (s, e) => { parseTimer.Stop(); Parse(); };
            FormClosed += (s, e) => parseTimer.Dispose();
            Shown += (s, e) => txt.Focus();
            UpdateButton();
        }

        void Parse()
        {
            var typing = txt.Focused;
            grid.Rows.Clear();
            var have = owned().ToList();
            foreach (var c in Extract.FromSpoken(txt.Text, settings.Genres))
            {
                var genre = settings.Genres.Contains(c.Genre) ? c.Genre : settings.Genres.Last();
                var dup = Dupes.Find(have, c.Name, c.Cultivar) != null;
                var i = grid.Rows.Add(!dup, c.Name, c.Cultivar, genre, "");
                grid.Rows[i].Tag = c;
                grid.Rows[i].Cells["check"].Value = !dup;   // 先頭の行で値が残らないように、もう一度入れる
                UpdateEntry(grid.Rows[i]);
            }
            grid.ClearSelection();
            if (typing) txt.Focus();
            UpdateButton();
        }

        void UpdateEntry(DataGridViewRow row)
        {
            var name = Convert.ToString(row.Cells["name"].Value);
            var cultivar = Convert.ToString(row.Cells["cultivar"].Value);
            var e = Catalog.Match(name + " " + cultivar);
            var dup = Dupes.Find(owned(), name, cultivar);
            row.Cells["entry"].Value = (dup != null ? "【登録済み】" : "") + (e == null ? "（図鑑にありません。名前だけ登録します）" : e.Name);
            row.Cells["entry"].Style.ForeColor = dup != null ? Theme.P.Amber : e == null ? Theme.P.Dim : Theme.P.Accent;
        }

        IEnumerable<DataGridViewRow> CheckedRows() => grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells["check"].Value is bool b && b);

        void UpdateButton()
        {
            var n = CheckedRows().Count();
            btnAdd.Text = n > 0 ? n + " 件を登録する" : "登録する";
            btnAdd.Enabled = n > 0 || txt.Text.Trim() != "";
            if (grid.Rows.Count > 0) lblInfo.Text = grid.Rows.Count + " 件見つかりました（登録済みの植物はチェックを外しています）。名前・品種・ジャンルは直せます。";
        }

        void Commit()
        {
            if (parseTimer.Enabled) { parseTimer.Stop(); Parse(); }   // 話し終わってすぐ Enter
            grid.EndEdit();
            var list = new List<Candidate>();
            foreach (var r in CheckedRows())
            {
                var c = (Candidate)r.Tag;
                c.Name = Convert.ToString(r.Cells["name"].Value).Trim();
                c.Cultivar = Convert.ToString(r.Cells["cultivar"].Value).Trim();
                c.Genre = Convert.ToString(r.Cells["genre"].Value);
                c.Date = DateTime.Today.ToString("yyyy-MM-dd");
                if (c.Name != "") list.Add(c);
            }
            if (list.Count == 0)
            {
                if (grid.Rows.Count > 0)
                {
                    // 全部登録済みだった
                    lblDone.Text = "登録済みの植物だけだったので、登録しませんでした（もう一度買ったときは、チェックを付けて登録すると「購入の記録」に入ります）。";
                    txt.Clear(); parseTimer.Stop(); grid.Rows.Clear(); UpdateButton();
                }
                txt.Focus();
                return;
            }
            var msg = add(list);
            total += list.Count;
            lblDone.Text = "✓ " + msg + "（この画面で計 " + total + " 件）。続けて次を話せます。";
            txt.Clear();
            parseTimer.Stop();
            grid.Rows.Clear();
            lblInfo.Text = "登録する植物がここに出ます。";
            UpdateButton();
            txt.Focus();
        }

        // ------------------------------------------------------------ 音声入力（Windows の音声入力 Win+H）

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        void StartVoice()
        {
            txt.Focus();
            txt.SelectionStart = txt.TextLength;
            if (txt.TextLength > 0 && !txt.Text.EndsWith("、")) txt.AppendText("、");
            BeginInvoke((Action)(() =>
            {
                try
                {
                    const byte LWin = 0x5B, H = 0x48; const uint Up = 2;
                    keybd_event(LWin, 0, 0, UIntPtr.Zero);
                    keybd_event(H, 0, 0, UIntPtr.Zero);
                    keybd_event(H, 0, Up, UIntPtr.Zero);
                    keybd_event(LWin, 0, Up, UIntPtr.Zero);
                }
                catch (Exception)
                {
                    MessageBox.Show(this, "音声入力を始められませんでした。入力欄をクリックしてから Windows キー + H を押してください。", Text);
                }
            }));
        }
    }
}
