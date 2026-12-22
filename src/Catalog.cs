using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace GardenZukan
{
    /// <summary>内蔵の植物図鑑（data/catalog.txt）と、植物名からの項目・ジャンルの判定</summary>
    public static class Catalog
    {
        public class Entry
        {
            public string Key, Name, Genre, Scientific, Family, Kind, Sun, Water, Height, Wiki, Description, Tips;
            public string[] Aliases = new string[0];
            public int Heat;            // 1〜5（0 = 不明）
            public double? Cold;        // 耐えられる最低気温
            public int[] Flowers = new int[0];
            internal string[] Terms = new string[0];   // 名前・別名を照合用に正規化したもの
            public bool HasTerm(string normalized) => Array.IndexOf(Terms, normalized) >= 0;
            public override string ToString() => Name;
        }

        /// <summary>ジャンルの基本の育て方</summary>
        public class GenreCare
        {
            public string Planting, Water, Fertilizer, Pruning, Pests;
        }

        /// <summary>作業カレンダーの 1 行（対象はジャンル名か図鑑のキー）</summary>
        public class CareTask
        {
            public string Target, Kind, Text;
            public int[] Months = new int[0];
            public bool InFlower;      // 花の時期に合わせる（月の欄が「花」）
            public bool ByGenre;       // ジャンルの作業
        }

        public static readonly List<CareTask> Tasks = new List<CareTask>();
        public static readonly List<Entry> Entries = new List<Entry>();
        public static readonly Dictionary<string, GenreCare> Care = new Dictionary<string, GenreCare>();
        static readonly Dictionary<string, Entry> byKey = new Dictionary<string, Entry>();

        static Catalog()
        {
            try
            {
                using (var s = typeof(Catalog).Assembly.GetManifestResourceStream("catalog.txt"))
                using (var r = new StreamReader(s, Encoding.UTF8))
                    Load(r.ReadToEnd());
            }
            catch { }
        }

        public static void Load(string text)
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split('|');
                if (line[0] == '!')
                {
                    if (f.Length < 4) continue;
                    var target = f[0].Substring(1);
                    Tasks.Add(new CareTask
                    {
                        Target = target, Kind = f[2], Text = f[3], InFlower = f[1].Trim() == "花",
                        Months = f[1].Split(',').Select(x => int.TryParse(x.Trim(), out var m) ? m : 0).Where(m => m >= 1 && m <= 12).ToArray(),
                        ByGenre = Care.ContainsKey(target),
                    });
                    continue;
                }
                if (line[0] == '@')
                {
                    if (f.Length < 6) continue;
                    Care[f[0].Substring(1)] = new GenreCare { Planting = f[1], Water = f[2], Fertilizer = f[3], Pruning = f[4], Pests = f[5] };
                    continue;
                }
                if (f.Length < 16) continue;
                var e = new Entry
                {
                    Key = f[0], Name = f[1], Genre = f[2],
                    Aliases = f[3].Split(',').Select(a => a.Trim()).Where(a => a != "").ToArray(),
                    Scientific = f[4], Family = f[5], Kind = f[6],
                    Heat = int.TryParse(f[7], out var h) ? h : 0,
                    Cold = double.TryParse(f[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? c : (double?)null,
                    Sun = f[9], Water = f[10],
                    Flowers = f[11].Split(',').Select(x => int.TryParse(x, out var m) ? m : 0).Where(m => m >= 1 && m <= 12).ToArray(),
                    Height = f[12], Wiki = f[13], Description = f[14], Tips = f[15],
                };
                // 「バラ（木立性）」は「バラ」「木立性」でも照合する
                var names = new List<string> { e.Name };
                var paren = e.Name.IndexOf('（');
                if (paren > 0)
                {
                    names.Add(e.Name.Substring(0, paren));
                    var inner = e.Name.Substring(paren + 1).TrimEnd('）');
                    if (inner.Length >= 3 && !inner.Contains("系") && !inner.Contains("など")) names.Add(inner);
                }
                names.AddRange(e.Aliases);
                e.Terms = names.Select(Normalize).Where(t => t.Length >= 2).Distinct().ToArray();
                Entries.Add(e);
                byKey[e.Key] = e;
            }
        }

        public static Entry Get(string key) => key != null && byKey.TryGetValue(key, out var e) ? e : null;

        /// <summary>照合用に文字をそろえる（全角半角・ひらがな→カタカナ・記号と空白を除く）</summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                var c = ch;
                if (c >= 'ぁ' && c <= 'ゖ') c = (char)(c + 0x60);   // ひらがな → カタカナ
                if (char.IsWhiteSpace(c) || c == '・' || c == '･' || c == '-' || c == '‐' || c == '=' || c == '＝' || c == '.' || c == '\'' || c == '’' || c == '“' || c == '”' || c == '"') continue;
                if (c == 'ヴ') { sb.Append("ブ"); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 空白なしで続けて言った「アジサイアナベル」の、先頭の植物名の長さ（文字数）。分けられなければ 0。
        /// 全体がもっと長い名前に合うとき（ローズマリーの「ローズ」など）は分けない
        /// </summary>
        public static int NamePrefix(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 4) return 0;
            var whole = Normalize(text);
            var longest = 0;
            foreach (var e in Entries) foreach (var t in e.Terms) if (t.Length > longest && whole.Contains(t)) longest = t.Length;
            for (var k = text.Length - 2; k >= 2; k--)
            {
                var head = Normalize(text.Substring(0, k));
                if (head.Length < 2 || !Entries.Any(e => e.Terms.Contains(head))) continue;
                // 全体がもっと長い名前に合うときは、残りも図鑑の名前（アジサイ＋アナベル）のときだけ分ける
                var rest = Normalize(text.Substring(k));
                if (head.Length < longest && !Entries.Any(e => e.Terms.Contains(rest))) continue;
                return k;
            }
            return 0;
        }

        /// <summary>植物名・商品名からいちばん合う図鑑の項目を探す（なければ null）</summary>
        public static Entry Match(string text)
        {
            var n = Normalize(text);
            if (n.Length < 2) return null;
            Entry best = null;
            var bestLen = 0;
            foreach (var e in Entries)
                foreach (var t in e.Terms)
                    if (t.Length > bestLen && n.Contains(t)) { best = e; bestLen = t.Length; }
            if (best == null) return null;
            // 「つる」と付いたバラは、つるバラにする
            if (best.Genre == "バラ" && best.Key != "climbrose" && best.Key != "banksia" && n.Contains("ツル")) return Get("climbrose") ?? best;
            return best;
        }

        // 図鑑にない植物のジャンルを言葉から推し量る（上から順に調べる）
        static readonly (string genre, string[] words)[] GenreWords =
        {
            ("バラ", new[] { "バラ", "薔薇", "ローズ", "rose" }),
            ("クレマチス", new[] { "クレマチス", "clematis", "テッセン", "鉄線" }),
            ("オージープランツ", new[] { "オージー", "オーストラリア", "ネイティブプランツ", "ニュージーランド", "南アフリカ", "南ア原産", "グレビレア", "バンクシア", "ユーカリ", "アカシア", "ミモザ", "リューカデンドロン", "プロテア", "ワラタ", "ハケア", "ドリアンドラ", "イソポゴン", "ペトロフィレ", "ブラキカム", "アデナンソス", "ディアネラ", "ロマンドラ" }),
            ("果樹", new[] { "果樹", "ベリー", "柑橘", "レモン", "ミカン", "オレンジ", "ブドウ", "リンゴ", "ナシ", "モモ", "スモモ", "プルーン", "アンズ", "サクランボ", "キウイ", "ザクロ", "ビワ", "グミ", "アケビ", "ムベ", "マルベリー", "クワ", "ポポー", "アボカド", "マンゴー" }),
            ("多肉・サボテン", new[] { "多肉", "サボテン", "エケベリア", "セダム", "ハオルチア", "アガベ", "カランコエ", "グラプトペタルム", "クラッスラ", "センペルビウム" }),
            ("観葉植物", new[] { "観葉", "フィロデンドロン", "アンスリウム", "ドラセナ", "サンスベリア", "シェフレラ", "アグラオネマ", "カラテア", "ビカクシダ", "コウモリラン", "ストレリチア" }),
            ("球根", new[] { "球根", "チューリップ", "スイセン", "ユリ", "グラジオラス", "アマリリス", "スノードロップ", "シラー", "イフェイオン", "フリージア", "カラー", "ネリネ", "リコリス", "ヒガンバナ" }),
            ("ハーブ・野菜", new[] { "ハーブ", "野菜", "ミント", "セージ", "タイム", "バジル", "パセリ", "ディル", "フェンネル", "レモンバーム", "カモミール", "チャイブ", "イチゴ", "苺" }),
            ("グラス・シダ", new[] { "グラス", "シダ", "スゲ", "ススキ", "ミスキャンサス", "フェスツカ", "ルズラ", "オカメヅタ" }),
            ("つる植物", new[] { "つる性", "ツル性", "蔓", "カズラ", "ジャスミン" }),
            ("一年草", new[] { "一年草", "花苗", "ポット苗", "ペチュニア", "ビオラ", "パンジー", "ジニア", "コスモス", "ヒマワリ", "アリッサム", "ロベリア", "ネメシア", "キンギョソウ", "ストック", "プリムラ", "ノースポール", "シクラメン" }),
            ("宿根草", new[] { "宿根", "多年草", "ペレニアル", "セダム", "ゲウム", "アスター", "ガイラルディア", "コレオプシス", "アキレア", "ヤロウ", "スカビオサ", "カンパニュラ", "ルピナス", "デルフィニウム", "アカンサス", "モナルダ", "アガスターシェ", "ヘレニウム", "ミヤコワスレ", "ホトトギス", "シラン", "ツワブキ", "ヤブラン", "クリスマスローズ" }),
            ("樹木", new[] { "樹木", "苗木", "シンボルツリー", "庭木", "高木", "低木", "株立", "生垣", "生け垣", "の木", "ノキ", "ツリー", "カエデ", "モミジ", "ツツジ", "サツキ", "シャクナゲ", "マユミ", "ニシキギ", "ヒメシャラ", "シラカバ", "ジューンベリー", "シャリンバイ", "トキワマンサク", "マンサク", "ロウバイ", "ミツマタ", "ビバーナム", "ガマズミ", "アベリア", "コニファー", "ヒバ", "ツゲ", "ボックスウッド", "マホニア", "ヒペリカム", "クチナシ", "ハナカイドウ", "ブッドレア" }),
        };

        /// <summary>ジャンルを決める（図鑑の項目 → 言葉 の順。わからなければ「その他」）</summary>
        public static string GuessGenre(string text, IList<string> genres)
        {
            var e = Match(text);
            if (e != null && genres.Contains(e.Genre)) return e.Genre;
            var n = Normalize(text);
            foreach (var (genre, words) in GenreWords)
                if (genres.Contains(genre) && words.Any(w => n.Contains(Normalize(w)))) return genre;
            return genres.Contains("その他") ? "その他" : genres.LastOrDefault() ?? "";
        }

        /// <summary>植物らしい言葉がどのくらい入っているか（取り込みの候補選びに使う）</summary>
        public static int PlantScore(string text)
        {
            var n = Normalize(text);
            var score = 0;
            if (Match(text) != null) score += 3;
            if (GenreWords.Any(g => g.words.Any(w => w.Length >= 3 && n.Contains(Normalize(w))))) score += 1;
            foreach (var w in new[] { "苗", "鉢", "ポット", "号", "球根", "株", "挿し木", "接ぎ木", "品種", "宿根", "多年草", "花木", "樹高", "苗木", "大苗", "新苗", "開花", "種子", "タネ" })
                if (n.Contains(Normalize(w))) { score += 1; }
            return score;
        }

        // ------------------------------------------------------------ 表示用の言葉

        public static readonly string[] HeatNames = { "不明", "弱い", "やや弱い", "普通", "やや強い", "強い" };

        public static string HeatLabel(int heat) => heat >= 1 && heat <= 5 ? HeatNames[heat] : "不明";

        /// <summary>耐寒性の段階（4 強い〜1 弱い、0 不明）</summary>
        public static int ColdLevel(double? cold)
        {
            if (!cold.HasValue) return 0;
            var c = cold.Value;
            if (c <= -10) return 4;
            if (c <= -3) return 3;
            if (c <= 3) return 2;
            return 1;
        }

        public static readonly string[] ColdNames = { "不明", "弱い", "やや弱い", "やや強い", "強い" };

        public static string ColdLabel(double? cold) => cold.HasValue ? ColdNames[ColdLevel(cold)] + "（" + Temp(cold.Value) + "）" : "不明";

        public static string Temp(double c) => (c > 0 ? "+" : "") + c.ToString("0.#", CultureInfo.InvariantCulture) + "℃";

        public static string Months(int[] months)
        {
            if (months == null || months.Length == 0) return "";
            // 続いている月は「5〜7月」のようにまとめる（12月→1月もつなげる）
            var set = new HashSet<int>(months);
            if (set.Count == 12) return "通年";
            var start = Enumerable.Range(1, 12).FirstOrDefault(m => set.Contains(m) && !set.Contains(m == 1 ? 12 : m - 1));
            if (start == 0) start = months.Min();
            var parts = new List<string>();
            for (int i = 0, m = start; i < 12; i++, m = m % 12 + 1)
            {
                if (!set.Contains(m) || set.Contains(m == 1 ? 12 : m - 1) && m != start) continue;
                var end = m;
                while (set.Contains(end % 12 + 1) && end % 12 + 1 != m) end = end % 12 + 1;
                parts.Add(end == m ? m + "月" : m + "〜" + end + "月");
            }
            return string.Join("、", parts);
        }
    }
}
