using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>1 つの植物について、文字か声で AI に質問する</summary>
    public class AiForm : Form
    {
        readonly Plant plant;
        readonly Settings settings;
        readonly Action saved;
        readonly RichTextBox talk;
        readonly TextBox txt, txtKey;
        readonly Button btnAsk, btnNote, btnMic;
        readonly CheckBox chkPhoto;
        readonly Control keyBox;
        readonly FlowLayoutPanel samples;
        readonly Label lblState;
        readonly List<Ai.Turn> turns;
        bool busy;

        // アプリを閉じるまで、植物ごとに続きから話せるようにする
        static readonly Dictionary<string, List<Ai.Turn>> talks = new Dictionary<string, List<Ai.Turn>>();
        public static readonly string[] Samples = { "今の時期にすることは？", "水やりはどのくらい？", "葉が黄色いのはなぜ？", "冬越しのしかたは？", "花を増やすには？" };

        /// <param name="saved">メモに残したとき（保存する）</param>
        public AiForm(Plant plant, Settings settings, Action saved)
        {
            this.plant = plant; this.settings = settings; this.saved = saved;
            if (!talks.TryGetValue(plant.Id, out turns)) talks[plant.Id] = turns = new List<Ai.Turn>();
            Ui.Setup(this, "AI に質問 — " + plant.DisplayName, new Size(720, 700));

            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16, 12, 16, 0) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (var i = 0; i < 3; i++) p.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // キーの設定（まだのとき、または「キーの設定」を押したとき）
            var kb = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3 };
            kb.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            kb.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            kb.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var how = Ui.Note("Google の Gemini を使います。はじめに 1 回だけ、キーを入れてください。\n" +
                "1. 「キーを作るページ」を開き、Google アカウントでログインして「API キーを作成」を押します。\n" +
                "2. できたキーをコピーして、下に貼り付けます（空のまま「保存」を押すと、入れたキーを消せます）。\n" +
                "キーはこの PC にだけ、暗号化して保存します。質問と、この植物の名前・場所・手入れの記録・メモ（チェックを付けたときは写真も）を Google に送ります。無料の枠では、送った内容が Google のサービスの改善に使われ、担当者が読むこともあります。人に知られたくないことは、質問やメモに書かないでください。");
            how.MaximumSize = new Size(660, 0);
            kb.Controls.Add(how, 0, 0); kb.SetColumnSpan(how, 3);
            txtKey = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true, Margin = new Padding(3, 5, 0, 6) };
            Ui.SetCue(txtKey, "ここにキーを貼り付け");
            var btnPage = Ui.Button("キーを作るページ");
            btnPage.Click += (s, e) => Ui.OpenUrl(Ai.KeyPage);
            var btnKey = Ui.Button("保存", true);
            btnKey.Click += (s, e) => SaveKey();
            kb.Controls.Add(txtKey, 0, 1); kb.Controls.Add(btnPage, 1, 1); kb.Controls.Add(btnKey, 2, 1);
            keyBox = kb;
            p.Controls.Add(kb, 0, 0);

            talk = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = Ui.F(11f), DetectUrls = false, Margin = new Padding(3, 4, 3, 8) };
            p.Controls.Add(talk, 0, 1);

            samples = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
            foreach (var q in Samples)
            {
                var b = Ui.Button(q);
                b.Margin = new Padding(0, 0, 6, 6);
                b.Click += (s, e) => { txt.Text = q; Ask(); };
                samples.Controls.Add(b);
            }
            p.Controls.Add(samples, 0, 2);

            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 2, 0, 0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            btnMic = Ui.Button("🎤 話す");
            btnMic.MinimumSize = new Size(92, 58); btnMic.Margin = new Padding(0, 0, 8, 0);
            btnMic.Click += (s, e) => { txt.Focus(); txt.SelectionStart = txt.TextLength; BeginInvoke((Action)(() => Ui.StartDictation(this))); };
            txt = new TextBox { Multiline = true, WordWrap = true, Dock = DockStyle.Fill, Height = 58, Font = Ui.F(12f), ScrollBars = ScrollBars.Vertical, MaxLength = 1000 };
            txt.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; e.Handled = true; Ask(); } };
            txt.TextChanged += (s, e) => UpdateButtons();
            btnAsk = Ui.Button("質問する", true);
            btnAsk.MinimumSize = new Size(100, 58); btnAsk.Margin = new Padding(8, 0, 0, 0);
            btnAsk.Click += (s, e) => Ask();
            row.Controls.Add(btnMic, 0, 0); row.Controls.Add(txt, 1, 0); row.Controls.Add(btnAsk, 2, 0);
            p.Controls.Add(row, 0, 3);

            var under = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
            chkPhoto = new CheckBox { Text = "いちばん新しい写真も見せる", AutoSize = true, Visible = LatestPhoto() != null };
            lblState = Ui.Note("話すときは Windows の音声入力（Win+H）を使います。答えは間違うことがあります。");
            under.Controls.Add(chkPhoto); under.Controls.Add(lblState);
            p.Controls.Add(under, 0, 4);

            var close = Ui.Button("閉じる");
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            var btnSet = Ui.Button("キーの設定");
            btnSet.Click += (s, e) => { keyBox.Visible = !keyBox.Visible; if (keyBox.Visible) txtKey.Focus(); };
            btnNote = Ui.Button("答えをメモに残す");
            btnNote.Click += (s, e) => KeepNote();
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(btnSet, btnNote, close));

            keyBox.Visible = Ai.Unprotect(settings.AiKey) == "";
            ShowTalk();
            UpdateButtons();
            Shown += (s, e) => { if (keyBox.Visible) txtKey.Focus(); else txt.Focus(); };
        }

        string LatestPhoto() => plant.Photos.OrderByDescending(Store.PhotoDate).Select(Store.PhotoPath).FirstOrDefault(File.Exists);

        void SaveKey()
        {
            var k = txtKey.Text.Trim();
            if (k == "" && settings.AiKey != "")
            {
                if (MessageBox.Show(this, "この PC からキーを消しますか？", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                settings.AiKey = ""; settings.Save();
                lblState.Text = "キーを消しました";
                return;
            }
            if (k == "" || k.Any(c => c <= ' ' || c > '~')) { lblState.Text = "キーを貼り付けてください（英数字と記号だけです）"; return; }
            try { settings.AiKey = Ai.Protect(k); settings.Save(); }
            catch (Exception ex) { lblState.Text = "キーを保存できませんでした: " + ex.Message; return; }
            txtKey.Text = "";
            keyBox.Visible = false;
            lblState.Text = "キーを保存しました。質問できます。";
            UpdateButtons();
            txt.Focus();
        }

        void UpdateButtons()
        {
            btnAsk.Enabled = !busy && txt.Text.Trim() != "";
            samples.Enabled = !busy;
            samples.Visible = turns.Count == 0;
            btnNote.Enabled = !busy && turns.Any(t => !t.Mine);
        }

        void ShowTalk(string waiting = null)
        {
            talk.Clear();
            void Put(string who, string text, Color c)
            {
                talk.SelectionFont = Ui.F(9f, FontStyle.Bold); talk.SelectionColor = c; talk.AppendText(who + "\n");
                talk.SelectionFont = Ui.F(11f); talk.SelectionColor = Theme.P.Text; talk.AppendText(text + "\n\n");
            }
            foreach (var t in turns) Put(t.Mine ? "あなた" : "AI", t.Text, t.Mine ? Theme.P.Sub : Theme.P.Accent);
            if (waiting != null) Put("AI", waiting, Theme.P.Accent);
            talk.SelectionStart = talk.TextLength;
            talk.ScrollToCaret();
        }

        async void Ask()
        {
            var q = txt.Text.Trim();
            if (busy || q == "") return;
            var key = Ai.Unprotect(settings.AiKey);
            if (key == "") { keyBox.Visible = true; lblState.Text = "先にキーを入れてください"; txtKey.Focus(); return; }
            busy = true;
            var mine = new Ai.Turn { Mine = true, Text = q };
            turns.Add(mine);
            txt.Text = "";
            lblState.Text = "";
            UpdateButtons();
            ShowTalk("考えています…");
            string error = null;
            try
            {
                byte[] photo = null;
                if (chkPhoto.Checked && LatestPhoto() is string file) photo = PhoneServer.Thumb(file, 1280);
                var map = plant.OnMap ? settings.Maps.FirstOrDefault(m => m.Id == plant.MapId) : null;
                var facts = Ai.Facts(plant, settings.WinterMin, DateTime.Today, plant.Location != "" ? plant.Location : map?.Name ?? "");
                var a = await Ai.Ask(key, facts, turns.ToList(), photo);
                turns.Add(new Ai.Turn { Text = a });
            }
            catch (InvalidOperationException ex) { error = ex.Message; }
            catch (Exception ex) { error = "うまくいきませんでした（" + ex.GetType().Name + "）"; }
            busy = false;
            if (error != null) turns.Remove(mine);
            if (IsDisposed) return;
            if (error != null) { if (txt.Text == "") txt.Text = q; lblState.Text = error; }
            UpdateButtons();
            ShowTalk();
            txt.Focus();
        }

        void KeepNote()
        {
            var i = turns.FindLastIndex(t => !t.Mine);
            if (i < 0) return;
            var add = NoteText(DateTime.Today, turns[i - 1].Text, turns[i].Text);
            if (plant.Note.Contains(add)) { lblState.Text = "この答えは、もうメモにあります"; return; }
            plant.Note = plant.Note.Trim() == "" ? add : plant.Note.TrimEnd() + "\n\n" + add;
            saved();
            lblState.Text = "最後の質問と答えを、この植物のメモに残しました";
        }

        public static string NoteText(DateTime day, string q, string a) => "【AI に質問 " + day.ToString("yyyy-MM-dd") + "】" + q + "\n" + a;
    }
}
