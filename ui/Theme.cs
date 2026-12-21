using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// 見た目（ダーク / ライト）。動画ランチャーと同じ部品で、差し色だけ葉の緑にしている
namespace UiKit
{
    public class Palette
    {
        public bool IsDark;
        public Color Bg, Panel, Panel2, Line, Text, Sub, Dim, Accent, Red, Green, Amber, Selected, Hover;

        public static readonly Palette Dark = new Palette
        {
            IsDark = true,
            Bg = Hex(0x141518), Panel = Hex(0x1b1d21), Panel2 = Hex(0x25282d), Line = Hex(0x2f333a),
            Text = Hex(0xe9eaec), Sub = Hex(0x9aa0a8), Dim = Hex(0x6b717a),
            Accent = Hex(0x4fb477), Red = Hex(0xff5c6c), Green = Hex(0x3ecf8e), Amber = Hex(0xffb547),
            Selected = Hex(0x1f3a2c), Hover = Hex(0x23262b),
        };

        public static readonly Palette Light = new Palette
        {
            IsDark = false,
            Bg = Hex(0xf3f4f6), Panel = Hex(0xffffff), Panel2 = Hex(0xeceef1), Line = Hex(0xdadde2),
            Text = Hex(0x1c1f24), Sub = Hex(0x5b616b), Dim = Hex(0x8b919a),
            Accent = Hex(0x2a8a55), Red = Hex(0xe0384a), Green = Hex(0x17945a), Amber = Hex(0xb47500),
            Selected = Hex(0xdcefe3), Hover = Hex(0xf2f4f7),
        };

        public static Color Hex(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        // 色を、この配色での同じ役割の色に置き換えるための一覧
        internal IEnumerable<Color> Roles() => new[] { Bg, Panel, Panel2, Line, Text, Sub, Dim, Accent, Red, Green, Amber, Selected, Hover };
    }

    /// <summary>画面部品の役割（背景色の決め方）</summary>
    public enum Role { Auto, Bg, Panel, Panel2, Primary, Image, Card, Ghost }

    public static class Theme
    {
        public static Palette P { get; private set; } = Palette.Dark;
        public static event Action Changed;
        public static readonly Font IconFont = PickIconFont();
        public static bool HasIconFont => IconFont != null;

        static readonly Dictionary<Control, Role> roles = new Dictionary<Control, Role>();
        static readonly HashSet<Control> hooked = new HashSet<Control>();
        static Palette previous;

        public static void SetRole(Control c, Role r) { roles[c] = r; }
        public static Role RoleOf(Control c) => roles.TryGetValue(c, out var r) ? r : Role.Auto;
        public static void Primary(Button b) => SetRole(b, Role.Primary);

        /// <summary>配色を切り替えて、開いているすべての画面に反映する</summary>
        public static void Set(bool dark)
        {
            var next = dark ? Palette.Dark : Palette.Light;
            if (next == P) return;
            previous = P;
            P = next;
            foreach (Form f in Application.OpenForms) Apply(f);
            previous = null;
            ThemedList.RedrawHeaders();
            Changed?.Invoke();
        }

        /// <summary>画面を表示する前に、今の配色を当てる（コンストラクタの最初で呼ぶ）</summary>
        public static void Attach(Form f)
        {
            f.Load += (s, e) => Apply(f);
        }

        public static void Init(bool dark)
        {
            P = dark ? Palette.Dark : Palette.Light;
            ToolStripManager.Renderer = new FlatRenderer();
        }

        // ------------------------------------------------------------ 色の置き換え

        /// <summary>前の配色の色や Windows 標準の色を、今の配色で同じ役割の色に置き換える</summary>
        public static Color Map(Color c)
        {
            if (c.IsEmpty || c.A == 0) return c;
            var argb = c.ToArgb();
            foreach (var pal in new[] { previous, Palette.Dark, Palette.Light })
            {
                if (pal == null) continue;
                var from = pal.Roles().ToArray();
                var to = P.Roles().ToArray();
                for (var i = 0; i < from.Length; i++)
                    if (from[i].ToArgb() == argb) return to[i];
            }
            if (argb == Color.DimGray.ToArgb() || argb == Color.Gray.ToArgb() || argb == SystemColors.GrayText.ToArgb()) return P.Sub;
            if (argb == SystemColors.ControlText.ToArgb() || argb == SystemColors.WindowText.ToArgb() || argb == Color.Black.ToArgb()) return P.Text;
            return c;
        }

        static Color Back(Control c, Color inherited)
        {
            switch (RoleOf(c))
            {
                case Role.Bg: return P.Bg;
                case Role.Panel: return P.Panel;
                case Role.Panel2: return P.Panel2;
                case Role.Card: return P.Panel;
                case Role.Primary: return P.Accent;
                case Role.Image: return P.IsDark ? Color.FromArgb(12, 12, 14) : Color.FromArgb(226, 228, 232);
            }
            return inherited;
        }

        // ------------------------------------------------------------ 画面部品に色を付ける

        public static void Apply(Control root)
        {
            var inherited = root.Parent != null ? Back(root.Parent, root.Parent.BackColor) : P.Bg;
            ApplyOne(root, inherited);
            root.Invalidate(true);
        }

