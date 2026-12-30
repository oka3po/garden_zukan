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
        public double MapSize = 1;                                // 庭マップでのピン・写真の大きさ（1 = ふつう）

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
            ["mapX"] = MapX, ["mapY"] = MapY, ["mapId"] = MapId, ["mapSize"] = MapSize,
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
            if (d.TryGetValue("mapSize", out var ms) && ms is double msd && msd > 0) p.MapSize = msd;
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
        /// <summary>この PC のデータのフォルダ（キャッシュ・窓の位置などはいつもここ）</summary>
        public static string LocalDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GardenZukan");
        /// <summary>植物・写真・設定を置くフォルダ（共有フォルダを選んでいればそこ）</summary>
        public static string Dir;
        /// <summary>共有フォルダを選んでいるのに見つからなかったとき、その場所（この PC のデータで開いている）</summary>
        public static string MissingShared;
        public static string PhotoDir => Path.Combine(Dir, "photos");
        public static string CacheDir => Path.Combine(LocalDir, "cache");
        static string DataFile => Path.Combine(Dir, "plants.json");
        static string PointerFile => Path.Combine(LocalDir, "data-location.txt");
        public static bool IsShared => !SamePath(Dir, LocalDir);

        static Store()
        {
            // exe と同じ場所に data フォルダがあれば、そこを使う（持ち運び用）
            try
            {
                var local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                if (Directory.Exists(local)) LocalDir = local;
            }
            catch { }
            Dir = LocalDir;
            // 複数の PC で使うときは、OneDrive などの同期フォルダを「データの場所」にする
            try
            {
                if (File.Exists(PointerFile))
                {
                    var shared = File.ReadAllText(PointerFile, Encoding.UTF8).Trim();
                    if (shared != "" && Directory.Exists(shared)) Dir = shared;
                    else if (shared != "") MissingShared = shared;
                }
            }
            catch { }
        }

        public static bool SamePath(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
            catch { return a == b; }
        }

        /// <summary>データの場所を変える（null ならこの PC に戻す）。次に起動したときから使う</summary>
        public static void UseFolder(string folder)
        {
            Directory.CreateDirectory(LocalDir);
            if (string.IsNullOrEmpty(folder) || SamePath(folder, LocalDir)) { if (File.Exists(PointerFile)) File.Delete(PointerFile); }
            else File.WriteAllText(PointerFile, folder, new UTF8Encoding(false));
        }

        /// <summary>そのフォルダにある植物の数（データがなければ -1）</summary>
        public static int CountIn(string folder)
        {
            try
            {
                var f = Path.Combine(folder, "plants.json");
                return File.Exists(f) ? ReadFile(f).Count : -1;
            }
            catch { return -1; }
        }

        /// <summary>植物・写真・設定・庭マップの画像をほかのフォルダへコピーする（キャッシュは除く）</summary>
        public static void CopyData(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from))
            {
                var name = Path.GetFileName(f);
                if (name == "data-location.txt" || name == "settings.local.json" || name.EndsWith(".tmp")) continue;
                File.Copy(f, Path.Combine(to, name), true);
            }
            var photos = Path.Combine(from, "photos");
            if (Directory.Exists(photos))
                foreach (var f in Directory.GetFiles(photos, "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(to, "photos", f.Substring(photos.Length).TrimStart('\\', '/'));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    if (!File.Exists(dest)) File.Copy(f, dest);
                }
        }

        // ---- ほかの PC と同時に使うための控え（最後に読み書きしたときの中身）
        static Dictionary<string, string> baseJson = new Dictionary<string, string>();
        static string diskStamp = "";

        static string Stamp(string file)
        {
            try { var fi = new FileInfo(file); return fi.Exists ? fi.LastWriteTimeUtc.Ticks + "|" + fi.Length : ""; }
            catch { return ""; }
        }

        static string Ser(Plant p) => Json.Serialize(p.ToJson());

        static void Remember(IEnumerable<Plant> plants)
        {
            baseJson = new Dictionary<string, string>();
            foreach (var p in plants) baseJson[p.Id] = Ser(p);
            diskStamp = Stamp(DataFile);
        }

        /// <summary>ほかの PC（同期フォルダ）で plants.json が書き換わったか</summary>
        public static bool ChangedOnDisk => File.Exists(DataFile) && Stamp(DataFile) != diskStamp;

        /// <summary>
        /// 植物ごとにまとめる。basis: 前に読み書きした中身、local: この PC の今、disk: ほかの PC が書いた今。
        /// この PC で変えた植物はこちら、変えていない植物はディスクの方を使う。消したもの・増えたものも両方を生かす
        /// </summary>
        public static List<Plant> Merge(Dictionary<string, string> basis, List<Plant> local, List<Plant> disk)
        {
            var localById = new Dictionary<string, Plant>();
            foreach (var p in local) localById[p.Id] = p;
            var diskIds = new HashSet<string>(disk.Select(p => p.Id));
            bool ChangedHere(Plant p) => !basis.TryGetValue(p.Id, out var b) || b != Ser(p);
            var result = new List<Plant>();
            foreach (var d in disk)
            {
                if (localById.TryGetValue(d.Id, out var lp))
                {
                    if (ChangedHere(lp)) result.Add(lp);                 // こちらで変えた
                    else result.Add(Ser(lp) == Ser(d) ? lp : d);         // 変えていない（同じなら今のものを使い続ける）
                }
                else if (!basis.ContainsKey(d.Id)) result.Add(d);      // ほかの PC で増えた
                // ここで消したものは入れない
            }
            foreach (var lp in local)
            {
                if (diskIds.Contains(lp.Id)) continue;
                if (!basis.ContainsKey(lp.Id)) result.Add(lp);          // ここで増やした
                else if (ChangedHere(lp)) result.Add(lp);                // ほかの PC で消したが、ここで変えた（残す）
            }
            return result;
        }

        static List<Plant> ReadFile(string file)
        {
            if (Json.Parse(File.ReadAllText(file, Encoding.UTF8)) is Dictionary<string, object> root
                && root.TryGetValue("plants", out var v) && v is List<object> list)
                return list.OfType<Dictionary<string, object>>().Select(Plant.FromJson).ToList();
            throw new InvalidDataException("plants.json を読めません");
        }

        /// <summary>
        /// ほかの PC で書き換わっていたら読み直して、この PC の変更とまとめる（plants の中身を入れ替える）。
        /// 変わったら true
        /// </summary>
        public static bool Reload(List<Plant> plants)
        {
            if (!ChangedOnDisk) return false;
            List<Plant> disk = null;
            for (var attempt = 0; disk == null && attempt < 3; attempt++)
            {
                disk = TryRead(DataFile);   // 同期の途中で読めないことがある（少し待ってもう一度）
                if (disk == null && attempt < 2) System.Threading.Thread.Sleep(300);
            }
            if (disk == null) return false;
            foreach (var p in plants) p.Tidy();
            var merged = Merge(baseJson, plants, disk);
            var changed = merged.Count != plants.Count || merged.Where((p, i) => !ReferenceEquals(p, plants[i])).Any();
            plants.Clear();
            plants.AddRange(merged);
            Remember(disk);
            // この PC の変更がまだディスクにない植物は、控えをこちらの中身にしない（次の保存で書く）
            foreach (var p in merged.Where(x => !disk.Any(d => d.Id == x.Id && Ser(d) == Ser(x)))) baseJson.Remove(p.Id);
            return changed;
        }

        /// <summary>読み込みで困ったこと（壊れていて控えから戻したなど）。起動時に知らせる。なければ null</summary>
        public static string LoadProblem;

        static void Problem(string msg) => LoadProblem = LoadProblem == null ? msg : LoadProblem + "\n\n" + msg;

        public static List<Plant> Load()
        {
            var tmp = DataFile + ".tmp";
            var backup = Path.Combine(Dir, "plants.backup.json");
            // 書き込みの途中で止まった（plants.json がなく .tmp だけある）
            if (!File.Exists(DataFile) && File.Exists(tmp) && TryRead(tmp) != null)
            {
                try { File.Move(tmp, DataFile); } catch { }
            }
            if (!File.Exists(DataFile)) { Remember(new Plant[0]); return new List<Plant>(); }
            for (var attempt = 0; ; attempt++)
            {
                var list = TryRead(DataFile);
                if (list != null) { Remember(list); return list; }
                if (attempt >= 2) break;
                System.Threading.Thread.Sleep(400);   // 同期の途中なら少し待つ
            }
            // 壊れていた: 壊れたものを残して、控えから戻す
            var broken = DataFile + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            try { File.Copy(DataFile, broken, true); } catch { }
            var fromBackup = File.Exists(backup) ? TryRead(backup) : null;
            if (fromBackup != null)
            {
                try { File.Copy(backup, DataFile, true); } catch { }
                Problem("植物のデータ（plants.json）が壊れていたので、" + File.GetLastWriteTime(backup).ToString("M 月 d 日") + "の控え（" + fromBackup.Count + " 種類）から戻しました。\n" +
                    "壊れたファイルは " + Path.GetFileName(broken) + " として残してあります。");
                Remember(fromBackup);
                return fromBackup;
            }
            Problem("植物のデータ（plants.json）が壊れていて、読めませんでした。控えもありません。\n" +
                "壊れたファイルは " + Path.GetFileName(broken) + " として残してあります。");
            Remember(new Plant[0]);
            return new List<Plant>();
        }

        static List<Plant> TryRead(string file)
        {
            try { return ReadFile(file); } catch { return null; }
        }

        /// <summary>保存のときに、ほかの PC の変更をまとめ込んだら呼ばれる（一覧を描き直す）</summary>
        public static event Action Merged;

        public static void Save(List<Plant> plants)
        {
            Directory.CreateDirectory(Dir);
            foreach (var p in plants) p.Tidy();
            // ほかの PC が先に書いていたら、上書きせずにまとめてから書く
            if (Reload(plants)) Merged?.Invoke();
            var root = new Dictionary<string, object> { ["version"] = 2.0, ["plants"] = plants.Select(p => (object)p.ToJson()).ToList() };
            var tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(root), new UTF8Encoding(false));
            if (File.Exists(DataFile))
            {
                // 1 日 1 回、前の内容を控えておく（読めるものだけ。壊れたもので良い控えを消さない）
                var backup = Path.Combine(Dir, "plants.backup.json");
                if ((!File.Exists(backup) || File.GetLastWriteTime(backup).Date != DateTime.Today) && TryRead(DataFile) != null) File.Copy(DataFile, backup, true);
                // 入れ替えは一度に（途中で止まっても、どちらかが必ず残る）
                try { File.Replace(tmp, DataFile, null); }
                catch (Exception)
                {
                    File.Delete(DataFile);
                    File.Move(tmp, DataFile);
                }
            }
            else File.Move(tmp, DataFile);
            Remember(plants);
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
        public bool UpdateCheck = true;    // 起動するたびに新しい版を確かめる
        public string UpdateChecked = "";  // 最後に確かめた日（yyyy-MM-dd）
        public string SkipVersion = "";    // 「この版はとばす」にした版
        public double HotDay = 35;         // この最高気温を超える日は、暑さに弱い植物に印を付ける
        public string ListFolder = "";     // 購入リストを置くフォルダ（新しいリストがあれば起動時に取り込む）
        public List<string> ImportedLists = new List<string>();   // 取り込んだリスト（ファイル名と更新日時）
        public string MapImage = "";       // 以前の 1 枚だけの庭マップの画像（読み込み時に Maps へ移す）
        public List<GardenMap> Maps = new List<GardenMap>();   // 庭マップ（南側・西側・玄関など、いくつでも）
        public double PinScale = 1;
        public bool PinPhotos;             // 庭マップで植物を写真で表示する
        public bool PhoneOn;               // スマホから登録を受け付ける（この PC だけ）
        public int PhonePort = 8765;
        public string PhoneToken = "";     // スマホのページのアドレスに入れる合言葉

        public string AiKey = "";          // AI（Gemini）のキー。暗号化したもの（この PC だけ）

        public bool HasPlace => !double.IsNaN(Latitude) && !double.IsNaN(Longitude);

        public static readonly string[] DefaultGenres =
            { "樹木", "果樹", "バラ", "クレマチス", "オージープランツ", "宿根草", "一年草", "球根", "多肉・サボテン", "観葉植物", "ハーブ・野菜", "グラス・シダ", "つる植物", "その他" };

        static string FilePath => Path.Combine(Store.Dir, "settings.json");
        static string LocalPath => Path.Combine(Store.LocalDir, "settings.local.json");
        static string BackupPath => Path.Combine(Store.Dir, "settings.backup.json");

        /// <summary>PC ごとの設定（共有フォルダを使うときも、この PC にだけ保存する）</summary>
        public static readonly string[] LocalKeys = { "x", "y", "w", "h", "split1", "split2", "maximized", "theme", "cardSize", "listFolder", "updateChecked", "phoneOn", "phonePort", "phoneToken", "aiKey" };

        // 最後に読み書きした共有の設定（キーごとの JSON）と、ファイルの日時
        Dictionary<string, string> basis = new Dictionary<string, string>();
        string stamp = "";

        static Dictionary<string, object> ReadDict(string file)
        {
            try { return File.Exists(file) ? Json.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object> : null; }
            catch { return null; }
        }

        static string Stamp(string file)
        {
            try { var fi = new FileInfo(file); return fi.Exists ? fi.LastWriteTimeUtc.Ticks + "|" + fi.Length : ""; }
            catch { return ""; }
        }

        public static Settings Load()
        {
            var s = new Settings();
            var d = ReadDict(FilePath);
            if (d == null && File.Exists(FilePath))
            {
                System.Threading.Thread.Sleep(400);   // 同期の途中ならもう一度
                d = ReadDict(FilePath);
            }
            if (d == null && File.Exists(FilePath))
            {
                // 壊れていた: 残して、控えから戻す（庭マップや図形を失わない）
                var broken = FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(FilePath, broken, true); } catch { }
                d = ReadDict(BackupPath);
                if (d != null) try { File.Copy(BackupPath, FilePath, true); } catch { }
                var msg = "設定（settings.json）が壊れていたので、" + (d != null ? File.GetLastWriteTime(BackupPath).ToString("M 月 d 日") + "の控えから戻しました。" : "はじめの設定で始めます（控えがありません）。") +
                    "\n壊れたファイルは " + Path.GetFileName(broken) + " として残してあります。";
                Store.LoadProblem = Store.LoadProblem == null ? msg : Store.LoadProblem + "\n\n" + msg;
            }
            if (d != null) { try { Read(s, d); } catch { } }
            s.Remember(d ?? new Dictionary<string, object>());
            // PC ごとの設定（共有をやめたあとも、窓の位置などを引き継ぐ）
            {
                var l = ReadDict(LocalPath);
                if (l != null) { try { Read(s, l.Where(kv => LocalKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value)); } catch { } }
            }
            return s;
        }

        void Remember(Dictionary<string, object> shared)
        {
            basis = shared.Where(kv => !Store.IsShared || !LocalKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => Json.Serialize(kv.Value));
            stamp = Stamp(FilePath);
        }

        /// <summary>ある項目だけを読む（ない項目はそのまま）</summary>
        static void Read(Settings s, Dictionary<string, object> d)
        {
            string S(string k) => d.TryGetValue(k, out var v) && v is string str ? str : null;
            double? N(string k) => d.TryGetValue(k, out var v) && v is double x ? x : (double?)null;
            bool? B(string k) => d.TryGetValue(k, out var v) && v is bool b ? b : (bool?)null;
            List<object> L(string k) => d.TryGetValue(k, out var v) ? v as List<object> : null;
            s.Theme = S("theme") ?? s.Theme;
            s.CardSize = (int)(N("cardSize") ?? s.CardSize);
            s.Sort = S("sort") ?? s.Sort;
            s.WinterMin = N("winterMin") ?? s.WinterMin;
            var gl = L("genres");
            if (gl != null && gl.Count > 0) s.Genres = gl.Select(x => Convert.ToString(x)).Where(x => x != "").ToList();
            s.X = (int)(N("x") ?? s.X); s.Y = (int)(N("y") ?? s.Y); s.W = (int)(N("w") ?? s.W); s.H = (int)(N("h") ?? s.H);
            s.Split1 = (int)(N("split1") ?? s.Split1); s.Split2 = (int)(N("split2") ?? s.Split2);
            s.Maximized = B("maximized") ?? s.Maximized;
            s.GalleryByMonth = B("galleryByMonth") ?? s.GalleryByMonth;
            s.PlaceName = S("placeName") ?? s.PlaceName;
            if (d.ContainsKey("lat")) s.Latitude = N("lat") ?? double.NaN;
            if (d.ContainsKey("lon")) s.Longitude = N("lon") ?? double.NaN;
            s.WeatherOn = B("weather") ?? s.WeatherOn;
            s.HotDay = N("hotDay") ?? s.HotDay;
            s.ListFolder = S("listFolder") ?? s.ListFolder;
            s.UpdateCheck = B("updateCheck") ?? s.UpdateCheck;
            s.UpdateChecked = S("updateChecked") ?? s.UpdateChecked;
            s.SkipVersion = S("skipVersion") ?? s.SkipVersion;
            var il = L("importedLists");
            if (il != null) s.ImportedLists = il.Select(x => Convert.ToString(x)).ToList();
            s.MapImage = S("mapImage") ?? s.MapImage;
            var mpl = L("maps");
            if (mpl != null) s.Maps = mpl.OfType<Dictionary<string, object>>().Select(GardenMap.FromJson).Where(x => x.Id != "").ToList();
            s.PinScale = N("pinScale") ?? s.PinScale;
            s.PinPhotos = B("pinPhotos") ?? s.PinPhotos;
            s.PhoneOn = B("phoneOn") ?? s.PhoneOn;
            s.PhonePort = (int)(N("phonePort") ?? s.PhonePort);
            s.PhoneToken = S("phoneToken") ?? s.PhoneToken;
            s.AiKey = S("aiKey") ?? s.AiKey;
            var sl = L("sites");
            if (sl != null)
                s.Sites = sl.OfType<Dictionary<string, object>>()
                    .Select(x => new RefSite(x.TryGetValue("name", out var n) ? Convert.ToString(n) : "", x.TryGetValue("url", out var u) ? Convert.ToString(u) : ""))
                    .Where(x => x.Name != "" && x.Url != "").ToList();
        }

        Dictionary<string, object> ToDict() => new Dictionary<string, object>
        {
            ["theme"] = Theme, ["cardSize"] = (double)CardSize, ["sort"] = Sort, ["winterMin"] = WinterMin,
            ["genres"] = Genres.Cast<object>().ToList(),
            ["x"] = (double)X, ["y"] = (double)Y, ["w"] = (double)W, ["h"] = (double)H,
            ["split1"] = (double)Split1, ["split2"] = (double)Split2, ["maximized"] = Maximized,
            ["galleryByMonth"] = GalleryByMonth,
            ["placeName"] = PlaceName, ["lat"] = HasPlace ? (object)Latitude : null, ["lon"] = HasPlace ? (object)Longitude : null,
            ["weather"] = WeatherOn, ["hotDay"] = HotDay, ["listFolder"] = ListFolder,
            ["updateCheck"] = UpdateCheck, ["updateChecked"] = UpdateChecked, ["skipVersion"] = SkipVersion,
            ["importedLists"] = ImportedLists.Cast<object>().ToList(), ["mapImage"] = MapImage, ["pinScale"] = PinScale, ["pinPhotos"] = PinPhotos,
            ["phoneOn"] = PhoneOn, ["phonePort"] = (double)PhonePort, ["phoneToken"] = PhoneToken, ["aiKey"] = AiKey,
            ["maps"] = Maps.Select(x => (object)x.ToJson()).ToList(),
            ["sites"] = Sites.Select(x => (object)new Dictionary<string, object> { ["name"] = x.Name, ["url"] = x.Url }).ToList(),
        };

        /// <summary>
        /// ほかの PC で設定が書き換わっていたら、この PC で変えていない項目はそちらに合わせる。
        /// 変わったら true（保存はしない）
        /// </summary>
        public bool Sync()
        {
            if (Stamp(FilePath) == stamp) return false;
            var disk = ReadDict(FilePath);
            if (disk == null) return false;
            var mine = ToDict();
            var take = new Dictionary<string, object>();
            foreach (var kv in disk)
            {
                if (Store.IsShared && LocalKeys.Contains(kv.Key)) continue;
                var now = mine.TryGetValue(kv.Key, out var mv) ? Json.Serialize(mv) : null;
                var before = basis.TryGetValue(kv.Key, out var b) ? b : null;
                if (now == before && Json.Serialize(kv.Value) != now) take[kv.Key] = kv.Value;   // ここでは変えていない → ほかの PC の値
            }
            // この PC で変えた項目は控えに残さない（次の保存で書く）
            var changedHere = mine.Where(kv => (basis.TryGetValue(kv.Key, out var b) ? b : null) != Json.Serialize(kv.Value)).Select(kv => kv.Key).ToList();
            if (take.Count > 0) Read(this, take);
            Remember(disk);
            foreach (var k in changedHere) basis.Remove(k);
            return take.Count > 0;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                Sync();   // ほかの PC の変更を消さない
                var d = ToDict();
                if (Store.IsShared)
                {
                    var local = d.Where(kv => LocalKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                    Directory.CreateDirectory(Store.LocalDir);
                    File.WriteAllText(LocalPath, Json.Serialize(local), new UTF8Encoding(false));
                    // 共有の設定は、変わったときだけ書く（窓の位置だけ変えたときに、ほかの PC と書き合わない）
                    var shared = d.Where(kv => !LocalKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                    if (shared.All(kv => basis.TryGetValue(kv.Key, out var b) && b == Json.Serialize(kv.Value)) && File.Exists(FilePath)) return;
                    d = shared;
                }
                else if (File.Exists(LocalPath)) File.Delete(LocalPath);   // 全部 settings.json に書くので、古い控えは消す
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(FilePath))
                {
                    // 1 日 1 回、読める設定を控えておく
                    if ((!File.Exists(BackupPath) || File.GetLastWriteTime(BackupPath).Date != DateTime.Today) && ReadDict(FilePath) != null) File.Copy(FilePath, BackupPath, true);
                    try { File.Replace(tmp, FilePath, null); }
                    catch (Exception) { File.Delete(FilePath); File.Move(tmp, FilePath); }
                }
                else File.Move(tmp, FilePath);
                Remember(d);
            }
            catch { }
        }
    }

    /// <summary>庭マップ 1 枚（名前は自由: 南側・西側・玄関など）</summary>
    public class GardenMap
    {
        public string Id = "", Name = "", Image = "";   // Image: データのフォルダの中のファイル名（"" なら画像なし）
        public List<MapShape> Shapes = new List<MapShape>();   // 描いた線・図形・文字

        public string ImagePath => Image == "" ? null : Path.Combine(Store.Dir, Image);
        public override string ToString() => Name;

        public static GardenMap New(string name) => new GardenMap { Id = Guid.NewGuid().ToString("N").Substring(0, 10), Name = name };

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["id"] = Id, ["name"] = Name, ["image"] = Image,
            ["shapes"] = Shapes.Select(x => (object)x.ToJson()).ToList(),
        };

        public static GardenMap FromJson(Dictionary<string, object> d)
        {
            var m = new GardenMap { Id = Plant.Str(d, "id"), Name = Plant.Str(d, "name"), Image = Plant.Str(d, "image") };
            if (d.TryGetValue("shapes", out var sv) && sv is List<object> sl)
                m.Shapes = sl.OfType<Dictionary<string, object>>().Select(MapShape.FromJson).Where(x => x != null).ToList();
            return m;
        }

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

    /// <summary>庭マップに描いた線・図形・文字（位置は地図の幅・高さに対する 0〜1）</summary>
    public class MapShape
    {
        public const string Line = "line", Curve = "curve", Pen = "pen", Rect = "rect", Ellipse = "ellipse", Text = "text";
        public static readonly string[] Kinds = { Line, Curve, Pen, Rect, Ellipse, Text };

        public string Kind = Line;
        public List<System.Drawing.PointF> Points = new List<System.Drawing.PointF>();
        public string Color = "#ffffff";
        public double Width = 4;        // 線の太さ（地図の幅を 1000 としたとき）
        public bool Fill;               // 四角・円を塗る
        public string Label = "";       // 文字
        public double Size = 20;        // 文字の大きさ（地図の幅を 1000 としたとき）

        public MapShape Clone()
        {
            var c = (MapShape)MemberwiseClone();
            c.Points = new List<System.Drawing.PointF>(Points);
            return c;
        }

        public Dictionary<string, object> ToJson()
        {
            var pts = new List<object>();
            foreach (var p in Points) { pts.Add(Math.Round((double)p.X, 5)); pts.Add(Math.Round((double)p.Y, 5)); }
            var d = new Dictionary<string, object> { ["kind"] = Kind, ["pts"] = pts, ["color"] = Color, ["width"] = Width };
            if (Fill) d["fill"] = true;
            if (Kind == Text) { d["text"] = Label; d["size"] = Size; }
            return d;
        }

        public static MapShape FromJson(Dictionary<string, object> d)
        {
            var s = new MapShape { Kind = Plant.Str(d, "kind"), Color = Plant.Str(d, "color"), Label = Plant.Str(d, "text") };
            if (!Kinds.Contains(s.Kind)) return null;
            if (s.Color == "") s.Color = "#ffffff";
            if (d.TryGetValue("width", out var w) && w is double wd) s.Width = wd;
            if (d.TryGetValue("size", out var z) && z is double zd) s.Size = zd;
            s.Fill = d.TryGetValue("fill", out var f) && f is bool fb && fb;
            if (d.TryGetValue("pts", out var pv) && pv is List<object> pl)
                for (var i = 0; i + 1 < pl.Count; i += 2)
                    if (pl[i] is double x && pl[i + 1] is double y) s.Points.Add(new System.Drawing.PointF((float)x, (float)y));
            return s.Points.Count == 0 ? null : s;
        }
    }

    /// <summary>詳細画面から調べに行くサイト。URL の {q} などを植物の名前に置き換える</summary>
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
