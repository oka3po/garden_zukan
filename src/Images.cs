using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace GardenZukan
{
    /// <summary>画像の読み込み（写真の向き・撮影日）と、Wikipedia からの画像・説明の取得</summary>
    public static class Images
    {
        public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".heic", ".tif", ".tiff" };

        public static bool IsImage(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        /// <summary>ファイルを掴んだままにしないで画像を読む。カメラの写真は向きを直す</summary>
        public static Bitmap Load(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                using (var ms = new MemoryStream(bytes))
                using (var img = Image.FromStream(ms))
                {
                    var bmp = new Bitmap(img);
                    var o = Orientation(img);
                    switch (o)
                    {
                        case 2: bmp.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                        case 3: bmp.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                        case 4: bmp.RotateFlip(RotateFlipType.Rotate180FlipX); break;
                        case 5: bmp.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                        case 6: bmp.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                        case 7: bmp.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                        case 8: bmp.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
                    }
                    return bmp;
                }
            }
            catch { return null; }
        }

        /// <summary>縮小した画像（一覧用）。元の画像は破棄しない</summary>
        public static Bitmap Thumb(string path, int max)
        {
            using (var b = Load(path))
            {
                if (b == null) return null;
                var scale = Math.Min(1.0, (double)max / Math.Max(b.Width, b.Height));
                var w = Math.Max(1, (int)(b.Width * scale));
                var h = Math.Max(1, (int)(b.Height * scale));
                var t = new Bitmap(w, h);
                using (var g = Graphics.FromImage(t))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(b, 0, 0, w, h);
                }
                return t;
            }
        }

        static int Orientation(Image img)
        {
            try
            {
                if (img.PropertyIdList.Contains(0x0112))
                {
                    var v = img.GetPropertyItem(0x0112).Value;
                    return v.Length >= 2 ? BitConverter.ToUInt16(v, 0) : 1;
                }
            }
            catch { }
            return 1;
        }

        /// <summary>写真の撮影日（わからなければファイルの更新日）</summary>
        public static DateTime TakenAt(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                using (var img = Image.FromStream(fs, false, false))
                {
                    foreach (var id in new[] { 0x9003, 0x0132 })
                        if (img.PropertyIdList.Contains(id))
                        {
                            var s = Encoding.ASCII.GetString(img.GetPropertyItem(id).Value).TrimEnd('\0');
                            if (DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
                        }
                }
            }
            catch { }
            try { return File.GetLastWriteTime(path); } catch { return DateTime.MinValue; }
        }

        // ------------------------------------------------------------ Wikipedia

        public class WikiInfo
        {
            public string Title, Extract, ImageFile, PageUrl;
        }

        static readonly Dictionary<string, Task<WikiInfo>> pending = new Dictionary<string, Task<WikiInfo>>();
        public static bool Offline;   // テスト用（ネットにつながない）

        static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s) sb.Append(Path.GetInvalidFileNameChars().Contains(c) ? '_' : c);
            return sb.ToString();
        }

        /// <summary>Wikipedia（日本語）の要約と画像。一度取ったものは cache フォルダに保存して使い回す</summary>
        public static Task<WikiInfo> Wiki(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return Task.FromResult<WikiInfo>(null);
            lock (pending)
            {
                if (pending.TryGetValue(title, out var t)) return t;
                t = Task.Run(() => FetchWiki(title));
                pending[title] = t;
                return t;
            }
        }

        static WikiInfo FetchWiki(string title)
        {
            var dir = Path.Combine(Store.CacheDir, "wiki");
            var baseName = Path.Combine(dir, Safe(title));
            var info = new WikiInfo { Title = title, PageUrl = "https://ja.wikipedia.org/wiki/" + Uri.EscapeDataString(title) };
            // 保存済み
            if (File.Exists(baseName + ".txt"))
            {
                info.Extract = File.ReadAllText(baseName + ".txt", Encoding.UTF8);
                foreach (var ext in new[] { ".jpg", ".png" })
                    if (File.Exists(baseName + ext)) info.ImageFile = baseName + ext;
                return info;
            }
            if (Offline) return null;
            try
            {
                Directory.CreateDirectory(dir);
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var json = Get("https://ja.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_')));
                if (!(Json.Parse(json) is Dictionary<string, object> d)) return null;
                if (d.TryGetValue("type", out var type) && (string)type == "disambiguation") return null;
                info.Extract = d.TryGetValue("extract", out var ex) ? ex as string ?? "" : "";
                string img = null;
                if (d.TryGetValue("thumbnail", out var th) && th is Dictionary<string, object> thd && thd.TryGetValue("source", out var src)) img = src as string;
                if (d.TryGetValue("originalimage", out var oi) && oi is Dictionary<string, object> oid && oid.TryGetValue("source", out var osrc)
                    && oid.TryGetValue("width", out var ow) && ow is double w && w <= 1600) img = osrc as string;
                if (img != null)
                {
                    // 大きすぎない画像にする（サムネイルの URL の幅を書き換える）
                    img = System.Text.RegularExpressions.Regex.Replace(img, @"/(\d+)px-", "/800px-");
                    var ext = img.ToLowerInvariant().Contains(".png") ? ".png" : ".jpg";
                    var bytes = GetBytes(img);
                    if (bytes != null && bytes.Length > 0) { File.WriteAllBytes(baseName + ext, bytes); info.ImageFile = baseName + ext; }
                }
                File.WriteAllText(baseName + ".txt", info.Extract ?? "", Encoding.UTF8);
                return info;
            }
            catch (WebException wex) when ((wex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                // 項目がない（次から問い合わせないように空の説明を保存）
                try { File.WriteAllText(baseName + ".txt", "", Encoding.UTF8); } catch { }
                return null;
            }
            catch { lock (pending) pending.Remove(title); return null; }
        }

        static WebClient Client()
        {
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "GardenZukan/1.0 (personal gardening catalog app)";
            return wc;
        }

        static string Get(string url) { using (var wc = Client()) return wc.DownloadString(url); }
        static byte[] GetBytes(string url) { using (var wc = Client()) return wc.DownloadData(url); }
    }
}
