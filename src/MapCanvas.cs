using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>
    /// 庭マップの絵: 画像・描いた図形・植物のピン（点か写真）。
    /// ホイールで拡大・縮小、空いているところのドラッグで動かす。Shift+ホイールでピン（写真）の大きさを変える
    /// </summary>
    public class MapCanvas : Control
    {
        public const string PlantTool = "plant";

        readonly Settings settings;
        Image image;
        public List<Plant> Plants = new List<Plant>();
        public GardenMap Map;
        public Plant Selected;          // 一覧で選んでいる植物（クリックでそこに置く）
        public bool ShowLabels = true;

        // 描く道具と、その色・太さ
        public string Tool = PlantTool;
        public Color PenColor = Color.White;
        public double PenWidth = 4;
        public bool PenFill;
        public double TextSize = 20;

        public MapShape SelectedShape { get; private set; }

        public event Action<Plant> Placed, PinClicked, PinOpen, PinResized;
        public event Action ShapesChanged, ShapeSelected, ZoomChanged, PlantCleared;

        float zoom = 1;
        PointF pan;
        Plant dragging, hot;
        bool moved;
        MapShape drawing, movingShape;
        PointF moveFrom;
        Point? panFrom;
        PointF panStart;
        Point mouse = new Point(-1, -1);
        readonly Stack<string> undo = new Stack<string>();

        // 植物の写真（小さくしたもの）。null は「写真なし」
        readonly Dictionary<string, Bitmap> photos = new Dictionary<string, Bitmap>();
        readonly HashSet<string> loading = new HashSet<string>();

        public MapCanvas(Settings settings)
        {
            this.settings = settings;
            DoubleBuffered = true; ResizeRedraw = true;
            SetStyle(ControlStyles.Selectable, true);
            Font = Ui.F(8.5f, FontStyle.Bold);
        }

        public float Zoom => zoom;

        public void SetImage(Image img) { image?.Dispose(); image = img; FitAll(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                image?.Dispose();
                foreach (var b in photos.Values) b?.Dispose();
                photos.Clear();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ 位置の計算

        /// <summary>拡大していないときの地図の場所（画像がなければ 4:3）</summary>
        RectangleF BaseArea()
        {
            var pad = 12f;
            var w = Math.Max(1, Width - pad * 2); var h = Math.Max(1, Height - pad * 2);
            float iw = image?.Width ?? 4, ih = image?.Height ?? 3;
            var s = Math.Min(w / iw, h / ih);
            return new RectangleF(pad + (w - iw * s) / 2, pad + (h - ih * s) / 2, iw * s, ih * s);
        }

        RectangleF Area()
        {
            var b = BaseArea();
            float w = b.Width * zoom, h = b.Height * zoom;
            return new RectangleF(b.X + (b.Width - w) / 2 + pan.X, b.Y + (b.Height - h) / 2 + pan.Y, w, h);
        }

        float U => Area().Width / 1000f;   // 線の太さ・文字の大きさの単位
        PointF ToScreen(PointF n) { var a = Area(); return new PointF(a.X + n.X * a.Width, a.Y + n.Y * a.Height); }
        PointF ToNorm(PointF p) { var a = Area(); return new PointF((p.X - a.X) / a.Width, (p.Y - a.Y) / a.Height); }
        PointF At(Plant p) => ToScreen(new PointF((float)p.MapX, (float)p.MapY));

        public void FitAll() { zoom = 1; pan = PointF.Empty; Invalidate(); ZoomChanged?.Invoke(); }

        public void ZoomBy(float factor) => ZoomAt(new PointF(Width / 2f, Height / 2f), factor);

        void ZoomAt(PointF pt, float factor)
        {
            var n = ToNorm(pt);
            zoom = Math.Max(0.5f, Math.Min(8f, zoom * factor));
            var b = BaseArea();
            float w = b.Width * zoom, h = b.Height * zoom;
            pan = new PointF(pt.X - n.X * w - (b.X + (b.Width - w) / 2), pt.Y - n.Y * h - (b.Y + (b.Height - h) / 2));
            if (Math.Abs(zoom - 1) < 0.01f) pan = PointF.Empty;
            Invalidate();
            ZoomChanged?.Invoke();
        }

        // ------------------------------------------------------------ ピン

        bool PhotoMode => settings.PinPhotos;

        /// <summary>ピンの半径（写真なら地図と一緒に大きくなる）</summary>
        float Radius(Plant p) => PhotoMode
            ? (float)(24 * settings.PinScale * p.MapSize) * zoom
            : (float)(9 * settings.PinScale * Math.Sqrt(p.MapSize));

        IEnumerable<Plant> Here => Plants.Where(p => p.Alive && p.IsOn(Map));

        Plant HitPin(Point pt) => Here
            .Select(p => (p, d: Dist(At(p), pt), r: Radius(p))).Where(x => x.d <= x.r + 3).OrderBy(x => x.d).Select(x => x.p).FirstOrDefault();

        static float Dist(PointF a, PointF b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        Bitmap Photo(Plant p)
        {
            if (photos.TryGetValue(p.Id, out var b)) return b;
            if (!loading.Add(p.Id)) return null;
            var cover = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists);
            var fileTask = cover != null ? Task.FromResult(cover) : Images.Auto(p).ContinueWith(t => t.IsFaulted ? null : t.Result?.File);
            fileTask.ContinueWith(t =>
            {
                var f = t.IsFaulted ? null : t.Result;
                if (f == null) return null;
                using (var th = Images.Thumb(f, 240)) return th == null ? null : Square(th);
            }, TaskScheduler.Default).ContinueWith(t =>
            {
                var bmp = t.IsFaulted ? null : t.Result;
                if (IsDisposed) { bmp?.Dispose(); return; }
                photos[p.Id] = bmp;
                loading.Remove(p.Id);
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return null;
        }

        /// <summary>真ん中を正方形に切り出す</summary>
        static Bitmap Square(Image src)
        {
            var side = Math.Min(src.Width, src.Height);
            var bmp = new Bitmap(side, side);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, new Rectangle(0, 0, side, side), new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side), GraphicsUnit.Pixel);
            }
            return bmp;
        }

        /// <summary>植物の写真の大きさを変える（1 = ふつう）</summary>
        public void ResizePin(Plant p, double size)
        {
            p.MapSize = Math.Round(Math.Max(0.3, Math.Min(5, size)), 2);
            Invalidate();
            if (p.OnMap) PinResized?.Invoke(p);
        }

        // ------------------------------------------------------------ 図形

        static Color ParseColor(string hex)
        {
            try { return ColorTranslator.FromHtml(hex); } catch { return Color.White; }
        }

        public static string Hex(Color c) => "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");

        RectangleF Box(MapShape s)
        {
            var a = ToScreen(s.Points[0]);
            var b = s.Points.Count > 1 ? ToScreen(s.Points[s.Points.Count - 1]) : a;
            return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        Font TextFont(MapShape s) => new Font(Font.FontFamily, (float)Math.Max(6, s.Size * U), FontStyle.Bold, GraphicsUnit.Pixel);

        RectangleF TextBox(Graphics g, MapShape s)
        {
            using (var f = TextFont(s))
            {
                var p = ToScreen(s.Points[0]);
                var size = g.MeasureString(s.Label == "" ? " " : s.Label, f);
                return new RectangleF(p.X, p.Y, size.Width, size.Height);
            }
        }

        /// <summary>図形の線（画面の位置）。文字は null</summary>
        GraphicsPath PathOf(MapShape s)
        {
            var path = new GraphicsPath();
            var pts = s.Points.Select(ToScreen).ToArray();
            switch (s.Kind)
            {
                case MapShape.Line:
                    if (pts.Length >= 2) path.AddLine(pts[0], pts[pts.Length - 1]);
                    break;
                case MapShape.Curve:
                    if (pts.Length >= 3) path.AddCurve(pts, 0.5f);
                    else if (pts.Length == 2) path.AddLine(pts[0], pts[1]);
                    break;
                case MapShape.Pen:
                    if (pts.Length >= 3) path.AddCurve(pts, 0.3f);
                    else if (pts.Length == 2) path.AddLine(pts[0], pts[1]);
                    break;
                case MapShape.Rect:
                    { var r = Box(s); if (r.Width > 0 && r.Height > 0) path.AddRectangle(r); }
                    break;
                case MapShape.Ellipse:
                    { var r = Box(s); if (r.Width > 0 && r.Height > 0) path.AddEllipse(r); }
                    break;
                default:
                    path.Dispose();
                    return null;
            }
            return path;
        }

        void DrawShape(Graphics g, MapShape s, bool preview = false)
        {
            var color = ParseColor(s.Color);
            if (s.Kind == MapShape.Text)
            {
                using (var f = TextFont(s))
                using (var b = new SolidBrush(color))
                using (var shadow = new SolidBrush(Color.FromArgb(150, color.GetBrightness() > 0.5f ? Color.Black : Color.White)))
                {
                    var p = ToScreen(s.Points[0]);
                    var text = s.Label == "" ? "文字" : s.Label;
                    g.DrawString(text, f, shadow, p.X + 1, p.Y + 1);
                    g.DrawString(text, f, b, p);
                }
                return;
            }
            using (var path = PathOf(s))
            {
                if (path == null || path.PointCount == 0) return;
                if (s.Fill && (s.Kind == MapShape.Rect || s.Kind == MapShape.Ellipse))
                    using (var fb = new SolidBrush(Color.FromArgb(preview ? 60 : 90, color))) g.FillPath(fb, path);
                using (var pen = new Pen(preview ? Color.FromArgb(200, color) : color, (float)Math.Max(1, s.Width * U))
                    { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawPath(pen, path);
            }
        }

        MapShape HitShape(Point pt)
        {
            if (Map == null) return null;
            using (var g = CreateGraphics())
                for (var i = Map.Shapes.Count - 1; i >= 0; i--)   // 上に描いたものから
                {
                    var s = Map.Shapes[i];
                    if (s.Kind == MapShape.Text) { if (TextBox(g, s).Contains(pt)) return s; continue; }
                    using (var path = PathOf(s))
                    {
                        if (path == null || path.PointCount == 0) continue;
                        if (s.Fill && path.IsVisible(pt)) return s;
                        using (var pen = new Pen(Color.Black, (float)Math.Max(10, s.Width * U + 8)))
                            if (path.IsOutlineVisible(pt, pen)) return s;
                    }
                }
            return null;
        }

        void Remember()
        {
            if (Map == null) return;
            undo.Push(Json.Serialize(Map.Shapes.Select(x => (object)x.ToJson()).ToList()));
            while (undo.Count > 60) { var keep = undo.Reverse().Skip(1).ToList(); undo.Clear(); foreach (var k in keep) undo.Push(k); }
        }

        public bool CanUndo => undo.Count > 0;

        public void Undo()
        {
            if (Map == null || undo.Count == 0) return;
            if (Json.Parse(undo.Pop()) is List<object> l)
                Map.Shapes = l.OfType<Dictionary<string, object>>().Select(MapShape.FromJson).Where(x => x != null).ToList();
            SelectShape(null);
            Invalidate();
            ShapesChanged?.Invoke();
        }

        public void ClearUndo() { undo.Clear(); drawing = null; SelectShape(null); }

        void SelectShape(MapShape s)
        {
            if (SelectedShape == s) return;
            SelectedShape = s;
            Invalidate();
            ShapeSelected?.Invoke();
        }

        public void DeleteShape()
        {
            if (Map == null || SelectedShape == null) return;
            Remember();
            Map.Shapes.Remove(SelectedShape);
            SelectShape(null);
            ShapesChanged?.Invoke();
        }

        /// <summary>選んでいる図形を今の色・太さにする</summary>
        public void ApplyStyle()
        {
            var s = SelectedShape;
            if (s == null) return;
            Remember();
            s.Color = Hex(PenColor);
            if (s.Kind == MapShape.Text) s.Size = TextSize;
            else s.Width = PenWidth;
            if (s.Kind == MapShape.Rect || s.Kind == MapShape.Ellipse) s.Fill = PenFill;
            Invalidate();
            ShapesChanged?.Invoke();
        }

        void Order(MapShape s, bool front)
        {
            Remember();
            Map.Shapes.Remove(s);
            if (front) Map.Shapes.Add(s); else Map.Shapes.Insert(0, s);
            Invalidate();
            ShapesChanged?.Invoke();
        }

        void Commit(MapShape s)
        {
            Remember();
            Map.Shapes.Add(s);
            SelectShape(null);
            Invalidate();
            ShapesChanged?.Invoke();
        }

        MapShape NewShape(string kind, PointF n) => new MapShape
        {
            Kind = kind, Color = Hex(PenColor), Width = PenWidth, Fill = PenFill, Size = TextSize,
            Points = new List<PointF> { n, n },
        };

        /// <summary>曲線を描き終える（クリックした点が 2 つ以上なら残す）</summary>
        public void FinishCurve()
        {
            if (drawing == null || drawing.Kind != MapShape.Curve) return;
            drawing.Points.RemoveAt(drawing.Points.Count - 1);   // マウスに付いてくる点
            var s = drawing;
            drawing = null;
            if (s.Points.Count >= 2) Commit(s); else Invalidate();
        }

        public void CancelDrawing() { drawing = null; Invalidate(); }

        void EditText(MapShape s)
        {
            var text = TextAsk.Ask(FindForm(), "文字を直す", s.Label);
            if (text == null) return;
            Remember();
            if (text == "") Map.Shapes.Remove(s); else s.Label = text;
            Invalidate();
            ShapesChanged?.Invoke();
        }

        // ------------------------------------------------------------ 描く

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var P = Theme.P;
            g.Clear(P.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = zoom > 1.5f ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
            var a = Area();
            if (image != null) g.DrawImage(image, a);
            else
            {
                Theme.FillRound(g, P.Panel, a, 12);
                var step = 40 * zoom;
                using (var pen = new Pen(Theme.Alpha(P.Line, 160)))
                {
                    for (var x = a.X + step; x < a.Right; x += step) g.DrawLine(pen, x, a.Y, x, a.Bottom);
                    for (var y = a.Y + step; y < a.Bottom; y += step) g.DrawLine(pen, a.X, y, a.Right, y);
                }
                if (Map != null && Map.Shapes.Count == 0 && !Here.Any())
                    TextRenderer.DrawText(g, "上の「地図の画像を選ぶ」で、庭の写真や見取り図を選んでください\n（画像がなくても、線や図形を描いて見取り図を作れます）", Ui.F(11f), Rectangle.Round(a), P.Sub,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }

            // 描いた図形
            if (Map != null)
                foreach (var s in Map.Shapes) DrawShape(g, s);
            if (drawing != null) DrawShape(g, drawing, true);
            if (SelectedShape != null)
            {
                var r = SelectedShape.Kind == MapShape.Text ? TextBox(g, SelectedShape) : ShapeBounds(SelectedShape);
                r.Inflate(6, 6);
                using (var pen = new Pen(P.Accent, 1.5f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            }

            // 植物
            foreach (var p in Here.OrderBy(p => p == Selected ? 1 : 0)) DrawPin(g, p, At(p), false);

            // 置く前の植物（マウスに付いてくる）
            if (Tool == PlantTool && Selected != null && Selected.Alive && !Selected.IsOn(Map) && dragging == null && panFrom == null
                && mouse.X >= 0 && a.Contains(mouse) && HitPin(mouse) == null)
                DrawPin(g, Selected, mouse, true);
        }

        RectangleF ShapeBounds(MapShape s)
        {
            using (var path = PathOf(s))
            {
                if (path == null || path.PointCount == 0) return Box(s);
                var r = path.GetBounds();
                var w = (float)(s.Width * U / 2);
                r.Inflate(w, w);
                return r;
            }
        }

        void DrawPin(Graphics g, Plant p, PointF c, bool ghost)
        {
            var r = Radius(p);
            var color = Ui.GenreColor(p.Genre, settings.Genres);
            var sel = p == Selected || p == hot;
            var alpha = ghost ? 150 : 255;
            var photo = PhotoMode ? Photo(p) : null;
            if (!ghost) using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(shadow, c.X - r + 1.5f, c.Y - r + 2.5f, r * 2, r * 2);
            var circle = new RectangleF(c.X - r, c.Y - r, r * 2, r * 2);
            if (photo != null)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(circle);
                    var state = g.Save();
                    g.SetClip(path);
                    if (ghost)
                        using (var ia = new System.Drawing.Imaging.ImageAttributes())
                        {
                            ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.6f });
                            g.DrawImage(photo, Rectangle.Round(circle), 0, 0, photo.Width, photo.Height, GraphicsUnit.Pixel, ia);
                        }
                    else g.DrawImage(photo, circle);
                    g.Restore(state);
                }
                using (var pen = new Pen(Color.FromArgb(alpha, sel ? Color.White : color), sel ? 3f : 2.5f)) g.DrawEllipse(pen, circle);
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(alpha, color))) g.FillEllipse(b, circle);
                using (var pen = new Pen(sel ? Color.White : Color.FromArgb(220, 255, 255, 255), sel ? 3f : 1.5f)) g.DrawEllipse(pen, circle);
            }
            if (ShowLabels || sel || ghost)
            {
                var text = p.Cultivar != "" ? p.Cultivar : p.Name;
                if (ghost && PhotoMode) text += "  (Shift+ホイールで大きさ)";
                var sz = TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding);
                var lr = new RectangleF(c.X - sz.Width / 2f - 5, c.Y + r + 3, sz.Width + 10, sz.Height + 4);
                Theme.FillRound(g, Color.FromArgb(sel ? 235 : 190, 20, 24, 21), lr, 5);
                TextRenderer.DrawText(g, text, Font, Rectangle.Round(lr), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        // ------------------------------------------------------------ マウス・キー

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Delete: case Keys.Escape: case Keys.Enter: case Keys.Back:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (drawing != null) CancelDrawing();
                else if (SelectedShape != null) SelectShape(null);
                else if (Selected != null) { Selected = null; Invalidate(); PlantCleared?.Invoke(); }   // 植物の選択をやめる（図形を選べるように）
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter) { FinishCurve(); e.Handled = true; }
            else if ((e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) && SelectedShape != null) { DeleteShape(); e.Handled = true; }
            else if (e.KeyCode == Keys.Z && e.Control) { Undo(); e.Handled = true; }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var up = e.Delta > 0;
            if ((ModifierKeys & Keys.Shift) != 0)
            {
                // Shift+ホイール: マウスの下の植物（なければ置こうとしている植物）の大きさ
                var p = HitPin(e.Location) ?? (Tool == PlantTool ? Selected : null);
                if (p != null) ResizePin(p, p.MapSize * (up ? 1.12 : 1 / 1.12));
                return;
            }
            ZoomAt(e.Location, up ? 1.2f : 1 / 1.2f);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Map == null) return;
            var n = ToNorm(e.Location);
            if (e.Button == MouseButtons.Middle) { panFrom = e.Location; panStart = pan; return; }

            if (e.Button == MouseButtons.Right)
            {
                if (drawing != null) { if (drawing.Kind == MapShape.Curve) FinishCurve(); else CancelDrawing(); return; }
                ShowMenu(e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (Tool != PlantTool)
            {
                switch (Tool)
                {
                    case MapShape.Text:
                        var text = TextAsk.Ask(FindForm(), "文字を書く", "");
                        if (!string.IsNullOrEmpty(text)) { var t = NewShape(MapShape.Text, n); t.Points = new List<PointF> { n }; t.Label = text; Commit(t); }
                        return;
                    case MapShape.Curve:
                        if (drawing == null) drawing = NewShape(MapShape.Curve, n);
                        else drawing.Points.Add(n);   // クリックした点を通る。ダブルクリック・Enter・右クリックで終わり
                        Invalidate();
                        return;
                    default:
                        drawing = NewShape(Tool, n);
                        if (Tool == MapShape.Pen) drawing.Points = new List<PointF> { n };
                        Invalidate();
                        return;
                }
            }

            // 植物・選ぶ
            var hit = HitPin(e.Location);
            if (hit != null) { dragging = hit; moved = false; Selected = hit; SelectShape(null); PinClicked?.Invoke(hit); Invalidate(); return; }
            // 置く植物を選んでいるときは、図形（花壇など）の上でも置く
            if (Selected != null && !Selected.IsOn(Map) && Area().Contains(e.Location))
            {
                SelectShape(null);
                Put(Selected, e.Location);
                Placed?.Invoke(Selected);
                return;
            }
            var shape = HitShape(e.Location);
            if (shape != null) { SelectShape(shape); movingShape = shape; moveFrom = n; moved = false; return; }
            SelectShape(null);
            panFrom = e.Location; panStart = pan;   // 空いているところ: 地図を動かす
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (drawing != null && drawing.Kind == MapShape.Curve)
            {
                // ダブルクリックの 2 回目で足した点を消してから終える
                if (drawing.Points.Count > 2) drawing.Points.RemoveAt(drawing.Points.Count - 1);
                FinishCurve();
                return;
            }
            if (Tool != PlantTool) return;
            var hit = HitPin(e.Location);
            if (hit != null) { PinOpen?.Invoke(hit); return; }
            var s = HitShape(e.Location);
            if (s != null && s.Kind == MapShape.Text) EditText(s);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = e.Location;
            var n = ToNorm(e.Location);
            if (panFrom != null) { pan = new PointF(panStart.X + e.X - panFrom.Value.X, panStart.Y + e.Y - panFrom.Value.Y); Invalidate(); return; }
            if (drawing != null)
            {
                if (drawing.Kind == MapShape.Pen)
                {
                    var last = ToScreen(drawing.Points[drawing.Points.Count - 1]);
                    if (Dist(last, e.Location) >= 4) drawing.Points.Add(n);
                }
                else if (drawing.Kind == MapShape.Curve) drawing.Points[drawing.Points.Count - 1] = n;
                else if (e.Button == MouseButtons.Left)
                {
                    if (drawing.Kind == MapShape.Ellipse && (ModifierKeys & Keys.Shift) != 0) n = Square(drawing.Points[0], n);   // Shift で真円
                    if (drawing.Kind == MapShape.Rect && (ModifierKeys & Keys.Shift) != 0) n = Square(drawing.Points[0], n);      // Shift で正方形
                    drawing.Points[1] = n;
                }
                Invalidate();
                return;
            }
            if (dragging != null && e.Button == MouseButtons.Left) { Put(dragging, e.Location); moved = true; return; }
            if (movingShape != null && e.Button == MouseButtons.Left)
            {
                if (!moved) Remember();
                moved = true;
                var dx = n.X - moveFrom.X; var dy = n.Y - moveFrom.Y;
                for (var i = 0; i < movingShape.Points.Count; i++) movingShape.Points[i] = new PointF(movingShape.Points[i].X + dx, movingShape.Points[i].Y + dy);
                moveFrom = n;
                Invalidate();
                return;
            }
            var h = Tool == PlantTool ? HitPin(e.Location) : null;
            if (h != hot) hot = h;
            Cursor = Tool != PlantTool ? (Tool == MapShape.Text ? Cursors.IBeam : Cursors.Cross)
                : h != null ? Cursors.Hand : HitShape(e.Location) != null ? Cursors.SizeAll : Selected != null && !Selected.IsOn(Map) ? Cursors.Cross : Cursors.Default;
            if (Tool == PlantTool && Selected != null) Invalidate();   // 置く前の写真がマウスに付いてくる
            else if (h != hot) Invalidate();
        }

        /// <summary>画面で縦横を同じ長さにする（地図の縦横比を考える）</summary>
        PointF Square(PointF start, PointF n)
        {
            var a = Area();
            var dx = (n.X - start.X) * a.Width; var dy = (n.Y - start.Y) * a.Height;
            var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new PointF(start.X + Math.Sign(dx == 0 ? 1 : dx) * d / a.Width, start.Y + Math.Sign(dy == 0 ? 1 : dy) * d / a.Height);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            // ホイール（拡大・大きさ）が地図に届くように。文字を入力中の欄からは奪わない
            var f = FindForm();
            if (f != null && !(f.ActiveControl is TextBox) && !(f.ActiveControl is ComboBox)) Focus();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouse = new Point(-1, -1);
            if (hot != null) hot = null;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (panFrom != null) { panFrom = null; Cursor = Cursors.Default; return; }
            if (drawing != null && drawing.Kind != MapShape.Curve && e.Button == MouseButtons.Left)
            {
                var s = drawing;
                drawing = null;
                var a = ToScreen(s.Points[0]); var b = ToScreen(s.Points[s.Points.Count - 1]);
                var tiny = s.Kind == MapShape.Pen ? s.Points.Count < 2 : Dist(a, b) < 4;
                if (!tiny) Commit(s); else Invalidate();
                return;
            }
            if (dragging != null && moved) Placed?.Invoke(dragging);
            if (movingShape != null && moved) ShapesChanged?.Invoke();
            dragging = null;
            movingShape = null;
        }

        void ShowMenu(Point at)
        {
            var m = new ContextMenuStrip();
            var hit = HitPin(at);
            var shape = hit == null ? HitShape(at) : null;
            if (hit != null)
            {
                m.Items.Add("「" + hit.DisplayName + "」を開く", null, (s, a) => PinOpen?.Invoke(hit));
                m.Items.Add("大きくする", null, (s, a) => ResizePin(hit, hit.MapSize * 1.25));
                m.Items.Add("小さくする", null, (s, a) => ResizePin(hit, hit.MapSize / 1.25));
                m.Items.Add("ふつうの大きさに戻す", null, (s, a) => ResizePin(hit, 1));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("地図から外す", null, (s, a) => { hit.TakeOffMap(); Invalidate(); Placed?.Invoke(hit); });
            }
            else if (shape != null)
            {
                SelectShape(shape);
                if (shape.Kind == MapShape.Text) m.Items.Add("文字を直す…", null, (s, a) => EditText(shape));
                m.Items.Add("今の色・太さにする", null, (s, a) => ApplyStyle());
                m.Items.Add("いちばん前へ", null, (s, a) => Order(shape, true));
                m.Items.Add("いちばん後ろへ", null, (s, a) => Order(shape, false));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("削除", null, (s, a) => DeleteShape());
            }
            else
            {
                m.Items.Add("全体を表示", null, (s, a) => FitAll());
                var u = m.Items.Add("元に戻す (Ctrl+Z)", null, (s, a) => Undo());
                u.Enabled = CanUndo;
            }
            Theme.Apply(m);
            m.Show(this, at);
        }

        void Put(Plant p, Point pt)
        {
            var a = Area();
            p.MapX = Math.Max(0, Math.Min(1, (pt.X - a.X) / a.Width));
            p.MapY = Math.Max(0, Math.Min(1, (pt.Y - a.Y) / a.Height));
            if (Map != null) p.MapId = Map.Id;   // 別のマップにあった植物は、このマップへ移る
            Invalidate();
        }
    }

    /// <summary>色の見本（テーマに色を塗り替えられないように、自分で描く）</summary>
    public class Swatch : Control
    {
        Color color;
        public bool Current;   // 「今の色」の大きい見本
        public Color Color { get => color; set { color = value; Invalidate(); } }

        public Swatch(Color c, int size)
        {
            color = c;
            Size = new Size(size, size);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.P.Bg);
            var r = new RectangleF(1.5f, 1.5f, Width - 3, Height - 3);
            Theme.FillRound(g, color, r, Current ? 6 : 4);
            using (var pen = new Pen(Current ? Theme.P.Text : Theme.Alpha(Theme.P.Text, 90), Current ? 2f : 1f))
            using (var path = Theme.Round(Rectangle.Round(r), Current ? 6 : 4))
                g.DrawPath(pen, path);
        }
    }

    /// <summary>短い文字を聞く</summary>
    public class TextAsk : Form
    {
        readonly TextBox txt;

        TextAsk(string title, string current)
        {
            Ui.Setup(this, title, new Size(440, 200));
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18, 14, 18, 4) };
            panel.Controls.Add(new Label { Text = "地図に書く文字（例: 物置、水道、南の花壇）", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 0, 3, 4) });
            txt = new TextBox { Text = current, Dock = DockStyle.Top, Font = Ui.F(11f) };
            panel.Controls.Add(txt);
            var ok = Ui.Button("OK", true);
            var cancel = Ui.Button("キャンセル");
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(panel);
            Controls.Add(Ui.ButtonRow(cancel, ok));
            Shown += (s, e) => { txt.Focus(); txt.SelectAll(); };
        }

        /// <summary>キャンセルなら null</summary>
        public static string Ask(IWin32Window owner, string title, string current)
        {
            using (var f = new TextAsk(title, current))
            {
                Theme.Apply(f);
                return f.ShowDialog(owner) == DialogResult.OK ? f.txt.Text.Trim() : null;
            }
        }
    }
}
