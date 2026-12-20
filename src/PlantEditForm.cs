using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>植物を 1 つ登録・編集する</summary>
    public class PlantEditForm : Form
    {
        readonly Plant plant;
        readonly bool isNew;
        readonly TextBox txtName, txtCultivar, txtShop, txtPrice, txtUrl, txtCold, txtNote;
        readonly ComboBox cmbGenre, cmbEntry, cmbLocation, cmbHeat;
        readonly DateTimePicker dtPurchased;
        readonly Label lblMatch, lblPhotos;
        readonly List<string> newPhotos = new List<string>();
        bool genreTouched;

        public PlantEditForm(Plant plant, Settings settings, bool isNew)
        {
            this.plant = plant;
            this.isNew = isNew;
            Ui.Setup(this, isNew ? "植物を追加" : "「" + plant.DisplayName + "」を編集", new Size(640, 720));

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 14, 16, 4), AutoScroll = true };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            void Row(string label, Control c, string note = null)
            {
                var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.P.Sub, Margin = new Padding(3, 8, 3, 3) };
                c.Dock = DockStyle.Fill;
                c.Margin = new Padding(3, 4, 3, note == null ? 4 : 0);
                grid.Controls.Add(l);
                grid.Controls.Add(c);
                if (note != null)
                {
                    grid.Controls.Add(new Label());
                    grid.Controls.Add(Ui.Note(note));
                }
            }

            txtName = new TextBox { Text = plant.Name, Font = Ui.F(11f) };
            txtName.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            txtName.AutoCompleteSource = AutoCompleteSource.CustomSource;
            var names = new AutoCompleteStringCollection();
            names.AddRange(Catalog.Entries.Select(x => x.Name.Split('（')[0]).Concat(Catalog.Entries.SelectMany(x => x.Aliases)).Distinct().ToArray());
            txtName.AutoCompleteCustomSource = names;
            txtCultivar = new TextBox { Text = plant.Cultivar };
            cmbGenre = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbGenre.Items.AddRange(settings.Genres.Cast<object>().ToArray());
            if (plant.Genre != "" && !settings.Genres.Contains(plant.Genre)) cmbGenre.Items.Add(plant.Genre);
            cmbGenre.SelectedItem = plant.Genre;
            if (cmbGenre.SelectedIndex < 0) cmbGenre.SelectedIndex = cmbGenre.Items.Count - 1;
            cmbGenre.SelectionChangeCommitted += (s, e) => genreTouched = true;
            genreTouched = !isNew;

            cmbEntry = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true };
            cmbEntry.Items.Add("自動（名前から探す）");
            cmbEntry.Items.Add("図鑑を使わない");
            foreach (var e in Catalog.Entries.OrderBy(x => x.Genre).ThenBy(x => x.Name)) cmbEntry.Items.Add(e);
            cmbEntry.SelectedIndex = plant.CatalogKey == "" ? 0 : plant.CatalogKey == "-" ? 1 : Math.Max(0, cmbEntry.Items.IndexOf(Catalog.Get(plant.CatalogKey)));
            cmbEntry.Format += (s, e) => { if (e.ListItem is Catalog.Entry en) e.Value = en.Genre + " ／ " + en.Name; };
            lblMatch = new Label { AutoSize = true, ForeColor = Theme.P.Accent, Margin = new Padding(3, 0, 3, 6) };

            dtPurchased = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", ShowCheckBox = true };
            if (DateTime.TryParse(plant.PurchasedOn, CultureInfo.InvariantCulture, DateTimeStyles.None, out var pd)) { dtPurchased.Value = pd; dtPurchased.Checked = true; }
            else dtPurchased.Checked = false;
            txtShop = new TextBox { Text = plant.Shop };
            txtPrice = new TextBox { Text = plant.Price };
            txtUrl = new TextBox { Text = plant.Url };
            cmbLocation = new ComboBox { Text = plant.Location };
            cmbLocation.Items.AddRange(new object[] { "地植え", "鉢植え", "ハンギング", "ベランダ", "室内", "温室" });
            cmbHeat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbHeat.Items.Add("図鑑のまま");
            for (var i = 1; i <= 5; i++) cmbHeat.Items.Add(i + " " + Catalog.HeatNames[i]);
            cmbHeat.SelectedIndex = Math.Max(0, Math.Min(5, plant.HeatOverride));
            txtCold = new TextBox { Text = plant.ColdOverride.HasValue ? plant.ColdOverride.Value.ToString("0.#", CultureInfo.InvariantCulture) : "" };
            txtNote = new TextBox { Text = plant.Note.Replace("\n", "\r\n"), Multiline = true, Height = 90, ScrollBars = ScrollBars.Vertical };

            var photoRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var btnPhoto = new Button { Text = "写真を選ぶ…", AutoSize = true };
            lblPhotos = new Label { AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(8, 8, 3, 3) };
            btnPhoto.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Filter = "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff" })
                    if (d.ShowDialog(this) == DialogResult.OK) { newPhotos.AddRange(d.FileNames); UpdatePhotos(); }
            };
            photoRow.Controls.Add(btnPhoto);
            photoRow.Controls.Add(lblPhotos);

            Row("植物名", txtName);
            Row("品種名", txtCultivar);
            Row("ジャンル", cmbGenre);
            Row("図鑑の項目", cmbEntry);
            grid.Controls.Add(new Label());
            grid.Controls.Add(lblMatch);
            Row("写真", photoRow, "写真はドロップでも追加できます。あとから詳細画面でいくらでも追加できます");
            Row("購入日", dtPurchased);
            Row("お店", txtShop);
            Row("価格", txtPrice);
            Row("購入ページ", txtUrl);
            Row("植えている場所", cmbLocation);
            Row("耐暑性", cmbHeat, "図鑑と違うときや、図鑑にない植物のときに設定します");
            Row("耐寒温度（℃）", txtCold, "例: -5（空欄なら図鑑の値）");
            Row("メモ", txtNote);
            UpdatePhotos();

            var ok = Ui.Button(isNew ? "追加" : "保存", true);
            var cancel = Ui.Button("キャンセル");
            ok.Click += (s, e) => Commit();
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(grid);
            Controls.Add(Ui.ButtonRow(cancel, ok));

            txtName.TextChanged += (s, e) => UpdateMatch();
            txtCultivar.TextChanged += (s, e) => UpdateMatch();
            cmbEntry.SelectedIndexChanged += (s, e) => UpdateMatch();
            UpdateMatch();

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) { newPhotos.AddRange(f.Where(Images.IsImage)); UpdatePhotos(); } };
            Shown += (s, e) => txtName.Focus();
        }

        void UpdatePhotos()
        {
            var have = plant.Photos.Count;
            lblPhotos.Text = (have > 0 ? "登録済み " + have + " 枚" : "") + (newPhotos.Count > 0 ? (have > 0 ? "・" : "") + "追加 " + newPhotos.Count + " 枚" : have == 0 ? "まだありません" : "");
        }

        Catalog.Entry CurrentEntry()
        {
            if (cmbEntry.SelectedIndex == 1) return null;
            if (cmbEntry.SelectedItem is Catalog.Entry e) return e;
            return Catalog.Match(txtName.Text + " " + txtCultivar.Text);
        }

        void UpdateMatch()
        {
            var e = CurrentEntry();
            if (e == null) { lblMatch.Text = cmbEntry.SelectedIndex == 1 ? "図鑑を使いません" : "図鑑に見つかりません（耐暑性・耐寒性は下で入れられます）"; lblMatch.ForeColor = Theme.P.Sub; return; }
            lblMatch.ForeColor = Theme.P.Accent;
            lblMatch.Text = "図鑑: " + e.Name + "（" + e.Genre + "・耐暑性 " + Catalog.HeatLabel(e.Heat) + "・耐寒性 " + Catalog.ColdLabel(e.Cold) + "）";
            if (!genreTouched && cmbGenre.Items.Contains(e.Genre)) cmbGenre.SelectedItem = e.Genre;
        }

        void Commit()
        {
            var name = txtName.Text.Trim();
            if (name == "") { MessageBox.Show(this, "植物名を入れてください", Text); txtName.Focus(); return; }
            double? cold = null;
            if (txtCold.Text.Trim() != "")
            {
                if (!double.TryParse(txtCold.Text.Trim().Replace("℃", "").Replace("−", "-").Replace("ー", "-"), NumberStyles.Float, CultureInfo.InvariantCulture, out var c))
                { MessageBox.Show(this, "耐寒温度は数字で入れてください（例: -5）", Text); txtCold.Focus(); return; }
                cold = c;
            }
            plant.Name = name;
            plant.Cultivar = txtCultivar.Text.Trim();
            plant.Genre = cmbGenre.SelectedItem as string ?? "";
            plant.CatalogKey = cmbEntry.SelectedIndex == 0 ? "" : cmbEntry.SelectedIndex == 1 ? "-" : ((Catalog.Entry)cmbEntry.SelectedItem).Key;
            plant.PurchasedOn = dtPurchased.Checked ? dtPurchased.Value.ToString("yyyy-MM-dd") : "";
            plant.Shop = txtShop.Text.Trim();
            plant.Price = txtPrice.Text.Trim();
            plant.Url = txtUrl.Text.Trim();
            plant.Location = cmbLocation.Text.Trim();
            plant.HeatOverride = cmbHeat.SelectedIndex;
            plant.ColdOverride = cold;
            plant.Note = txtNote.Text.Replace("\r\n", "\n").Trim();
            foreach (var f in newPhotos.OrderBy(Images.TakenAt))
                try { plant.Photos.Add(Store.ImportPhoto(plant, f)); } catch { }
            DialogResult = DialogResult.OK;
        }
    }
}
