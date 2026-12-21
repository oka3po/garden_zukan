using System;
using System.Drawing;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>新しい版のお知らせ（変更点を見て、ボタン 1 つで更新する）</summary>
    public class UpdateForm : Form
    {
        readonly ReleaseInfo release;
        readonly Settings settings;
        readonly ProgressBar bar;
        readonly Label lblState;
        readonly Button btnUpdate, btnSkip, btnLater;

        /// <summary>更新して、起動し直すためにアプリを閉じてほしいとき true</summary>
        public bool Restart { get; private set; }

        public UpdateForm(ReleaseInfo r, Settings settings)
        {
            release = r;
            this.settings = settings;
            Ui.Setup(this, "新しい版があります", new Size(560, 460));
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 14, 18, 4) };
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(new Label
            {
                Text = "ガーデニング図鑑 " + r.VersionText + " が出ています（今の版: " + Updater.Text(Updater.Current) + "）",
                AutoSize = true, Font = Ui.F(11f, FontStyle.Bold), Margin = new Padding(3, 0, 3, 6),
            });
            panel.Controls.Add(Ui.Note("植物のデータ・写真・設定はそのまま残ります。更新するとアプリが自動で起動し直します。"));
            var notes = new TextBox
            {
                Text = (r.Notes != "" ? r.Notes : "（変更点の説明はありません）").Replace("\n", Environment.NewLine),
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = Ui.F(9.5f),
            };
            panel.Controls.Add(notes);
            bar = new ProgressBar { Dock = DockStyle.Top, Height = 8, Visible = false, Margin = new Padding(3, 8, 3, 0) };
            panel.Controls.Add(bar);
            lblState = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 6, 3, 0) };
            var page = new LinkLabel { Text = "リリースのページを開く", AutoSize = true, Margin = new Padding(3, 6, 3, 0) };
            page.LinkClicked += (s, e) => Ui.OpenUrl(r.PageUrl);
            var foot = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            foot.Controls.Add(page);
            foot.Controls.Add(lblState);
            panel.Controls.Add(foot);

            btnUpdate = Ui.Button("更新して再起動", true);
            btnSkip = Ui.Button("この版はとばす");
            btnLater = Ui.Button("あとで");
            btnLater.DialogResult = DialogResult.Cancel;
            btnSkip.Click += (s, e) => { settings.SkipVersion = r.Tag; settings.Save(); DialogResult = DialogResult.Cancel; };
            btnUpdate.Click += async (s, e) => await Run();
            AcceptButton = btnUpdate; CancelButton = btnLater;
            Controls.Add(panel);
            Controls.Add(Ui.ButtonRow(btnSkip, btnLater, btnUpdate));
        }

        async System.Threading.Tasks.Task Run()
        {
            if (!Updater.CanWriteHere())
            {
                MessageBox.Show(this, "アプリの置き場所に書き込めないため、自動では更新できません（Program Files などに置いているときに起こります）。\n" +
                    "リリースのページから GardenZukan.exe をダウンロードして、今の exe と入れ替えてください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Ui.OpenUrl(release.PageUrl);
                return;
            }
            btnUpdate.Enabled = btnSkip.Enabled = btnLater.Enabled = false;
            bar.Visible = true;
            lblState.Text = "ダウンロードしています…";
            try
            {
                var file = await Updater.Download(release, new Progress<int>(p => { bar.Value = Math.Max(0, Math.Min(100, p)); lblState.Text = "ダウンロードしています… " + p + "%"; }));
                lblState.Text = "入れ替えています…";
                Updater.Install(file);
                settings.SkipVersion = "";
                settings.Save();
                Restart = true;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                bar.Visible = false;
                lblState.Text = "";
                btnUpdate.Enabled = btnSkip.Enabled = btnLater.Enabled = true;
                MessageBox.Show(this, "更新できませんでした: " + ex.Message + "\n今の版のまま使えます。リリースのページから手動でダウンロードすることもできます。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
