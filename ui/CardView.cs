using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace UiKit
{
    public enum BadgeKind { Red, Green, Amber, Blue, Gray, Dark }

    public class CardBadge
    {
        public string Text;
        public BadgeKind Kind;
        public CardBadge(string text, BadgeKind kind) { Text = text; Kind = kind; }
    }

    /// <summary>カード 1 枚分（画像・題名・補足・札）</summary>
    public class CardItem
    {
        public string Title = "", Meta = "", ToolTipText;
        public object Tag;
        public bool Watched;            // 右上に ✔
        public bool Playable;           // マウスを乗せると ▶ を出す
        public bool Dim;                // 少し薄く表示（持っている作品など）
        public bool TitleAlert;         // 題名を赤で表示（予約中など）
        public string Corner;           // 右下（再生時間など）
        public string Placeholder = "読み込み中";
        public readonly List<CardBadge> Badges = new List<CardBadge>();
        internal CardView Owner;
        internal Bitmap scaled;
        internal Size scaledFor;
        Image image;

        /// <summary>カードの画像。カードの一覧が持ち主になり、消すときに破棄する</summary>
        public Image Image
        {
            get => image;
            set
            {
                if (image == value) return;
                var old = image;
                image = value;
                DropScaled();
                old?.Dispose();
                Refresh();
            }
        }

        public bool Selected => Owner != null && Owner.SelectedItem == this;
        public int Index => Owner?.Items.IndexOf(this) ?? -1;
        public void Refresh() => Owner?.InvalidateItem(this);

        internal void DropScaled()
        {
            scaled?.Dispose();
            scaled = null;
            scaledFor = Size.Empty;
        }

        internal void DisposeImages()
        {
            DropScaled();
            image?.Dispose();
            image = null;
        }
    }

    /// <summary>
    /// 画像付きのカードを並べる一覧（手持ちの動画・新作・画像）。
    /// ListView の代わり。横幅に合わせて列の数とカードの幅が決まる
    /// </summary>
    public class CardView : ScrollableControl
    {
        public class ItemList : IEnumerable<CardItem>
        {
            readonly CardView owner;
            readonly List<CardItem> list = new List<CardItem>();
            internal ItemList(CardView o) { owner = o; }
            public int Count => list.Count;
            public CardItem this[int i] => list[i];
            public int IndexOf(CardItem c) => list.IndexOf(c);
            public void Add(CardItem c) { c.Owner = owner; list.Add(c); owner.Changed(); }
            public void AddRange(IEnumerable<CardItem> items) { foreach (var c in items) { c.Owner = owner; list.Add(c); } owner.Changed(); }
            public void Clear()
            {
                foreach (var c in list) { c.DisposeImages(); c.Owner = null; }
                list.Clear();
                owner.ClearSelection();
                owner.Changed();
            }
            public IEnumerator<CardItem> GetEnumerator() => list.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
        }

        public readonly ItemList Items;
        public event EventHandler SelectedIndexChanged;
        public event EventHandler ItemActivate;

        /// <summary>小・中・大それぞれの、カードのいちばん狭い幅（96dpi のときのピクセル）</summary>
        public int[] Widths = { 160, 210, 290 };
        /// <summary>画像の高さ ÷ 幅</summary>
        public float Aspect = 10f / 16f;
        public int TitleLines = 2;
        public bool ShowMeta = true;

        int sizeIndex = 1;
        public int SizeIndex
        {
            get => sizeIndex;
            set { sizeIndex = Math.Max(0, Math.Min(2, value)); Relayout(); }
        }

        CardItem selected, hot;
        int updating;
        int cols = 1, cardW, imgH, cellH;
        float dpi = 1f;
        const int Pad = 14, Gap = 14;
        readonly ToolTip tip = new ToolTip { InitialDelay = 600, ReshowDelay = 200 };
        Font titleFont, metaFont, badgeFont, cornerFont, playFont;

        public CardView()
        {
            Items = new ItemList(this);
            DoubleBuffered = true;
            ResizeRedraw = true;
            AutoScroll = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TabStop = true;
            Theme.Changed += OnThemeChanged;
        }

        void OnThemeChanged() { foreach (var c in Items) c.DropScaled(); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Theme.Changed -= OnThemeChanged; Items.Clear(); tip.Dispose(); }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
            Relayout();
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); titleFont = null; Relayout(); }

        void MakeFonts()
        {
            if (titleFont != null) return;
            var fam = Font.FontFamily;
            titleFont = new Font(fam, 9.5f, FontStyle.Bold);
            metaFont = new Font(fam, 8.5f);
            badgeFont = new Font(fam, 7.5f, FontStyle.Bold);
            cornerFont = new Font(fam, 8f, FontStyle.Bold);
            playFont = new Font(fam, 15f, FontStyle.Bold);
        }

        public void BeginUpdate() { updating++; }
        public void EndUpdate() { if (--updating <= 0) { updating = 0; Relayout(); } }

        void Changed() { if (updating == 0) Relayout(); }

        int S(int px) => (int)Math.Round(px * dpi);

        int TextHeight()
        {
            MakeFonts();
            var h = S(8) + titleFont.Height * TitleLines + S(2);
            if (ShowMeta) h += metaFont.Height + S(2);
            return h + S(6);
        }

        void Relayout()
        {
            if (!IsHandleCreated) return;
            // スクロールバーが出たり消えたりすると横幅が変わるので、もう一度並べ直す
            for (var i = 0; i < 3; i++)
            {
                var before = UsableWidth;
                LayoutOnce();
                if (UsableWidth == before) break;
            }
            Invalidate();
        }

        static readonly bool OnMono = Type.GetType("Mono.Runtime") != null;

        /// <summary>カードを並べられる横幅（Mono ではスクロールバーが中に重なるので、その分を引く）</summary>
        int UsableWidth => ClientSize.Width - (OnMono && VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);

        void LayoutOnce()
        {
            var w = UsableWidth - S(Pad) * 2;
            var min = S(Widths[sizeIndex]);
            cols = Math.Max(1, (w + S(Gap)) / (min + S(Gap)));
            cardW = Math.Max(S(60), (w - (cols - 1) * S(Gap)) / cols);
            imgH = (int)(cardW * Aspect);
            cellH = imgH + TextHeight();
            var rows = (Items.Count + cols - 1) / cols;
            var total = rows == 0 ? 0 : S(Pad) * 2 + rows * cellH + (rows - 1) * S(Gap);
            AutoScrollMinSize = new Size(0, total);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            var before = cardW;
            Relayout();
            if (before != cardW) foreach (var c in Items) c.DropScaled();
        }

        Rectangle CellRect(int index)
        {
            var r = index / cols;
            var c = index % cols;
            return new Rectangle(S(Pad) + c * (cardW + S(Gap)), S(Pad) + r * (cellH + S(Gap)) + AutoScrollPosition.Y, cardW, cellH);
        }

        public CardItem GetItemAt(Point p)
        {
            for (var i = 0; i < Items.Count; i++)
            {
                var r = CellRect(i);
                if (r.Bottom < 0) continue;
                if (r.Top > ClientSize.Height) break;
                if (r.Contains(p)) return Items[i];
            }
            return null;
        }

        internal void InvalidateItem(CardItem c)
        {
            var i = Items.IndexOf(c);
            if (i < 0) return;
            var r = CellRect(i);
            r.Inflate(S(4), S(4));
            Invalidate(r);
        }

        // ------------------------------------------------------------ 選択

        public CardItem SelectedItem => selected;

        public void Select(CardItem c)
        {
            if (c != null && c.Owner != this) return;
            if (c == selected) return;
            var old = selected;
            selected = c;
            if (old != null) InvalidateItem(old);
            if (c != null) InvalidateItem(c);
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }

        void ClearSelection()
        {
            var had = selected != null;
            selected = null;
            hot = null;
            if (had) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }

        public void EnsureVisible(CardItem c)
        {
            var i = Items.IndexOf(c);
            if (i < 0 || !IsHandleCreated) return;
            var r = CellRect(i);
            var y = -AutoScrollPosition.Y;
            if (r.Top < 0) AutoScrollPosition = new Point(0, y + r.Top - S(Pad));
            else if (r.Bottom > ClientSize.Height) AutoScrollPosition = new Point(0, y + r.Bottom - ClientSize.Height + S(Pad));
        }

        // ------------------------------------------------------------ マウス・キー

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var c = GetItemAt(e.Location);
            if (c != null) Select(c);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && GetItemAt(e.Location) is CardItem c && c == selected)
                ItemActivate?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var c = GetItemAt(e.Location);
            if (c == hot) return;
            var old = hot;
            hot = c;
            if (old != null) InvalidateItem(old);
            if (c != null) InvalidateItem(c);
            tip.SetToolTip(this, c?.ToolTipText);
            Cursor = c != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot != null) { var old = hot; hot = null; InvalidateItem(old); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // スクロールを少し速くする（1 段で 1 行の半分くらい）
            var y = -AutoScrollPosition.Y - Math.Sign(e.Delta) * Math.Max(S(60), cellH / 2);
            AutoScrollPosition = new Point(0, Math.Max(0, y));
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: case Keys.Enter:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Items.Count == 0) return;
            var i = selected == null ? -1 : Items.IndexOf(selected);
            var page = Math.Max(1, ClientSize.Height / Math.Max(1, cellH + S(Gap))) * cols;
            var next = i;
            switch (e.KeyCode)
            {
                case Keys.Left: next = i - 1; break;
                case Keys.Right: next = i + 1; break;
                case Keys.Up: next = i < 0 ? 0 : i - cols; break;
                case Keys.Down: next = i < 0 ? 0 : i + cols; break;
                case Keys.Home: next = 0; break;
                case Keys.End: next = Items.Count - 1; break;
                case Keys.PageUp: next = i - page; break;
                case Keys.PageDown: next = i + page; break;
                case Keys.Enter:
                    if (selected != null) ItemActivate?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return;
                default: return;
            }
            next = Math.Max(0, Math.Min(Items.Count - 1, next));
            Select(Items[next]);
            EnsureVisible(Items[next]);
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (selected != null) InvalidateItem(selected); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if (selected != null) InvalidateItem(selected); }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }

        // ------------------------------------------------------------ 描画

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            MakeFonts();
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (var i = 0; i < Items.Count; i++)
            {
                var r = CellRect(i);
                if (r.Bottom < e.ClipRectangle.Top - S(4)) continue;
                if (r.Top > e.ClipRectangle.Bottom + S(4)) break;
                DrawCard(g, Items[i], r);
            }
        }

        static Color KindColor(BadgeKind k)
        {
            var P = Theme.P;
            switch (k)
            {
                case BadgeKind.Red: return P.Red;
                case BadgeKind.Green: return P.Green;
                case BadgeKind.Amber: return P.Amber;
                case BadgeKind.Blue: return Palette.Hex(P.IsDark ? 0x4c8dff : 0x2f6fe4);
                case BadgeKind.Dark: return Color.FromArgb(20, 22, 26);
                default: return Color.FromArgb(110, 116, 126);
            }
        }

        void DrawCard(Graphics g, CardItem c, Rectangle r)
        {
            var P = Theme.P;
            var radius = S(10);
            var img = new Rectangle(r.X, r.Y, r.Width, imgH);
            var isSel = c == selected;
            var isHot = c == hot;

            // 画像（角を丸くする）
            using (var path = Theme.Round(img, radius))
            {
                var bmp = Scaled(c, img.Size);
                if (bmp != null)
                {
                    using (var brush = new TextureBrush(bmp, WrapMode.Clamp))
                    {
                        brush.TranslateTransform(img.X, img.Y);
                        g.FillPath(brush, path);
                    }
                }
                else
                {
                    using (var b = new SolidBrush(P.Panel2)) g.FillPath(b, path);
                    TextRenderer.DrawText(g, c.Placeholder, metaFont, img, P.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (c.Dim)
                    using (var b = new SolidBrush(Color.FromArgb(P.IsDark ? 110 : 120, P.Bg))) g.FillPath(b, path);
                if (isHot && c.Playable)
                    using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillPath(b, path);
                if (isSel || isHot)
                {
                    var w = isSel ? S(3) : S(2);
                    var outer = Rectangle.Inflate(img, w / 2 + 1, w / 2 + 1);
                    using (var p2 = Theme.Round(outer, radius + w / 2 + 1))
                    using (var pen = new Pen(isSel ? P.Accent : Theme.Alpha(P.Accent, 170), w))
                        g.DrawPath(pen, p2);
                }
            }

            // 左上の札
            float bx = img.X + S(8), by = img.Y + S(8);
            foreach (var b in c.Badges)
            {
                var size = Theme.PillSize(g, b.Text, badgeFont);
                if (bx + size.Width > img.Right - S(30)) break;
                var rr = new RectangleF(bx, by, size.Width, size.Height);
                Theme.FillRound(g, b.Kind == BadgeKind.Gray || b.Kind == BadgeKind.Dark ? Color.FromArgb(190, 20, 22, 26) : KindColor(b.Kind), rr, S(4));
                TextRenderer.DrawText(g, b.Text, badgeFont, Rectangle.Round(rr), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                bx += size.Width + S(5);
            }

            // 右上の ✔（見た動画）
            if (c.Watched)
            {
                var d = S(22);
                var cr = new Rectangle(img.Right - d - S(8), img.Y + S(8), d, d);
                using (var b = new SolidBrush(P.Green)) g.FillEllipse(b, cr);
                using (var pen = new Pen(Color.White, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cr.X + d * 0.28f, cr.Y + d * 0.52f),
                        new PointF(cr.X + d * 0.44f, cr.Y + d * 0.68f),
                        new PointF(cr.X + d * 0.74f, cr.Y + d * 0.36f),
                    });
            }

            // 右下（再生時間）
            if (!string.IsNullOrEmpty(c.Corner))
            {
                var size = TextRenderer.MeasureText(g, c.Corner, cornerFont, Size.Empty, TextFormatFlags.NoPadding);
                var cr = new RectangleF(img.Right - size.Width - S(14), img.Bottom - size.Height - S(12), size.Width + S(8), size.Height + S(4));
                Theme.FillRound(g, Color.FromArgb(200, 10, 10, 12), cr, S(4));
                TextRenderer.DrawText(g, c.Corner, cornerFont, Rectangle.Round(cr), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            // マウスを乗せたときの ▶
            if (isHot && c.Playable)
            {
                var d = S(46);
                var pr = new Rectangle(img.X + (img.Width - d) / 2, img.Y + (img.Height - d) / 2, d, d);
                using (var b = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.FillEllipse(b, pr);
                var cx = pr.X + d * 0.54f;
                var cy = pr.Y + d / 2f;
                var t = d * 0.2f;
                using (var b = new SolidBrush(Color.FromArgb(20, 20, 24)))
                    g.FillPolygon(b, new[] { new PointF(cx - t * 0.8f, cy - t), new PointF(cx - t * 0.8f, cy + t), new PointF(cx + t, cy) });
            }

            // 題名と補足
            var ty = img.Bottom + S(8);
            var titleColor = c.TitleAlert ? P.Red : c.Dim ? P.Sub : P.Text;
            var tr = new Rectangle(r.X + S(2), ty, r.Width - S(4), titleFont.Height * TitleLines + S(2));
            TextRenderer.DrawText(g, c.Title, titleFont, tr, titleColor,
                (TitleLines > 1 ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine) | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl);
            if (ShowMeta && !string.IsNullOrEmpty(c.Meta))
            {
                // 題名が 1 行で収まるときは、補足をすぐ下に詰める
                var used = TextRenderer.MeasureText(g, c.Title, titleFont, new Size(tr.Width, tr.Height),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl).Height;
                var top = ty + Math.Min(tr.Height, Math.Max(titleFont.Height, used));
                var mr = new Rectangle(r.X + S(2), top + S(3), r.Width - S(4), metaFont.Height + S(2));
                TextRenderer.DrawText(g, c.Meta, metaFont, mr, P.Sub, TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }

        /// <summary>画像を、カードの大きさに合わせて切り抜いて縮めたもの（作ったものは覚えておく）</summary>
        static Bitmap Scaled(CardItem c, Size size)
        {
            if (c.Image == null || size.Width <= 0 || size.Height <= 0) return null;
            if (c.scaled != null && c.scaledFor == size) return c.scaled;
            c.DropScaled();
            try
            {
                var src = c.Image;
                var bmp = new Bitmap(size.Width, size.Height);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Black);
                    // 余白が出ないように、はみ出す分を切り取る（中央に合わせる）
                    var scale = Math.Max((float)size.Width / src.Width, (float)size.Height / src.Height);
                    var w = src.Width * scale;
                    var h = src.Height * scale;
                    using (var ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(src, new Rectangle((int)((size.Width - w) / 2), (int)((size.Height - h) / 2), (int)Math.Ceiling(w), (int)Math.Ceiling(h)),
                            0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                }
                c.scaled = bmp;
                c.scaledFor = size;
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>一覧に入れる画像を、表示に十分な大きさに縮める（大きな画像をそのまま持たないように）</summary>
        public static Bitmap Shrink(Image src, int maxWidth)
        {
            if (src == null) return null;
            var scale = Math.Min(1f, (float)maxWidth / src.Width);
            var w = Math.Max(1, (int)(src.Width * scale));
            var h = Math.Max(1, (int)(src.Height * scale));
            var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            return bmp;
        }
    }
}
