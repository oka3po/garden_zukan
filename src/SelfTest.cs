using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GardenZukan
{
    /// <summary>取り込みの読み取りなどの確かめ（GardenZukan.exe --selftest）</summary>
    public static class SelfTest
    {
        static int failed;

        static void Eq(string label, object expected, object actual)
        {
            var ok = Equals(Convert.ToString(expected), Convert.ToString(actual));
            if (!ok) failed++;
            Console.WriteLine((ok ? "OK   " : "NG   ") + label + (ok ? "" : "  期待: " + expected + "  実際: " + actual));
        }

        public static int Run()
        {
            var genres = Settings.DefaultGenres.ToList();
            Eq("図鑑の件数 > 100", true, Catalog.Entries.Count > 100);
            Eq("ジャンルの育て方", genres.Count, genres.Count(g => Catalog.Care.ContainsKey(g)));
            Eq("図鑑のジャンルは既定のジャンル", 0, Catalog.Entries.Count(e => !genres.Contains(e.Genre)));
            Eq("キーの重複なし", Catalog.Entries.Count, Catalog.Entries.Select(e => e.Key).Distinct().Count());
            Eq("全項目に耐暑性", 0, Catalog.Entries.Count(e => e.Heat < 1 || e.Heat > 5));
            Eq("全項目に耐寒温度", 0, Catalog.Entries.Count(e => !e.Cold.HasValue));

            Eq("照合: クレマチス プリンセスダイアナ", "clematis_texensis", Catalog.Match("クレマチス プリンセスダイアナ")?.Key);
            Eq("照合: ピエール・ドゥ・ロンサール", "climbrose", Catalog.Match("つるバラ ピエール・ドゥ・ロンサール 大苗")?.Key);
            Eq("照合: つる + アイスバーグ", "climbrose", Catalog.Match("つるバラ アイスバーグ")?.Key);
            Eq("照合: グラハムトーマス", "shrubrose", Catalog.Match("イングリッシュローズ グラハム・トーマス")?.Key);
            Eq("照合: ひらがな", "olive", Catalog.Match("おりーぶ ルッカ")?.Key);
            Eq("照合: 全角英数", "eucalyptus", Catalog.Match("ユーカリ　グニー　１０．５ｃｍポット")?.Key);
            Eq("照合: なし", null, Catalog.Match("園芸用支柱 150cm"));
            Eq("ジャンル推測: 図鑑なし", "オージープランツ", Catalog.GuessGenre("ドリアンドラ 苗", genres));
            Eq("ジャンル推測: 果樹", "果樹", Catalog.GuessGenre("ザクロ 苗木", genres));

            var (n1, c1) = Extract.SplitName("【送料無料】クレマチス 'プリンセス・ダイアナ' 3号ポット苗 ★数量限定★");
            Eq("品種の分離 名前", "クレマチス", n1);
            Eq("品種の分離 品種", "プリンセス・ダイアナ", c1);
            var (n2, c2) = Extract.SplitName("バラ アイスバーグ 大苗 6号鉢");
            Eq("品種の分離2 名前", "バラ", n2);
            Eq("品種の分離2 品種", "アイスバーグ", c2);
            var (n3, _) = Extract.SplitName("【楽天市場】グレビレア ムーンライト 5号 樹高50cm：花ひろばオンライン");
            var (n4, c4) = Extract.SplitName("アジサイ アナベル");
            Eq("先頭が図鑑の植物名", "アジサイ/アナベル", n4 + "/" + c4);
            Eq("ショップ名を外す", true, n3.StartsWith("グレビレア"));

            // 品種名だけにする
            Eq("品種: 英名・苗・香り", "ピエール・ドゥ・ロンサール", Extract.CleanCultivar("'ピエール・ドゥ・ロンサール'(Pierre de Ronsard) 大苗 つるバラ 強香", "つるバラ"));
            Eq("品種: 植物名と号数", "プリンセスダイアナ", Extract.CleanCultivar("クレマチス プリンセスダイアナ 3.5号ポット", "クレマチス"));
            Eq("品種: 飾りと系統", "ボスコベル", Extract.CleanCultivar("【送料無料】イングリッシュローズ ボスコベル 四季咲き 6号鉢 2025年春苗"));
            Eq("品種: 樹高", "ムーンライト", Extract.CleanCultivar("ムーンライト 樹高50cm前後"));
            Eq("品種: 何も残らない", "", Extract.CleanCultivar("大苗 6号鉢"));
            Eq("品種: そのまま", "ジャクリーヌ・デュ・プレ", Extract.CleanCultivar("ジャクリーヌ・デュ・プレ"));
            var (n5, c5) = Extract.SplitName("バラ 苗 ジュビレ・デュ・プリンス・ドゥ・モナコ 四季咲き 大輪 新苗 4号");
            Eq("商品名から品種", "バラ/ジュビレ・デュ・プリンス・ドゥ・モナコ", n5 + "/" + c5);

            // 見出し付きのリスト（Claude が作るリスト）
            var tsv = "植物名\t品種名\tジャンル\t購入日\tお店\t価格\tURL\tメモ\t取り込み元\n" +
                      "クレマチス\t'エトワール・バイオレット' 3号ポット\t\t2025/4/12\t花ひろば\t1,650円\t\t\tメール\n" +
                      "ユーカリ 苗\tグニー 5号鉢\tオージープランツ\t2024年11月3日\tグリーンショップ\t2,200円\thttps://example.com/g\t玄関の横\tメール\n";
            var hl = Extract.FromList(tsv, genres, null);
            Eq("表の件数", 2, hl.Count);
            Eq("表 1 品種", "エトワール・バイオレット", hl[0].Cultivar);
            Eq("表 1 ジャンル（自動）", "クレマチス", hl[0].Genre);
            Eq("表 1 日付", "2025-04-12", hl[0].Date);
            Eq("表 1 取り込み元", "メール", hl[0].Source);
            Eq("表 2 名前", "ユーカリ", hl[1].Name);
            Eq("表 2 品種", "グニー", hl[1].Cultivar);
            Eq("表 2 日付", "2024-11-03", hl[1].Date);
            Eq("表 2 メモ", "玄関の横", hl[1].Note);
            var csv = Extract.FromList("植物名,品種名,お店\nアジサイ,アナベル 5号,楽天\n", genres, null);
            Eq("CSV の表", "アジサイ/アナベル/楽天", csv[0].Name + "/" + csv[0].Cultivar + "/" + csv[0].Shop);

            Eq("漢字 1 文字の品種名", "紅", Extract.CleanCultivar("紅", "ヤマアジサイ"));
            Eq("1 文字のかなは品種名にしない", "", Extract.CleanCultivar("ー", "バラ"));
            // 購入ページの代表画像
            var bu = new Uri("https://item.rakuten.co.jp/ogis/217c/");
            Eq("og:image", "https://thumbnail.image.rakuten.co.jp/a/b.jpg", Images.PageImage("<head><meta content=\"https://thumbnail.image.rakuten.co.jp/a/b.jpg\" property=\"og:image\"></head>", bu));
            Eq("og:image（相対）", "https://item.rakuten.co.jp/img/x.png", Images.PageImage("<meta property='og:image' content='/img/x.png'>", bu));
            Eq("twitter:image", "https://example.com/t.jpg", Images.PageImage("<meta name=\"twitter:image\" content=\"//example.com/t.jpg\">", bu));
            Eq("画像なし", null, Images.PageImage("<meta property=\"og:title\" content=\"x\">", bu));
            var rel = typeof(Images).GetMethod("Related", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Eq("検索結果: 広すぎる項目は使わない", false, rel.Invoke(null, new object[] { "イネ科", "ペニセタム" }));
            Eq("検索結果: 名前を含む項目は使う", true, rel.Invoke(null, new object[] { "キンギョソウ", "宿根キンギョソウ" }));
            // 写真の撮影年月・調べるサイト
            Eq("写真の撮影日", "2025-06-03", Store.PhotoDate("abc/20250603_101500.jpg").ToString("yyyy-MM-dd"));
            Eq("写真の撮影日（連番）", "2024-11", Store.PhotoDate("abc/20241130_235959_2.png").ToString("yyyy-MM"));
            Eq("年月の見出し", "2025年6月", DetailView.MonthTitle(new DateTime(2025, 6, 3)));
            var rp = new Plant { Name = "バラ", Cultivar = "ムーンライト" };
            Eq("サイトの URL", "https://example.com/s?k=%E3%83%90%E3%83%A9%20%E3%83%A0%E3%83%BC%E3%83%B3%E3%83%A9%E3%82%A4%E3%83%88",
                new RefSite("例", "https://example.com/s?k={q}").For(rp));
            Eq("サイトの URL（品種名）", "https://example.com/%E3%83%A0%E3%83%BC%E3%83%B3%E3%83%A9%E3%82%A4%E3%83%88", new RefSite("例", "example.com/{cultivar}").For(rp));
            Eq("最初のサイトにおぎはら植物園", true, RefSite.Defaults().Any(x => x.Name == "おぎはら植物園"));

            Eq("月: 5,6,10,11", "5〜6月、10〜11月", Catalog.Months(new[] { 5, 6, 10, 11 }));
            Eq("月: 年をまたぐ", "11〜3月", Catalog.Months(new[] { 11, 12, 1, 2, 3 }));
            Eq("月: 1つ", "4月", Catalog.Months(new[] { 4 }));
            Eq("耐寒の段階", "強い（-15℃）", Catalog.ColdLabel(-15));

            // メール（ISO-2022-JP の件名 + quoted-printable の本文）
            var raw = "From: =?ISO-2022-JP?B?GyRCMlZJRBsoQg==?= <shop@example.com>\r\n" +
                      "Subject: =?UTF-8?B?44GU5rOo5paH44Gu56K66KqN?=\r\n" +
                      "Date: Sat, 12 Apr 2025 10:00:00 +0900\r\n" +
                      "Content-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n" +
                      QP("ご注文ありがとうございます。\n[商品] クレマチス 'エトワール・バイオレット' 3号ポット 1,650円\n[商品] 園芸用土 14L 980円\n送料 800円\n合計 3,430円\n");
            var m = Mime.Parse(Encoding.ASCII.GetBytes(raw));
            Eq("メールの件名", "ご注文の確認", m.Subject);
            Eq("メールの差出人", "花苗", m.FromName);
            var cands = Extract.FromMail(m, genres);
            Eq("メールの候補数", 1, cands.Count);
            Eq("メールの候補 名前", "クレマチス", cands.FirstOrDefault()?.Name);
            Eq("メールの候補 品種", "エトワール・バイオレット", cands.FirstOrDefault()?.Cultivar);
            Eq("メールの候補 価格", "1,650円", cands.FirstOrDefault()?.Price);
            Eq("メールの候補 日付", "2025-04-12", cands.FirstOrDefault()?.Date);

            // HTML の本文
            var html = "Content-Type: multipart/alternative; boundary=\"b1\"\r\n\r\n--b1\r\nContent-Type: text/html; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n" +
                       Convert.ToBase64String(Encoding.UTF8.GetBytes("<table><tr><td>商品名</td><td>ユーカリ グニー 5号鉢</td></tr><tr><td>合計</td><td>3,000円</td></tr></table>")) + "\r\n--b1--\r\n";
            var hc = Extract.FromMail(Mime.Parse(Encoding.ASCII.GetBytes(html)), genres);
            Eq("HTML メールの候補", "ユーカリ グニー", hc.Count > 0 ? (hc[0].Name + " " + hc[0].Cultivar).Trim() : "");

            // リスト
            var list = Extract.FromList("オリーブ ネバディロブランコ\nアジサイ, 樹木\nダリア\t球根\t黒蝶\n", genres, null);
            Eq("リストの件数", 3, list.Count);
            Eq("リスト ジャンル指定", "樹木", list[1].Genre);
            Eq("リスト 品種の列", "黒蝶", list[2].Cultivar);

            // ブックマーク（HTML 書き出し）
            var bmHtml = "<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<DL><p>\n<DT><H3>ガーデン</H3>\n<DL><p>\n<DT><A HREF=\"https://item.rakuten.co.jp/x/1\" ADD_DATE=\"1700000000\">【楽天市場】ジューンベリー 苗木 樹高1.2m：グリーンショップ</A>\n</DL><p>\n<DT><A HREF=\"https://example.com\">ニュース</A>\n</DL><p>";
            var tmp = System.IO.Path.GetTempFileName();
            System.IO.File.WriteAllText(tmp, bmHtml);
            var root = Bookmarks.Load(tmp);
            Eq("ブックマーク 全件", 2, root.TotalCount);
            var bm = root.All().First(b => b.Title.Contains("ジューンベリー"));
            var bc = Extract.FromBookmark(bm, genres);
            Eq("ブックマーク 名前", "ジューンベリー", bc.Name);
            Eq("ブックマーク お店", "楽天市場", bc.Shop);
            Eq("ブックマーク ジャンル", "樹木", bc.Genre);

            Eq("OCR の空白を詰める", "クリスマスローズ 3.5号", Extract.JoinCjk("ク リ ス マ ス ロ ー ズ 3.5号"));
            Eq("タグの行選び", "クリスマスローズニゲル", Extract.TagLines("価格 498円\nクリスマスローズ ニゲル\n日当たり: 半日陰\nJAN 4900000000000")[0]);

            Console.WriteLine(failed == 0 ? "すべて OK" : failed + " 件 NG");
            return failed == 0 ? 0 : 1;
        }

        static string QP(string s)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(s.Replace("\n", "\r\n")))
                sb.Append(b >= 33 && b <= 126 && b != '=' || b == '\r' || b == '\n' || b == ' ' ? ((char)b).ToString() : "=" + b.ToString("X2"));
            return sb.ToString();
        }
    }
}