        static void ApplyOne(Control c, Color inherited)
        {
            var back = Back(c, inherited);
            switch (c)
            {
                case Form f:
                    f.BackColor = RoleOf(f) == Role.Auto ? P.Bg : back;
                    f.ForeColor = P.Text;
                    back = f.BackColor;
                    DarkTitleBar(f);
                    break;
                case SplitContainer sc:
                    sc.BackColor = back;
                    sc.Panel1.BackColor = Back(sc.Panel1, back);
                    sc.Panel2.BackColor = Back(sc.Panel2, back);
                    break;
                case TextBoxBase t:
                    t.BackColor = P.Panel2;
                    t.ForeColor = P.Text;
                    if (t is TextBox tb && tb.BorderStyle == BorderStyle.Fixed3D) tb.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ComboBox cb:
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = P.Panel2;
                    cb.ForeColor = P.Text;
                    break;
                case NumericUpDown n:
                    n.BackColor = P.Panel2;
                    n.ForeColor = P.Text;
                    n.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ListBox lb:
                    lb.BackColor = P.Panel2;
                    lb.ForeColor = P.Text;
                    lb.BorderStyle = BorderStyle.None;
                    break;
                case ListView lv:
                    lv.BackColor = RoleOf(lv) == Role.Auto ? P.Panel : back;
                    lv.ForeColor = P.Text;
                    lv.BorderStyle = BorderStyle.None;
                    foreach (ListViewItem item in lv.Items)
                    {
                        item.ForeColor = Map(item.ForeColor);
                        if (!item.UseItemStyleForSubItems)
                            foreach (ListViewItem.ListViewSubItem si in item.SubItems) si.ForeColor = Map(si.ForeColor);
                    }
                    if (lv.View == View.Details) ThemedList.Hook(lv);
                    NativeTheme(lv);
                    break;
                case DataGridView g:
                    g.EnableHeadersVisualStyles = false;
                    g.BorderStyle = BorderStyle.None;
                    g.BackgroundColor = P.Panel;
                    g.GridColor = P.Line;
                    g.DefaultCellStyle.BackColor = P.Panel;
                    g.DefaultCellStyle.ForeColor = P.Text;
                    g.DefaultCellStyle.SelectionBackColor = P.Selected;
                    g.DefaultCellStyle.SelectionForeColor = P.Text;
                    g.ColumnHeadersDefaultCellStyle.BackColor = P.Panel2;
                    g.ColumnHeadersDefaultCellStyle.ForeColor = P.Sub;
                    g.ColumnHeadersDefaultCellStyle.SelectionBackColor = P.Panel2;
                    g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
                    g.RowHeadersDefaultCellStyle.BackColor = P.Panel2;
                    g.RowHeadersDefaultCellStyle.SelectionBackColor = P.Selected;
                    NativeTheme(g);
                    break;
                case Button b:
                    StyleButton(b, back);
                    break;
                case CheckBox ch:
                    ch.FlatStyle = FlatStyle.Flat;
                    ch.FlatAppearance.BorderColor = P.Sub;
                    ch.FlatAppearance.CheckedBackColor = P.Panel2;
                    ch.BackColor = back;
                    ch.ForeColor = Map(ch.ForeColor);
                    break;
                case RadioButton rb:
                    rb.FlatStyle = FlatStyle.Flat;
                    rb.ForeColor = Map(rb.ForeColor);
                    if (rb.Appearance == Appearance.Button)
                    {
                        // 押しボタン型（いくつかの中から 1 つを選ぶ）
                        rb.FlatAppearance.BorderColor = P.Line;
                        rb.FlatAppearance.CheckedBackColor = Mix(P.Panel2, P.Accent, P.IsDark ? 0.35 : 0.22);
                        rb.FlatAppearance.MouseOverBackColor = Mix(P.Panel2, P.Text, 0.07);
                        rb.BackColor = P.Panel2;
                    }
                    else
                    {
                        rb.FlatAppearance.BorderColor = P.Sub;
                        rb.BackColor = back;
                    }
                    break;
                case LinkLabel ll:
                    ll.BackColor = back;
                    ll.LinkColor = ll.LinkColor.ToArgb() == Color.FromArgb(0, 0, 255).ToArgb() ? P.Accent : Map(ll.LinkColor);
                    ll.ActiveLinkColor = P.Red;
                    ll.VisitedLinkColor = ll.LinkColor;
                    ll.ForeColor = Map(ll.ForeColor);
                    break;
                case Label l:
                    l.BackColor = RoleOf(l) == Role.Auto ? back : Back(l, back);
                    l.ForeColor = Map(l.ForeColor);
                    break;
                case PictureBox pb:
                    pb.BackColor = RoleOf(pb) == Role.Auto ? back : Back(pb, back);
                    break;
                case ToolStrip ts:
                    ts.BackColor = RoleOf(ts) == Role.Auto ? P.Panel : back;
                    ts.ForeColor = P.Text;
                    foreach (ToolStripItem it in ts.Items) StyleStripItem(it);
                    break;
                case GroupBox gb:
                    gb.BackColor = back;
                    gb.ForeColor = P.Sub;
                    break;
                case TrackBar tr:
                    tr.BackColor = back;
                    break;
                case ProgressBar _:
                    break;
                case ScrollableControl sc when sc.AutoScroll && !(sc is Panel) && !(sc is FlatTabs):
                    sc.BackColor = back;
                    sc.ForeColor = P.Text;
                    NativeTheme(sc);
                    break;
                default:
                    c.BackColor = back;
                    c.ForeColor = Map(c.ForeColor);
                    break;
            }
            if (c.ContextMenuStrip != null) StyleStrip(c.ContextMenuStrip);
            if (!(c is ListView) && !(c is DataGridView) && !(c is ComboBox) && !(c is NumericUpDown) && !(c is TextBoxBase))
            {
                var childBack = c is SplitContainer ? back : c.BackColor;
                foreach (Control child in c.Controls) ApplyOne(child, childBack);
            }
            else if (c is ComboBox || c is NumericUpDown) { }
            if (hooked.Add(c))
            {
                // あとから追加された部品にも色を付ける
                c.ControlAdded += (s, e) => { if (e.Control != null) { ApplyOne(e.Control, Back(c, c.BackColor)); } };
                c.Disposed += (s, e) => { hooked.Remove(c); roles.Remove(c); };
            }
        }

