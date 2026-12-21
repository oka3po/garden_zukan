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

        /// <summary>
        /// 縮小した画像（一覧用）。データのフォルダの中の画像は、縮小したものを cache/thumbs に保存して次から使う
        /// （スマホの大きな写真を毎回読み直さないので速い）
        /// </summary>
        static bool Under(string path, string dir) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase);

        public static Bitmap Thumb(string path, int max)
        {
            string cached = null;
            try
            {
                if (path != null && (Under(path, Store.Dir) || Under(path, Store.CacheDir)) && File.Exists(path))
                {
                    var fi = new FileInfo(path);
                    cached = Path.Combine(Store.CacheDir, "thumbs", Hash(fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks) + "_" + max + ".jpg");
                    if (File.Exists(cached))
                    {
                        var t = Load(cached);
                        if (t != null) return t;
                    }
                }
            }
            catch { cached = null; }
            var made = MakeThumb(path, max);
            if (made != null && cached != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cached));
                    SaveJpeg(made, cached, 85);
                }
                catch { }
            }
            return made;
        }

        public static void SaveJpeg(Image img, string file, long quality)
        {
            var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var ps = new EncoderParameters(1))
            {
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                var tmp = file + ".tmp";
                using (var flat = new Bitmap(img.Width, img.Height))
                {
                    using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImage(img, 0, 0, img.Width, img.Height); }
                    flat.Save(tmp, enc, ps);
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
        }

        static Bitmap MakeThumb(string path, int max)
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
        static readonly bool onMono = Type.GetType("Mono.Runtime") != null;

        /// <summary>EXIF を読むために開く（Windows では画素を読まない速い開き方。Mono はファイルから開く）</summary>
        public static Image OpenForExif(string path)
        {
            if (onMono) return Image.FromFile(path);   // Mono はストリームから開くと EXIF が読めない
            return Image.FromStream(new MemoryStream(File.ReadAllBytes(path)), false, false);
        }

        public static DateTime TakenAt(string path)
        {
            try
            {
                using (var img = OpenForExif(path))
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
                // 原寸の画像（originalimage）は取得を制限されやすいので、サムネイルを使う
                if (img != null)
                {
                    // 大きすぎない画像にする。Wikimedia は決まった幅（330・500・960・1280 など）しか作らないので 960px を試し、だめなら元の URL
                    var tries = new List<string>();
                    if (System.Text.RegularExpressions.Regex.IsMatch(img, @"/\d+px-")) tries.Add(System.Text.RegularExpressions.Regex.Replace(img, @"/\d+px-", "/960px-"));
                    tries.Add(img);
                    var ext = img.ToLowerInvariant().Contains(".png") ? ".png" : ".jpg";
                    foreach (var u in tries)
                    {
                        try
                        {
                            var bytes = GetBytes(u);
                            if (bytes != null && bytes.Length > 0) { File.WriteAllBytes(baseName + ext, bytes); info.ImageFile = baseName + ext; break; }
                        }
                        catch (WebException) { }
                    }
                    if (info.ImageFile == null) { lock (pending) pending.Remove(title); return info; }   // 画像の取得に失敗: 保存せず次回やり直す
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

        // ------------------------------------------------------------ 植物の画像を自動で探す

        public class AutoImage
        {
            public string File, Credit, PageUrl;
        }

        static readonly Dictionary<string, Task<AutoImage>> autoPending = new Dictionary<string, Task<AutoImage>>();

        /// <summary>
        /// 自分の写真がない植物の画像を探す。購入ページの商品画像 → Wikipedia（図鑑の項目名・植物名・学名・検索）の順
        /// </summary>
        public static Task<AutoImage> Auto(Plant p)
        {
            var key = AutoKey(p);
            lock (autoPending)
            {
                if (autoPending.TryGetValue(key, out var t)) return t;
                t = Task.Run(() =>
                {
                    // ネットに同時にたくさん問い合わせない（画面が重くならないように）
                    net.Wait();
                    try { return FindAuto(p); } finally { net.Release(); }
                });
                autoPending[key] = t;
                // 見つからなかったときは覚えない（通信の失敗かもしれないので、次に表示したときに探し直す）
                t.ContinueWith(r => { if (r.IsFaulted || r.Result == null) lock (autoPending) autoPending.Remove(key); });
                return t;
            }
        }

        static readonly System.Threading.SemaphoreSlim net = new System.Threading.SemaphoreSlim(4);

        static string AutoKey(Plant p) => (p.Url ?? "") + "|" + (p.Entry?.Wiki ?? "") + "|" + p.Name + "|" + p.Cultivar;

        /// <summary>すべての植物の自動の画像を忘れて、はじめから探し直す（自分の写真は消さない）</summary>
        public static void ForgetAll()
        {
            lock (autoPending) autoPending.Clear();
            lock (pending) pending.Clear();
            foreach (var d in new[] { "shop", "wiki", "product" })
            {
                try { var dir = Path.Combine(Store.CacheDir, d); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        /// <summary>「画像を探し直す」: 覚えている結果を忘れる</summary>
        public static void Forget(Plant p)
        {
            lock (autoPending) autoPending.Remove(AutoKey(p));
            lock (pending) pending.Clear();
            try
            {
                foreach (var f in ProductFiles(ProductQuery(p))) if (File.Exists(f)) File.Delete(f);
                foreach (var f in ShopFiles(p.Url)) if (File.Exists(f)) File.Delete(f);
                foreach (var t in WikiTitles(p)) foreach (var ext in new[] { ".txt", ".jpg", ".png" })
                    { var f = Path.Combine(Store.CacheDir, "wiki", Safe(t)) + ext; if (File.Exists(f)) File.Delete(f); }
            }
            catch { }
        }

        static IEnumerable<string> WikiTitles(Plant p)
        {
            var list = new List<string>();
            void Add(string t) { t = (t ?? "").Trim(); if (t != "" && !list.Contains(t)) list.Add(t); }
            Add(p.Entry?.Wiki);
            Add(p.Name);
            Add(p.Entry?.Name.Split('（')[0]);
            var sci = p.Entry?.Scientific ?? "";
            Add(System.Text.RegularExpressions.Regex.Replace(sci, @"\s*(spp?\.|cv\.|'.*|‘.*).*$", "").Trim());
            return list;
        }

        /// <summary>
        /// 画像を探す順番。品種名があれば、まず品種そのものの画像を探す:
        /// 1) 購入ページ（ページの題名に品種名があるとき） 2) 楽天市場の商品（題名に品種名がある商品）
        /// 3) Wikipedia の品種の項目 → 品種で見つからなければ 4) 購入ページ 5) Wikipedia（種類）6) 楽天市場の商品（植物名）
        /// </summary>
        static AutoImage FindAuto(Plant p)
        {
            var cultivar = (p.Cultivar ?? "").Trim();
            AutoImage FromShop()
            {
                var shop = ShopImage(p.Url);
                if (shop == null) return null;
                return new AutoImage { File = shop, Credit = "画像: 購入ページ（" + (!string.IsNullOrEmpty(p.Shop) ? p.Shop : Extract.ShopFromUrl(p.Url) is string sh && sh != "" ? sh : new Uri(p.Url).Host) + "）", PageUrl = p.Url };
            }
            if (cultivar != "")
            {
                // 1. 購入ページが、その品種のページなら
                var shop = FromShop();
                if (shop != null && TitleHas(ShopTitle(p.Url), cultivar)) { shop.Credit += "・品種の画像"; return shop; }
                // 2. 楽天市場で「植物名 品種名」を探して、題名に品種名がある商品
                var prod = ProductImage(p.Name, cultivar);
                if (prod != null) return prod;
                // 3. Wikipedia に品種の項目があれば（つるバラ「ピエール・ドゥ・ロンサール」など）
                var w = FetchWiki(cultivar);
                if (w?.ImageFile != null && !string.IsNullOrEmpty(w.Extract) && (Catalog.Normalize(w.Extract).Contains(Catalog.Normalize(p.Name)) || p.Entry != null && Catalog.Normalize(w.Extract).Contains(Catalog.Normalize(p.Entry.Name.Split('（')[0]))))
                    return new AutoImage { File = w.ImageFile, Credit = "画像: Wikipedia「" + w.Title + "」・品種の画像", PageUrl = w.PageUrl };
                if (shop != null) return shop;
            }
            else
            {
                var shop = FromShop();
                if (shop != null) return shop;
            }
            // Wikipedia（植物の種類）
            var titles = WikiTitles(p).ToList();
            foreach (var t in titles)
            {
                var w = FetchWiki(t);
                if (w?.ImageFile != null) return new AutoImage { File = w.ImageFile, Credit = "画像: Wikipedia「" + w.Title + "」" + (cultivar != "" ? "（品種の画像は見つかりませんでした）" : ""), PageUrl = w.PageUrl };
            }
            // Wikipedia の検索で見つかった項目
            foreach (var q in titles.Take(2))
            {
                var found = SearchWiki(q);
                if (found == null || titles.Contains(found) || !Related(found, q)) continue;
                var w = FetchWiki(found);
                if (w?.ImageFile != null) return new AutoImage { File = w.ImageFile, Credit = "画像: Wikipedia「" + w.Title + "」", PageUrl = w.PageUrl };
            }
            // 楽天市場の商品（植物名だけ）
            return cultivar == "" ? ProductImage(p.Name, "") : null;
        }

        /// <summary>題名に名前が入っているか（「・」や空白、ひらがな・カタカナの違いは無視）</summary>
        public static bool TitleHas(string title, string name)
        {
            var n = Catalog.Normalize(name);
            if (string.IsNullOrEmpty(title) || n.Length == 0) return false;
            var t = Catalog.Normalize(title);
            if (t.Contains(n)) return true;
            // 長音の有無の違い（プリンセスダイアナ / プリンセスダイアナー）や「ヴ」「ブ」は Normalize で吸収。品種名が複数の言葉なら、全部入っていればよい
            var words = (name ?? "").Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries).Select(Catalog.Normalize).Where(w => w.Length >= 2).ToList();
            return words.Count >= 2 && words.All(t.Contains);
        }

        // ------------------------------------------------------------ 楽天市場の商品画像

        static string ProductQuery(Plant p) => ((p.Name ?? "") + " " + (p.Cultivar ?? "")).Trim();

        static IEnumerable<string> ProductFiles(string q)
        {
            var b = Path.Combine(Store.CacheDir, "product", Hash(q));
            yield return b + ".jpg"; yield return b + ".txt"; yield return b + ".none";
        }

        /// <summary>楽天市場で「植物名 品種名」を探し、題名に品種名（品種名がなければ植物名）が入った商品の画像を取る</summary>
        public static AutoImage ProductImage(string name, string cultivar)
        {
            var q = ((name ?? "") + " " + (cultivar ?? "")).Trim();
            if (q == "") return null;
            var files = ProductFiles(q).ToArray();
            if (File.Exists(files[0]) && File.Exists(files[1]))
            {
                var lines = File.ReadAllText(files[1], Encoding.UTF8).Split('\n');
                return new AutoImage { File = files[0], Credit = lines[0], PageUrl = lines.Length > 1 ? lines[1].Trim() : null };
            }
            // 見つからなかった記録は 2 週間で忘れて、また探す
            if (File.Exists(files[2]) && DateTime.Now - File.GetLastWriteTime(files[2]) < TimeSpan.FromDays(14) || Offline) return null;
            void NotFound() { try { Directory.CreateDirectory(Path.GetDirectoryName(files[2])); File.WriteAllText(files[2], ""); } catch { } }
            var must = string.IsNullOrEmpty(cultivar) ? name : cultivar;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var html = GetPage("https://search.rakuten.co.jp/search/mall/" + Uri.EscapeDataString(q + " 苗") + "/");
                var items = ItemUrls(html).Take(8).ToList();
                var tried = 0;
                foreach (var item in items)
                {
                    if (tried++ >= 4) break;
                    string page;
                    try { page = GetPage(item); } catch { continue; }
                    var title = PageTitle(page);
                    if (!TitleHas(title, must) || !string.IsNullOrEmpty(cultivar) && !TitleHas(title, name) && Catalog.Match(title) == null) continue;
                    var img = PageImage(page, new Uri(item));
                    if (img == null) continue;
                    var bytes = GetBytes(img);
                    using (var ms = new MemoryStream(bytes)) using (var test = Image.FromStream(ms)) { if (test.Width < 80 || test.Height < 80) continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(files[0]));
                    File.WriteAllBytes(files[0], bytes);
                    var shopName = System.Text.RegularExpressions.Regex.Match(item, @"item\.rakuten\.co\.jp/([^/]+)/").Groups[1].Value;
                    var credit = "画像: 楽天市場の商品（" + shopName + "）" + (string.IsNullOrEmpty(cultivar) ? "" : "・品種の画像");
                    File.WriteAllText(files[1], credit + "\n" + item, Encoding.UTF8);
                    return new AutoImage { File = files[0], Credit = credit, PageUrl = item };
                }
                // 合う商品がなかった（検索を断られたときも。しばらく問い合わせない）
                NotFound();
            }
            catch (WebException wex) when (wex.Response != null) { NotFound(); }
            catch { }
            return null;
        }

        /// <summary>楽天市場の検索結果の HTML から、商品ページの URL を出てくる順に</summary>
        public static IEnumerable<string> ItemUrls(string html)
        {
            var seen = new HashSet<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", @"https?://item\.rakuten\.co\.jp/[A-Za-z0-9_\-]+/[A-Za-z0-9_\-\.]+/?"))
            {
                var u = m.Value.TrimEnd('/') + "/";
                if (u.Contains("/c/") || !seen.Add(u)) continue;
                yield return u.Replace("http://", "https://");
            }
        }

        /// <summary>ページの題名（og:title → title）</summary>
        public static string PageTitle(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            var og = System.Text.RegularExpressions.Regex.Match(html, @"<meta\b[^>]*property\s*=\s*[""']og:title[""'][^>]*content\s*=\s*[""'](?<v>[^""']*)[""']", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (og.Success) return WebUtility.HtmlDecode(og.Groups["v"].Value).Trim();
            var t = System.Text.RegularExpressions.Regex.Match(html, @"<title[^>]*>(?<v>[^<]*)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return t.Success ? WebUtility.HtmlDecode(t.Groups["v"].Value).Trim() : "";
        }

        /// <summary>ページを文字コード（meta charset）に合わせて読む</summary>
        static string GetPage(string url)
        {
            var bytes = GetBytes(url);
            var head = Encoding.GetEncoding("ISO-8859-1").GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            var cs = System.Text.RegularExpressions.Regex.Match(head, @"charset\s*=\s*[""']?([A-Za-z0-9_\-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return Mime.Decode(bytes, cs.Success ? cs.Groups[1].Value : "");
        }

        /// <summary>購入ページの題名（画像を取ったときに保存したもの）</summary>
        static string ShopTitle(string url)
        {
            var f = ShopFiles(url).Select(x => Path.ChangeExtension(x, ".title")).FirstOrDefault();
            try { return f != null && File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8) : ""; } catch { return ""; }
        }

        /// <summary>検索で見つかった項目が、探した名前と同じものを指していそうか（「ペニセタム」→「イネ科」のような広すぎる項目は使わない）</summary>
        static bool Related(string found, string q)
        {
            var f = Catalog.Normalize(found.Split('（', '(')[0]);
            var n = Catalog.Normalize(q);
            if (f.Length < 2 || n.Length < 2) return false;
            return f.Contains(n) || n.Contains(f) && f.Length >= 3;
        }

        /// <summary>Wikipedia の検索で一番近い項目名</summary>
        static string SearchWiki(string q)
        {
            if (Offline || string.IsNullOrWhiteSpace(q)) return null;
            var cache = Path.Combine(Store.CacheDir, "wiki", "search_" + Safe(q) + ".txt");
            try
            {
                if (File.Exists(cache)) { var c = File.ReadAllText(cache, Encoding.UTF8); return c == "" ? null : c; }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var json = Get("https://ja.wikipedia.org/w/api.php?action=query&list=search&srlimit=1&srnamespace=0&format=json&srsearch=" + Uri.EscapeDataString(q));
                string title = null;
                if (Json.Parse(json) is Dictionary<string, object> d && d.TryGetValue("query", out var qo) && qo is Dictionary<string, object> qd
                    && qd.TryGetValue("search", out var so) && so is List<object> sl && sl.Count > 0 && sl[0] is Dictionary<string, object> first)
                    title = first.TryGetValue("title", out var t) ? t as string : null;
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                File.WriteAllText(cache, title ?? "", Encoding.UTF8);
                return title;
            }
            catch { return null; }
        }

        static IEnumerable<string> ShopFiles(string url)
        {
            if (string.IsNullOrEmpty(url)) yield break;
            var b = Path.Combine(Store.CacheDir, "shop", Hash(url));
            yield return b + ".jpg"; yield return b + ".png"; yield return b + ".none"; yield return b + ".title";
        }

        static string Hash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(10).Select(x => x.ToString("x2")));
        }

        /// <summary>購入ページ（商品ページ）の代表画像（og:image）を取って保存する。なければ null</summary>
        public static string ShopImage(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            var files = ShopFiles(url).ToArray();
            var hit = files.Take(2).FirstOrDefault(File.Exists);
            if (hit != null) return hit;
            if (File.Exists(files[2]) || Offline) return null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                Directory.CreateDirectory(Path.GetDirectoryName(files[0]));
                var html = GetPage(url);
                try { File.WriteAllText(Path.ChangeExtension(files[0], ".title"), PageTitle(html), Encoding.UTF8); } catch { }
                var img = PageImage(html, u);
                if (img == null) { File.WriteAllText(files[2], ""); return null; }
                var bytes = GetBytes(img);
                using (var ms = new MemoryStream(bytes)) using (var test = Image.FromStream(ms)) { if (test.Width < 80 || test.Height < 80) { File.WriteAllText(files[2], ""); return null; } }
                var file = img.ToLowerInvariant().Contains(".png") ? files[1] : files[0];
                File.WriteAllBytes(file, bytes);
                return file;
            }
            catch (WebException wex) when ((wex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                try { File.WriteAllText(files[2], ""); } catch { }
                return null;
            }
            catch { return null; }
        }

        /// <summary>HTML から代表画像の URL を探す（og:image → twitter:image → image_src）</summary>
        public static string PageImage(string html, Uri baseUri)
        {
            if (string.IsNullOrEmpty(html)) return null;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, @"<(meta|link)\b[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                var tag = m.Value;
                string Attr(string name)
                {
                    var a = System.Text.RegularExpressions.Regex.Match(tag, @"\b" + name + @"\s*=\s*(""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    return a.Success ? System.Net.WebUtility.HtmlDecode(a.Groups["v"].Value).Trim() : null;
                }
                var key = (Attr("property") ?? Attr("name") ?? Attr("rel") ?? "").ToLowerInvariant();
                var val = m.Groups[1].Value.ToLowerInvariant() == "link" ? Attr("href") : Attr("content");
                if (string.IsNullOrEmpty(val)) continue;
                if (key == "og:image" || key == "og:image:url" || key == "og:image:secure_url" || key == "twitter:image" || key == "image_src")
                {
                    if (val.StartsWith("//")) val = baseUri.Scheme + ":" + val;
                    if (Uri.TryCreate(baseUri, val, out var abs) && (abs.Scheme == "http" || abs.Scheme == "https")) return abs.ToString();
                }
            }
            return null;
        }

        static WebClient Client()
        {
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) GardenZukan/1.2 (https://github.com/oka3po/garden_zukan; personal gardening catalog)";
            wc.Headers[HttpRequestHeader.AcceptLanguage] = "ja,en;q=0.8";
            return wc;
        }

        internal static string Get(string url) => Retry(() => { using (var wc = Client()) return wc.DownloadString(url); });
        internal static byte[] GetBytes(string url) => Retry(() => { using (var wc = Client()) return wc.DownloadData(url); });

        /// <summary>混み合っている（429・503）ときは少し待ってやり直す</summary>
        static T Retry<T>(Func<T> f)
        {
            for (var i = 0; ; i++)
            {
                try { return f(); }
                catch (WebException wex) when (i < 3 && (wex.Response as HttpWebResponse) is HttpWebResponse r && ((int)r.StatusCode == 429 || (int)r.StatusCode == 503))
                {
                    System.Threading.Thread.Sleep(1500 * (i + 1));
                }
            }
        }
    }
}
