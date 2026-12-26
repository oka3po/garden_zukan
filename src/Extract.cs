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
        public string Note = "", Location = "";
        public string CatalogKey = "";  // 図鑑の項目（空なら名前から自動）
        public string Photo;          // 写真ファイル（商品タグの写真など）。登録するとギャラリーに入れる
        public DateTime? PhotoTaken; // その写真を撮った日時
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

        // 「 - 」の後ろがサイト名なら切る
        const string SiteWords = @"(Wikipedia|ウィキペディア|LOVEGREEN|ラブグリーン|GardenStory|ガーデンストーリー|趣味の園芸|NHK|みんなの花図鑑|花図鑑|植物図鑑|ヤサシイエンゲイ|やさしい園芸|BOTANICA|ボタニカ|HORTI|ホルティ|GreenSnap|グリーンスナップ|AGRI PICK|タキイ|サカタ|楽天ブログ|Yahoo!知恵袋|note|ブログ|Instagram|YouTube|PlantiaQ&A|Plantia|プランティア|garden-vision|おぎはら植物園|図鑑|通販|公式)";

        /// <summary>
        /// ブックマークの題名など、ウェブページの題名から植物名だけを残す
        /// （例: 「ガマズミ(ビバーナム)の育て方・栽培方法|植物図鑑|みんなの趣味の園芸(NHK出」→「ガマズミ(ビバーナム)」）
        /// </summary>
        public static string CleanPageTitle(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return s ?? "";
            var t = s.Trim();
            // 「|」「｜」で区切られていれば、最初の区切り（ページの題名）だけ
            var bar = t.IndexOfAny(new[] { '|', '｜' });
            if (bar > 0) t = t.Substring(0, bar).Trim();
            // 「 - サイト名」「 – サイト名」「 / サイト名」
            t = Regex.Replace(t, @"\s+[-–—/／]\s+.*" + SiteWords + @".*$", "", RegexOptions.IgnoreCase).Trim();
            t = Regex.Replace(t, @"\s*[-–—]\s*(Wikipedia|ウィキペディア)\s*$", "", RegexOptions.IgnoreCase).Trim();
            // 「〜の育て方・栽培方法」「〜とは？」「〜の花言葉」など
            t = Regex.Replace(t, @"\s*の\s*(育て方|育てかた|栽培方法|栽培|育成|管理方法|管理|お手入れ|手入れ|剪定方法|剪定|植え替え|植え付け|増やし方|殖やし方|挿し木|種類|品種一覧|品種|特徴|花言葉|基本情報|魅力|写真|画像|図鑑|通販|販売|苗|楽しみ方|育て方のコツ)([・、と&＆\s]|[!！?？]|$).*$", "").Trim();
            t = Regex.Replace(t, @"\s*(とは|について|って何|ってどんな)([\s!！?？。、].*|$)$", "").Trim();
            t = Regex.Replace(t, @"^(【[^】]*】|\[[^\]]*\])\s*", "").Trim();
            // 閉じていないかっこ（題名が途中で切れたもの）
            t = Regex.Replace(t, @"[(（][^)）]*$", "").Trim();
            t = t.Trim(' ', '　', '・', '-', '|', '｜', ':', '：', '~', '〜', '～');
            return t == "" ? s.Trim() : t;
        }

        /// <summary>登録済みの植物名・品種名に、ウェブページの題名の余計な文字が残っていれば整える。直した数を返す</summary>
        public static int FixNames(IEnumerable<Plant> plants)
        {
            var n = 0;
            foreach (var p in plants)
            {
                var name = CleanPageTitle(p.Name);
                var cultivar = string.IsNullOrEmpty(p.Cultivar) ? p.Cultivar : CleanPageTitle(p.Cultivar);
                if (name != p.Name || cultivar != p.Cultivar)
                {
                    if (!string.IsNullOrWhiteSpace(name)) p.Name = name;
                    p.Cultivar = cultivar ?? "";
                    n++;
                }
            }
            return n;
        }

        /// <summary>商品名から余計な飾りを取る（【送料無料】、[数量限定]、価格、ショップ名など）</summary>
        public static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = CleanPageTitle(s.Normalize(System.Text.NormalizationForm.FormKC));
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

        // 大きさ・苗の形などの言葉（植物名・品種名のどちらからも外す）
        const string SizeWords = @"\(?\s*(\d+(\.\d+)?\s*(号|寸|cm|センチ|L|リットル|mm|m)\s*(鉢|ポット|スリット鉢|ロング|ロングポット)?|樹高\s*[\d.~〜\-]+\s*(cm|m)?(前後|程度|位)?|\d+年生|大苗|新苗|中苗|開花株|開花苗|ポット苗|鉢植え|鉢苗|苗木|苗|1株|\d+株|\d+球|\d+本|\d+個|\d+鉢|\d+粒|セット|根巻き|株立ち?|単木|単幹|接ぎ木|挿し木|実生|プラ鉢|素焼き鉢|鉢|ポット)\s*\)?";

        // 品種名の前後に付きがちな説明の言葉
        static readonly string[] Descriptors =
        {
            "四季咲き性", "四季咲き", "一季咲き", "返り咲き", "繰り返し咲き", "二季咲き", "秋咲き", "春咲き", "冬咲き", "早咲き", "遅咲き",
            "極大輪", "大輪", "中大輪", "中輪", "小輪", "極小輪", "房咲き", "一重咲き", "半八重咲き", "八重咲き", "万重咲き", "カップ咲き", "ロゼット咲き", "剣弁高芯咲き",
            "強香", "中香", "微香", "芳香", "香りが良い", "良い香り", "香り",
            "新品種", "人気品種", "定番品種", "希少品種", "珍しい", "レア", "品種",
            "春苗", "秋苗", "冬苗", "国産", "輸入", "耐病性", "強健", "丈夫", "育てやすい", "初心者向け", "おすすめ",
            "常緑", "半常緑", "落葉", "耐寒性", "耐暑性", "宿根草", "多年草", "一年草", "花苗", "シンボルツリー", "庭木", "生垣", "グランドカバー", "グラウンドカバー",
        };

        // 品種名からは外すが、植物名としては残す言葉（系統・種類）
        static readonly string[] TypeWords =
        {
            "つるバラ", "ツルバラ", "つる性", "木立性", "木立バラ", "半つる性", "半つる", "シュラブローズ", "シュラブ", "イングリッシュローズ", "デビッドオースチン", "デビッド・オースチン", "オースチン",
            "オールドローズ", "ミニバラ", "フロリバンダ", "ハイブリッドティー", "ランブラー", "クライミング",
            "新枝咲き", "旧枝咲き", "新旧両枝咲き", "テキセンシス系", "インテグリフォリア系", "ビチセラ系", "ヴィチセラ系", "パテンス系", "フロリダ系", "モンタナ系", "アーマンディー系", "ジャックマニー系",
        };

        static string RemoveWords(string s, IEnumerable<string> words)
        {
            foreach (var w in words.OrderByDescending(x => x.Length))
            {
                // カタカナの言葉は、ほかのカタカナの言葉の一部なら消さない（グレビレア の「レア」など）
                var kana = Regex.IsMatch(w, @"^[ァ-ヶー・]+$");
                s = kana ? Regex.Replace(s, @"(?<![ァ-ヶー・])" + Regex.Escape(w) + @"(?![ァ-ヶー])", " ") : s.Replace(w, " ");
            }
            return s;
        }

        static string Tidy(string s)
        {
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '・', '/', '-', ',', '、', '。', '(', '（', ':', '：', '~', '〜', '|', '｜', '_', '+', '&');
            // 閉じかっこは、対になる開きかっこがないときだけ外す（「ガマズミ(ビバーナム)」は残す）
            while (s.EndsWith(")") || s.EndsWith("）"))
            {
                var open = s.Count(c => c == '(' || c == '（');
                var close = s.Count(c => c == ')' || c == '）');
                if (open >= close) break;
                s = s.Substring(0, s.Length - 1).TrimEnd();
            }
            return s;
        }

        /// <summary>
        /// 品種名から余計な文字を消して、品種名だけにする
        /// （例: 「'ピエール・ドゥ・ロンサール'(Pierre de Ronsard) 大苗 つるバラ 強香」→「ピエール・ドゥ・ロンサール」）
        /// </summary>
        public static string CleanCultivar(string cultivar, string plantName = "")
        {
            if (string.IsNullOrWhiteSpace(cultivar)) return "";
            var s = CleanTitle(cultivar);
            // かっこ書き（英名・説明）は外す。かっこの中にしか文字がなければ中身を使う
            var outside = Tidy(Regex.Replace(s, @"[(（][^()（）]*[)）]", " "));
            if (outside != "") s = outside;
            s = Regex.Replace(s, "[「」『』'‘’\"“”〈〉<>]", " ");
            s = Regex.Replace(s, SizeWords, " ", RegexOptions.IgnoreCase);
            s = RemoveWords(s, Descriptors);
            s = RemoveWords(s, TypeWords);
            s = Regex.Replace(s, @"(19|20)\d\d\s*年(産|春|秋|度)?", " ");
            // 植物名が入っていれば外す（例: クレマチス プリンセスダイアナ → プリンセスダイアナ）
            if (!string.IsNullOrEmpty(plantName))
            {
                var name = plantName.Trim();
                if (name.Length >= 2) s = s.Replace(name, " ");
            }
            var head = s.Trim().Split(' ');
            if (head.Length >= 2 && Catalog.Match(head[0]) is Catalog.Entry e && !Catalog.Normalize(string.Join("", head.Skip(1))).Contains(Catalog.Normalize(head[0])))
            {
                // 先頭が植物名（バラ・クレマチスなど）で、品種名の一部ではないとき
                var isCultivarItself = e.Aliases.Any(a => Catalog.Normalize(a) == Catalog.Normalize(head[0])) && e.Name.Split('（')[0] != head[0] && Catalog.Normalize(head[0]).Length > 4;
                if (!isCultivarItself) s = string.Join(" ", head.Skip(1));
            }
            s = Tidy(s);
            // 植物の種類の名前だけが残ったら、品種名はなし
            // 1 文字は「紅」「雅」のような漢字の品種名だけ残す
            if (s.Length == 0 || s.Length < 2 && !Regex.IsMatch(s, @"^\p{IsCJKUnifiedIdeographs}$")) return "";
            var ns = Catalog.Normalize(s);
            if (!string.IsNullOrEmpty(plantName))
            {
                // 植物名そのもの（またはその図鑑の項目名）なら品種名はなし。アジサイ「アナベル」のように別の項目名は品種名として残す
                var pe = Catalog.Match(plantName);
                if (ns == Catalog.Normalize(plantName) || pe != null && ns == Catalog.Normalize(pe.Name.Split('（')[0])) return "";
            }
            else if (Catalog.Entries.Any(x => Catalog.Normalize(x.Name.Split('（')[0]) == ns)) return "";
            if (Regex.IsMatch(s, @"^[\d\s.,]+$")) return "";
            return s.Length > 40 ? s.Substring(0, 40).Trim() : s;
        }

        /// <summary>商品名を「植物名」「品種名」に分ける（例: クレマチス プリンセスダイアナ 3号ポット → クレマチス / プリンセスダイアナ）</summary>
        public static (string name, string cultivar) SplitName(string title)
        {
            var s = CleanTitle(title);
            // 品種名が「」や''で書かれている
            var q = Regex.Match(s, @"[「『'‘""“](?<c>[^」』'’""”]{2,30})[」』'’""”]");
            string cultivar = q.Success ? q.Groups["c"].Value.Trim() : "";
            if (q.Success) s = (s.Substring(0, q.Index) + " " + s.Substring(q.Index + q.Length)).Trim();
            // 大きさ・形・説明の言葉は名前から外す
            s = Regex.Replace(s, SizeWords, " ", RegexOptions.IgnoreCase);
            s = RemoveWords(s, Descriptors);
            s = Regex.Replace(s, @"[(（][A-Za-z0-9 .,'&\-]*[)）]", " ");   // 英名のかっこ書き
            s = Regex.Replace(s, @"[()（）]\s*[()（）]", " ");
            s = Tidy(s);
            if (s.Length == 0) return (Tidy(CleanTitle(title)), CleanCultivar(cultivar));
            // 先頭の言葉が図鑑の植物名なら、残りを品種名にする（例: バラ アイスバーグ、アジサイ アナベル）
            if (cultivar == "")
            {
                var parts = s.Split(' ');
                if (parts.Length >= 2 && Catalog.Match(parts[0]) != null)
                    return (parts[0], CleanCultivar(string.Join(" ", parts.Skip(1)), parts[0]));
            }
            if (s.Length > 40) s = s.Substring(0, 40).Trim();
            return (s, CleanCultivar(cultivar, s));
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

        // リストの見出しの名前 → 列の役割
        static readonly (string role, string[] names)[] ListColumns =
        {
            ("name", new[] { "植物名", "名前", "植物", "商品名", "name" }),
            ("cultivar", new[] { "品種名", "品種", "cultivar" }),
            ("genre", new[] { "ジャンル", "分類", "genre" }),
            ("date", new[] { "購入日", "日付", "注文日", "date" }),
            ("shop", new[] { "お店", "店", "ショップ", "購入先", "購入店", "shop" }),
            ("price", new[] { "価格", "金額", "値段", "price" }),
            ("url", new[] { "url", "購入ページ", "リンク" }),
            ("note", new[] { "メモ", "備考", "note" }),
            ("location", new[] { "場所", "植えている場所", "location" }),
            ("source", new[] { "取り込み元", "出どころ", "source" }),
            ("detail", new[] { "メールの件名", "件名", "subject" }),
        };

        static string[] SplitCols(string line) => line.Contains('\t') ? line.Split('\t') : Regex.Split(line, @"\s*[,，]\s*");

        /// <summary>
        /// 改行区切りのリスト（1 行に 1 つ）。次の形を読める:
        /// ・商品名だけ（植物名と品種名に分ける）
        /// ・「名前, ジャンル」「名前&lt;TAB&gt;ジャンル&lt;TAB&gt;品種」
        /// ・1 行目が見出しの表（植物名・品種名・ジャンル・購入日・お店・価格・URL・メモ・場所・取り込み元・件名。タブかカンマ区切り）
        /// </summary>
        public static List<Candidate> FromList(string text, IList<string> genres, string defaultGenre)
        {
            var list = new List<Candidate>();
            var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            if (lines.Count == 0) return list;
            // 見出しの行があるか
            Dictionary<string, int> map = null;
            var headCols = SplitCols(lines[0]).Select(c => c.Trim().Trim('"').ToLowerInvariant()).ToArray();
            foreach (var (role, names) in ListColumns)
            {
                var i = Array.FindIndex(headCols, c => names.Contains(c));
                if (i >= 0) { map = map ?? new Dictionary<string, int>(); map[role] = i; }
            }
            if (map != null && map.ContainsKey("name")) lines.RemoveAt(0); else map = null;

            foreach (var line in lines)
            {
                var cols = SplitCols(line).Select(c => c.Trim().Trim('"').Trim()).ToArray();
                string Col(string role) => map != null && map.TryGetValue(role, out var i) && i < cols.Length ? cols[i] : "";
                var c = new Candidate { Original = line, Source = "リスト", Checked = true, Score = 9 };
                if (map != null)
                {
                    var rawName = Col("name");
                    var rawCultivar = Col("cultivar");
                    var (name, cultivar) = SplitName(rawCultivar == "" ? rawName : rawName);
                    if (rawCultivar != "")
                    {
                        // 品種名の列があれば、植物名の列はそのまま（大きさなどの言葉だけ外す）を使う
                        name = Tidy(RemoveWords(Regex.Replace(CleanTitle(rawName), SizeWords, " ", RegexOptions.IgnoreCase), Descriptors));
                        if (name == "") name = rawName;
                        cultivar = CleanCultivar(rawCultivar, name);
                    }
                    c.Name = name;
                    c.Cultivar = cultivar;
                    var g = Col("genre");
                    c.Genre = genres.Contains(g) ? g : !string.IsNullOrEmpty(defaultGenre) ? defaultGenre : Catalog.GuessGenre(rawName + " " + rawCultivar, genres);
                    c.Date = NormalizeDate(Col("date"));
                    c.Shop = Col("shop");
                    c.Price = Col("price");
                    c.Url = Col("url");
                    c.Note = Col("note");
                    c.Location = Col("location");
                    c.SourceDetail = Col("detail");
                    var src = Col("source");
                    if (new[] { "メール", "ブックマーク", "商品タグ", "手動", "リスト" }.Contains(src)) c.Source = src;
                }
                else
                {
                    var title = cols[0];
                    c.Genre = cols.Length > 1 && genres.Contains(cols[1]) ? cols[1]
                        : !string.IsNullOrEmpty(defaultGenre) ? defaultGenre : Catalog.GuessGenre(title, genres);
                    (c.Name, c.Cultivar) = SplitName(title);
                    if (cols.Length > 2 && cols[2] != "") c.Cultivar = CleanCultivar(cols[2], c.Name);
                }
                if (c.Name != "") list.Add(c);
            }
            return list;
        }

        // ------------------------------------------------------------ 話して登録

        /// <summary>
        /// 話した（または打った）文を植物ごとに分ける。
        /// 「アジサイのアナベルとバラのアイスバーグ、それからミモザを登録して」→ 「アジサイ アナベル」「バラ アイスバーグ」「ミモザ」
        /// </summary>
        public static List<string> SplitSpoken(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            var s = text.Normalize(NormalizationForm.FormKC);
            // 言いよどみ・頼む言葉・区切りの言葉
            s = Regex.Replace(s, @"(えーっと|えーと|えっと|ええと|えー|あのー|うーん|うんと)", "、");
            s = Regex.Replace(s, @"[をもは]?\s*(登録|追加|入れ|いれ)(して|する|したい|しといて|しておいて|お願い|て)?(ください|下さい|ほしい|欲しい|ね|くれる|もらえる|します|お願いします)?[。.!！?？]?", "、");
            s = Regex.Replace(s, @"(お願いします|お願い|ください|下さい|ですね|でした|です)", "、");
            s = Regex.Replace(s, @"(それから|それと|あとは|そして|さらに|および|及び|ならびに|または|あるいは|あと)", "、");
            // 数（2 株、3 つ、1 鉢…）
            s = Regex.Replace(s, @"(\d+|[一二三四五六七八九十]|ひと|ふた|みっ|よっ)\s*(つ|株|鉢|本|個|ポット|苗|球)", " ");
            s = Regex.Replace(s, @"品種(名)?\s*(は|が|の)?", " ");
            // 「アジサイのアナベル」の「の」は植物名と品種名の区切り
            s = Regex.Replace(s, @"(?<=[^\p{IsHiragana}\s、])の(?=[^\p{IsHiragana}\s、])", " ");
            foreach (var part in Regex.Split(s, @"[、,，。\.\n\r;；/／]+"))
            {
                var partStart = list.Count;
                // 「と」「や」で分ける。ひらがな同士の間（ほととぎす など）や、1 文字になるところでは分けない
                var tok = Regex.Split(part, "([とや])");
                var cur = tok[0];
                for (var i = 1; i + 1 < tok.Length; i += 2)
                {
                    var next = tok[i + 1];
                    var l = cur.TrimEnd(); var r = next.TrimStart();
                    var kanaBoth = l.Length > 0 && r.Length > 0 && IsHira(l[l.Length - 1]) && IsHira(r[0]);
                    var split = l.Trim().Length >= 2 && r.Trim().Length >= 2
                        && (!kanaBoth || Catalog.Match(l) != null || Catalog.Match(r) != null || l.Trim().Length >= 3 && r.Trim().Length >= 3);
                    if (split) { AddSpoken(list, cur); cur = next; }
                    else cur += tok[i] + next;
                }
                AddSpoken(list, cur);
                // 「バラ、ジュビレ・デュ・プリンス・ドゥ・モナコ」: 「、」の前が植物名だけで、後ろが同じ植物の品種名なら 1 つにする（「と」では分けたまま）
                if (partStart > 0 && list.Count > partStart && TryJoin(list[partStart - 1], list[partStart]) is string joined)
                {
                    list[partStart - 1] = joined;
                    list.RemoveAt(partStart);
                }
            }
            return list;
        }

        static string TryJoin(string a, string b)
        {
            if (a.Contains(" ") || b.Contains(" ") || !IsTerm(a) || IsTerm(b)) return null;
            var ea = Catalog.Match(a);
            return ea != null && ea == Catalog.Match(b) ? a + " " + b : null;
        }

        /// <summary>図鑑の名前・別名そのもの（アジサイ・バラ・アナベルなど）か</summary>
        static bool IsTerm(string word)
        {
            var e = Catalog.Match(word);
            return e != null && IsPlantNameWord(word);
        }

        static bool IsHira(char c) => c >= 'ぁ' && c <= 'ゖ';

        static void AddSpoken(List<string> list, string piece)
        {
            var t = Regex.Replace(piece, @"\s+", " ").Trim();
            // 終わりの「を」「も」「は」など
            t = Regex.Replace(t, @"(?<=[^\p{IsHiragana}])[をもはがねとや]$", "").Trim();
            t = t.Trim('「', '」', '"', '\'', ' ', '・');
            // 「オリーブの木」「トマトの苗」の「木」「苗」は名前ではない
            var d = Regex.Replace(t, @"\s*(苗木|苗|木|鉢植え|寄せ植え|鉢|株|ポット苗|ポット)$", "").Trim();
            if (d.Length >= 2) t = d;
            if (t.Length < 2) return;
            // 区切りなしで続けて言った「アジサイ アナベル バラ アイスバーグ」: 別の植物の名前が来たら分ける
            var words = t.Split(' ');
            var cur = new List<string> { words[0] };
            for (var i = 1; i < words.Length; i++)
            {
                var w = words[i];
                var split = false;
                if (IsPlantNameWord(w))
                {
                    var joined = string.Join("", cur) + w;
                    var sameAsJoined = Catalog.Match(joined) is Catalog.Entry je && je.HasTerm(Catalog.Normalize(joined));
                    var curEntry = Catalog.Match(string.Join(" ", cur));
                    var wEntry = Catalog.Match(w);
                    split = !sameAsJoined && (cur.Count >= 2 || curEntry != null && wEntry != null && curEntry != wEntry);
                }
                if (split) { list.Add(string.Join(" ", cur)); cur = new List<string>(); }
                cur.Add(w);
            }
            list.Add(string.Join(" ", cur));
        }

        /// <summary>植物の名前（属・種）を表す言葉か（アジサイ・バラ・オリーブなど。アイスバーグのような品種名だけの別名は除く）</summary>
        static bool IsPlantNameWord(string w)
        {
            var n = Catalog.Normalize(w);
            if (n.Length < 2) return false;
            foreach (var e in Catalog.Entries)
            {
                if (!e.HasTerm(n)) continue;
                var name = Catalog.Normalize(Regex.Replace(e.Name, @"（.*?）|\(.*?\)", ""));
                if (name == n || name.EndsWith(n) || name.StartsWith(n)) return true;
            }
            return Catalog.Entries.Any(e => Catalog.Normalize(Regex.Replace(e.Name, @"（.*?）|\(.*?\)", "")) == n);
        }

        /// <summary>話した文から、登録する植物の候補を作る（植物名・品種名・ジャンルは自動）</summary>
        public static List<Candidate> FromSpoken(string text, IList<string> genres)
        {
            var list = new List<Candidate>();
            foreach (var piece in SplitSpoken(text))
            {
                var (name, cultivar) = SplitName(piece);
                // 「アジサイアナベル」のように続けて言ったとき
                if (cultivar == "" && !name.Contains(" "))
                {
                    var k = Catalog.NamePrefix(name);
                    if (k > 0) { cultivar = CleanCultivar(name.Substring(k).Trim(), name.Substring(0, k)); name = name.Substring(0, k); }
                }
                if (name == "") continue;
                list.Add(new Candidate
                {
                    Name = name, Cultivar = cultivar, Original = piece, Source = "手動", SourceDetail = "話して登録", Checked = true, Score = 9,
                    Genre = Catalog.GuessGenre(name + " " + cultivar, genres),
                });
            }
            return list;
        }

        static string NormalizeDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = s.Normalize(System.Text.NormalizationForm.FormKC);
            var m = Regex.Match(s, @"(\d{4})\s*[-/年.]\s*(\d{1,2})\s*[-/月.]\s*(\d{1,2})");
            return m.Success ? int.Parse(m.Groups[1].Value).ToString("0000") + "-" + int.Parse(m.Groups[2].Value).ToString("00") + "-" + int.Parse(m.Groups[3].Value).ToString("00") : s;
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

        /// <summary>商品タグから読んだ植物名・品種名と、文字の行（よさそうな順）</summary>
        public class TagText
        {
            public string Name = "", Cultivar = "";
            public List<string> Lines = new List<string>();
        }

        /// <summary>
        /// 商品タグ 1 枚の文字から、植物名と品種名を決める。
        /// タグは「クレマチス」「プリンセス ダイアナ」のように行が分かれていることが多いので、ほかの行からも品種名を探す
        /// </summary>
        public static TagText FromTag(string ocrText, IList<string> genres)
        {
            var tag = new TagText { Lines = TagLines(ocrText).Where(l => l.Length <= 40 && Regex.IsMatch(l, @"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}A-Za-z]{2,}")).Take(12).ToList() };
            if (tag.Lines.Count == 0) return tag;
            var usable = tag.Lines.Where(l => !SkipWords.Any(w => l.Contains(w))).ToList();
            // 植物名だけの行があれば、それを植物名にする
            var plain = usable.FirstOrDefault(IsPlantName);
            foreach (var l in usable)
            {
                var (n, c) = SplitName(l);
                // 「クリスマスローズニゲル」のように続いているとき（残りがカタカナの品種名らしいときだけ）
                if (c == "" && Catalog.NamePrefix(n) is int k && k > 0 && Regex.IsMatch(n.Substring(k), @"^[ァ-ヶー・\s]{3,24}$")) { c = CleanCultivar(n.Substring(k), n.Substring(0, k)); n = n.Substring(0, k); }
                if (c != "" && Catalog.Match(n) != null && n.Length <= 20) { tag.Name = n; tag.Cultivar = c; return tag; }
            }
            var known = CultivarSearch.InLines(usable, plain);
            if (known != null) { tag.Name = plain ?? known.Value.name; tag.Cultivar = known.Value.cultivar; return tag; }
            if (plain != null)
            {
                tag.Name = plain;
                // 知らない品種: 植物名のすぐ次の行がカタカナだけなら品種名とみなす
                var order = (ocrText ?? "").Replace("\r", "").Split('\n').Select(l => JoinCjk(l.Normalize(NormalizationForm.FormKC)).Trim()).Where(l => l != "").ToList();
                var next = order.SkipWhile(l => l != plain).Skip(1).FirstOrDefault() ?? "";
                if (Regex.IsMatch(next, @"^[ァ-ヶー・\s]{3,24}$") && Catalog.Match(next) == null && usable.Contains(next)) tag.Cultivar = CleanCultivar(next, plain);
                return tag;
            }
            var first = usable.FirstOrDefault(l => Catalog.PlantScore(l) >= 3);
            if (first != null) (tag.Name, tag.Cultivar) = SplitName(first);
            return tag;
        }

        /// <summary>タグの行を選んだとき、植物名と品種名をどうするか（now: 今入っている植物名）</summary>
        public static (string name, string cultivar) PickLine(string line, string now, IList<string> genres)
        {
            var t = FromTag(line, genres);
            if (t.Cultivar != "" || t.Name != "" && IsPlantName(t.Name)) return (t.Name, t.Cultivar);
            var (name, cultivar) = SplitName(line);
            // 植物名が分かっていれば、選んだ行は品種名
            return cultivar == "" && !string.IsNullOrEmpty(now) && IsPlantName(now) ? (now, name) : (name, cultivar);
        }

        /// <summary>「クレマチス」「アジサイ」のような植物名そのものか（品種名は含まない）</summary>
        public static bool IsPlantName(string s) => IsPlantNameWord(s);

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