        static void StyleStrip(ToolStrip ts)
        {
            ts.BackColor = P.Panel;
            ts.ForeColor = P.Text;
            foreach (ToolStripItem it in ts.Items) StyleStripItem(it);
        }

        static void StyleStripItem(ToolStripItem it)
        {
            it.ForeColor = Map(it.ForeColor);
            if (it is ToolStripComboBox tc) { tc.ComboBox.FlatStyle = FlatStyle.Flat; tc.BackColor = P.Panel2; tc.ForeColor = P.Text; }
            if (it is ToolStripTextBox tt) { tt.BackColor = P.Panel2; tt.ForeColor = P.Text; tt.BorderStyle = BorderStyle.FixedSingle; }
            if (it is ToolStripDropDownItem dd && dd.HasDropDownItems)
            {
                dd.DropDown.BackColor = P.Panel;
                foreach (ToolStripItem sub in dd.DropDownItems) StyleStripItem(sub);
            }
        }

        static readonly HashSet<Button> buttons = new HashSet<Button>();

        public static void StyleButton(Button b, Color? parentBack = null)
        {
            if (buttons.Add(b))
            {
                b.EnabledChanged += (s, e) => StyleButton(b, b.Parent?.BackColor);
                b.Disposed += (s, e) => buttons.Remove(b);
            }
            if (RoleOf(b) == Role.Ghost)
            {
                // 枠のない平らなボタン（ツールバー用）
                var back = parentBack ?? b.Parent?.BackColor ?? P.Panel;
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                b.FlatAppearance.BorderSize = 0;
                b.BackColor = back;
                b.ForeColor = b.Enabled ? P.Text : P.Dim;
                b.FlatAppearance.MouseOverBackColor = Mix(back, P.Text, 0.08);
                b.FlatAppearance.MouseDownBackColor = Mix(back, P.Text, 0.14);
                return;
            }
            var primary = RoleOf(b) == Role.Primary;
            if (primary && !b.Enabled)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                b.BackColor = Mix(P.Accent, P.Panel, 0.6);
                b.FlatAppearance.BorderColor = b.BackColor;
                b.ForeColor = Mix(Color.White, P.Panel, 0.3);
                return;
            }
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = primary ? P.Accent : P.Line;
            b.BackColor = primary ? P.Accent : P.Panel2;
            b.ForeColor = primary ? Color.White : P.Text;
            b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(P.Accent, 0.15f) : Mix(P.Panel2, P.Text, 0.08);
            b.FlatAppearance.MouseDownBackColor = primary ? ControlPaint.Dark(P.Accent, 0.05f) : Mix(P.Panel2, P.Text, 0.14);
            if (b.Padding == Padding.Empty) b.Padding = new Padding(6, 1, 6, 1);
        }

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public static Color Alpha(Color c, int a) => Color.FromArgb(a, c.R, c.G, c.B);

        // ------------------------------------------------------------ Windows の部品（タイトルバー・スクロールバー）

        static class Native
        {
            [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
            [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
            [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
            [DllImport("user32.dll")] public static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);
        }

        /// <summary>一覧の見出し（別のウィンドウになっている）を描き直す</summary>
        internal static void RedrawHeader(ListView lv)
        {
            if (!lv.IsHandleCreated || lv.Columns.Count == 0) return;
            if (OnWindows)
            {
                try
                {
                    NativeTheme(lv);
                    var header = Native.SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);
                    if (header != IntPtr.Zero) Native.InvalidateRect(header, IntPtr.Zero, true);
                    return;
                }
                catch { }
            }
            var c = lv.Columns[lv.Columns.Count - 1];
            var w = c.Width;
            c.Width = w + 1;
            c.Width = w;
        }

        internal static bool OnWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        static void DarkTitleBar(Form f)
        {
            if (!OnWindows) return;
            void Set()
            {
                try
                {
                    var on = P.IsDark ? 1 : 0;
                    if (Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0)
                        Native.DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
                }
                catch { }
            }
            if (f.IsHandleCreated) Set();
            if (hooked.Contains(f)) return;
            f.HandleCreated += (s, e) => Set();
        }

        /// <summary>スクロールバーなどを暗い色にする（Windows 10 1809 以降）</summary>
        public static void NativeTheme(Control c)
        {
            if (!OnWindows) return;
            void Set()
            {
                try
                {
                    Native.SetWindowTheme(c.Handle, P.IsDark ? "DarkMode_Explorer" : "Explorer", null);
                    if (c is ListView)
                    {
                        var header = Native.SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);   // LVM_GETHEADER
                        if (header != IntPtr.Zero) Native.SetWindowTheme(header, P.IsDark ? "DarkMode_ItemsView" : "ItemsView", null);
                    }
                }
                catch { }
            }
            if (c.IsHandleCreated) Set();
            if (hooked.Contains(c)) return;
            c.HandleCreated += (s, e) => Set();
        }

        // ------------------------------------------------------------ アイコン用の文字

        static Font PickIconFont()
        {
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                try
                {
                    var f = new Font(name, 11f);
                    if (f.Name == name) return f;
                    f.Dispose();
                }
                catch { }
            }
            return null;
        }

