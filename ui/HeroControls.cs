using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using UiKit;

namespace UiKit
{
    /// <summary>角の丸い写真。画像がないときは頭文字を出す</summary>
    public class RoundPicture : PictureBox
    {
        public string Initial = "";
        public int Radius = 12;

        public RoundPicture()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SizeMode = PictureBoxSizeMode.Normal;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;
            using (var path = Theme.Round(r, Radius))
            {
                if (Image != null)
                {
                    // 枠いっぱいに、はみ出す分は切り取る（上に合わせる: 顔が切れないように）
                    var img = Image;
                    var scale = Math.Max((float)r.Width / img.Width, (float)r.Height / img.Height);
                    var w = img.Width * scale;
                    var h = img.Height * scale;
                    var state = g.Save();
                    g.SetClip(path);
                    g.DrawImage(img, new RectangleF(r.X + (r.Width - w) / 2, r.Y, w, h));
                    g.Restore(state);
                    // 縁をなめらかにする
                    using (var pen = new Pen(Parent?.BackColor ?? Theme.P.Bg, 2f)) g.DrawPath(pen, path);
                }
                else
                {
                    var P = Theme.P;
                    using (var b = new LinearGradientBrush(r, Theme.Mix(P.Accent, P.Panel2, 0.55), Theme.Mix(P.Red, P.Panel2, 0.6), 45f))
                        g.FillPath(b, path);
                    using (var f = new Font(Font.FontFamily, Math.Max(12f, r.Width / 4f), FontStyle.Bold))
                        TextRenderer.DrawText(g, Initial, f, r, Color.FromArgb(230, 255, 255, 255),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
        }
    }

    /// <summary>小さな札（「手持ち 12 本」「★ 新作 2」など）</summary>
    public class Chip : Control
    {
        public BadgeKind? Kind;   // null なら目立たない灰色

        public Chip(string text, BadgeKind? kind = null)
        {
            Text = text;
            Kind = kind;
            DoubleBuffered = true;
            Margin = new Padding(0, 0, 6, 0);
            Font = new Font("Yu Gothic UI", 8.5f, FontStyle.Bold);
            Size = GetPreferredSize(Size.Empty);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var s = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding);
            return new Size(s.Width + 18, s.Height + 8);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Size = GetPreferredSize(Size.Empty); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var color = Kind.HasValue ? KindColor(Kind.Value) : P.Sub;
            var back = Kind.HasValue ? Theme.Mix(Parent?.BackColor ?? P.Bg, color, P.IsDark ? 0.2 : 0.14) : P.Panel2;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, back, r, r.Height / 2);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        internal static Color KindColor(BadgeKind k)
        {
            var P = Theme.P;
            switch (k)
            {
                case BadgeKind.Red: return P.Red;
                case BadgeKind.Green: return P.Green;
                case BadgeKind.Amber: return P.Amber;
                case BadgeKind.Blue: return Palette.Hex(P.IsDark ? 0x4c8dff : 0x2f6fe4);
                default: return P.Sub;
            }
        }
    }

    /// <summary>「最新作」「予約中」の 1 行（角の丸い箱。クリックでその作品へ移る）</summary>
    public class HeroRow : Control
    {
        public string Head = "", When = "", Pill = "";
        public BadgeKind PillKind = BadgeKind.Gray;
        bool hot;
        Font headFont, titleFont, pillFont;

        public HeroRow()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Height = 34;
            Margin = new Padding(0, 0, 0, 6);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            if (headFont == null)
            {
                headFont = new Font(Font.FontFamily, 8.5f);
                titleFont = new Font(Font.FontFamily, 9.5f, FontStyle.Bold);
                pillFont = new Font(Font.FontFamily, 8.5f, FontStyle.Bold);
            }
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, hot ? Theme.Mix(P.Panel2, P.Text, 0.06) : P.Panel2, r, 8);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            // 右端の札
            var pillW = 0;
            if (!string.IsNullOrEmpty(Pill))
            {
                var ps = Theme.PillSize(g, Pill, pillFont);
                pillW = ps.Width;
                Theme.Pill(g, Pill, pillFont, Chip.KindColor(PillKind), Width - ps.Width - 10, (Height - ps.Height) / 2f);
            }
            var x = 12;
            var hw = TextRenderer.MeasureText(g, Head, headFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, Head, headFont, new Rectangle(x, 0, hw + 2, Height), P.Sub, flags);
            x += Math.Max(hw, 40) + 10;
            // 発売日（狭いときは「何日前」を省く）
            var date = Width >= 560 || When.Length <= 10 ? When : When.Substring(0, 10);
            var dw = TextRenderer.MeasureText(g, date, headFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, date, headFont, new Rectangle(x, 0, dw + 2, Height), P.Sub, flags);
            x += dw + 12;
            var right = Width - pillW - 22;
            TextRenderer.DrawText(g, Text, titleFont, new Rectangle(x, 0, Math.Max(0, right - x), Height), hot ? P.Accent : P.Text, flags | TextFormatFlags.EndEllipsis);
        }
    }
}
