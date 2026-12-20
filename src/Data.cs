using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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
        };

        public static Plant FromJson(Dictionary<string, object> d)
        {
            string S(string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
            var p = new Plant
            {
                Id = S("id"), Name = S("name"), Cultivar = S("cultivar"), Genre = S("genre"), CatalogKey = S("catalog"),
                Source = S("source"), SourceDetail = S("sourceDetail"), Shop = S("shop"), Url = S("url"),
                PurchasedOn = S("purchased"), Price = S("price"), Location = S("location"), Note = S("note"),
            };
            if (p.Id == "") p.Id = Guid.NewGuid().ToString("N");
            if (d.TryGetValue("photos", out var ph) && ph is List<object> l) p.Photos = l.Select(x => Convert.ToString(x)).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (d.TryGetValue("heat", out var h) && h is double hd) p.HeatOverride = (int)hd;
            if (d.TryGetValue("cold", out var c) && c is double cd) p.ColdOverride = cd;
            if (DateTime.TryParse(S("added"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var a)) p.Added = a;
            return p;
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
            var root = new Dictionary<string, object> { ["version"] = 1.0, ["plants"] = plants.Select(p => (object)p.ToJson()).ToList() };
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
        public static string ImportPhoto(Plant p, string sourceFile)
        {
            var dir = Path.Combine(PhotoDir, p.Id);
            Directory.CreateDirectory(dir);
            var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (ext == "" || ext.Length > 5) ext = ".jpg";
            var name = DateTime.Now.ToString("yyyyMMdd_HHmmss") + ext;
            for (var i = 2; File.Exists(Path.Combine(dir, name)); i++) name = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + i + ext;
            File.Copy(sourceFile, Path.Combine(dir, name));
            return p.Id + "/" + name;
        }

        /// <summary>貼り付けた画像などを保存して、相対パスを返す</summary>
        public static string SavePhoto(Plant p, System.Drawing.Image img)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "garden_" + Guid.NewGuid().ToString("N") + ".png");
            img.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
            try { return ImportPhoto(p, tmp); } finally { try { File.Delete(tmp); } catch { } }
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
        // メール（IMAP）
        public string ImapHost = "imap.gmail.com", ImapUser = "", ImapPassword = "";   // パスワードは Windows の暗号化で保存
        public int ImapPort = 993;
        public int MailYears = 3;
        public string MailWords = "苗,球根,種子,鉢植え,植物,園芸,ガーデン,ナーセリー,花苗,バラ,クレマチス";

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
                s.ImapHost = S("imapHost", s.ImapHost); s.ImapUser = S("imapUser", ""); s.ImapPort = I("imapPort", 993);
                s.ImapPassword = Unprotect(S("imapPassword", ""));
                s.MailYears = I("mailYears", s.MailYears);
                s.MailWords = S("mailWords", s.MailWords);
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
                    ["imapHost"] = ImapHost, ["imapUser"] = ImapUser, ["imapPort"] = (double)ImapPort, ["imapPassword"] = Protect(ImapPassword),
                    ["mailYears"] = (double)MailYears, ["mailWords"] = MailWords,
                };
                File.WriteAllText(FilePath, Json.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        static string Protect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }   // 暗号化できない環境では保存しない
        }

        static string Unprotect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
    }
}