        /// <summary>アイコン（Segoe のアイコン文字があればそれ、なければ代わりの記号）</summary>
        public static string Glyph(string name)
        {
            if (HasIconFont)
            {
                switch (name)
                {
                    case "settings": return "\uE713";
                    case "refresh": return "\uE72C";
                    case "broom": return "\uE74D";
                    case "image": return "\uEB9F";
                    case "search": return "\uE721";
                    case "people": return "\uE716";
                    case "tag": return "\uE8EC";
                    case "history": return "\uE81C";
                    case "star": return "\uE734";
                    case "play": return "\uE768";
                    case "folder": return "\uE838";
                    case "sun": return "\uE706";
                    case "moon": return "\uE708";
                    case "more": return "\uE712";
                    case "link": return "\uE71B";
                    case "shuffle": return "\uE8B1";
                    case "import": return "\uE896";
                    case "phone": return "\uE8EA";
                    case "scenes": return "\uE8A9";
                    case "starfill": return "\uE735";
                    case "add": return "\uE710";
                    case "mail": return "\uE715";
                    case "bookmark": return "\uE8A4";
                    case "camera": return "\uE722";
                    case "list": return "\uE8FD";
                    case "calendar": return "\uE787";
                    case "cold": return "\uE9CA";
                    case "hot": return "\uE706";
                    case "photos": return "\uE91B";
                    case "export": return "\uEDE1";
                    case "pin": return "\uE707";
                    case "check": return "\uE73E";
                    case "map": return "\uE826";
                }
            }
            switch (name)
            {
                case "settings": return "⚙";
                case "refresh": return "⟳";
                case "broom": return "♻";
                case "image": return "▣";
                case "search": return "⌕";
                case "people": return "☺";
                case "tag": return "#";
                case "history": return "◷";
                case "star": return "★";
                case "play": return "▶";
                case "folder": return "▤";
                case "sun": return "☀";
                case "moon": return "☾";
                case "more": return "⋯";
                case "link": return "↗";
                case "shuffle": return "⤮";
                case "import": return "⤓";
                case "phone": return "▯";
                case "scenes": return "▦";
                case "starfill": return "★";
                case "add": return "＋";
                case "mail": return "✉";
                case "bookmark": return "🔖";
                case "camera": return "◉";
                case "list": return "≡";
                case "calendar": return "▦";
                case "cold": return "❄";
                case "hot": return "☀";
                case "photos": return "▣";
                case "export": return "⇪";
                case "pin": return "⌖";
                case "check": return "✓";
                case "map": return "▧";
            }
            return "";
        }

