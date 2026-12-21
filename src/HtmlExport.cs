using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace GardenZukan
{
    /// <summary>スマホで見られる 1 つの HTML ファイルに書き出す（写真は小さくして中に入れる）</summary>
    public static class HtmlExport
    {
        public static void Write(string path, IList<Plant> plants, Settings s, bool photos = true, Func<Plant, string> autoImage = null)
        {
            File.WriteAllText(path, Build(plants, s, photos, autoImage), new UTF8Encoding(false));
        }

        /// <summary>HTML の特別な文字だけを置き換える（日本語はそのまま）</summary>
        static string H(string x) => (x ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

        public static string Build(IList<Plant> plants, Settings s, bool photos = true, Func<Plant, string> autoImage = null)
        {
            var sb = new StringBuilder();
            var now = DateTime.Now;
            sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            sb.Append("<title>ガーデニング図鑑</title><style>").Append(Css).Append("</style></head><body>");
            sb.Append("<header><h1>ガーデニング図鑑</h1><p class=\"sub\">").Append(plants.Count(p => p.Alive)).Append(" 種類を育てています · ")
              .Append(now.ToString("yyyy/M/d")).Append(" に書き出し</p>");
            sb.Append("<input id=\"q\" type=\"search\" placeholder=\"植物名・品種・場所で検索\" autocomplete=\"off\">");
            sb.Append("<div class=\"chips\" id=\"genres\"><button class=\"on\" data-g=\"\">すべて</button>");
            foreach (var g in s.Genres.Where(g => plants.Any(p => p.Genre == g)))
                sb.Append("<button data-g=\"").Append(H(g)).Append("\">").Append(H(g)).Append("</button>");
            sb.Append("</div><label class=\"gone\"><input type=\"checkbox\" id=\"gone\"> 枯れた・手放した植物も出す</label></header><main id=\"list\">");
            var byName = StringComparer.Create(new System.Globalization.CultureInfo("ja-JP"), true);
            foreach (var p in plants.OrderBy(p => s.Genres.IndexOf(p.Genre) is var i && i < 0 ? 999 : i).ThenBy(p => p.Name, byName).ThenBy(p => p.Cultivar, byName))
            {
                var search = string.Join(" ", p.Name, p.Cultivar, p.Genre, p.Location, p.Shop, p.Entry?.Name, p.Note);
                sb.Append("<article data-g=\"").Append(H(p.Genre)).Append("\" data-alive=\"").Append(p.Alive ? "1" : "0")
                  .Append("\" data-s=\"").Append(H(Catalog.Normalize(search))).Append("\"").Append(p.Alive ? "" : " hidden").Append(">");
                string img = null;
                if (photos)
                {
                    var cover = p.Photos.Select(Store.PhotoPath).FirstOrDefault(File.Exists) ?? autoImage?.Invoke(p);
                    if (cover != null) img = DataUri(cover, 360);
                }
                sb.Append(img != null ? "<img loading=\"lazy\" src=\"" + img + "\" alt=\"\">" : "<div class=\"noimg\">✿</div>");
                sb.Append("<div class=\"b\"><h2>").Append(H(p.Name)).Append(p.Cultivar != "" ? "<small>" + H(p.Cultivar) + "</small>" : "").Append("</h2>");
                var meta = new List<string> { p.Genre };
                if (p.Location != "") meta.Add("📍" + p.Location);
                if (!p.Alive) meta.Add(p.Status + (p.StatusDate != "" ? "（" + p.StatusDate + "）" : ""));
                sb.Append("<p class=\"m\">").Append(H(string.Join(" · ", meta.Where(x => x != "")))).Append("</p><p class=\"tags\">");
                if (p.Heat > 0) sb.Append("<span class=\"t ").Append(p.Heat <= 2 ? "red" : "amb").Append("\">☀ ").Append(Catalog.HeatNames[p.Heat]).Append("</span>");
                if (p.Cold.HasValue) sb.Append("<span class=\"t ").Append(p.Cold > s.WinterMin ? "red" : "blue").Append("\">❄ ").Append(H(Catalog.Temp(p.Cold.Value))).Append("</span>");
                if (p.FlowerMonths.Length > 0) sb.Append("<span class=\"t\">✿ ").Append(H(Catalog.Months(p.FlowerMonths))).Append("</span>");
                if (p.PurchaseCount > 1) sb.Append("<span class=\"t amb\">").Append(p.PurchaseCount).Append(" 回購入</span>");
                sb.Append("</p><details><summary>詳しく</summary><dl>");
                void Row(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) sb.Append("<dt>").Append(H(k)).Append("</dt><dd>").Append(H(v)).Append("</dd>"); }
                Row("図鑑", p.Entry?.Name);
                Row("日当たり", p.Entry?.Sun);
                Row("水やり", p.Entry?.Water);
                Row("購入", string.Join(" / ", p.AllPurchases().Select(x => x.ToString()).Where(x => x != "日付なし")));
                var mine = p.MyBloomMonths();
                if (mine.Length > 0) Row("わたしの庭で咲いた月", Catalog.Months(mine));
                var water = p.LastLog("水やり");
                if (water != null) Row("最後の水やり", water.Date);
                var tasks = Calendar.InMonth(p, now.Month, s).Select(t => t.Kind + "：" + t.Text).ToList();
                if (tasks.Count > 0) Row(now.Month + "月の作業", string.Join("\n", tasks));
                Row("こつ", p.Entry?.Tips);
                Row("メモ", p.Note);
                sb.Append("</dl></details></div></article>");
            }
            sb.Append("</main><script>").Append(Js).Append("</script></body></html>");
            return sb.ToString();
        }

        static string DataUri(string file, int max)
        {
            try
            {
                using (var b = Images.Thumb(file, max))
                {
                    if (b == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                        var ps = new EncoderParameters(1);
                        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 72L);
                        using (var flat = new Bitmap(b.Width, b.Height))
                        {
                            using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
                            flat.Save(ms, enc, ps);
                        }
                        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
                    }
                }
            }
            catch { return null; }
        }

        const string Css = @"
:root{--bg:#f6f5f1;--card:#fff;--text:#1f2a22;--sub:#6b766d;--line:#e3e1da;--acc:#3f8f5c;--red:#c9483f;--amb:#b7791f;--blue:#2f6fe4}
@media (prefers-color-scheme:dark){:root{--bg:#141815;--card:#1d221e;--text:#e8ede9;--sub:#97a39a;--line:#2c332e;--acc:#5fc183;--red:#ff7b72;--amb:#f0b35a;--blue:#6aa9ff}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.55 system-ui,-apple-system,'Hiragino Sans','Yu Gothic UI',sans-serif}
header{position:sticky;top:0;z-index:2;background:var(--bg);padding:14px 14px 8px;border-bottom:1px solid var(--line)}
h1{margin:0;font-size:22px}.sub{margin:2px 0 10px;color:var(--sub);font-size:13px}
#q{width:100%;padding:10px 12px;border-radius:10px;border:1px solid var(--line);background:var(--card);color:var(--text);font-size:16px}
.chips{display:flex;gap:6px;overflow-x:auto;padding:10px 0 4px}.chips button{flex:none;border:1px solid var(--line);background:var(--card);color:var(--text);border-radius:99px;padding:5px 12px;font-size:13px}
.chips button.on{background:var(--acc);border-color:var(--acc);color:#fff}.gone{font-size:12px;color:var(--sub)}
main{display:grid;grid-template-columns:repeat(auto-fill,minmax(160px,1fr));gap:12px;padding:12px}
article{background:var(--card);border:1px solid var(--line);border-radius:14px;overflow:hidden}article[hidden]{display:none}
article img,.noimg{width:100%;aspect-ratio:4/3;object-fit:cover;display:block;background:var(--line)}.noimg{display:flex;align-items:center;justify-content:center;font-size:30px;color:var(--sub)}
.b{padding:8px 10px 10px}h2{margin:0;font-size:15px;line-height:1.35}h2 small{display:block;font-size:13px;color:var(--acc);font-weight:600}
.m{margin:2px 0;color:var(--sub);font-size:12px}.tags{margin:4px 0;display:flex;flex-wrap:wrap;gap:4px}
.t{font-size:11px;border-radius:6px;padding:1px 6px;background:var(--line)}.t.red{color:var(--red)}.t.amb{color:var(--amb)}.t.blue{color:var(--blue)}
details{font-size:13px}summary{color:var(--acc);cursor:pointer}dl{margin:6px 0 0}dt{color:var(--sub);font-size:11px;margin-top:6px}dd{margin:0;white-space:pre-wrap}
";

        const string Js = @"
var q=document.getElementById('q'),gone=document.getElementById('gone'),genre='';
function norm(s){return s.normalize('NFKC').toLowerCase().replace(/[\u3041-\u3096]/g,function(c){return String.fromCharCode(c.charCodeAt(0)+96)}).replace(/[\s・･\-‐=＝.'’“”""]/g,'').replace(/ヴ/g,'ブ')}
function apply(){var t=norm(q.value);document.querySelectorAll('article').forEach(function(a){
var ok=(!genre||a.dataset.g===genre)&&(gone.checked||a.dataset.alive==='1')&&(!t||a.dataset.s.indexOf(t)>=0);a.hidden=!ok})}
q.addEventListener('input',apply);gone.addEventListener('change',apply);
document.querySelectorAll('#genres button').forEach(function(b){b.addEventListener('click',function(){
document.querySelectorAll('#genres button').forEach(function(x){x.classList.remove('on')});b.classList.add('on');genre=b.dataset.g;apply()})});
";
    }
}
