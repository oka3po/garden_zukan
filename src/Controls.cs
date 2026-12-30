using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>画面づくりの小さな道具</summary>
    public static class Ui
    {
        public const string FontName = "Yu Gothic UI";
        public static Font F(float size, FontStyle style = FontStyle.Regular) => new Font(FontName, size, style);

        /// <summary>画面の共通の初期設定（フォント・配色）</summary>
        public static void Setup(Form f, string title, Size size)
        {
            f.Text = title;
            f.Font = F(9.5f);
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.StartPosition = FormStartPosition.CenterParent;
            f.Size = size;
            f.MinimumSize = new Size(Math.Min(size.Width, 520), Math.Min(size.Height, 360));
            f.ShowInTaskbar = false;
            f.KeyPreview = true;
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Theme.Attach(f);
        }

        public static Label EmptyLabel(string text = "") => new Label
        {
            Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.P.Sub,
            Font = F(11f), Visible = false,
        };

        public static Label Note(string text) => new Label { Text = text, AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 4, 3, 6) };

        public static Label Heading(string text) => new Label { Text = text, AutoSize = true, Font = F(10.5f, FontStyle.Bold), Margin = new Padding(0, 12, 3, 4) };

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(88, 32), Padding = new Padding(8, 2, 8, 2), Margin = new Padding(6, 0, 0, 0), Cursor = Cursors.Hand };
            if (primary) Theme.Primary(b);
            return b;
        }

        /// <summary>ツールバー用の平らなボタン（アイコン付き）</summary>
        public static Button ToolButton(string text, string glyph)
        {
            var b = new Button
            {
                Text = text, Tag = glyph, AutoSize = true, Height = 32, Margin = new Padding(0, 0, 2, 0), Padding = new Padding(4, 0, 6, 0),
                TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand,
            };
            Theme.SetRole(b, Role.Ghost);
            SetGlyph(b, glyph);
            return b;
        }

        public static void SetGlyph(ButtonBase b, string glyph, Color? color = null)
        {
            var old = b.Image;
            b.Image = Theme.GlyphImage(glyph, 16, color ?? Theme.P.Sub);
            old?.Dispose();
        }

        public static void SetCue(TextBox box, string text)
        {
            // Windows の「入力欄の薄い案内文字」を使う
            box.HandleCreated += (s, e) =>
            {
                try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) SendMessage(box.Handle, 0x1501, (IntPtr)1, text); } catch { }
            };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// <summary>Windows の音声入力（Win+H）を、今の入力欄で始める</summary>
        public static void StartDictation(Form f)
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
                MessageBox.Show(f, "音声入力を始められませんでした。入力欄をクリックしてから Windows キー + H を押してください。", f.Text);
            }
        }

        /// <summary>下に並べるボタンの列（右寄せ）</summary>
        public static FlowLayoutPanel ButtonRow(params Control[] buttons)
        {
            var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 12), WrapContents = false };
            foreach (var b in buttons.Reverse()) p.Controls.Add(b);
            return p;
        }

        public static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        public static Color HeatColor(int heat)
        {
            var P = Theme.P;
            if (heat >= 4) return P.Red;
            if (heat == 3) return P.Amber;
            if (heat >= 1) return Theme.Mix(P.Amber, P.Sub, 0.5);
            return P.Dim;
        }

        public static Color ColdColor(int level)
        {
            var P = Theme.P;
            if (level >= 3) return Blue;
            if (level == 2) return Theme.Mix(Blue, P.Sub, 0.45);
            if (level == 1) return P.Red;
            return P.Dim;
        }

        public static Color Blue => Palette.Hex(Theme.P.IsDark ? 0x5aa9ff : 0x2f6fe4);

        /// <summary>ジャンルごとの色（左の一覧の丸・札）</summary>
        public static Color GenreColor(string genre, IList<string> genres)
        {
            var colors = new[] { 0x4fb477, 0xa0c050, 0xff6f91, 0xa678ff, 0x5ac8c8, 0xf0a04b, 0xffd166, 0xe07ad8, 0x7bc67b, 0x3fa7a0, 0x9bd174, 0xb5a07a, 0x6fa8ff, 0x9aa0a8 };
            var i = genres.IndexOf(genre);
            if (i < 0) return Theme.P.Sub;
            var c = Palette.Hex(colors[i % colors.Length]);
            return Theme.P.IsDark ? c : Theme.Mix(c, Color.Black, 0.18);
        }
    }

    /// <summary>「耐暑性 ■■■■□ 強い」のような段階の棒</summary>
    public class MeterRow : Control
    {
        public string Label = "";
        public string ValueText = "";
        public int Value, Max = 5;
        public Color BarColor = Color.Gray;

        public MeterRow()
        {
            DoubleBuffered = true; ResizeRedraw = true;
            Height = 26; Margin = new Padding(0, 2, 0, 2);
            Font = Ui.F(9.5f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, Label, Font, new Rectangle(0, 0, 70, Height), P.Sub, flags);
            var x = 74; var w = 22; var gap = 4; var h = 10;
            for (var i = 0; i < Max; i++)
            {
                var r = new RectangleF(x + i * (w + gap), (Height - h) / 2f, w, h);
                Theme.FillRound(g, i < Value ? BarColor : P.Panel2, r, h / 2f);
            }
            var tx = x + Max * (w + gap) + 8;
            using (var bf = new Font(Font, FontStyle.Bold))
                TextRenderer.DrawText(g, ValueText, bf, new Rectangle(tx, 0, Math.Max(0, Width - tx), Height), Value > 0 ? P.Text : P.Dim, flags | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>花の時期（1〜12 月のます目）</summary>
    public class MonthBar : Control
    {
        public int[] Months = new int[0];
        public int[] Mine = new int[0];      // 自分の庭で咲いた月（小さな花の印）
        public Color OnColor = Color.HotPink;

        public MonthBar()
        {
            DoubleBuffered = true; ResizeRedraw = true;
            Height = 40; Margin = new Padding(0, 2, 0, 4);
            Font = Ui.F(8f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var gap = 3f;
            var w = (Width - gap * 11 - 1) / 12f;
            var now = DateTime.Now.Month;
            for (var m = 1; m <= 12; m++)
            {
                var r = new RectangleF((m - 1) * (w + gap), 0, w, 20);
                var on = Months.Contains(m);
                Theme.FillRound(g, on ? OnColor : P.Panel2, r, 5);
                if (m == now)
                    using (var pen = new Pen(P.Text, 1.5f)) using (var path = Theme.Round(r, 5)) g.DrawPath(pen, path);
                if (Mine.Contains(m))
                    TextRenderer.DrawText(g, "✿", Font, Rectangle.Round(r), on ? Color.White : OnColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, m.ToString(), Font, Rectangle.Round(new RectangleF(r.X, 22, w, 16)), m == now ? P.Text : P.Sub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>写真の小さな四角（ギャラリーの 1 枚）。null の画像は「＋ 追加」</summary>
    public class PhotoTile : Control
    {
        public Image Image;
        public string Caption = "";
        public bool IsAdd, IsCover;
        bool hot;

        public PhotoTile(int size)
        {
            DoubleBuffered = true;
            Size = new Size(size, size + 18);
            Margin = new Padding(0, 0, 8, 8);
            Cursor = Cursors.Hand;
            Font = Ui.F(8f);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) Image?.Dispose(); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Width - 1.5f);
            using (var path = Theme.Round(r, 8))
            {
                if (IsAdd)
                {
                    using (var b = new SolidBrush(hot ? Theme.Mix(P.Panel2, P.Text, 0.07) : P.Panel2)) g.FillPath(b, path);
                    using (var pen = new Pen(P.Dim, 1.2f) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, path);
                    using (var f = Ui.F(Width / 4f))
                        TextRenderer.DrawText(g, "＋", f, Rectangle.Round(r), hot ? P.Accent : P.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                else if (Image != null)
                {
                    var s = Math.Max(r.Width / Image.Width, r.Height / Image.Height);
                    var w = Image.Width * s; var h = Image.Height * s;
                    var st = g.Save();
                    g.SetClip(path);
                    g.DrawImage(Image, new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
                    g.Restore(st);
                    if (hot || IsCover)
                        using (var pen = new Pen(IsCover ? P.Accent : Theme.Alpha(P.Text, 120), IsCover ? 2.5f : 1.5f)) g.DrawPath(pen, path);
                }
                else
                    using (var b = new SolidBrush(P.Panel2)) g.FillPath(b, path);
            }
            TextRenderer.DrawText(g, Caption, Font, new Rectangle(0, Width + 2, Width, 16), IsCover ? P.Accent : P.Sub,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}
