using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GardenZukan
{
    /// <summary>植物について AI（Google の Gemini）に質問する。キーは利用者のもので、この PC にだけ暗号化して保存する</summary>
    public static class Ai
    {
        const string Url = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";
        /// <summary>聞く順番。混んでいるときは、少し待って次に聞く（スマホ版の AI_MODELS と同じにする）。-latest はいつも新しい版を指す名前</summary>
        public static readonly string[] Models = { "gemini-flash-latest", "gemini-flash-lite-latest", "gemini-3.6-flash", "gemini-flash-latest" };
        static readonly int[] Waits = { 0, 1000, 2000, 5000 };
        public const string KeyPage = "https://aistudio.google.com/apikey";

        public class Turn { public bool Mine; public string Text = ""; }

        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };

        public static string Protect(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        }

        /// <summary>この PC のこの利用者だけが戻せる。戻せなければ空（キーを入れ直してもらう）</summary>
        public static string Unprotect(string saved)
        {
            if (string.IsNullOrEmpty(saved)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        static string prompt;
        static string Prompt
        {
            get
            {
                if (prompt == null)
                    using (var s = typeof(Ai).Assembly.GetManifestResourceStream("ai.txt"))
                    using (var r = new StreamReader(s, Encoding.UTF8)) prompt = r.ReadToEnd().Replace("\r\n", "\n").Trim();
                return prompt;
            }
        }

        /// <summary>質問に添える植物の情報（お店・価格・購入ページは送らない）。スマホ版の aiFacts と同じ内容にする</summary>
        public static string Facts(Plant p, double winterMin, DateTime today, string place)
        {
            var e = p.Entry;
            var l = new List<string>();
            void Add(string k, string v) { if (!string.IsNullOrWhiteSpace(v) && v != "—") l.Add(k + ": " + v.Trim()); }
            Add("今日", today.ToString("yyyy-MM-dd"));
            Add("植物名", p.Name);
            Add("品種名", p.Cultivar);
            Add("ジャンル", p.Genre);
            if (e != null) { Add("図鑑での名前", e.Name); Add("学名", e.Scientific); }
            Add("状態", p.Alive ? "育てている" : p.Status + (p.StatusDate != "" ? "（" + p.StatusDate + "）" : ""));
            Add("植えている場所", place);
            Add("庭の冬の最低気温", Catalog.Temp(winterMin));
            if (p.Cold.HasValue) Add("耐えられる寒さの目安", Catalog.Temp(p.Cold.Value));
            if (p.Heat > 0) Add("耐暑性", Catalog.HeatLabel(p.Heat));
            if (e != null)
            {
                Add("日当たり", e.Sun);
                Add("水やりの目安", e.Water);
                if (e.Flowers.Length > 0) Add("花の時期", string.Join("・", e.Flowers.Select(m => m + "月")));
            }
            Add("購入日", p.PurchasedOn);
            Add("庭で咲いた日", string.Join("、", p.Blooms.OrderByDescending(x => x, StringComparer.Ordinal).Take(5)));
            var logs = p.Logs.OrderByDescending(x => x.Date, StringComparer.Ordinal).Take(15).Select(x => x.Date + " " + x.Kind + (x.Note != "" ? "（" + x.Note + "）" : "")).ToList();
            Add("最近の手入れの記録", logs.Count == 0 ? "なし" : string.Join("、", logs));
            Add("メモ", p.Note.Length > 500 ? p.Note.Substring(0, 500) : p.Note);
            return string.Join("\n", l);
        }

        /// <summary>送る中身。photo は最後の質問に添える JPEG（なければ null）</summary>
        public static Dictionary<string, object> Request(string facts, List<Turn> turns, byte[] photo)
        {
            Dictionary<string, object> Text(string t) => new Dictionary<string, object> { ["text"] = t };
            var recent = turns.Skip(Math.Max(0, turns.Count - 21)).SkipWhile(t => !t.Mine).ToList();
            var contents = new List<object>();
            for (var i = 0; i < recent.Count; i++)
            {
                var parts = new List<object>();
                if (photo != null && i == recent.Count - 1)
                    parts.Add(new Dictionary<string, object> { ["inlineData"] = new Dictionary<string, object> { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(photo) } });
                parts.Add(Text(recent[i].Text));
                contents.Add(new Dictionary<string, object> { ["role"] = recent[i].Mine ? "user" : "model", ["parts"] = parts });
            }
            return new Dictionary<string, object>
            {
                ["systemInstruction"] = new Dictionary<string, object> { ["parts"] = new List<object> { Text(Prompt + "\n\nこの植物の情報:\n" + facts) } },
                ["contents"] = contents,
                ["generationConfig"] = new Dictionary<string, object> { ["maxOutputTokens"] = 8192.0 },
            };
        }

        /// <summary>返事から答えの文を取り出す。答えがなければ、理由を書いた例外</summary>
        public static string Read(int status, string body)
        {
            if (status != 200)
                throw new InvalidOperationException(
                    status == 401 || status == 403 || status == 400 && body.Contains("API_KEY_INVALID") ? "キーが正しくないか、使えない設定になっています。作ったばかりなら 1 分ほど待ち、だめなら「キーの設定」で入れ直してください。"
                    : status == 429 ? "Gemini の使える回数を超えました。少し待つか、明日もう一度試してください。"
                    : status == 404 ? "Gemini のモデルが見つかりません。アプリを新しい版にしてください。"
                    : status >= 500 ? "Google の Gemini が混み合っています。別のモデルにも聞きましたが、だめでした。数分待ってから、もう一度送ってください（" + status + "）。"
                    : "Gemini に受け付けてもらえませんでした（" + status + "）。");
            var d = Json.Parse(body) as Dictionary<string, object>;
            var c = d != null && d.TryGetValue("candidates", out var cs) && cs is List<object> cl && cl.Count > 0 ? cl[0] as Dictionary<string, object> : null;
            var parts = c != null && c.TryGetValue("content", out var ct) && ct is Dictionary<string, object> cd && cd.TryGetValue("parts", out var ps) ? ps as List<object> : null;
            var text = parts == null ? "" : string.Concat(parts.OfType<Dictionary<string, object>>()
                .Where(x => !(x.TryGetValue("thought", out var t) && t is bool b && b)).Select(x => x.TryGetValue("text", out var v) ? v as string ?? "" : ""));
            text = Plain(text);
            if (text == "") throw new InvalidOperationException("答えが返ってきませんでした。聞き方を変えて、もう一度試してください。");
            return c.TryGetValue("finishReason", out var f) && f as string == "MAX_TOKENS" ? text + "\n（長いので、途中で切れています）" : text;
        }

        /// <summary>太字や見出しの記号を外す</summary>
        public static string Plain(string s)
        {
            s = (s ?? "").Replace("\r\n", "\n").Replace("**", "");
            s = Regex.Replace(s, @"^#{1,6} +", "", RegexOptions.Multiline);
            return Regex.Replace(s, @"^( *)[*\-] +", "$1・", RegexOptions.Multiline).Trim();
        }

        public static Task<string> Ask(string key, string facts, List<Turn> turns, byte[] photo)
        {
            var json = Json.Serialize(Request(facts, turns, photo));
            return AskAny(m => Send(key, m, json), Task.Delay);
        }

        /// <summary>混んでいる・回数を超えた・モデルがないときは次のモデルに聞く。全部だめなら、最初に断られた理由を伝える</summary>
        public static async Task<string> AskAny(Func<string, Task<KeyValuePair<int, string>>> send, Func<int, Task> wait)
        {
            var first = new KeyValuePair<int, string>();
            for (var i = 0; i < Models.Length; i++)
            {
                if (i > 0) await wait(Waits[i]);
                var r = await send(Models[i]);
                if (r.Key < 500 && r.Key != 429 && r.Key != 404) return Read(r.Key, r.Value);
                if (i == 0) first = r;
            }
            return Read(first.Key, first.Value);
        }

        static async Task<KeyValuePair<int, string>> Send(string key, string model, string json)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var q = new HttpRequestMessage(HttpMethod.Post, string.Format(Url, model)))
            {
                q.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                q.Content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    using (var r = await http.SendAsync(q)) return new KeyValuePair<int, string>((int)r.StatusCode, await r.Content.ReadAsStringAsync());
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException)
                {
                    throw new InvalidOperationException("Gemini につながりませんでした。インターネットの接続を確かめてください。");
                }
            }
        }
    }
}
