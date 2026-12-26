using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GardenZukan
{
    /// <summary>品種名だけ（途中まででもよい）から、登録する植物の候補を出す</summary>
    public static class CultivarSearch
    {
        public class Hit
        {
            public string Name = "", Cultivar = "", Genre = "";
            public string CatalogKey = "";   // 名前からの自動判定では違う項目になるときだけ入れる
            public bool Owned;               // もう登録している植物
            public bool Guess;               // 品種名が見つからず、植物の種類だけを候補にしたもの
            public string Label => Cultivar == "" ? Name : Name + "「" + Cultivar + "」";

            public Catalog.Entry Entry => CatalogKey == "-" ? null : CatalogKey != "" ? Catalog.Get(CatalogKey) : Catalog.Match(Name + " " + Cultivar);

            public Candidate ToCandidate() => new Candidate
            {
                Name = Name, Cultivar = Cultivar, Genre = Genre, CatalogKey = CatalogKey, Source = "手動", SourceDetail = "品種名で登録",
                Date = DateTime.Today.ToString("yyyy-MM-dd"), Checked = true,
            };
        }

        class Item { public string Key, Name, Cultivar, Norm; }
        static readonly List<Item> items = Load();

        /// <summary>品種が見つからないときに出す植物（自分の庭にある植物を先に出し、足りない分をここから）</summary>
        static readonly string[] CommonNames = { "バラ", "クレマチス", "アジサイ", "クリスマスローズ", "ギボウシ", "ヒューケラ", "チューリップ", "ダリア" };

        public static int Count => items.Count;

        /// <summary>データの中の、図鑑にないキー（確かめ用）</summary>
        public static List<string> UnknownKeys() => items.Select(x => x.Key).Distinct().Where(k => Catalog.Get(k) == null).ToList();

        static List<Item> Load()
        {
            var list = new List<Item>();
            using (var s = typeof(CultivarSearch).Assembly.GetManifestResourceStream("cultivars.txt"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                while (r.ReadLine() is string line)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    var f = line.Split('|');
                    if (f.Length < 3) continue;
                    foreach (var c in f[2].Split(',').Select(x => x.Trim()).Where(x => x != ""))
                        list.Add(new Item { Key = f[0], Name = f[1], Cultivar = c, Norm = Loose(c) });
                }
            return list;
        }

        /// <summary>照合用: 記号に加えて、「ー」「ッ」と「ヴァ／バ」の違いも気にしない</summary>
        internal static string Loose(string s)
        {
            var n = Catalog.Normalize(s);
            return n.Replace("ブァ", "バ").Replace("ブィ", "ビ").Replace("ブェ", "ベ").Replace("ブォ", "ボ").Replace("ー", "").Replace("ッ", "");
        }

        /// <summary>どのくらい合うか（小さいほどよい。合わなければ -1）</summary>
        static int Rank(string query, string term)
        {
            if (term == query) return 0;
            if (term.StartsWith(query, StringComparison.Ordinal)) return 1;
            if (query.Length >= 2 && term.IndexOf(query, StringComparison.Ordinal) >= 0) return 2;
            return query.Length >= 5 && NearlySame(query, term) ? 3 : -1;
        }

        /// <summary>
        /// タグの行の中から、知っている品種名を探す。植物名が分かっていれば、その植物の品種だけ。
        /// 分からないときは、行がまるごと品種名で、1 つの植物にしかないものだけ
        /// </summary>
        public static (string name, string cultivar)? InLines(IList<string> lines, string plantName)
        {
            var entry = string.IsNullOrEmpty(plantName) ? null : Catalog.Match(plantName);
            foreach (var l in lines)
            {
                var n = Loose(l);
                if (entry != null)
                {
                    var hit = items.Where(x => (x.Name == plantName || x.Key == entry.Key) && (x.Norm == n || x.Norm.Length >= 4 && n.Contains(x.Norm))).OrderByDescending(x => x.Norm.Length).FirstOrDefault();
                    if (hit != null) return (hit.Name, hit.Cultivar);
                }
                else if (n.Length >= 3)
                {
                    var same = items.Where(x => x.Norm == n).ToList();
                    if (same.Count > 0 && same.Select(x => x.Name).Distinct().Count() == 1) return (same[0].Name, same[0].Cultivar);
                }
            }
            return null;
        }

        /// <summary>1 文字だけ違う・多い・足りない</summary>
        static bool NearlySame(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1) return false;
            var i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            var ra = a.Substring(a.Length > b.Length || a.Length == b.Length ? Math.Min(i + 1, a.Length) : i);
            var rb = b.Substring(b.Length > a.Length || a.Length == b.Length ? Math.Min(i + 1, b.Length) : i);
            return ra == rb;
        }

        /// <param name="preferName">直前に登録した植物名。同じ植物の品種を続けて登録しやすいように先に出す</param>
        public static List<Hit> Find(string text, IEnumerable<Plant> plants, IList<string> genres, string preferName = "", int max = 12)
        {
            var typed = (text ?? "").Trim().Trim('「', '」', '\'', '"', '、', '。').Trim();
            var q = Loose(typed);
            var result = new List<Hit>();
            if (q.Length == 0) return result;
            var owned = plants.ToList();
            var found = new List<(Hit hit, int rank)>();
            var seen = new HashSet<string>();
            string Id(string name, string cultivar) => Catalog.Normalize(name) + "|" + Loose(cultivar);

            // 登録済みの植物
            foreach (var p in owned.Where(p => !string.IsNullOrEmpty(p.Cultivar)))
            {
                var r = Rank(q, Loose(p.Cultivar));
                if (r < 0 || !seen.Add(Id(p.Name, p.Cultivar))) continue;
                found.Add((new Hit { Name = p.Name, Cultivar = p.Cultivar, Genre = p.Genre, CatalogKey = p.CatalogKey ?? "", Owned = true }, r));
            }
            // 「つるバラ」と「バラ」のように呼び方が違っても、図鑑の項目と品種が同じなら同じ植物
            var ownedEntries = new HashSet<string>(found.Where(f => f.hit.Entry != null).Select(f => f.hit.Entry.Key + "|" + Loose(f.hit.Cultivar)));

            // 品種名のデータ
            foreach (var it in items)
            {
                var r = Rank(q, it.Norm);
                if (r < 0 || ownedEntries.Contains(it.Key + "|" + it.Norm) || !seen.Add(Id(it.Name, it.Cultivar))) continue;
                var genre = Catalog.Get(it.Key)?.Genre ?? "";
                found.Add((new Hit
                {
                    Name = it.Name, Cultivar = it.Cultivar,
                    Genre = genres.Contains(genre) ? genre : Catalog.GuessGenre(it.Name + " " + it.Cultivar, genres),
                    CatalogKey = Catalog.Match(it.Name + " " + it.Cultivar)?.Key == it.Key ? "" : it.Key,
                }, r));
            }
            // 似ているだけのものは、ちゃんと合うものがないときだけ
            if (found.Any(f => f.rank < 3)) found.RemoveAll(f => f.rank == 3);
            result.AddRange(found.OrderBy(f => f.rank).ThenBy(f => f.hit.Name == preferName ? 0 : 1).ThenBy(f => f.hit.Cultivar.Length).Select(f => f.hit).Take(max));

            // 「バラ アイスバーグ」「ミモザ」のように植物名も打ったとき
            var spoken = Extract.FromSpoken(typed, genres);
            var isPlant = Catalog.Match(typed)?.HasTerm(Catalog.Normalize(typed)) == true && !items.Any(x => x.Norm == q);
            if (spoken.Count == 1 && spoken[0].Name != "" && (spoken[0].Cultivar != "" || isPlant))
            {
                var c = spoken[0];
                if (!result.Any(h => Id(h.Name, h.Cultivar) == Id(c.Name, c.Cultivar)))
                    result.Insert(0, new Hit { Name = c.Name, Cultivar = c.Cultivar, Genre = c.Genre, Owned = Dupes.Find(owned, c.Name, c.Cultivar) != null });
                return result;
            }

            // 打った品種名そのものがなければ、「どの植物の品種か」を選んで登録できるようにする
            if (typed.Length >= 2 && !found.Any(f => f.rank == 0))
            {
                var names = new[] { preferName ?? "" }
                    .Concat(owned.Where(p => p.Alive && !string.IsNullOrEmpty(p.Cultivar)).GroupBy(p => p.Name).OrderByDescending(g => g.Count()).Select(g => g.Key))
                    .Concat(CommonNames).Where(n => n != "").Distinct().Take(8);
                foreach (var n in names)
                {
                    // 「バラ」の未知の品種は、品種名の一部（「ローズ」など）で別の植物と取り違えないように、植物名で項目を決める
                    var entry = Catalog.Match(n);
                    var auto = Catalog.Match(n + " " + typed);
                    result.Add(new Hit
                    {
                        Name = n, Cultivar = typed, Guess = true,
                        Genre = owned.FirstOrDefault(p => p.Name == n && genres.Contains(p.Genre))?.Genre ?? Catalog.GuessGenre(n, genres),
                        CatalogKey = entry != null && entry != auto && entry.Genre != auto?.Genre ? entry.Key : "",
                    });
                }
            }
            return result;
        }
    }
}