        /// <summary>アイコンを小さな画像にする（ツールバーのボタン用）</summary>
        public static Bitmap GlyphImage(string name, int px, Color color)
        {
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                var text = Glyph(name);
                var family = HasIconFont ? IconFont.FontFamily : SystemFonts.MessageBoxFont.FontFamily;
                using (var f = new Font(family, px * (HasIconFont ? 0.78f : 0.85f), GraphicsUnit.Pixel))
                using (var b = new SolidBrush(color))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, f, b, new RectangleF(0, 0, px, px + (HasIconFont ? 0 : 1)), sf);
            }
            return bmp;
        }

        // ------------------------------------------------------------ 描画の道具

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        /// <summary>角の丸い小さな札（「新作」「H.265」など）を描いて、その幅を返す</summary>
        public static float Pill(Graphics g, string text, Font font, Color color, float x, float y, bool solid = false)
        {
            var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(x, y, size.Width + 12, size.Height + 4);
            FillRound(g, solid ? color : Alpha(color, P.IsDark ? 46 : 34), r, r.Height / 2);
            TextRenderer.DrawText(g, text, font, Rectangle.Round(r), solid ? Color.White : color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return r.Width;
        }

        public static Size PillSize(Graphics g, string text, Font font)
        {
            var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
            return new Size(size.Width + 12, size.Height + 4);
        }
    }

    // ------------------------------------------------------------ メニュー・ツールバー

    class FlatColors : ProfessionalColorTable
    {
        static Palette P => Theme.P;
        Color Hover => Theme.Mix(P.Panel, P.Text, 0.09);
        Color Press => Theme.Mix(P.Panel, P.Text, 0.15);
        public override Color ToolStripGradientBegin => P.Panel;
        public override Color ToolStripGradientMiddle => P.Panel;
        public override Color ToolStripGradientEnd => P.Panel;
        public override Color ToolStripBorder => P.Line;
        public override Color ToolStripDropDownBackground => P.Panel;
        public override Color ToolStripContentPanelGradientBegin => P.Panel;
        public override Color ToolStripContentPanelGradientEnd => P.Panel;
        public override Color ToolStripPanelGradientBegin => P.Panel;
        public override Color ToolStripPanelGradientEnd => P.Panel;
        public override Color StatusStripGradientBegin => P.Panel;
        public override Color StatusStripGradientEnd => P.Panel;
        public override Color MenuStripGradientBegin => P.Panel;
        public override Color MenuStripGradientEnd => P.Panel;
        public override Color MenuBorder => P.Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Press;
        public override Color MenuItemPressedGradientMiddle => Press;
        public override Color MenuItemPressedGradientEnd => Press;
        public override Color ImageMarginGradientBegin => P.Panel;
        public override Color ImageMarginGradientMiddle => P.Panel;
        public override Color ImageMarginGradientEnd => P.Panel;
        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedHighlightBorder => Hover;
        public override Color ButtonSelectedBorder => Hover;
        public override Color ButtonSelectedGradientBegin => Hover;
        public override Color ButtonSelectedGradientMiddle => Hover;
        public override Color ButtonSelectedGradientEnd => Hover;
        public override Color ButtonPressedHighlight => Press;
        public override Color ButtonPressedBorder => Press;
        public override Color ButtonPressedGradientBegin => Press;
        public override Color ButtonPressedGradientMiddle => Press;
        public override Color ButtonPressedGradientEnd => Press;
        public override Color ButtonCheckedHighlight => Press;
        public override Color ButtonCheckedHighlightBorder => P.Accent;
        public override Color ButtonCheckedGradientBegin => Press;
        public override Color ButtonCheckedGradientMiddle => Press;
        public override Color ButtonCheckedGradientEnd => Press;
        public override Color CheckBackground => Press;
        public override Color CheckSelectedBackground => Press;
        public override Color CheckPressedBackground => Press;
        public override Color SeparatorDark => P.Line;
        public override Color SeparatorLight => P.Line;
        public override Color GripDark => P.Line;
        public override Color GripLight => P.Panel;
    }

    class FlatRenderer : ToolStripProfessionalRenderer
    {
        public FlatRenderer() : base(new FlatColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.TextColor = Theme.P.Dim;
            else if (e.Item.Tag as string == "accent") e.TextColor = Theme.P.Accent;
            else e.TextColor = Theme.Map(e.Item.ForeColor);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.P.Sub;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var r = e.Item.ContentRectangle;
            using (var pen = new Pen(Theme.P.Line))
            {
                if (e.Vertical) e.Graphics.DrawLine(pen, r.X + r.Width / 2, r.Y + 4, r.X + r.Width / 2, r.Bottom - 4);
                else e.Graphics.DrawLine(pen, r.X + 4, r.Y + r.Height / 2, r.Right - 4, r.Y + r.Height / 2);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBorder(e); return; }
            using (var pen = new Pen(Theme.P.Line))
            {
                var r = e.ToolStrip.ClientRectangle;
                if (e.ToolStrip is StatusStrip) e.Graphics.DrawLine(pen, 0, 0, r.Width, 0);
                else e.Graphics.DrawLine(pen, 0, r.Height - 1, r.Width, r.Height - 1);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            Theme.FillRound(e.Graphics, Theme.Alpha(Theme.P.Accent, 60), new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), 4);
            TextRenderer.DrawText(e.Graphics, "✔", e.Item.Font, r, Theme.P.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    // ------------------------------------------------------------ いくつかの中から 1 つを選ぶボタン（小・中・大など）

    public class Segmented : Control
    {
        string[] items = new string[0];
        int selected = -1, hot = -1;
        public event EventHandler SelectedChanged;
        public string[] ToolTips;
        readonly ToolTip tip = new ToolTip();

        public Segmented()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Font = new Font("Yu Gothic UI", 9f);
            Cursor = Cursors.Hand;
            Margin = new Padding(6, 0, 0, 0);
        }

        public string[] Items { get => items; set { items = value ?? new string[0]; Size = GetPreferredSize(Size.Empty); Invalidate(); } }

        public int Selected
        {
            get => selected;
            set { if (value == selected) return; selected = value; Invalidate(); SelectedChanged?.Invoke(this, EventArgs.Empty); }
        }

        int ItemWidth(int i) => TextRenderer.MeasureText(items[i], Font, Size.Empty, TextFormatFlags.NoPadding).Width + 20;

        public override Size GetPreferredSize(Size proposedSize)
        {
            var w = 4;
            for (var i = 0; i < items.Length; i++) w += ItemWidth(i);
            return new Size(w, Font.Height + 14);
        }

        Rectangle ItemRect(int i)
        {
            var x = 2;
            for (var k = 0; k < i; k++) x += ItemWidth(k);
            return new Rectangle(x, 2, ItemWidth(i), Height - 4);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.FillRound(g, P.Panel2, new RectangleF(0, 0, Width - 1, Height - 1), 8);
            for (var i = 0; i < items.Length; i++)
            {
                var r = ItemRect(i);
                if (i == selected) Theme.FillRound(g, P.IsDark ? Theme.Mix(P.Panel2, P.Text, 0.16) : P.Panel, r, 6);
                else if (i == hot) Theme.FillRound(g, Theme.Mix(P.Panel2, P.Text, 0.07), r, 6);
                TextRenderer.DrawText(g, items[i], Font, r, i == selected ? P.Text : P.Sub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        int Hit(Point p)
        {
            for (var i = 0; i < items.Length; i++) if (ItemRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var h = Hit(e.Location);
            if (h == hot) return;
            hot = h;
            Invalidate();
            tip.SetToolTip(this, h >= 0 && ToolTips != null && h < ToolTips.Length ? ToolTips[h] : null);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var h = Hit(e.Location);
            if (h >= 0) Selected = h;
        }
    }

    // ------------------------------------------------------------ 角の丸い枠（カード）

    /// <summary>角が丸く、上に見出しのある枠。中の部品の背景は Panel 色になる</summary>
    public class RoundPanel : Panel
    {
        public string Title;
        public int Radius = 12;
        Font titleFont;

        public RoundPanel(string title)
        {
            Title = title;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Theme.SetRole(this, Role.Panel);
            Padding = new Padding(16, title == null ? 12 : 40, 16, 12);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, P.Panel, r, Radius);
            using (var path = Theme.Round(r, Radius))
            using (var pen = new Pen(P.Line))
                g.DrawPath(pen, path);
            if (!string.IsNullOrEmpty(Title))
            {
                titleFont = titleFont ?? new Font(Font.FontFamily, 10.5f, FontStyle.Bold);
                TextRenderer.DrawText(g, Title, titleFont, new Point(16, 13), P.Text, TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>点線の枠の案内（「ここにドラッグ＆ドロップ」など）</summary>
    public class DropHint : Control
    {
        public bool Active;   // ドラッグ中は強調する

        public DropHint(string text)
        {
            Text = text;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Font = new Font("Yu Gothic UI", 9f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            if (Active) Theme.FillRound(g, Theme.Alpha(P.Accent, 40), r, 10);
            using (var path = Theme.Round(r, 10))
            using (var pen = new Pen(Active ? P.Accent : P.Dim, 1.4f) { DashStyle = DashStyle.Dash })
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Active ? P.Accent : P.Sub,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // ------------------------------------------------------------ 細い進み具合のバー

    /// <summary>ステータスバーなどに置く、細くて角の丸い進み具合のバー</summary>
    public class ThinBar : Control
    {
        int value, maximum = 100;
        public int Value { get => value; set { this.value = Math.Max(0, Math.Min(maximum, value)); Invalidate(); } }
        public int Maximum { get => maximum; set { maximum = Math.Max(1, value); Invalidate(); } }

        public ThinBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Size = new Size(140, 6);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            g.Clear(Parent?.BackColor ?? P.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var h = Math.Min(6, Height);
            var r = new RectangleF(0, (Height - h) / 2f, Width - 1, h);
            Theme.FillRound(g, P.Panel2, r, h / 2f);
            if (value > 0)
                Theme.FillRound(g, P.Accent, new RectangleF(r.X, r.Y, Math.Max(h, r.Width * value / maximum), h), h / 2f);
        }
    }

    // ------------------------------------------------------------ 一覧（詳細表示）の見た目

    /// <summary>詳細表示の ListView を、見出し・行とも今の配色で描く</summary>
    public static class ThemedList
    {
        static readonly HashSet<ListView> done = new HashSet<ListView>();
        static readonly Dictionary<ListView, int> lastWidth = new Dictionary<ListView, int>();
        static readonly Dictionary<ListView, Action<Graphics, ListViewItem, Rectangle, bool>> custom = new Dictionary<ListView, Action<Graphics, ListViewItem, Rectangle, bool>>();
        static readonly Dictionary<ListView, Func<Graphics, ListViewItem, int, Rectangle, bool>> cells = new Dictionary<ListView, Func<Graphics, ListViewItem, int, Rectangle, bool>>();

        /// <summary>特定の列だけ自分で描く。描いたら true を返す（false なら普通に文字を描く）</summary>
        public static void CustomCell(ListView lv, Func<Graphics, ListViewItem, int, Rectangle, bool> draw)
        {
            cells[lv] = draw;
            Hook(lv);
        }

        /// <summary>行の中身を自分で描く（背景と選択の帯はここで描く）。引数: 描く先・行・行の範囲・マウスが乗っているか</summary>
        public static void CustomRow(ListView lv, Action<Graphics, ListViewItem, Rectangle, bool> draw)
        {
            custom[lv] = draw;
            Hook(lv);
        }
        static bool fitting;

        internal static void RedrawHeaders()
        {
            foreach (var lv in done.ToList()) Theme.RedrawHeader(lv);
        }

        /// <summary>最後の列を一覧の右端まで広げる（見出しの右に空白が残らないように）</summary>
        static void FitLast(ListView lv)
        {
            if (fitting || lv.View != View.Details || lv.Columns.Count == 0 || !lv.IsHandleCreated) return;
            var last = lv.Columns[lv.Columns.Count - 1];
            if (!lastWidth.ContainsKey(lv)) lastWidth[lv] = last.Width;
            var others = 0;
            for (var i = 0; i < lv.Columns.Count - 1; i++) others += lv.Columns[i].Width;
            var want = Math.Max(lastWidth[lv], lv.ClientSize.Width - others);
            if (want == last.Width) return;
            fitting = true;
            try { last.Width = want; } finally { fitting = false; }
        }
        static readonly Dictionary<ListView, int> hover = new Dictionary<ListView, int>();

        public static void Hook(ListView lv)
        {
            if (!done.Add(lv)) return;
            lv.OwnerDraw = true;
            lv.DrawColumnHeader += (s, e) =>
            {
                var P = Theme.P;
                using (var b = new SolidBrush(P.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var pen = new Pen(P.Line))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, r, P.Sub, Align(e.Header.TextAlign) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            lv.DrawItem += (s, e) =>
            {
                if (lv.View != View.Details) { e.DrawDefault = true; return; }
                var P = Theme.P;
                var back = e.Item.Selected ? P.Selected : hover.TryGetValue(lv, out var h) && h == e.ItemIndex ? P.Hover : lv.BackColor;
                var bounds = new Rectangle(0, e.Bounds.Y, Math.Max(e.Bounds.Right, lv.ClientSize.Width), e.Bounds.Height);
                using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, bounds);
                if (e.Item.Selected)
                    using (var b = new SolidBrush(P.Accent)) e.Graphics.FillRectangle(b, 0, e.Bounds.Y, 3, e.Bounds.Height);
                if (custom.TryGetValue(lv, out var draw))
                    draw(e.Graphics, e.Item, bounds, hover.TryGetValue(lv, out var h2) && h2 == e.ItemIndex);
            };
            lv.DrawSubItem += (s, e) =>
            {
                if (lv.View != View.Details) { e.DrawDefault = true; return; }
                if (custom.ContainsKey(lv)) return;
                if (cells.TryGetValue(lv, out var cell))
                {
                    // 先頭の列の Bounds は行全体になることがあるので、列の幅に切る
                    var cb = e.ColumnIndex == 0 ? new Rectangle(e.Bounds.X, e.Bounds.Y, lv.Columns[0].Width, e.Bounds.Height) : e.Bounds;
                    if (cell(e.Graphics, e.Item, e.ColumnIndex, cb)) return;
                }
                var P = Theme.P;
                var r = e.Bounds;
                var x = r.X + 6;
                if (e.ColumnIndex == 0)
                {
                    r = new Rectangle(lv.Items[e.ItemIndex].Bounds.X, r.Y, lv.Columns[0].Width, r.Height);
                    x = r.X + 8;
                    if (lv.CheckBoxes)
                    {
                        var box = new Rectangle(x, r.Y + (r.Height - 14) / 2, 14, 14);
                        Theme.FillRound(e.Graphics, e.Item.Checked ? P.Accent : P.Panel2, box, 3);
                        using (var pen = new Pen(e.Item.Checked ? P.Accent : P.Sub)) e.Graphics.DrawRectangle(pen, box);
                        if (e.Item.Checked)
                            TextRenderer.DrawText(e.Graphics, "✔", lv.Font, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        x += 20;
                    }
                    var il = lv.SmallImageList;
                    if (il != null && e.Item.ImageIndex >= 0 && e.Item.ImageIndex < il.Images.Count)
                    {
                        e.Graphics.DrawImage(il.Images[e.Item.ImageIndex], x, r.Y + (r.Height - il.ImageSize.Height) / 2, il.ImageSize.Width, il.ImageSize.Height);
                        x += il.ImageSize.Width + 4;
                    }
                }
                var item = e.Item;
                var color = item.UseItemStyleForSubItems || e.ColumnIndex == 0 ? item.ForeColor : e.SubItem.ForeColor;
                if (color.ToArgb() == lv.ForeColor.ToArgb() || color.IsEmpty) color = P.Text;
                var font = item.UseItemStyleForSubItems || e.ColumnIndex == 0 ? item.Font : e.SubItem.Font;
                var tr = new Rectangle(x, r.Y, Math.Max(0, r.Right - x - 6), r.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, font ?? lv.Font, tr, Theme.Map(color),
                    Align(lv.Columns[e.ColumnIndex].TextAlign) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            };
            lv.MouseMove += (s, e) =>
            {
                var it = lv.GetItemAt(5, e.Y);
                var idx = it?.Index ?? -1;
                hover.TryGetValue(lv, out var old);
                if (hover.ContainsKey(lv) && old == idx) return;
                hover[lv] = idx;
                if (old >= 0 && old < lv.Items.Count) lv.Invalidate(lv.Items[old].Bounds);
                if (it != null) lv.Invalidate(it.Bounds);
            };
            lv.MouseLeave += (s, e) =>
            {
                if (hover.TryGetValue(lv, out var old) && old >= 0 && old < lv.Items.Count) { hover[lv] = -1; lv.Invalidate(lv.Items[old].Bounds); }
            };
            lv.Disposed += (s, e) => { done.Remove(lv); hover.Remove(lv); lastWidth.Remove(lv); custom.Remove(lv); cells.Remove(lv); };
            lv.Resize += (s, e) => FitLast(lv);
            lv.HandleCreated += (s, e) => FitLast(lv);
            lv.ColumnWidthChanged += (s, e) =>
            {
                if (fitting) return;
                if (e.ColumnIndex == lv.Columns.Count - 1) lastWidth[lv] = lv.Columns[e.ColumnIndex].Width;
                else FitLast(lv);
            };
            FitLast(lv);
            // 選択が変わったとき、選択の帯が残らないように描き直す
            lv.ItemSelectionChanged += (s, e) => { if (e.Item != null) lv.Invalidate(e.Item.Bounds); };
            lv.ItemChecked += (s, e) => { if (e.Item != null) lv.Invalidate(e.Item.Bounds); };
        }

        static TextFormatFlags Align(HorizontalAlignment a) =>
            a == HorizontalAlignment.Right ? TextFormatFlags.Right : a == HorizontalAlignment.Center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
    }

    // ------------------------------------------------------------ タブ（下線のタブ）

    /// <summary>タブの中身。FlatTabs に入れて使う</summary>
    public class FlatPage : Panel
    {
        public FlatPage(string text) { Text = text; Dock = DockStyle.Fill; }
        /// <summary>見出しの横に出す小さな札（件数など）。空なら出さない</summary>
        public string Badge { get => badge; set { badge = value; Parent?.Invalidate(); } }
        public bool BadgeAlert { get => alert; set { alert = value; Parent?.Invalidate(); } }
        /// <summary>サイドバーに出すアイコンの名前（Theme.Glyph）</summary>
        public string Icon;
        string badge;
        bool alert;
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Parent?.Invalidate(); }
    }

    /// <summary>
    /// 平らなタブ。Underline は上に下線付きの見出し、Sidebar は左に縦に並ぶアイコンの見出し。
    /// 使い方は TabControl とほぼ同じ（TabPages / SelectedTab / SelectedIndex / SelectedIndexChanged）
    /// </summary>
    public class FlatTabs : Panel
    {
        public enum TabLayout { Underline, Sidebar }

        public class PageList : IEnumerable<FlatPage>
        {
            readonly FlatTabs owner;
            internal readonly List<FlatPage> list = new List<FlatPage>();
            internal PageList(FlatTabs o) { owner = o; }
            public int Count => list.Count;
            public FlatPage this[int i] => list[i];
            public bool Contains(FlatPage p) => list.Contains(p);
            public int IndexOf(FlatPage p) => list.IndexOf(p);
            public void Add(FlatPage p) => Insert(list.Count, p);
            public void Insert(int index, FlatPage p)
            {
                if (list.Contains(p)) return;
                list.Insert(Math.Max(0, Math.Min(index, list.Count)), p);
                p.Visible = false;
                owner.Controls.Add(p);
                if (owner.selected == null) { owner.selected = p; p.Visible = true; }
                owner.Invalidate();
            }
            public void Remove(FlatPage p)
            {
                var i = list.IndexOf(p);
                if (i < 0) return;
                list.RemoveAt(i);
                owner.Controls.Remove(p);
                if (owner.selected == p)
                {
                    owner.selected = null;
                    owner.Select(list.Count == 0 ? null : list[Math.Min(i, list.Count - 1)], true);
                }
                owner.Invalidate();
            }
            public IEnumerator<FlatPage> GetEnumerator() => list.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => list.GetEnumerator();
        }

        public readonly PageList TabPages;
        public event EventHandler SelectedIndexChanged;
        public TabLayout Style { get => style; set { style = value; UpdatePadding(); Invalidate(); } }
        public int HeaderSize { get => header; set { header = value; UpdatePadding(); Invalidate(); } }
        /// <summary>見出しの右端に置く部品（並び順など）を入れる場所</summary>
        public readonly FlowLayoutPanel Extra;

        TabLayout style = TabLayout.Underline;
        int header = 40;
        FlatPage selected;
        int hot = -1;
        readonly List<Rectangle> rects = new List<Rectangle>();

        public FlatTabs()
        {
            TabPages = new PageList(this);
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.Selectable, true);
            Extra = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0), Visible = false };
            Controls.Add(Extra);
            UpdatePadding();
        }

        void UpdatePadding()
        {
            Padding = style == TabLayout.Underline ? new Padding(0, header, 0, 0) : new Padding(header, 0, 0, 0);
            PlaceExtra();
        }

        void PlaceExtra()
        {
            if (Extra == null) return;
            Extra.Visible = Extra.Controls.Count > 0 && style == TabLayout.Underline;
            if (Extra.Visible)
                Extra.Location = new Point(Width - Extra.Width - 8, (header - Extra.Height) / 2);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceExtra(); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            PlaceExtra();
        }

        public FlatPage SelectedTab { get => selected; set => Select(value, false); }

        public int SelectedIndex
        {
            get => selected == null ? -1 : TabPages.IndexOf(selected);
            set => Select(value >= 0 && value < TabPages.Count ? TabPages[value] : null, false);
        }

        internal void Select(FlatPage p, bool force)
        {
            if (p != null && !TabPages.Contains(p)) return;
            if (p == selected && !force) return;
            var old = selected;
            selected = p;
            SuspendLayout();
            if (p != null) p.Visible = true;
            if (old != null && old != p) old.Visible = false;
            ResumeLayout();
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }

        Font tabFont, boldFont, iconFont, badgeFont;
        void Fonts()
        {
            if (tabFont != null && tabFont.FontFamily.Name == Font.FontFamily.Name) return;
            tabFont = new Font(Font.FontFamily, 10f);
            boldFont = new Font(Font.FontFamily, 10f, FontStyle.Bold);
            badgeFont = new Font(Font.FontFamily, 8f, FontStyle.Bold);
            iconFont = Theme.HasIconFont ? new Font(Theme.IconFont.FontFamily, 15f) : new Font(Font.FontFamily, 15f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var P = Theme.P;
            Fonts();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            rects.Clear();
            if (style == TabLayout.Underline)
            {
                using (var pen = new Pen(P.Line)) g.DrawLine(pen, 0, header - 1, Width, header - 1);
                var x = 14;
                for (var i = 0; i < TabPages.Count; i++)
                {
                    var p = TabPages[i];
                    var sel = p == selected;
                    var font = sel ? boldFont : tabFont;
                    var tw = TextRenderer.MeasureText(g, p.Text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
                    var bw = string.IsNullOrEmpty(p.Badge) ? 0 : Theme.PillSize(g, p.Badge, badgeFont).Width + 6;
                    var r = new Rectangle(x, 0, tw + bw + 16, header);
                    rects.Add(r);
                    var color = sel ? P.Text : i == hot ? P.Text : P.Sub;
                    TextRenderer.DrawText(g, p.Text, font, new Rectangle(r.X + 8, 0, tw + 2, header), color,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    if (bw > 0)
                    {
                        var ps = Theme.PillSize(g, p.Badge, badgeFont);
                        Theme.Pill(g, p.Badge, badgeFont, p.BadgeAlert ? P.Red : P.Sub, r.X + 8 + tw + 6, (header - ps.Height) / 2f, p.BadgeAlert);
                    }
                    if (sel) Theme.FillRound(g, P.Accent, new RectangleF(r.X + 6, header - 3, r.Width - 12, 3), 1.5f);
                    x = r.Right + 4;
                }
            }
            else
            {
                using (var b = new SolidBrush(P.Panel)) g.FillRectangle(b, 0, 0, header, Height);
                using (var pen = new Pen(P.Line)) g.DrawLine(pen, header - 1, 0, header - 1, Height);
                var y = 10;
                for (var i = 0; i < TabPages.Count; i++)
                {
                    var p = TabPages[i];
                    var sel = p == selected;
                    var r = new Rectangle(8, y, header - 16, 58);
                    rects.Add(r);
                    if (sel) Theme.FillRound(g, Theme.Alpha(P.Accent, P.IsDark ? 50 : 36), r, 10);
                    else if (i == hot) Theme.FillRound(g, P.Hover, r, 10);
                    var color = sel ? (P.IsDark ? Color.White : P.Accent) : P.Sub;
                    TextRenderer.DrawText(g, Theme.Glyph(p.Icon ?? ""), iconFont, new Rectangle(r.X, r.Y + 6, r.Width, 26), color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, p.Text, badgeFont, new Rectangle(r.X - 4, r.Y + 34, r.Width + 8, 18), color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    if (!string.IsNullOrEmpty(p.Badge))
                    {
                        var dot = new RectangleF(r.Right - 16, r.Y + 6, 9, 9);
                        using (var b = new SolidBrush(p.BadgeAlert ? P.Red : P.Accent)) g.FillEllipse(b, dot);
                    }
                    y = r.Bottom + 6;
                }
            }
        }

        int HitTest(Point pt)
        {
            for (var i = 0; i < rects.Count; i++) if (rects[i].Contains(pt)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var h = HitTest(e.Location);
            if (h != hot) { hot = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot != -1) { hot = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var h = HitTest(e.Location);
            if (h >= 0 && h < TabPages.Count) Select(TabPages[h], false);
        }
    }
}
