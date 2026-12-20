using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>ギャラリーの写真を大きく見る（← → で前後、Delete で削除）</summary>
    public class PhotoViewerForm : Form
    {
        readonly Plant plant;
        int index;
        readonly PictureBox pic;
        readonly Label lblInfo;
        readonly Button btnCover;
        public event Action Changed;

        public PhotoViewerForm(Plant plant, int index)
        {
            this.plant = plant;
            this.index = index;
            Ui.Setup(this, plant.DisplayName + " の写真", new Size(1000, 760));
            ShowInTaskbar = true;
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
            Theme.SetRole(pic, Role.Image);
            pic.Click += (s, e) => Step(1);
            var bar = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(12, 8, 12, 10) };
            Theme.SetRole(bar, Role.Panel);
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblInfo = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.P.Sub };
            var prev = Ui.Button("← 前へ");
            var next = Ui.Button("次へ →");
            btnCover = Ui.Button("表紙にする");
            var del = Ui.Button("削除");
            var open = Ui.Button("ほかのアプリで開く");
            prev.Click += (s, e) => Step(-1);
            next.Click += (s, e) => Step(1);
            btnCover.Click += (s, e) => MakeCover();
            del.Click += (s, e) => Delete();
            open.Click += (s, e) => Ui.OpenUrl(Current);
            var fl = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
            fl.Controls.AddRange(new Control[] { prev, next, btnCover, open, del });
            bar.Controls.Add(lblInfo, 0, 0);
            bar.Controls.Add(fl, 1, 0);
            Controls.Add(pic);
            Controls.Add(bar);
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Left) { Step(-1); e.Handled = true; }
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Space) { Step(1); e.Handled = true; }
                else if (e.KeyCode == Keys.Delete) { Delete(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) Close();
            };
            Load += (s, e) => ShowCurrent();
            FormClosed += (s, e) => pic.Image?.Dispose();
        }

        string Current => index >= 0 && index < plant.Photos.Count ? Store.PhotoPath(plant.Photos[index]) : null;

        void ShowCurrent()
        {
            if (plant.Photos.Count == 0) { Close(); return; }
            index = (index % plant.Photos.Count + plant.Photos.Count) % plant.Photos.Count;
            var old = pic.Image;
            pic.Image = File.Exists(Current) ? Images.Load(Current) : null;
            old?.Dispose();
            var taken = File.Exists(Current) ? Images.TakenAt(Current) : DateTime.MinValue;
            lblInfo.Text = (index + 1) + " / " + plant.Photos.Count + (index == 0 ? "  ·  表紙" : "") +
                (taken != DateTime.MinValue ? "  ·  撮影 " + taken.ToString("yyyy/MM/dd HH:mm") : "");
            btnCover.Enabled = index > 0;
        }

        void Step(int d) { index += d; ShowCurrent(); }

        void MakeCover()
        {
            if (index <= 0) return;
            var rel = plant.Photos[index];
            plant.Photos.RemoveAt(index);
            plant.Photos.Insert(0, rel);
            index = 0;
            Changed?.Invoke();
            ShowCurrent();
        }

        void Delete()
        {
            if (Current == null) return;
            if (MessageBox.Show(this, "この写真を削除しますか？", "写真の削除", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var old = pic.Image; pic.Image = null; old?.Dispose();
            Store.DeletePhoto(plant.Photos[index]);
            plant.Photos.RemoveAt(index);
            Changed?.Invoke();
            ShowCurrent();
        }
    }
}
