using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GardenZukan
{
    /// <summary>持っている植物 1 つ分</summary>
    public class Plant
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "";          // 植物名（例: クレマチス）
        public string Cultivar = "";      // 品種名（例: プリンセス・ダイアナ）
        public string Genre = "";
        public string CatalogKey = "";    // 図鑑の項目。空なら名前から自動で探す。"-" なら使わない
        public string Source = "手動";     // メール / ブックマーク / 商品タグ / 手動 / リスト
        public string SourceDetail = "";  // メールの件名、ブックマークの題名など
        public string Shop = "", Url = "", PurchasedOn = "", Price = "", Location = "", Note = "";
        public List<string> Photos = new List<string>();   // 写真（photos フォルダからの相対パス）。先頭が表紙
        public int HeatOverride;          // 0 なら図鑑の値
        public double? ColdOverride;      // null なら図鑑の値
        public DateTime Added = DateTime.Now;

        // 状態（"" = 育てている / 枯れた / 手放した）
        public string Status = "", StatusDate = "", StatusNote = "";
        public List<Purchase> Purchases = new List<Purchase>();   // もう一度買った記録（最初の 1 回は PurchasedOn・Shop など）
        public List<string> BloomPhotos = new List<string>();     // 「開花」の印を付けた写真
        public List<string> Blooms = new List<string>();          // 咲いた日（yyyy-MM-dd）
        public List<CareLog> Logs = new List<CareLog>();          // 水やり・肥料などの記録
        public double MapX = -1, MapY = -1;                       // 庭マップの位置（0〜1。-1 なら置いていない）
        public string MapId = "";                                 // 置いている庭マップ（GardenMap.Id）

        public const string Growing = "", Dead = "枯れた", GaveAway = "手放した";
        public static readonly string[] Statuses = { "育てている", Dead, GaveAway };
        public bool Alive => string.IsNullOrEmpty(Status);
        public string StatusText => Alive ? "育てている" : Status;
        public bool OnMap => MapX >= 0 && MapY >= 0;
        public bool IsOn(GardenMap m) => OnMap && m != null && MapId == m.Id;
        public void TakeOffMap() { MapX = MapY = -1; MapId = ""; }

        /// <summary>買った回数（最初の 1 回 + もう一度買った記録）</summary>
        public int PurchaseCount => 1 + Purchases.Count;

        /// <summary>購入の記録すべて（古い順）</summary>
        public List<Purchase> AllPurchases()
        {
            var list = new List<Purchase> { new Purchase { Date = PurchasedOn, Shop = Shop, Price = Price, Url = Url } };
            list.AddRange(Purchases);
            return list.OrderBy(x => x.Date == "" ? "9999" : x.Date).ToList();
        }

        /// <summary>自分の庭で咲いた日（記録した日と、開花の写真の撮影日）</summary>
        public List<DateTime> BloomDates()
        {
            var list = new List<DateTime>();
            foreach (var b in Blooms)
                if (DateTime.TryParseExact(b, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) list.Add(d);
            foreach (var ph in BloomPhotos.Where(Photos.Contains))
            {
                var d = Store.PhotoDate(ph);
                if (d != DateTime.MinValue) list.Add(d.Date);
            }
            return list.Distinct().OrderBy(d => d).ToList();
        }

        public int[] MyBloomMonths() => BloomDates().Select(d => d.Month).Distinct().OrderBy(m => m).ToArray();

        /// <summary>種類ごとの最後の記録（なければ null）</summary>
        public CareLog LastLog(string kind) => Logs.Where(l => l.Kind == kind).OrderByDescending(l => l.Date).FirstOrDefault();

        public void AddLog(string kind, DateTime date, string note = "")
        {
            Logs.Add(new CareLog { Date = date.ToString("yyyy-MM-dd"), Kind = kind, Note = note ?? "" });
        }

        /// <summary>なくなった写真の印などを片付ける</summary>
        public void Tidy()
        {
            BloomPhotos.RemoveAll(x => !Photos.Contains(x));
            BloomPhotos = BloomPhotos.Distinct().ToList();
            Blooms = Blooms.Distinct().OrderBy(x => x).ToList();
        }

        public string DisplayName => string.IsNullOrEmpty(Cultivar) ? Name : Name + "「" + Cultivar + "」";

        Catalog.Entry entry; string entryFor;
        /// <summary>図鑑の項目（なければ null）</summary>
        public Catalog.Entry Entry
        {
            get
            {
                var key = CatalogKey + "\n" + Name + "\n" + Cultivar;
                if (entryFor != key)
                {
                    entryFor = key;
                    entry = CatalogKey == "-" ? null
                        : !string.IsNullOrEmpty(CatalogKey) ? Catalog.Get(CatalogKey)
                        : Catalog.Match(Name + " " + Cultivar);
                }
                return entry;
            }
        }

        public int Heat => HeatOverride > 0 ? HeatOverride : Entry?.Heat ?? 0;               // 0 = 不明
        public double? Cold => ColdOverride ?? Entry?.Cold;                                     // null = 不明
        public int[] FlowerMonths => Entry?.Flowers ?? new int[0];

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["id"] = Id, ["name"] = Name, ["cultivar"] = Cultivar, ["genre"] = Genre, ["catalog"] = CatalogKey,
            ["source"] = Source, ["sourceDetail"] = SourceDetail, ["shop"] = Shop, ["url"] = Url,
            ["purchased"] = PurchasedOn, ["price"] = Price, ["location"] = Location, ["note"] = Note,
            ["photos"] = Photos.Cast<object>().ToList(),
            ["heat"] = (double)HeatOverride, ["cold"] = ColdOverride.HasValue ? (object)ColdOverride.Value : null,
            ["added"] = Added.ToString("o", CultureInfo.InvariantCulture),
            ["status"] = Status, ["statusDate"] = StatusDate, ["statusNote"] = StatusNote,
            ["purchases"] = Purchases.Select(x => (object)x.ToJson()).ToList(),
            ["bloomPhotos"] = BloomPhotos.Cast<object>().ToList(),
            ["blooms"] = Blooms.Cast<object>().ToList(),
            ["logs"] = Logs.Select(x => (object)x.ToJson()).ToList(),
            ["mapX"] = MapX, ["mapY"] = MapY, ["mapId"] = MapId,
        };

        static List<string> Strings(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v is List<object> l ? l.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).Where(x => !string.IsNullOrEmpty(x)).ToList() : new List<string>();

        static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>() : Enumerable.Empty<Dictionary<string, object>>();

        internal static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";

        public static Plant FromJson(Dictionary<string, object> d)
        {
            string S(string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
            var p = new Plant
            {
                Id = S("id"), Name = S("name"), Cultivar = S("cultivar"), Genre = S("genre"), CatalogKey = S("catalog"),
                Source = S("source"), SourceDetail = S("sourceDetail"), Shop = S("shop"), Url = S("url"),
                PurchasedOn = S("purchased"), Price = S("price"), Location = S("location"), Note = S("note"),
                Status = S("status"), StatusDate = S("statusDate"), StatusNote = S("statusNote"),
            };
            if (p.Status == "育てている") p.Status = "";
            p.Purchases = Objects(d, "purchases").Select(Purchase.FromJson).ToList();
            p.BloomPhotos = Strings(d, "bloomPhotos");
            p.Blooms = Strings(d, "blooms");
            p.Logs = Objects(d, "logs").Select(CareLog.FromJson).Where(x => x.Date != "").ToList();
            if (d.TryGetValue("mapX", out var mx) && mx is double mxd) p.MapX = mxd;
            if (d.TryGetValue("mapY", out var my) && my is double myd) p.MapY = myd;
            p.MapId = S("mapId");
            if (p.Id == "") p.Id = Guid.NewGuid().ToString("N");
            if (d.TryGetValue("photos", out var ph) && ph is List<object> l) p.Photos = l.Select(x => Convert.ToString(x)).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (d.TryGetValue("heat", out var h) && h is double hd) p.HeatOverride = (int)hd;
            if (d.TryGetValue("cold", out var c) && c is double cd) p.ColdOverride = cd;
            if (DateTime.TryParse(S("added"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var a)) p.Added = a;
            return p;
        }
    }

    /// <summary>購入の記録 1 回分</summary>
    public class Purchase
    {
        public string Date = "", Shop = "", Price = "", Url = "", Note = "";

        public Dictionary<string, object> ToJson() => new Dictionary<string, object> { ["date"] = Date, ["shop"] = Shop, ["price"] = Price, ["url"] = Url, ["note"] = Note };

        public static Purchase FromJson(Dictionary<string, object> d) => new Purchase
        {
            Date = Plant.Str(d, "date"), Shop = Plant.Str(d, "shop"), Price = Plant.Str(d, "price"), Url = Plant.Str(d, "url"), Note = Plant.Str(d, "note"),
        };

        /// <summary>同じ買い物か（日付とお店が同じ）</summary>
        public bool Same(string date, string shop) => Date == (date ?? "") && Catalog.Normalize(Shop) == Catalog.Normalize(shop ?? "");

        public override string ToString() => string.Join("  ", new[] { Date == "" ? "日付なし" : Date, Shop, Price }.Where(x => !string.IsNullOrEmpty(x)));
    }

    /// <summary>水やり・肥料などの記録 1 件</summary>
    public class CareLog
    {
        public string Date = "", Kind = "", Note = "";

        public static readonly string[] Kinds = { "水やり", "肥料", "剪定", "花がら摘み", "植え替え", "誘引", "消毒", "防寒", "夏の対策", "掘り上げ", "収穫", "その他" };

        public DateTime When => DateTime.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;

        public Dictionary<string, object> ToJson() => new Dictionary<string, object> { ["date"] = Date, ["kind"] = Kind, ["note"] = Note };

        public static CareLog FromJson(Dictionary<string, object> d) => new CareLog { Date = Plant.Str(d, "date"), Kind = Plant.Str(d, "kind"), Note = Plant.Str(d, "note") };

        /// <summary>「今日」「3 日前」など</summary>
        public static string Ago(DateTime d)
        {
            if (d == DateTime.MinValue) return "";
            var days = (DateTime.Today - d.Date).Days;
            if (days == 0) return "今日";
            if (days == 1) return "昨日";
            if (days < 0) return (-days) + " 日後";
            if (days < 60) return days + " 日前";
            return d.ToString("yyyy/M/d");
        }
    }

    /// <summary>データの置き場所と、植物一覧の読み書き</summary>
    public static class Store
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GardenZukan");
        public static string PhotoDir => Path.Combine(Dir, "photos");
        public static string CacheDir => Path.Combine(Dir, "cache");
        static string DataFile => Path.Combine(Dir, "plants.json");

        static Store()
        {
            // exe と同じ場所に data フォルダがあれば、そこを使う（持ち運び用）
            try
            {
                var local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (Directory.Exists(local)) Dir = local;
            }
            catch { }
        }

        public static List<Plant> Load()
        {
            try
            {
                if (!File.Exists(DataFile)) return new List<Plant>();
                if (Json.Parse(File.ReadAllText(DataFile, Encoding.UTF8)) is Dictionary<string, object> root
                    && root.TryGetValue("plants", out var v) && v is List<object> list)
                    return list.OfType<Dictionary<string, object>>().Select(Plant.FromJson).ToList();
            }
            catch (Exception ex)
            {
                // 壊れていたら控えを残して、空から始める
                try { File.Copy(DataFile, DataFile + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss")); } catch { }
                System.Diagnostics.Debug.WriteLine(ex);
            }
            return new List<Plant>();
        }

        public static void Save(List<Plant> plants)
        {
            Directory.CreateDirectory(Dir);
            foreach (var p in plants) p.Tidy();
            var root = new Dictionary<string, object> { ["version"] = 2.0, ["plants"] = plants.Select(p => (object)p.ToJson()).ToList() };
            var tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(root), new UTF8Encoding(false));
            if (File.Exists(DataFile))
            {
                // 1 日 1 回、前の内容を控えておく
                var backup = Path.Combine(Dir, "plants.backup.json");
                if (!File.Exists(backup) || File.GetLastWriteTime(backup).Date != DateTime.Today) File.Copy(DataFile, backup, true);
                File.Delete(DataFile);
            }
            File.Move(tmp, DataFile);
        }

        public static string PhotoPath(string rel) => Path.Combine(PhotoDir, rel);

        /// <summary>写真をアプリの写真フォルダにコピーして、相対パスを返す</summary>
        public static string ImportPhoto(Plant p, string sourceFile, DateTime? when = null)
        {
            var dir = Path.Combine(PhotoDir, p.Id);
            Directory.CreateDirectory(dir);
            var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (ext == "" || ext.Length > 5) ext = ".jpg";
            // ファイル名は撮影日時（年月ごとに分けるときに使う）
            var taken = when ?? Images.TakenAt(sourceFile);
            if (taken == DateTime.MinValue) taken = DateTime.Now;
            var name = UniqueName(dir, taken.ToString("yyyyMMdd_HHmmss"), ext);
            File.Copy(sourceFile, Path.Combine(dir, name));
            return p.Id + "/" + name;
        }

        static string UniqueName(string dir, string stem, string ext)
        {
            var name = stem + ext;
            for (var i = 2; File.Exists(Path.Combine(dir, name)); i++) name = stem + "_" + i + ext;
            return name;
        }

        /// <summary>写真の撮影日時（ファイル名の日時。読めなければファイルの更新日時）</summary>
        public static DateTime PhotoDate(string rel)
        {
            var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(rel ?? ""), @"^(\d{8})_(\d{6})");
            if (m.Success && DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmmss",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)) return d;
            try { var f = PhotoPath(rel); return File.Exists(f) ? File.GetLastWriteTime(f) : DateTime.MinValue; } catch { return DateTime.MinValue; }
        }

        /// <summary>写真の撮影年月を付け替える（ファイル名を変える）。新しい相対パスを返す</summary>
        public static string SetPhotoMonth(string rel, int year, int month)
        {
            var old = PhotoDate(rel);
            var day = old == DateTime.MinValue ? 1 : Math.Min(old.Day, DateTime.DaysInMonth(year, month));
            var t = new DateTime(year, month, day, old == DateTime.MinValue ? 12 : old.Hour, old == DateTime.MinValue ? 0 : old.Minute, old == DateTime.MinValue ? 0 : old.Second);
            var src = PhotoPath(rel);
            var dir = Path.GetDirectoryName(src);
            var name = UniqueName(dir, t.ToString("yyyyMMdd_HHmmss"), Path.GetExtension(src));
            File.Move(src, Path.Combine(dir, name));
            return rel.Substring(0, rel.LastIndexOf('/') + 1) + name;
        }

        /// <summary>貼り付けた画像などを保存して、相対パスを返す</summary>
        public static string SavePhoto(Plant p, System.Drawing.Image img)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "garden_" + Guid.NewGuid().ToString("N") + ".png");
            img.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
            try { return ImportPhoto(p, tmp, DateTime.Now); } finally { try { File.Delete(tmp); } catch { } }
        }

        public static void DeletePhoto(string rel)
        {
            try { File.Delete(PhotoPath(rel)); } catch { }
        }

        public static void DeleteAllPhotos(Plant p)
        {
            foreach (var rel in p.Photos) DeletePhoto(rel);
            try { var d = Path.Combine(PhotoDir, p.Id); if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }
    }

    public class Settings
    {
        public string Theme = "dark";
        public int CardSize = 1;
        public string Sort = "名前順";
        public double WinterMin = -5;      // お住まいの地域の冬の最低気温（これより寒さに弱い植物に印を付ける）
        public List<string> Genres = new List<string>(DefaultGenres);
        public int X = -1, Y, W = 1360, H = 820, Split1 = 280, Split2 = 430;
        public bool Maximized;
        public bool GalleryByMonth = true;  // ギャラリーの写真を撮影年月ごとに分ける
        public List<RefSite> Sites = RefSite.Defaults();
        public string PlaceName = "";      // 天気予報の場所
        public double Latitude = double.NaN, Longitude = double.NaN;
        public bool WeatherOn = true;
        public bool UpdateCheck = true;    // 起動時に新しい版を確かめる（1 日 1 回）
        public string UpdateChecked = "";  // 最後に確かめた日（yyyy-MM-dd）
        public string SkipVersion = "";    // 「この版はとばす」にした版
        public double HotDay = 35;         // この最高気温を超える日は、暑さに弱い植物に印を付ける
        public string ListFolder = "";     // 購入リストを置くフォルダ（新しいリストがあれば起動時に取り込む）
        public List<string> ImportedLists = new List<string>();   // 取り込んだリスト（ファイル名と更新日時）
        public string MapImage = "";       // 以前の 1 枚だけの庭マップの画像（読み込み時に Maps へ移す）
        public List<GardenMap> Maps = new List<GardenMap>();   // 庭マップ（南側・西側・玄関など、いくつでも）
        public double PinScale = 1;

        public bool HasPlace => !double.IsNaN(Latitude) && !double.IsNaN(Longitude);

        public static readonly string[] DefaultGenres =
            { "樹木", "果樹", "バラ", "クレマチス", "オージープランツ", "宿根草", "一年草", "球根", "多肉・サボテン", "観葉植物", "ハーブ・野菜", "グラス・シダ", "つる植物", "その他" };

        static string FilePath => Path.Combine(Store.Dir, "settings.json");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                if (!(Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8)) is Dictionary<string, object> d)) return s;
                string S(string k, string def) => d.TryGetValue(k, out var v) && v is string str ? str : def;
                int I(string k, int def) => d.TryGetValue(k, out var v) && v is double x ? (int)x : def;
                s.Theme = S("theme", s.Theme);
                s.CardSize = I("cardSize", s.CardSize);
                s.Sort = S("sort", s.Sort);
                if (d.TryGetValue("winterMin", out var wm) && wm is double w) s.WinterMin = w;
                if (d.TryGetValue("genres", out var g) && g is List<object> gl && gl.Count > 0) s.Genres = gl.Select(x => Convert.ToString(x)).Where(x => x != "").ToList();
                s.X = I("x", -1); s.Y = I("y", 0); s.W = I("w", s.W); s.H = I("h", s.H);
                s.Split1 = I("split1", s.Split1); s.Split2 = I("split2", s.Split2);
                s.Maximized = d.TryGetValue("maximized", out var m) && m is bool mb && mb;
                if (d.TryGetValue("galleryByMonth", out var gm) && gm is bool gmb) s.GalleryByMonth = gmb;
                s.PlaceName = S("placeName", "");
                if (d.TryGetValue("lat", out var la) && la is double lad) s.Latitude = lad;
                if (d.TryGetValue("lon", out var lo) && lo is double lod) s.Longitude = lod;
                if (d.TryGetValue("weather", out var we) && we is bool web) s.WeatherOn = web;
                if (d.TryGetValue("hotDay", out var hd) && hd is double hdd) s.HotDay = hdd;
                s.ListFolder = S("listFolder", "");
                if (d.TryGetValue("updateCheck", out var uc) && uc is bool ucb) s.UpdateCheck = ucb;
                s.UpdateChecked = S("updateChecked", "");
                s.SkipVersion = S("skipVersion", "");
                if (d.TryGetValue("importedLists", out var il) && il is List<object> ill) s.ImportedLists = ill.Select(x => Convert.ToString(x)).ToList();
                s.MapImage = S("mapImage", "");
                if (d.TryGetValue("maps", out var mp) && mp is List<object> mpl)
                    s.Maps = mpl.OfType<Dictionary<string, object>>().Select(GardenMap.FromJson).Where(x => x.Id != "").ToList();
                if (d.TryGetValue("pinScale", out var ps) && ps is double psd) s.PinScale = psd;
                if (d.TryGetValue("sites", out var st) && st is List<object> sl)
                    s.Sites = sl.OfType<Dictionary<string, object>>()
                        .Select(x => new RefSite(x.TryGetValue("name", out var n) ? Convert.ToString(n) : "", x.TryGetValue("url", out var u) ? Convert.ToString(u) : ""))
                        .Where(x => x.Name != "" && x.Url != "").ToList();
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                var d = new Dictionary<string, object>
                {
                    ["theme"] = Theme, ["cardSize"] = (double)CardSize, ["sort"] = Sort, ["winterMin"] = WinterMin,
                    ["genres"] = Genres.Cast<object>().ToList(),
                    ["x"] = (double)X, ["y"] = (double)Y, ["w"] = (double)W, ["h"] = (double)H,
                    ["split1"] = (double)Split1, ["split2"] = (double)Split2, ["maximized"] = Maximized,
                    ["galleryByMonth"] = GalleryByMonth,
                    ["placeName"] = PlaceName, ["lat"] = HasPlace ? (object)Latitude : null, ["lon"] = HasPlace ? (object)Longitude : null,
                    ["weather"] = WeatherOn, ["hotDay"] = HotDay, ["listFolder"] = ListFolder,
                    ["updateCheck"] = UpdateCheck, ["updateChecked"] = UpdateChecked, ["skipVersion"] = SkipVersion,
                    ["importedLists"] = ImportedLists.Cast<object>().ToList(), ["mapImage"] = MapImage, ["pinScale"] = PinScale,
                    ["maps"] = Maps.Select(x => (object)x.ToJson()).ToList(),
                    ["sites"] = Sites.Select(x => (object)new Dictionary<string, object> { ["name"] = x.Name, ["url"] = x.Url }).ToList(),
                };
                File.WriteAllText(FilePath, Json.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    /// <summary>詳細画面から調べに行くサイト。URL の {q} などを植物の名前に置き換える</summary>
    /// <summary>庭マップ 1 枚（名前は自由: 南側・西側・玄関など）</summary>
    public class GardenMap
    {
        public string Id = "", Name = "", Image = "";   // Image: データのフォルダの中のファイル名（"" なら画像なし）

        public string ImagePath => Image == "" ? null : Path.Combine(Store.Dir, Image);
        public override string ToString() => Name;

        public static GardenMap New(string name) => new GardenMap { Id = Guid.NewGuid().ToString("N").Substring(0, 10), Name = name };

        public Dictionary<string, object> ToJson() => new Dictionary<string, object> { ["id"] = Id, ["name"] = Name, ["image"] = Image };

        public static GardenMap FromJson(Dictionary<string, object> d) =>
            new GardenMap { Id = Plant.Str(d, "id"), Name = Plant.Str(d, "name"), Image = Plant.Str(d, "image") };

        /// <summary>
        /// 以前の 1 枚だけの庭マップを「庭」というマップに移す。どのマップにも属さないピンは最初のマップに入れる。
        /// 変えたら true
        /// </summary>
        public static bool Migrate(Settings s, IEnumerable<Plant> plants)
        {
            var changed = false;
            if (s.MapImage != "" && !s.Maps.Any(m => m.Image == s.MapImage))
            {
                var m = New("庭"); m.Image = s.MapImage;
                s.Maps.Insert(0, m);
                changed = true;
            }
            s.MapImage = "";
            var lost = plants.Where(p => p.OnMap && !s.Maps.Any(m => m.Id == p.MapId)).ToList();
            if (lost.Count > 0)
            {
                if (s.Maps.Count == 0) s.Maps.Add(New("庭"));
                foreach (var p in lost) p.MapId = s.Maps[0].Id;
                changed = true;
            }
            return changed;
        }
    }

    public class RefSite
    {
        public string Name, Url;
        public RefSite(string name, string url) { Name = name.Trim(); Url = url.Trim(); }

        public static List<RefSite> Defaults() => new List<RefSite>
        {
            new RefSite("Wikipedia", "https://ja.wikipedia.org/wiki/{wiki}"),
            new RefSite("おぎはら植物園", OgiharaUrl),
            new RefSite("Google 画像", "https://www.google.com/search?tbm=isch&q={q}"),
        };

        public const string OgiharaUrl = "https://www.google.com/search?q={q}+site%3Aitem.rakuten.co.jp%2Fogis";

        public const string Help = "{q} = 植物名と品種名、{name} = 植物名、{cultivar} = 品種名（なければ植物名）、{wiki} = 図鑑の Wikipedia の項目名";

        /// <summary>植物に合わせた URL を作る</summary>
        public string For(Plant p)
        {
            string E(string x) => Uri.EscapeDataString(x ?? "");
            var name = p.Name ?? "";
            var cultivar = string.IsNullOrEmpty(p.Cultivar) ? name : p.Cultivar;
            var q = string.IsNullOrEmpty(p.Cultivar) ? name : name + " " + p.Cultivar;
            var wiki = p.Entry?.Wiki;
            if (string.IsNullOrEmpty(wiki)) wiki = name;
            var u = Url.Replace("{q}", E(q)).Replace("{name}", E(name)).Replace("{cultivar}", E(cultivar)).Replace("{wiki}", E(wiki));
            if (!u.Contains("://")) u = "https://" + u;
            return u;
        }

        public override string ToString() => Name;
    }
}
