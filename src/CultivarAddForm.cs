using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>品種名を打つと候補が出て、Enter で登録、すぐ次を打てる画面</summary>
    public class CultivarAddForm : Form
    {
        readonly TextBox txt;
        readonly ListView list;
        readonly Label lblInfo, lblDone;
        readonly Button btnAdd;
        readonly Settings settings;
        readonly Func<IEnumerable<Plant>> owned;
        readonly Func<List<Candidate>, string> add;
        string lastName = "";
        int total;

        /// <param name="add">登録する。結果の文を返す（空なら何も変わらなかった）</param>
        public CultivarAddForm(Settings settings, Func<IEnumerable<Plant>> owned, Func<List<Candidate>, string> add)
        {
            this.settings = settings;
            this.owned = owned;
            this.add = add;
            Ui.Setup(this, "品種名で登録（候補から選ぶ）", new Size(720, 600));
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16, 12, 16, 4) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note = Ui.Note("品種名を途中まで打つと候補が出ます。↑↓ で選んで Enter（またはダブルクリック）で登録すると、入力欄が空になり、続けて次を打てます。");
            note.MaximumSize = new Size(670, 0);
            p.Controls.Add(note);

            txt = new TextBox { Dock = DockStyle.Fill, Font = Ui.F(14f), Margin = new Padding(0, 6, 0, 0), MaxLength = 60 };
            Ui.SetCue(txt, "品種名（例: アイスバーグ、ピエール、アナベル）");
            txt.TextChanged += (s, e) => ShowHits();
            txt.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down) { Move(1); e.Handled = true; }
                else if (e.KeyCode == Keys.Up) { Move(-1); e.Handled = true; }
            };
            p.Controls.Add(txt);

            lblInfo = new Label { AutoSize = true, MaximumSize = new Size(670, 0), ForeColor = Theme.P.Sub, Margin = new Padding(0, 10, 0, 4) };
            p.Controls.Add(lblInfo);

            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Font = Ui.F(11f),
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(0),
            };
            list.Columns.Add("植物", 300);
            list.Columns.Add("ジャンル", 150);
            list.Columns.Add("", 200);
            list.SelectedIndexChanged += (s, e) => UpdateButton();
            list.MouseDoubleClick += (s, e) => { if (list.HitTest(e.Location).Item != null) Commit(); };
            p.Controls.Add(list);

            lblDone = new Label { AutoSize = true, MaximumSize = new Size(670, 0), ForeColor = Theme.P.Accent, Margin = new Padding(0, 8, 0, 0), Text = "" };
            p.Controls.Add(lblDone);

            btnAdd = Ui.Button("登録する", true);
            btnAdd.Click += (s, e) => Commit();
            var close = Ui.Button("閉じる");
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            AcceptButton = btnAdd;
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(close, btnAdd));
            Shown += (s, e) => txt.Focus();
            ShowHits();
        }

        CultivarSearch.Hit Selected => list.SelectedItems.Count == 0 ? null : (CultivarSearch.Hit)list.SelectedItems[0].Tag;

        void ShowHits()
        {
            var hits = CultivarSearch.Find(txt.Text, owned(), settings.Genres, lastName);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var h in hits)
            {
                var item = new ListViewItem(h.Label) { Tag = h };
                item.SubItems.Add(h.Genre);
                item.SubItems.Add(h.Owned ? "登録済み（購入の記録に追加）" : h.Guess ? "この植物の品種として登録" : "");
                list.Items.Add(item);
            }
            list.EndUpdate();
            // 種類だけの推測は、よく見ずに Enter で登録されないように選んでおかない（続けて同じ植物を登録しているときは選ぶ）。登録済みも同じ
            if (hits.Count > 0 && !hits[0].Owned && (!hits[0].Guess || lastName != "")) list.Items[0].Selected = true;
            lblInfo.Text = txt.Text.Trim() == "" ? "候補がここに出ます。"
                : hits.Count == 0 ? "候補がありません。もう少し打ってください。"
                : hits[0].Guess ? "この品種名は見つかりませんでした。どの植物の品種か選ぶと登録できます（一覧にない植物は「バラ ○○」のように植物名から打ってください）。"
                : hits.Any(h => h.Guess) ? "候補から選んでください。違うときは、下の「この植物の品種として登録」を選べます。"
                : "候補から選んでください。";
            UpdateButton();
        }

        new void Move(int step)
        {
            if (list.Items.Count == 0) return;
            var i = list.SelectedIndices.Count == 0 ? (step > 0 ? 0 : list.Items.Count - 1) : Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndices[0] + step));
            list.Items[i].Selected = true;
            list.EnsureVisible(i);
        }

        void UpdateButton() => btnAdd.Enabled = Selected != null;

        void Commit()
        {
            var h = Selected;
            if (h == null) return;
            var msg = add(new List<Candidate> { h.ToCandidate() });
            lastName = h.Name;
            if (msg != "") total++;
            lblDone.Text = msg == "" ? h.Label + " は登録済みで、今日の購入の記録もあります。" : "✓ " + msg + "（この画面で計 " + total + " 件）。続けて次を打てます。";
            txt.Clear();
            txt.Focus();
        }
    }
}
