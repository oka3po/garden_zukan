using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GardenZukan
{
    /// <summary>取り込みの候補 1 件（確認の画面で、取り込むかどうか・名前・ジャンルを直してから登録する）</summary>
    public class Candidate
    {
        public bool Checked;
        public string Name = "", Cultivar = "", Genre = "", Source = "", SourceDetail = "", Shop = "", Url = "", Date = "", Price = "";
        public string Photo;          // 写真ファイル（商品タグの写真など）
        public string Original = "";  // 元の文（商品名など）
        public int Score;
    }

    public static class Extract
    {
        // 商品の行ではないもの
        static readonly string[] SkipWords =
        {
            "合計", "小計", "送料", "手数料", "支払", "ポイント", "クーポン", "割引", "税込", "消費税", "請求", "お届け先", "配送先", "住所", "〒", "電話", "TEL", "メール", "http", "www.",
            "注文番号", "受注番号", "注文日", "ご注文日", "発送日", "お届け予定", "配達", "お問い合わせ", "ログイン", "会員", "店舗", "ショップ", "株式会社", "有限会社", "営業日",
            "キャンセル", "返品", "決済", "カード", "振込", "代引", "領収", "ありがとう", "お客様", "様", "数量", "個数", "単価", "価格", "金額", "配送方法", "宅配", "ヤマト", "佐川", "ゆうパック",
        };

        /// <summary>商品名から余計な飾りを取る（【送料無料】、[数量限定]、価格、ショップ名など）</summary>
        public static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Normalize(System.Text.NormalizationForm.FormKC);
            // ショップ・サイト名
            s = Regex.Replace(s, @"^(【楽天市場】|楽天市場[:：]|Amazon(\.co\.jp)?\s*[:：]|amazon\.co\.jp[:：]|Yahoo!ショッピング[:：]?)\s*", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*[|｜:：\-–—]\s*(楽天市場|Amazon.*|Yahoo!ショッピング|ヤフーショッピング|PayPayモール|メルカリ|Creema|minne|楽天|通販|オンラインショップ|公式.*)\s*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*[:：]\s*(ホーム＆キッチン|花・ガーデン・DIY|ガーデニング|DIY・工具・ガーデン)\s*$", "");
            // 括弧の飾り
            s = Regex.Replace(s, @"【[^】]*】|\[[^\]]*\]|≪[^≫]*≫|《[^》]*》|★+|☆+|◆|◇|■|□|●|○|♪", " ");
            // 価格・数量
            s = Regex.Replace(s, @"[¥￥]\s*[\d,]+円?|[\d,]+\s*円(\s*\(税込\))?|(x|×|✕)\s*\d+\s*(個|点|本|鉢)?$|数量\s*[:：]?\s*\d+", " ");
            s = Regex.Replace(s, @"(送料無料|送料込み?|ポイント\d+倍|あす楽|即日発送|期間限定|数量限定|限定品|SALE|セール|お買い得|おすすめ|オススメ|人気|新入荷|再入荷|予約|ギフト|プレゼント|母の日|父の日|敬老の日|誕生日)", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '・', '/', '-', ',', '、', '。', '|');
            return s;
        }

        /// <summary>商品名を「植物名」「品種名」に分ける（例: クレマチス プリンセスダイアナ 3号ポット → クレマチス / プリンセスダイアナ）</summary>
        public static (string name, string cultivar) SplitName(string title)
        {
            var s = CleanTitle(title);
            // 品種名が「」や''で書かれている
            var q = Regex.Match(s, @"[「『'‘""“](?<c>[^」』'’""”]{2,30})[」』'’""”]");
            string cultivar = q.Success ? q.Groups["c"].Value.Trim() : "";
            if (q.Success) s = (s.Substring(0, q.Index) + " " + s.Substring(q.Index + q.Length)).Trim();
            // 大きさ・形の言葉は名前から外す
            s = Regex.Replace(s, @"\(?\s*(\d+(\.\d+)?\s*(号|寸|cm|センチ|L|リットル|mm|m)\s*(鉢|ポット|スリット鉢|ロング)?|樹高\s*[\d.~〜\-]+\s*(cm|m)?|\d+年生|大苗|新苗|中苗|開花株|開花苗|ポット苗|鉢植え|苗木|苗|1株|\d+株|\d+球|\d+本|\d+個|\d+鉢|セット|根巻き|株立ち?|単木|接ぎ木|挿し木|実生|プラ鉢|鉢)\s*\)?", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"[()（）]\s*[()（）]", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '・', '/', '-', ',', '、', '(', ')', '（', '）');
            if (s.Length == 0) return (title.Trim(), cultivar);
            // 先頭の言葉が図鑑の植物名なら、残りを品種名にする（例: バラ アイスバーグ、アジサイ アナベル）
            if (cultivar == "")
            {
                var parts = s.Split(' ');
                if (parts.Length >= 2 && Catalog.Match(parts[0]) != null)
                    return (parts[0], string.Join(" ", parts.Skip(1)));
            }
            if (s.Length > 40) s = s.Substring(0, 40).Trim();
            return (s, cultivar);
        }

        // 植物ではない園芸用品
        static readonly string[] NotPlantWords =
        {
            "用土", "培養土", "肥料", "活力剤", "殺虫", "殺菌", "スプレー", "鉢カバー", "プランター", "支柱", "オベリスク", "アーチ", "トレリス", "フェンス", "ジョウロ", "じょうろ",
            "ハサミ", "鋏", "手袋", "グローブ", "スコップ", "ホース", "鉢底", "マルチング材", "ウッドチップ", "ラベル", "結束", "麻ひも", "腐葉土", "堆肥", "赤玉土", "鹿沼土", "軽石",
        };

        static bool NotPlant(string text) => NotPlantWords.Any(w => text.Contains(w)) && !Regex.IsMatch(text, "苗|球根|株|種子");

        static bool LooksLikeProduct(string line)
        {
            var t = line.Trim();
            if (t.Length < 2 || t.Length > 120) return false;
            if (Regex.IsMatch(t, @"^[\d\s,.:：/\-¥￥円]+$")) return false;
            if (SkipWords.Any(w => t.Contains(w)) && Catalog.Match(t) == null) return false;
            return true;
        }

        /// <summary>メール 1 通から、植物らしい商品の行を拾う</summary>
        public static List<Candidate> FromMail(MailMessage m, IList<string> genres)
        {
            var list = new List<Candidate>();
            var lines = (m.Body ?? "").Replace("\r", "").Split('\n')
                .Select(l => l.Normalize(System.Text.NormalizationForm.FormKC).Trim())
                .Where(l => l.Length > 0).ToList();
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                // 「商品名：〇〇」「[商品] 〇〇」の形
                var mm = Regex.Match(line, @"^(\[?\s*(商品名?|品名|ご注文商品|商品情報|アイテム)\s*\]?\s*[:：]?\s*)(?<v>.+)$");
                var text = mm.Success ? mm.Groups["v"].Value : line;
                text = Regex.Replace(text, @"^[\s\-・*>]+|^\d+[.)．]\s*", "");
                if (!LooksLikeProduct(text)) continue;
                var score = Catalog.PlantScore(text);
                if (score == 0) continue;
                if (mm.Success) score++;
                if (NotPlant(text)) score -= 3;
                if (score < 2) continue;
                var (name, cultivar) = SplitName(text);
                if (name.Length < 2) continue;
                // 価格が同じ行か次の行にあれば拾う
                var price = Regex.Match(line + " " + (i + 1 < lines.Count ? lines[i + 1] : ""), @"([\d,]{3,})\s*円|[¥￥]\s*([\d,]{3,})");
                list.Add(new Candidate
                {
                    Name = name, Cultivar = cultivar, Genre = Catalog.GuessGenre(text, genres), Original = text,
                    Source = "メール", SourceDetail = m.Subject, Shop = m.FromName, Date = m.Date == default ? "" : m.Date.ToString("yyyy-MM-dd"),
                    Price = price.Success ? (price.Groups[1].Success ? price.Groups[1].Value : price.Groups[2].Value) + "円" : "",
                    Score = score, Checked = score >= 3,
                });
            }
            return Dedupe(list);
        }

        /// <summary>改行区切りのリスト（1 行に 1 つ。「名前, ジャンル」「名前<TAB>ジャンル」も可）</summary>
        public static List<Candidate> FromList(string text, IList<string> genres, string defaultGenre)
        {
            var list = new List<Candidate>();
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var cols = line.Split('\t');
                if (cols.Length == 1) cols = Regex.Split(line, @"\s*[,，]\s*");
                var title = cols[0].Trim();
                var genre = cols.Length > 1 && genres.Contains(cols[1].Trim()) ? cols[1].Trim()
                    : !string.IsNullOrEmpty(defaultGenre) ? defaultGenre : Catalog.GuessGenre(title, genres);
                var (name, cultivar) = SplitName(title);
                if (cols.Length > 2 && cols[2].Trim() != "") cultivar = cols[2].Trim();
                list.Add(new Candidate { Name = name, Cultivar = cultivar, Genre = genre, Original = line, Source = "リスト", Checked = true, Score = 9 });
            }
            return list;
        }

        public static Candidate FromBookmark(Bookmark b, IList<string> genres)
        {
            var (name, cultivar) = SplitName(b.Title);
            var score = Catalog.PlantScore(b.Title) - (NotPlant(b.Title) ? 3 : 0);
            return new Candidate
            {
                Name = name, Cultivar = cultivar, Genre = Catalog.GuessGenre(b.Title, genres), Original = b.Title,
                Source = "ブックマーク", SourceDetail = b.Title, Url = b.Url, Shop = ShopFromUrl(b.Url),
                Date = b.Added == default ? "" : b.Added.ToString("yyyy-MM-dd"), Score = score, Checked = score >= 2,
            };
        }

        public static string ShopFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            try
            {
                var host = new Uri(url).Host.ToLowerInvariant();
                if (host.Contains("rakuten")) return "楽天市場";
                if (host.Contains("amazon")) return "Amazon";
                if (host.Contains("yahoo")) return "Yahoo!ショッピング";
                if (host.Contains("mercari")) return "メルカリ";
                return host.StartsWith("www.") ? host.Substring(4) : host;
            }
            catch { return ""; }
        }

        /// <summary>商品タグの文字（OCR の結果）から、植物名らしい行を並べる（よさそうな順）</summary>
        public static List<string> TagLines(string ocrText)
        {
            var lines = (ocrText ?? "").Replace("\r", "").Split('\n')
                .Select(l => JoinCjk(l.Normalize(System.Text.NormalizationForm.FormKC)).Trim())
                .Where(l => l.Length >= 2 && !Regex.IsMatch(l, @"^[\d\s\W]+$"))
                .Distinct().ToList();
            return lines.OrderByDescending(l => Catalog.PlantScore(l) * 10 + (Regex.IsMatch(l, @"[ァ-ヶー]{3,}") ? 5 : 0) - (SkipWords.Any(w => l.Contains(w)) ? 20 : 0) - Math.Max(0, l.Length - 25))
                .ToList();
        }

        /// <summary>OCR の結果にある日本語の文字の間の空白を詰める</summary>
        public static string JoinCjk(string s)
        {
            return Regex.Replace(s, @"(?<=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}ー・])\s+(?=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}ー・])", "");
        }

        /// <summary>同じ植物の候補をまとめる</summary>
        public static List<Candidate> Dedupe(IEnumerable<Candidate> items)
        {
            var seen = new Dictionary<string, Candidate>();
            var result = new List<Candidate>();
            foreach (var c in items)
            {
                var key = Catalog.Normalize(c.Name + c.Cultivar);
                if (key == "") continue;
                if (seen.TryGetValue(key, out var prev)) { if (c.Score > prev.Score) { prev.Score = c.Score; prev.Checked |= c.Checked; } continue; }
                seen[key] = c;
                result.Add(c);
            }
            return result;
        }
    }
}
