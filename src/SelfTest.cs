using System.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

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
            Eq("照合: ガイラルディア", "gaillardia", Catalog.Match("ガイラルディア グレープ センセーション")?.Key);
            Eq("照合: ミューレンベルギア", "muhlenbergia", Catalog.Match("ミューレンベルギア ホワイト クラウド")?.Key);
            Eq("照合: ロドデンドロン → シャクナゲ", "rhododendron", Catalog.Match("ロドデンドロン カッパーエバー")?.Key);
            Eq("照合: ビバーナム", "viburnum", Catalog.Match("ビバーナム シナモミフォリウム")?.Key);
            Eq("照合: 宿根キンギョソウ", "snapdragon", Catalog.Match("宿根キンギョソウ ブラック プリンス")?.Key);
            {
                string Spoken(string t) => string.Join(" / ", Extract.FromSpoken(t, new[] { "バラ", "樹木", "宿根草", "その他" }).Select(c => c.Name + (c.Cultivar != "" ? "=" + c.Cultivar : "")));
                Eq("話して登録: 3 つ", "アジサイ=アナベル / バラ=アイスバーグ / ミモザ", Spoken("アジサイのアナベルとバラのアイスバーグと、それからミモザ"));
                Eq("話して登録: 頼む言葉・数・それから", "クレマチス=プリンセスダイアナ / ローズマリー", Spoken("えーと、クレマチスのプリンセスダイアナ、それからローズマリーを2株登録してください。"));
                Eq("話して登録: ひらがなの名前は切らない", "ほととぎす / つつじ / さつき", Spoken("ほととぎすとつつじとさつき"));
                Eq("話して登録: 続けて言った品種", "アジサイ=アナベル", Spoken("アジサイアナベル"));
                Eq("話して登録: ローズマリーは分けない", "ローズマリー", Spoken("ローズマリー"));
                Eq("話して登録: 空", "", Spoken("登録して"));
                Eq("話して登録: 区切りなしで続けて言う", "アジサイ=アナベル / バラ=アイスバーグ", Spoken("アジサイ アナベル バラ アイスバーグ"));
                Eq("話して登録: 「の木」「の苗」は外す", "シマトネリコ / オリーブ", Spoken("シマトネリコと、オリーブの木"));
                Eq("話して登録: 「、」のあとの品種名", "バラ=ジュビレ・デュ・プリンス・ドゥ・モナコ", Spoken("バラ、ジュビレ・デュ・プリンス・ドゥ・モナコ"));
                Eq("話して登録: 「と」で並べた野菜は別々", "トマト / ナス / キュウリ", Spoken("トマトとナスとキュウリの苗"));
                Eq("スマホ: 家のネットワーク 192.168", true, PhoneServer.IsHomeNetwork(System.Net.IPAddress.Parse("192.168.1.5")));
                Eq("スマホ: Tailscale", true, PhoneServer.IsHomeNetwork(System.Net.IPAddress.Parse("100.101.2.3")));
                Eq("スマホ: 外のアドレスは断る", false, PhoneServer.IsHomeNetwork(System.Net.IPAddress.Parse("8.8.8.8")));
                Eq("スマホ: 合言葉は 12 文字", 12, PhoneServer.NewToken().Length);
                Eq("QR: 型番 3（29 マス）", 29, Qr.Encode("http://192.168.1.23:8765/abcdefghijkm").GetLength(0));
                Eq("QR: 長すぎるときは作らない", true, Qr.Encode(new string('x', 200)) == null);
            }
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

            // ウェブページの題名から植物名
            Eq("題名: 趣味の園芸", "ガマズミ(ビバーナム)", Extract.CleanPageTitle("ガマズミ(ビバーナム)の育て方・栽培方法|植物図鑑|みんなの趣味の園芸(NHK出"));
            Eq("題名: 取り込みでも", "ガマズミ(ビバーナム)", Extract.SplitName("ガマズミ(ビバーナム)の育て方・栽培方法|植物図鑑|みんなの趣味の園芸(NHK出").name);
            Eq("題名: Wikipedia", "ガマズミ", Extract.CleanPageTitle("ガマズミ - Wikipedia"));
            Eq("題名: とは", "ユーフォルビア", Extract.CleanPageTitle("ユーフォルビアとは？育て方や種類を解説 - LOVEGREEN(ラブグリーン)"));
            Eq("題名: 花言葉", "シュウメイギク", Extract.CleanPageTitle("シュウメイギクの花言葉｜種類、特徴、色別の花言葉 - GreenSnap"));
            Eq("題名: そのまま", "アジサイ(アナベル)", Extract.CleanPageTitle("アジサイ(アナベル)"));
            Eq("題名: の が入った名前は残す", "ノの字の木", Extract.CleanPageTitle("ノの字の木"));
            var junk = new Plant { Name = "ガマズミ(ビバーナム)の育て方・栽培方法|植物図鑑|みんなの趣味の園芸(NHK出" };
            Eq("題名: 登録済みを直す", "1/ガマズミ(ビバーナム)", Extract.FixNames(new[] { junk, new Plant { Name = "バラ" } }) + "/" + junk.Name);
            Eq("画像: 題名に品種名", true, Images.TitleHas("【楽天市場】クレマチス プリンセス・ダイアナ 3号ポット：花ひろば", "プリンセスダイアナ"));
            Eq("画像: 題名に品種名なし", false, Images.TitleHas("クレマチス エトワールバイオレット 3号", "プリンセスダイアナ"));
            Eq("画像: 楽天の商品 URL", "https://item.rakuten.co.jp/shop-a/cl-001/,https://item.rakuten.co.jp/shopb/x_2/",
                string.Join(",", Images.ItemUrls("<a href=\"https://item.rakuten.co.jp/shop-a/cl-001/?iasid=1\">a</a><a href='https://item.rakuten.co.jp/shop-a/cl-001/'>b</a><a href=\"http://item.rakuten.co.jp/shopb/x_2\">c</a><a href=\"https://item.rakuten.co.jp/shopc/c/0000001/\">cat</a>")));
            Eq("画像: ページの題名", "クレマチス 'プリンセス・ダイアナ'", Images.PageTitle("<head><meta property=\"og:title\" content=\"クレマチス &#39;プリンセス・ダイアナ&#39;\"><title>x</title>"));

            // 作業カレンダー
            var st = new Settings { WinterMin = -5 };
            Eq("作業: 全ジャンルに作業", 0, Settings.DefaultGenres.Count(g => !Catalog.Tasks.Any(t => t.ByGenre && t.Target == g)));
            Eq("作業: 対象はジャンルか図鑑のキー", 0, Catalog.Tasks.Count(t => !t.ByGenre && Catalog.Get(t.Target) == null));
            var rose = new Plant { Name = "バラ", Cultivar = "アイスバーグ", Genre = "バラ" };
            Eq("作業: バラの 1 月は剪定", true, Calendar.InMonth(rose, 1, st).Any(t => t.Kind == "剪定"));
            Eq("作業: バラの花がら摘みは花の時期", "5,6,10,11", string.Join(",", Calendar.For(rose, st).First(t => t.Kind == "花がら摘み").Months));
            var cr = new Plant { Name = "クリスマスローズ", Genre = "宿根草" };
            Eq("作業: 図鑑の作業がジャンルの同じ種類より優先", "クリスマスローズ", Calendar.InMonth(cr, 11, st).First(t => t.Kind == "剪定").Label);
            var acacia = new Plant { Name = "アカシア", Genre = "オージープランツ", ColdOverride = -3 };
            Eq("作業: 寒さに弱いと防寒", true, Calendar.InMonth(acacia, 12, st).Any(t => t.Kind == "防寒"));
            rose.AddLog("剪定", new DateTime(2026, 1, 20));
            var prune = Calendar.InMonth(rose, 1, st).First(t => t.Kind == "剪定");
            Eq("作業: 記録があれば済み", true, Calendar.Done(rose, prune, 2026, 1));
            Eq("作業: 別の年は済みでない", false, Calendar.Done(rose, prune, 2027, 1));
            var gs = Calendar.Groups(new[] { rose, new Plant { Name = "バラ", Cultivar = "ピース", Genre = "バラ" } }, 2, st);
            Eq("作業: 同じ作業をまとめる", 2, gs.First(g => g.task.Kind == "剪定").plants.Count);

            // 重複・購入の記録
            var a = new Plant { Name = "オルラヤ", Cultivar = "ホワイト レース", PurchasedOn = "2026-03-01", Shop = "A店", Price = "500円" };
            var b2 = new Plant { Name = "オルラヤ", Cultivar = "ホワイトレース", PurchasedOn = "2026-09-10", Shop = "B店", Note = "追加" };
            Eq("重複: 空白の違いは同じ", 1, Dupes.Groups(new[] { a, b2, rose }).Count);
            Dupes.Merge(a, new[] { b2 });
            Eq("重複: まとめると 2 回購入", 2, a.PurchaseCount);
            Eq("重複: メモも引き継ぐ", "追加", a.Note);
            Dupes.AddPurchase(a, new Purchase { Date = "2026-09-10", Shop = "B店" });
            Eq("重複: 同じ買い物は足さない", 2, a.PurchaseCount);
            Dupes.AddPurchase(a, new Purchase { Date = "2025-05-01", Shop = "C店" });
            Eq("重複: 古い購入が最初の購入になる", "2025-05-01/C店", a.PurchasedOn + "/" + a.Shop);
            Eq("重複: 購入は古い順", "2025-05-01,2026-03-01,2026-09-10", string.Join(",", a.AllPurchases().Select(x => x.Date)));

            // 保存と読み込み（新しい項目）
            a.Status = Plant.Dead; a.StatusDate = "2026-08-01"; a.Blooms.Add("2026-05-03"); a.MapX = 0.25; a.MapY = 0.5;
            a.AddLog("水やり", new DateTime(2026, 7, 1), "朝");
            var back = Plant.FromJson((Dictionary<string, object>)Json.Parse(Json.Serialize(a.ToJson())));
            Eq("保存: 状態", "枯れた/2026-08-01", back.Status + "/" + back.StatusDate);
            Eq("保存: 購入の記録", 3, back.PurchaseCount);
            Eq("保存: 手入れの記録", "水やり/2026-07-01/朝", back.Logs[0].Kind + "/" + back.Logs[0].Date + "/" + back.Logs[0].Note);
            Eq("保存: 咲いた月", "5", string.Join(",", back.MyBloomMonths()));
            Eq("保存: 庭マップ", "0.25,0.5", back.MapX.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + back.MapY.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // 庭マップ（複数）: 以前の 1 枚のマップは「庭」に移り、ピンもそこに入る
            {
                var ms = new Settings { MapImage = "map.jpg" };
                var old = new Plant { Name = "x", MapX = 0.1, MapY = 0.2 };
                var none = new Plant { Name = "y" };
                Eq("マップ: 以前のマップを移す", true, GardenMap.Migrate(ms, new[] { old, none }));
                Eq("マップ: 名前と画像", "庭/map.jpg", ms.Maps.Count + "" == "1" ? ms.Maps[0].Name + "/" + ms.Maps[0].Image : "count " + ms.Maps.Count);
                Eq("マップ: ピンが入る", true, old.IsOn(ms.Maps[0]));
                Eq("マップ: 置いていない植物はそのまま", false, none.OnMap);
                Eq("マップ: 2 回目は何もしない", false, GardenMap.Migrate(ms, new[] { old, none }));
                var south = GardenMap.New("南側"); ms.Maps.Add(south);
                old.MapId = south.Id;
                var ms2 = new Settings();
                var sd = (Dictionary<string, object>)Json.Parse(Json.Serialize(new Dictionary<string, object> { ["maps"] = ms.Maps.Select(x => (object)x.ToJson()).ToList() }));
                ms2.Maps = ((List<object>)sd["maps"]).OfType<Dictionary<string, object>>().Select(GardenMap.FromJson).ToList();
                Eq("マップ: 保存", "庭,南側", string.Join(",", ms2.Maps.Select(x => x.Name)));
                var back2 = Plant.FromJson((Dictionary<string, object>)Json.Parse(Json.Serialize(old.ToJson())));
                Eq("マップ: 植物のマップを保存", true, back2.IsOn(south) && !back2.IsOn(ms.Maps[0]));
                back2.TakeOffMap();
                Eq("マップ: 外す", false, back2.OnMap || back2.MapId != "");
            }
            Eq("保存: 古いデータは育てている", true, Plant.FromJson(new Dictionary<string, object> { ["name"] = "x" }).Alive);
            Eq("記録: 何日前", "3 日前", CareLog.Ago(DateTime.Today.AddDays(-3)));

            // 複数の PC で共有: 植物ごとにまとめる
            {
                Plant P(string id, string name) => new Plant { Id = id, Name = name, Added = new DateTime(2026, 1, 1) };
                string J(Plant p) => Json.Serialize(p.ToJson());
                var sb1 = P("1", "バラ"); var sb2 = P("2", "アジサイ"); var sb3 = P("3", "ミモザ"); var sb4 = P("4", "ユーカリ");
                var basis = new[] { sb1, sb2, sb3, sb4 }.ToDictionary(x => x.Id, J);
                // この PC: 1 を変えた・3 を消した・5 を足した
                var here = new List<Plant> { P("1", "バラ（ここで変更）"), P("2", "アジサイ"), P("4", "ユーカリ"), P("5", "レモン") };
                // ほかの PC: 2 を変えた・4 を消した・6 を足した・1 も変えた（ぶつかる → この PC が勝つ）
                var there = new List<Plant> { P("1", "バラ（あちらで変更）"), P("2", "アジサイ（あちらで変更）"), P("3", "ミモザ"), P("6", "オリーブ") };
                var merged = Store.Merge(basis, here, there);
                Eq("共有: まとめた結果", "1:バラ（ここで変更）,2:アジサイ（あちらで変更）,6:オリーブ,5:レモン", string.Join(",", merged.Select(x => x.Id + ":" + x.Name)));
                Eq("共有: 変わっていない植物は今のものを使い続ける", true, ReferenceEquals(Store.Merge(basis, here, new List<Plant> { P("2", "アジサイ") }).First(x => x.Id == "2"), here[1]));
            }

            // 複数の PC で共有: 設定は項目ごとにまとめる（2 台が同じフォルダを使う）
            {
                var dirBefore = Store.Dir; var localBefore = Store.LocalDir;
                var shareTmp = Path.Combine(Path.GetTempPath(), "gz-share-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Store.Dir = Path.Combine(shareTmp, "shared"); Store.LocalDir = Path.Combine(shareTmp, "pcA");
                    Directory.CreateDirectory(Store.Dir);
                    var first = new Settings { PlaceName = "八王子" }; first.Save();
                    var setA = Settings.Load();
                    var sb1 = Settings.Load();
                    setA.Maps.Add(GardenMap.New("南側")); setA.Save();          // PC A: マップを足す
                    System.Threading.Thread.Sleep(20);
                    sb1.PlaceName = "町田"; sb1.W = 1500; sb1.Save();          // PC B: 場所を変える（A のマップを消さない）
                    var setC = Settings.Load();
                    Eq("共有設定: 両方の変更が残る", "町田/南側", setC.PlaceName + "/" + string.Join(",", setC.Maps.Select(x => x.Name)));
                    Eq("共有設定: B にもマップが入る", "南側", string.Join(",", sb1.Maps.Select(x => x.Name)));
                    Eq("共有設定: 窓の大きさは共有しない", false, File.ReadAllText(Path.Combine(Store.Dir, "settings.json")).Contains("\"w\""));
                    Eq("共有設定: 窓の大きさはこの PC に", 1500, setC.W);
                }
                finally
                {
                    Store.Dir = dirBefore; Store.LocalDir = localBefore;
                    try { Directory.Delete(shareTmp, true); } catch { }
                }
            }

            // 品種名だけで登録
            {
                var none = new List<Plant>();
                string First(string t, List<Plant> have = null, string last = "") => CultivarSearch.Find(t, have ?? none, genres, last).FirstOrDefault()?.Label ?? "";
                Eq("品種名: データの件数 > 800", true, CultivarSearch.Count > 800);
                Eq("品種名: 図鑑にないキーなし", "", string.Join(",", CultivarSearch.UnknownKeys()));
                Eq("品種名: アイスバーグ", "バラ「アイスバーグ」", First("アイスバーグ"));
                Eq("品種名: 途中まで", "バラ「ピエール・ドゥ・ロンサール」", First("ピエール"));
                Eq("品種名: ひらがな", "アジサイ「アナベル」", First("あなべる"));
                Eq("品種名: ヴァ・長音の違い", "クレマチス「ドクターラッペル」", First("ドクタラペル"));
                Eq("品種名: 1 文字違い", "バラ「ボスコベル」", First("ボスコペル"));
                Eq("品種名: 同じ品種名の別の植物も出す", true, CultivarSearch.Find("スノーフレーク", none, genres).Select(h => h.Name).Intersect(new[] { "クレマチス", "カシワバアジサイ" }).Count() == 2);
                Eq("品種名: 直前と同じ植物を先に", "カシワバアジサイ「スノーフレーク」", First("スノーフレーク", null, "カシワバアジサイ"));
                Eq("品種名: 植物名も打ったとき", "バラ「アイスバーグ」", First("バラ アイスバーグ"));
                Eq("品種名: 植物名だけ", "ミモザ", First("ミモザ"));
                Eq("品種名: 空", 0, CultivarSearch.Find(" ", none, genres).Count);
                var unknown = CultivarSearch.Find("ほげほげ姫", none, genres, "クレマチス");
                Eq("品種名: 知らない品種は植物を選ぶ", "クレマチス「ほげほげ姫」", unknown[0].Label);
                Eq("品種名: 知らない品種の印", true, unknown.All(h => h.Guess));
                var entry = CultivarSearch.Find("ウィンチェスター", none, genres)[0].Entry;
                Eq("品種名: 図鑑の項目", "shrubrose", entry?.Key);
                var mine = new List<Plant> { new Plant { Name = "つるバラ", Cultivar = "アンジェラ", Genre = "バラ" }, new Plant { Name = "バラ", Cultivar = "わが家の実生", Genre = "バラ" } };
                var angela = CultivarSearch.Find("アンジェラ", mine, genres);
                Eq("品種名: 登録済みは 1 つだけ", "つるバラ「アンジェラ」:True", string.Join(",", angela.Select(h => h.Label + ":" + h.Owned)));
                Eq("品種名: 自分の植物からも探す", "バラ「わが家の実生」", First("わが家", mine));
            }

            // 商品タグ 1 枚から植物名と品種名
            {
                string Tag(string t) { var x = Extract.FromTag(t, genres); return x.Name + "=" + x.Cultivar; }
                Eq("タグ: 行が分かれた植物名と品種名", "クレマチス=プリンセス・ダイアナ", Tag("株式会社〇〇園芸\n価格 598円\nクレマチス\nプリンセス ダイアナ\n日当たりのよい場所で育ててください\n4 901234 567890"));
                Eq("タグ: 品種名が先", "ヒューケラ=キャラメル", Tag("キャラメル\nヒューケラ\n半日陰\n税込 480円"));
                Eq("タグ: 1 行に両方", "クリスマスローズ=ニゲル", Tag("価格 498円\nクリスマスローズ ニゲル\n日当たり: 半日陰"));
                Eq("タグ: 品種名だけ", "バラ=アイスバーグ", Tag("アイスバーグ\n四季咲き大輪\n1,980円"));
                Eq("タグ: 知らない品種は次の行", "クレマチス=ホゲラッタ", Tag("クレマチス\nホゲラッタ\n598円"));
                Eq("タグ: 説明の行は品種名にしない", "アジサイ=", Tag("アジサイ\n日なたから半日陰\n598円"));
                Eq("タグ: 読めない", "=", Tag(null));
                Eq("タグ: 行を選ぶと品種名に", "(クレマチス, ホゲラッタ)", Extract.PickLine("ホゲラッタ", "クレマチス", genres));
                Eq("タグ: 行を選ぶと植物名に", "(アジサイ, )", Extract.PickLine("アジサイ", "クレマチス", genres));
                Eq("タグ: 植物名なし", "=", Tag("ありがとうございました\n合計 598円"));
            }

            // AI への質問
            {
                var ap = new Plant { Name = "バラ", Cultivar = "カクテル", Genre = "バラ", Shop = "ひみつの店", Price = "980", Url = "https://example.com/x", Note = "鉢植え" };
                ap.AddLog("水やり", new DateTime(2025, 6, 1));
                var facts = Ai.Facts(ap, -5, new DateTime(2025, 6, 2), "玄関");
                Eq("AI: 植物の情報を添える", true, facts.Contains("品種名: カクテル") && facts.Contains("植えている場所: 玄関") && facts.Contains("2025-06-01 水やり") && facts.Contains("今日: 2025-06-02"));
                Eq("AI: お店・価格・購入ページは送らない", false, facts.Contains("ひみつ") || facts.Contains("980") || facts.Contains("example"));
                var turns = Enumerable.Range(0, 31).Select(i => new Ai.Turn { Mine = i % 2 == 0, Text = "t" + i }).ToList();
                var req = Ai.Request(facts, turns, new byte[] { 1 });
                var cs = (List<object>)req["contents"];
                Eq("AI: 長い会話は新しい分だけ、質問から始める", "21 user", cs.Count + " " + ((Dictionary<string, object>)cs[0])["role"]);
                Eq("AI: 写真は最後の質問にだけ", "1 2", ((List<object>)((Dictionary<string, object>)cs[18])["parts"]).Count + " " + ((List<object>)((Dictionary<string, object>)cs[20])["parts"]).Count);
                Eq("AI: 答えを読む", "結論\n・水を\n・控える", Ai.Read(200, "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"考え中\",\"thought\":true},{\"text\":\"## **結論**\\n* 水を\\n- 控える\\n\"}]},\"finishReason\":\"STOP\"}]}"));
                string Err(int st, string b) { try { return Ai.Read(st, b); } catch (InvalidOperationException ex) { return ex.Message.Substring(0, 6); } }
                Eq("AI: 断られた理由", "キーが正しく|Gemini|答えが返って", Err(400, "API_KEY_INVALID") + "|" + Err(429, "") + "|" + Err(200, "{\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}"));
                string Any(params int[] st)
                {
                    var n = 0;
                    try { return Ai.AskAny(m => Task.FromResult(new KeyValuePair<int, string>(st[n++], "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"はい\"}]}}]}")), ms => Task.FromResult(0)).GetAwaiter().GetResult() + n; }
                    catch (InvalidOperationException ex) { return ex.Message.Substring(0, 10) + n; }
                }
                Eq("AI: 混んでいたら次のモデルに聞く", "はい1 はい2 はい4", Any(200) + " " + Any(503, 200) + " " + Any(429, 404, 500, 200));
                Eq("AI: 全部だめなら最初の理由、キーの間違いは聞き直さない", "Google の G4 キーが正しくないか、1", Any(503, 429, 404, 503) + " " + Any(403));
                var enc = Ai.Protect("AIzaTest");
                Eq("AI: キーは暗号化して保存", "True AIzaTest ", !enc.Contains("AIza") + " " + Ai.Unprotect(enc) + " " + Ai.Unprotect("こわれた"));
            }

            // Android アプリとの同期（パソコン側）
            {
                var id = new string('a', 32);
                var pl = new List<Plant> { new Plant { Id = id, Name = "バラ", Cultivar = "カクテル" } };
                var same = pl[0];
                Dictionary<string, object> Change(string cid, string rev, Plant p) => new Dictionary<string, object> { ["id"] = cid, ["rev"] = rev, ["plant"] = p?.ToJson() };
                Plant Copy(Action<Plant> edit) { var c = Plant.FromJson(Json.Parse(Json.Serialize(pl[0].ToJson())) as Dictionary<string, object>); edit(c); return c; }
                Eq("同期: 印は読み書きで変わらない", PhoneSync.Rev(pl[0]), PhoneSync.Rev(Copy(c => { })));
                Eq("同期: 印が違えば断る", 0, PhoneSync.Apply(pl, new List<Dictionary<string, object>> { Change(id, "zzz", Copy(c => c.Note = "x")) }).Count);
                Eq("同期: 変更を入れる", 1, PhoneSync.Apply(pl, new List<Dictionary<string, object>> { Change(id, PhoneSync.Rev(pl[0]), Copy(c => { c.Note = "x"; c.AddLog("水やり", DateTime.Today); })) }).Count);
                Eq("同期: 同じ物の中身だけ変わる", "True x 1", ReferenceEquals(same, pl[0]) + " " + same.Note + " " + same.Logs.Count);
                Eq("同期: ほかのフォルダを指す写真は断る", 0, PhoneSync.Apply(pl, new List<Dictionary<string, object>> { Change(id, PhoneSync.Rev(pl[0]), Copy(c => c.Photos.Add("../../x.jpg"))) }).Count);
                Eq("同期: 写真の名前", "True False False False", string.Join(" ", new[] { id + "/20250101_120000_ab12.jpg", id + "/../x.jpg", "C:/x.jpg", id + "/20250101_120000_ab12.jpg\n" }.Select(PhoneSync.SafeUpload)));
                var nid = new string('b', 32);
                PhoneSync.Apply(pl, new List<Dictionary<string, object>> { Change(nid, "", new Plant { Id = nid, Name = "ミモザ" }), Change(id, "古い", null) });
                Eq("同期: 新しい植物は入り、印の古い削除は断る", "バラ,ミモザ", string.Join(",", pl.Select(p => p.Name)));
                PhoneSync.Apply(pl, new List<Dictionary<string, object>> { Change(id, PhoneSync.Rev(pl[0]), null) });
                Eq("同期: 削除", "ミモザ", string.Join(",", pl.Select(p => p.Name)));
            }

            // 壊れたデータ: 控えから戻し、良い控えを壊れたもので上書きしない
            {
                var dirBefore = Store.Dir; var localBefore = Store.LocalDir; var problemBefore = Store.LoadProblem;
                var brokenTmp = Path.Combine(Path.GetTempPath(), "gz-broken-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Store.Dir = Store.LocalDir = brokenTmp;
                    Directory.CreateDirectory(brokenTmp);
                    Store.LoadProblem = null;
                    Store.Save(new List<Plant> { new Plant { Name = "A" }, new Plant { Name = "B" } });
                    var pj = Path.Combine(brokenTmp, "plants.json");
                    File.Copy(pj, Path.Combine(brokenTmp, "plants.backup.json"), true);
                    File.SetLastWriteTime(Path.Combine(brokenTmp, "plants.backup.json"), DateTime.Today.AddDays(-1));
                    var text = File.ReadAllText(pj);
                    File.WriteAllText(pj, text.Substring(0, text.Length / 2));   // 同期の途中などで切れた
                    var got = Store.Load();
                    Eq("壊れたデータ: 控えから戻す", "A,B", string.Join(",", got.Select(x => x.Name)));
                    Eq("壊れたデータ: 知らせる", true, Store.LoadProblem != null);
                    got.Add(new Plant { Name = "C" }); Store.Save(got);
                    Eq("壊れたデータ: 保存できる", "A,B,C", string.Join(",", Store.Load().Select(x => x.Name)));
                    File.WriteAllText(pj, "{\"plants\": [");
                    File.SetLastWriteTime(Path.Combine(brokenTmp, "plants.backup.json"), DateTime.Today.AddDays(-1));
                    Store.Save(new List<Plant> { new Plant { Name = "X" } });
                    Eq("壊れたデータ: 控えを壊れたもので上書きしない", true, File.ReadAllText(Path.Combine(brokenTmp, "plants.backup.json")).Contains("\"A\""));
                    // 設定（庭マップ）も
                    Store.LoadProblem = null;
                    var bset = new Settings(); bset.Maps.Add(GardenMap.New("南側")); bset.Save();
                    var sj = Path.Combine(brokenTmp, "settings.json");
                    File.WriteAllText(sj, File.ReadAllText(sj) + " ");   // 変更して控えを作らせる
                    File.SetLastWriteTime(sj, DateTime.Today.AddDays(-1));
                    bset.PlaceName = "町田"; bset.Save();   // ここで控えができる
                    File.WriteAllText(sj, "{\"maps\": [ {");
                    var st2 = Settings.Load();
                    Eq("壊れた設定: 控えから庭マップを戻す", "南側", string.Join(",", st2.Maps.Select(x => x.Name)));
                    Eq("壊れた設定: 知らせる", true, Store.LoadProblem != null);
                    // 書き込み途中で止まった（.tmp だけ残った）
                    Store.Save(new List<Plant> { new Plant { Name = "T" } });
                    File.Move(pj, pj + ".tmp");
                    Eq("書き込み途中: .tmp から戻す", "T", string.Join(",", Store.Load().Select(x => x.Name)));
                }
                finally
                {
                    Store.Dir = dirBefore; Store.LocalDir = localBefore; Store.LoadProblem = problemBefore;
                    try { Directory.Delete(brokenTmp, true); } catch { }
                }
            }

            // 庭マップの図形と植物の大きさ
            {
                var gm = GardenMap.New("南側");
                gm.Shapes.Add(new MapShape { Kind = MapShape.Rect, Color = "#e84c3d", Width = 8, Fill = true, Points = { new System.Drawing.PointF(0.1f, 0.2f), new System.Drawing.PointF(0.5f, 0.6f) } });
                gm.Shapes.Add(new MapShape { Kind = MapShape.Text, Label = "物置", Size = 30, Points = { new System.Drawing.PointF(0.7f, 0.1f) } });
                var gb = GardenMap.FromJson((Dictionary<string, object>)Json.Parse(Json.Serialize(gm.ToJson())));
                Eq("図形: 保存", "rect/#e84c3d/8/True/0.5,0.6 text/物置/30", string.Join(" ", gb.Shapes.Select(x => x.Kind == MapShape.Text
                    ? x.Kind + "/" + x.Label + "/" + x.Size
                    : x.Kind + "/" + x.Color + "/" + x.Width + "/" + x.Fill + "/" + x.Points[1].X.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + x.Points[1].Y.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                Eq("図形: 知らない種類は読まない", null, MapShape.FromJson(new Dictionary<string, object> { ["kind"] = "star", ["pts"] = new List<object> { 0.1, 0.1 } }));
                var big = new Plant { Name = "x", MapSize = 2.5 };
                Eq("植物の大きさ: 保存", 2.5, Plant.FromJson((Dictionary<string, object>)Json.Parse(Json.Serialize(big.ToJson()))).MapSize);
                Eq("植物の大きさ: 古いデータは 1", 1.0, Plant.FromJson(new Dictionary<string, object> { ["name"] = "x" }).MapSize);
            }

            // アプリの更新
            Eq("更新: タグを読む", "1.2.3", Updater.Text(Updater.ParseTag("v1.2.3")));
            Eq("更新: 2 桁のタグ", "1.2.0", Updater.Text(Updater.ParseTag("v1.2")));
            Eq("更新: 読めないタグ", null, Updater.ParseTag("latest"));
            Eq("更新: 新しい版", true, Updater.IsNewer(new Version(1, 2, 0), new Version(1, 1, 9, 0)));
            Eq("更新: 同じ版は新しくない", false, Updater.IsNewer(new Version(1, 1), new Version(1, 1, 0, 0)));
            Eq("更新: 古い版は新しくない", false, Updater.IsNewer(new Version(1, 0, 5), new Version(1, 1, 0, 0)));
            {
                var up = Updater.Parse(@"{""tag_name"":""v1.4.0"",""name"":""v1.4.0"",""body"":""- 庭マップ\r\n- 更新"",""html_url"":""https://github.com/oka3po/garden_zukan/releases/tag/v1.4.0"",
                    ""draft"":false,""prerelease"":false,""assets"":[
                    {""name"":""GardenZukan-v1.4.0.zip"",""browser_download_url"":""https://github.com/oka3po/garden_zukan/releases/download/v1.4.0/GardenZukan-v1.4.0.zip"",""size"":10},
                    {""name"":""GardenZukan.exe"",""browser_download_url"":""https://github.com/oka3po/garden_zukan/releases/download/v1.4.0/GardenZukan.exe"",""size"":123456,""digest"":""sha256:ABCDEF""}]}");
                Eq("更新: リリースを読む", "1.4.0/123456/abcdef", up == null ? "null" : up.VersionText + "/" + up.Size + "/" + up.Sha256);
                Eq("更新: exe の場所", true, up != null && up.ExeUrl.EndsWith("/v1.4.0/GardenZukan.exe"));
                Eq("更新: 変更点", "- 庭マップ\n- 更新", up?.Notes);
                Eq("更新: よそのサイトの exe は使わない", null, Updater.Parse(@"{""tag_name"":""v9.0.0"",""assets"":[{""name"":""GardenZukan.exe"",""browser_download_url"":""https://example.com/GardenZukan.exe""}]}"));
                Eq("更新: 下書きは使わない", null, Updater.Parse(@"{""tag_name"":""v9.0.0"",""draft"":true,""assets"":[]}"));
                Eq("更新: exe のないリリース", null, Updater.Parse(@"{""tag_name"":""v9.0.0"",""assets"":[]}"));
                // 落としたファイルの確かめ: 自分自身の exe は本物、中身が違えば SHA-256 で弾く
                var selfExe = typeof(Updater).Assembly.Location;
                var mine = new ReleaseInfo { Version = Updater.Current, Size = new FileInfo(selfExe).Length, Sha256 = Updater.Sha256(selfExe) };
                Eq("更新: 本物の exe", null, Updater.Verify(selfExe, mine));
                mine.Sha256 = "00";
                Eq("更新: SHA-256 が違う", "ダウンロードしたファイルの SHA-256 が合いません", Updater.Verify(selfExe, mine));
                mine.Sha256 = ""; mine.Version = new Version(99, 0, 0);
                Eq("更新: 版が違う", true, Updater.Verify(selfExe, mine)?.Contains("合いません") == true);
            }

            // 天気予報
            var fj = "{\"daily\":{\"time\":[\"" + DateTime.Today.ToString("yyyy-MM-dd") + "\",\"" + DateTime.Today.AddDays(1).ToString("yyyy-MM-dd") + "\",\"" + DateTime.Today.AddDays(5).ToString("yyyy-MM-dd") + "\"],"
                + "\"temperature_2m_max\":[8.1,6.0,36.5],\"temperature_2m_min\":[-1.2,-4.5,-9.0]}}";
            var fc = Weather.Parse(fj);
            Eq("天気: 3 日分", 3, fc?.Days.Count);
            Eq("天気: 3 日以内でいちばん寒い", -4.5, fc?.Coldest(Weather.WatchDays).Min);
            var warm = new Plant { Name = "アカシア", ColdOverride = -3 };
            var tough = new Plant { Name = "オリーブ", ColdOverride = -10 };
            var inside = new Plant { Name = "アカシア", ColdOverride = -3, Location = "室内" };
            Eq("天気: 寒さで危ない植物", "アカシア", string.Join(",", Weather.ColdRisk(new[] { warm, tough, inside }, fc).Select(x => x.Name)));
            Eq("天気: 3 日以内に猛暑なし", 0, Weather.HeatRisk(new[] { new Plant { Name = "x", HeatOverride = 1 } }, fc, st).Count);
            var places = Weather.ParsePlaces("{\"results\":[{\"name\":\"八王子市\",\"latitude\":35.66,\"longitude\":139.32,\"admin1\":\"東京都\",\"country\":\"日本\"}]}");
            Eq("天気: 場所の検索", "八王子市・東京都・日本", places.FirstOrDefault()?.Name);

            // GPS
            var dms = new byte[24];
            void R(int i, uint n, uint d) { BitConverter.GetBytes(n).CopyTo(dms, i * 8); BitConverter.GetBytes(d).CopyTo(dms, i * 8 + 4); }
            R(0, 35, 1); R(1, 30, 1); R(2, 3600, 100);
            Eq("GPS: 度分秒", "35.51", PhotoPlace.Dms(dms).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            var be = new byte[24];
            void RB(int i, uint n, uint d) { for (var k = 0; k < 4; k++) { be[i * 8 + k] = (byte)(n >> (24 - 8 * k)); be[i * 8 + 4 + k] = (byte)(d >> (24 - 8 * k)); } }
            RB(0, 35, 1); RB(1, 30, 1); RB(2, 3600, 100);
            Eq("GPS: Motorola のバイト順", "35.51", PhotoPlace.Dms(be).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            Eq("GPS: 距離", "111", Math.Round(PhotoPlace.Meters((35.0, 139.0), (35.001, 139.0))).ToString());

            // HTML 書き出し
            var page = HtmlExport.Build(new List<Plant> { rose, a }, st, false);
            Eq("HTML: 植物が入る", true, page.Contains("アイスバーグ") && page.Contains("オルラヤ"));
            Eq("HTML: 枯れた植物は最初は隠す", true, page.Contains("data-alive=\"0\"") && page.Contains(" hidden>"));
            Eq("HTML: 文字はエスケープ", true, HtmlExport.Build(new List<Plant> { new Plant { Name = "<b>" } }, st, false).Contains("&lt;b&gt;"));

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
