using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>
    /// スマホから話して登録するための小さな Web サーバー。
    /// 家の Wi-Fi の中だけで動く（このパソコンのアプリが起動している間）。アドレスには合言葉が入っていて、知らない人は使えない
    /// </summary>
    public class PhoneServer : IDisposable
    {
        TcpListener listener;
        volatile bool running;
        public readonly int Port;
        readonly string token;

        /// <summary>話した文から候補を作る（name, cultivar, genre, entry, dup）</summary>
        public Func<string, List<Dictionary<string, object>>> Preview;
        /// <summary>品種名（と直前に選んだ植物名）から候補を出す</summary>
        public Func<string, string, List<Dictionary<string, object>>> Suggest;
        /// <summary>名札の文字（読めなければ null）と撮った日時から候補を作る（name, cultivar, genre, entry, dup, same, lines）</summary>
        public Func<string, DateTime, Dictionary<string, object>> ReadTag;
        /// <summary>名札の行を選んだとき（行, 今の植物名）の候補（name, cultivar, genre, entry, dup, same）</summary>
        public Func<string, string, Dictionary<string, object>> PickLine;
        /// <summary>写真の文字を読む（省けば Windows の文字認識。確かめ用に差し替えられる）</summary>
        public Func<string, string> ReadText;
        /// <summary>登録して、結果の文を返す</summary>
        public Func<List<Candidate>, string> Add;
        public Func<IList<string>> Genres;
        /// <summary>一覧（plants: id, name, cultivar, genre, location, alive, water, waterToday, bloomToday, feedToday, warn / locations）</summary>
        public Func<Dictionary<string, object>> Plants;
        /// <summary>植物の表紙の画像ファイル（なければ null。ほかのスレッドから呼ばれる）</summary>
        public Func<string, string> Cover;
        /// <summary>まとめて記録する（ids, 種類: 水やり・肥料・咲いた）。結果の文を返す</summary>
        public Func<List<string>, string, string> Log;
        /// <summary>写真を植物のギャラリーに入れる（id, 一時ファイル, 撮った日時）。結果の文を返す</summary>
        public Func<string, string, DateTime, string> AddPhoto;
        /// <summary>Android アプリとの同期: 今の中身を渡す・変更を受け取る</summary>
        public Func<Dictionary<string, object>> SyncState;
        public Func<List<Dictionary<string, object>>, Dictionary<string, object>> SyncApply;
        /// <summary>スマホから登録したとき（ほかのスレッドから呼ばれる）</summary>
        public event Action<string> Logged;

        public PhoneServer(int port, string token)
        {
            Port = port;
            this.token = token;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, Port);
            listener.Start();
            running = true;
            new Thread(Loop) { IsBackground = true, Name = "PhoneServer" }.Start();
        }

        public void Dispose()
        {
            running = false;
            try { listener?.Stop(); } catch { }
            lock (tags) { foreach (var x in tags) try { File.Delete(x.file); } catch { } tags.Clear(); }
        }

        // 読んだ名札の写真（登録するまで一時ファイルに置いておき、登録したらギャラリーに入れる）
        readonly List<(string id, string file, DateTime when)> tags = new List<(string id, string file, DateTime when)>();
        const int MaxTags = 200;

        string KeepTag(string file, DateTime when)
        {
            var id = Guid.NewGuid().ToString("N");
            lock (tags)
            {
                tags.Add((id, file, when));
                while (tags.Count > MaxTags) { try { File.Delete(tags[0].file); } catch { } tags.RemoveAt(0); }
            }
            return id;
        }

        /// <summary>スマホで写真を撮った日時（アドレスの t=ミリ秒。なければ今）</summary>
        static DateTime TakenTime(string query)
        {
            var m = Regex.Match(query, @"(?:^|&)t=(\d{10,13})");
            if (m.Success && long.TryParse(m.Groups[1].Value, out var ms))
            {
                var t = DateTimeOffset.FromUnixTimeMilliseconds(m.Groups[1].Value.Length == 10 ? ms * 1000 : ms).LocalDateTime;
                if (t.Year >= 2000 && t <= DateTime.Now.AddDays(1)) return t;
            }
            return DateTime.Now;
        }

        int active;
        const int MaxConnections = 64;
        /// <summary>話した文として受け付ける長さ（これより長い分は使わない）</summary>
        public const int MaxText = 2000;

        void Loop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { if (!running) return; Thread.Sleep(200); continue; }
                // 接続ごとに専用のスレッド（スマホのブラウザが先回りで開く空の接続に、ほかの要求を待たせない）
                if (Interlocked.Increment(ref active) > MaxConnections) { Interlocked.Decrement(ref active); try { c.Close(); } catch { } continue; }
                new Thread(() => { try { Handle(c); } finally { Interlocked.Decrement(ref active); } }) { IsBackground = true }.Start();
            }
        }

        // ------------------------------------------------------------ HTTP

        void Handle(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = 5000;    // 何も送ってこない接続は早めに切る
                    c.SendTimeout = 10000;
                    var stream = c.GetStream();
                    var remote = (c.Client.RemoteEndPoint as IPEndPoint)?.Address;
                    if (remote == null || !IsHomeNetwork(remote)) { Send(stream, 403, "text/plain", "forbidden"); return; }
                    if (!ReadRequest(stream, out var method, out var fullPath, out var raw)) return;
                    var path = fullPath.Split('?')[0];
                    var query = fullPath.Contains("?") ? fullPath.Substring(fullPath.IndexOf('?') + 1) : "";
                    var body = raw.Length > 128 * 1024 ? "" : Encoding.UTF8.GetString(raw);
                    var root = "/" + token;
                    if (method == "GET" && (path == root || path == root + "/"))
                        Send(stream, 200, "text/html", Page.Replace("__GENRES__", Json.Serialize(Genres().Cast<object>().ToList()).Replace("</", "<\\/")));
                    else if (method == "POST" && (path == root + "/parse" || path == root + "/add"))
                    {
                        object result;
                        try
                        {
                            result = path.EndsWith("/parse")
                                ? new Dictionary<string, object> { ["items"] = Preview(body.Length > MaxText ? body.Substring(0, MaxText) : body).Take(60).Cast<object>().ToList() }
                                : new Dictionary<string, object> { ["message"] = DoAdd(body) };
                        }
                        catch (Exception ex) { Send(stream, 400, "application/json", Json.Serialize(new Dictionary<string, object> { ["error"] = "うまく受け取れませんでした（" + ex.GetType().Name + "）" })); return; }
                        Send(stream, 200, "application/json", Json.Serialize(result));
                    }
                    else if (method == "POST" && path == root + "/line" && PickLine != null)
                    {
                        // 1 行目が選んだ名札の行、2 行目が今の植物名
                        var lines = body.Split('\n');
                        Send(stream, 200, "application/json", Json.Serialize(PickLine(lines[0].Length > 60 ? lines[0].Substring(0, 60) : lines[0], lines.Length > 1 ? lines[1].Trim() : "")));
                    }
                    else if (method == "POST" && path == root + "/suggest" && Suggest != null)
                    {
                        // 1 行目が品種名、2 行目が直前に選んだ植物名
                        var lines = body.Split('\n');
                        var word = lines[0].Trim();
                        var hits = Suggest(word.Length > 60 ? word.Substring(0, 60) : word, lines.Length > 1 ? lines[1].Trim() : "");
                        Send(stream, 200, "application/json", Json.Serialize(new Dictionary<string, object> { ["items"] = hits.Cast<object>().ToList() }));
                    }
                    else if (method == "GET" && path == root + "/icon.svg")
                        Send(stream, 200, "image/svg+xml", Icon);
                    else if (method == "GET" && path == root + "/plants" && Plants != null)
                        Send(stream, 200, "application/json", Json.Serialize(Plants()));
                    else if (method == "GET" && path.StartsWith(root + "/thumb/") && Cover != null)
                    {
                        var jpeg = Thumb(Cover(path.Substring((root + "/thumb/").Length)), 240);
                        if (jpeg == null) Send(stream, 404, "text/plain", "no image");
                        else Send(stream, 200, "image/jpeg", jpeg, "private, max-age=600");
                    }
                    else if (method == "GET" && path == root + "/sync/state" && SyncState != null)
                        Send(stream, 200, "application/json", Json.Serialize(SyncState()));
                    else if (method == "POST" && path == root + "/sync/apply" && SyncApply != null)
                    {
                        Dictionary<string, object> done;
                        try
                        {
                            var d = Json.Parse(Encoding.UTF8.GetString(raw)) as Dictionary<string, object>;
                            if (!(d != null && d.TryGetValue("changes", out var v) && v is List<object> list)) { SendError(stream, "変更を読めませんでした"); return; }
                            done = SyncApply(list.OfType<Dictionary<string, object>>().ToList());
                        }
                        catch (Exception ex) { SendError(stream, "変更を保存できませんでした（" + ex.GetType().Name + "）"); return; }
                        Send(stream, 200, "application/json", Json.Serialize(done));
                    }
                    else if (path == root + "/sync/photo" && SyncState != null)
                    {
                        var rel = Regex.Match(query, @"(?:^|&)rel=([^&]+)").Groups[1].Value;
                        if (method == "POST") SaveUpload(stream, rel, raw);
                        else
                        {
                            var jpeg = PhoneSync.SafeRel(rel) ? Thumb(Store.PhotoPath(rel), 1600) : null;
                            if (jpeg == null) Send(stream, 404, "text/plain", "no image"); else Send(stream, 200, "image/jpeg", jpeg);
                        }
                    }
                    else if (method == "GET" && path.StartsWith(root + "/sync/cover/") && Cover != null)
                    {
                        var jpeg = Thumb(Cover(path.Substring((root + "/sync/cover/").Length)), 640);
                        if (jpeg == null) Send(stream, 404, "text/plain", "no image"); else Send(stream, 200, "image/jpeg", jpeg);
                    }
                    else if (method == "POST" && path == root + "/log" && Log != null)
                    {
                        string msg;
                        try
                        {
                            var d = Json.Parse(body) as Dictionary<string, object>;
                            var ids = (d?["ids"] as List<object>)?.Select(x => Convert.ToString(x)).Where(x => !string.IsNullOrEmpty(x)).Take(500).ToList() ?? new List<string>();
                            var kind = Convert.ToString(d?["kind"]);
                            if (ids.Count == 0 || !LogKinds.Contains(kind)) { SendError(stream, "記録する植物か種類がありません"); return; }
                            msg = Log(ids, kind);
                            if (msg == NotFound) { SendError(stream, msg); return; }
                        }
                        catch (Exception ex) { SendError(stream, "うまく受け取れませんでした（" + ex.GetType().Name + "）"); return; }
                        Send(stream, 200, "application/json", Json.Serialize(new Dictionary<string, object> { ["message"] = msg }));
                    }
                    else if (method == "POST" && path.StartsWith(root + "/photo/") && AddPhoto != null)
                    {
                        var tmp = SaveImage(raw);
                        if (tmp == null) { SendError(stream, "画像を読めませんでした"); return; }
                        try
                        {
                            var when = TakenTime(query);
                            var msg = AddPhoto(path.Substring((root + "/photo/").Length), tmp, when);
                            if (msg == NotFound) { SendError(stream, msg); return; }
                            Send(stream, 200, "application/json", Json.Serialize(new Dictionary<string, object> { ["message"] = msg }));
                        }
                        finally { try { File.Delete(tmp); } catch { } }
                    }
                    else if (method == "POST" && path == root + "/tag" && ReadTag != null)
                    {
                        var tmp = SaveImage(raw);
                        if (tmp == null) { SendError(stream, "画像を読めませんでした"); return; }
                        var when = TakenTime(query);
                        // 文字を読めなくても、写真は残して名前を打てるようにする
                        var text = ReadText != null ? ReadText(tmp) : Ocr.Available ? Ocr.ReadAsync(tmp).Result : null;
                        var item = ReadTag(text, when);
                        item["photo"] = KeepTag(tmp, when);
                        item["canRead"] = ReadText != null || Ocr.Available;
                        Send(stream, 200, "application/json", Json.Serialize(item));
                    }
                    else
                        Send(stream, 404, "text/plain; charset=utf-8", "アドレスが違います。パソコンのアプリの「追加」→「スマホで使う」の QR コードを読み取ってください。");
                }
                catch (Exception) { }
            }
        }

        public const string NotFound = "植物が見つかりません（パソコンで消されたかもしれません）。一覧を開き直してください";
        public static readonly string[] LogKinds = { "水やり", "肥料", "咲いた" };
        static readonly SemaphoreSlim bigWork = new SemaphoreSlim(2);

        static void SendError(Stream s, string message) =>
            Send(s, 400, "application/json", Json.Serialize(new Dictionary<string, object> { ["error"] = message }));

        /// <summary>送られてきた画像を確かめて一時ファイルにする（画像でなければ null）</summary>
        static string SaveImage(byte[] raw)
        {
            if (raw == null || raw.Length < 100) return null;
            bigWork.Wait();
            try
            {
                using (var ms = new MemoryStream(raw))
                using (var img = Image.FromStream(ms, false, false))
                    if (img.Width < 8 || img.Height < 8) return null;
                var tmp = Path.Combine(Path.GetTempPath(), "garden_phone_" + Guid.NewGuid().ToString("N") + ".jpg");
                File.WriteAllBytes(tmp, raw);
                return tmp;
            }
            catch { return null; }
            finally { bigWork.Release(); }
        }

        /// <summary>アプリから届いた写真を、植物の写真フォルダに置く（同じ名前がもうあれば、送り直しなのでそのまま）</summary>
        static void SaveUpload(Stream stream, string rel, byte[] raw)
        {
            if (!PhoneSync.SafeUpload(rel)) { SendError(stream, "写真の名前が正しくありません"); return; }
            var dest = Store.PhotoPath(rel);
            if (!File.Exists(dest))
            {
                var tmp = SaveImage(raw);
                if (tmp == null) { SendError(stream, "画像を読めませんでした"); return; }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(tmp, dest + ".tmp", true);
                    if (!File.Exists(dest)) File.Move(dest + ".tmp", dest); else File.Delete(dest + ".tmp");
                }
                catch (Exception ex) { SendError(stream, "写真を保存できませんでした（" + ex.GetType().Name + "）"); return; }
                finally { try { File.Delete(tmp); } catch { } }
            }
            Send(stream, 200, "application/json", "{\"ok\":true}");
        }

        internal static byte[] Thumb(string file, int max)
        {
            if (file == null || !File.Exists(file)) return null;
            bigWork.Wait();
            try
            {
                using (var bmp = Images.Thumb(file, max))
                using (var ms = new MemoryStream())
                {
                    if (bmp == null) return null;
                    var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                    var ps = new System.Drawing.Imaging.EncoderParameters(1);
                    ps.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                    bmp.Save(ms, codec, ps);
                    return ms.ToArray();
                }
            }
            catch { return null; }
            finally { bigWork.Release(); }
        }

        string DoAdd(string body)
        {
            var list = new List<Candidate>();
            if (Json.Parse(body) is Dictionary<string, object> d && d.TryGetValue("items", out var v) && v is List<object> items)
                foreach (var o in items.OfType<Dictionary<string, object>>())
                {
                    string S(string k) => o.TryGetValue(k, out var x) ? Convert.ToString(x)?.Trim() ?? "" : "";
                    var c = new Candidate
                    {
                        Name = S("name"), Cultivar = S("cultivar"), Genre = S("genre"), CatalogKey = Catalog.Get(S("key")) != null ? S("key") : "",
                        Source = "手動", SourceDetail = "スマホで登録", Date = DateTime.Today.ToString("yyyy-MM-dd"), Checked = true,
                    };
                    lock (tags)
                    {
                        var tag = tags.FirstOrDefault(x => x.id == S("photo"));
                        if (tag.file != null && File.Exists(tag.file)) { c.Photo = tag.file; c.PhotoTaken = tag.when; c.Date = tag.when.ToString("yyyy-MM-dd"); c.Source = "商品タグ"; }
                    }
                    if (c.Name.Length > 0 && c.Name.Length <= 60 && c.Cultivar.Length <= 60) list.Add(c);
                }
            if (list.Count == 0) return "登録する植物がありません（名前は 60 文字まで）";
            if (list.Count > 50) list = list.Take(50).ToList();
            var msg = Add(list);
            lock (tags)
                foreach (var c in list.Where(x => x.Photo != null)) { try { File.Delete(c.Photo); } catch { } tags.RemoveAll(x => x.file == c.Photo); }
            Logged?.Invoke(msg);
            return msg;
        }

        /// <summary>写真を受け取るときの大きさの上限（スマホで縮めてから送る）</summary>
        public const int MaxUpload = 12 * 1024 * 1024;

        static bool ReadRequest(NetworkStream s, out string method, out string path, out byte[] body)
        {
            method = path = ""; body = new byte[0];
            var buf = new MemoryStream();
            var one = new byte[4096];
            var headerEnd = -1;
            while (headerEnd < 0)
            {
                var n = s.Read(one, 0, one.Length);
                if (n <= 0) return false;
                buf.Write(one, 0, n);
                if (buf.Length > 16 * 1024) return false;
                headerEnd = IndexOf(buf.GetBuffer(), (int)buf.Length, "\r\n\r\n");
            }
            var all = buf.ToArray();
            var head = Encoding.ASCII.GetString(all, 0, headerEnd);
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return false;
            method = first[0];
            path = Uri.UnescapeDataString(first[1]);
            var len = 0;
            foreach (var l in lines.Skip(1))
            {
                var m = Regex.Match(l, @"^content-length:\s*(\d+)", RegexOptions.IgnoreCase);
                if (m.Success) len = int.Parse(m.Groups[1].Value);
            }
            var isUpload = Regex.IsMatch(path, @"/(photo/[^/]+|tag|sync/apply|sync/photo\?.*)$");
            if (len > (isUpload ? MaxUpload : 64 * 1024)) return false;
            var bodyBytes = new MemoryStream();
            bodyBytes.Write(all, headerEnd + 4, all.Length - headerEnd - 4);
            while (bodyBytes.Length < len)
            {
                var n = s.Read(one, 0, Math.Min(one.Length, len - (int)bodyBytes.Length));
                if (n <= 0) break;
                bodyBytes.Write(one, 0, n);
            }
            body = bodyBytes.ToArray();
            return true;
        }

        static int IndexOf(byte[] b, int len, string pat)
        {
            for (var i = 0; i + pat.Length <= len; i++)
            {
                var ok = true;
                for (var j = 0; j < pat.Length && ok; j++) ok = b[i + j] == pat[j];
                if (ok) return i;
            }
            return -1;
        }

        static void Send(Stream s, int code, string type, string text)
        {
            if (!type.Contains("charset")) type += "; charset=utf-8";
            Send(s, code, type, Encoding.UTF8.GetBytes(text));
        }

        static void Send(Stream s, int code, string type, byte[] body, string cache = "no-store")
        {
            var status = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 403 ? "Forbidden" : "Not Found";
            var head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: " + cache + "\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        /// <summary>家の中のネットワーク（プライベートアドレス）からのアクセスか</summary>
        public static bool IsHomeNetwork(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (a.GetAddressBytes()[0] & 0xFE) == 0xFC;
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 169 && b[1] == 254
                || b[0] == 100 && b[1] >= 64 && b[1] <= 127;   // Tailscale などの VPN（外出先から家のパソコンへ）
        }

        /// <summary>このパソコンの家の中のアドレス（Wi-Fi・有線のものを先に）</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<(string ip, int score)>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); } catch { continue; }
                    var hasGateway = false;
                    try { hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch { }
                    var virt = Regex.IsMatch(ni.Description + " " + ni.Name, "virtual|vmware|hyper-v|vethernet|virtualbox|wsl|docker|vpn|tap|bluetooth", RegexOptions.IgnoreCase);
                    foreach (var ua in props.UnicastAddresses)
                    {
                        var a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a) || a.ToString().StartsWith("169.254.")) continue;
                        var vpn = a.GetAddressBytes()[0] == 100;
                        list.Add((a.ToString(), (hasGateway ? 0 : 2) + (virt || vpn ? 4 : 0) + (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1) + (IsHomeNetwork(a) ? 0 : 20)));
                    }
                }
            }
            catch { }
            return list.OrderBy(x => x.score).Select(x => x.ip).Distinct().ToList();
        }

        public static string NewToken()
        {
            const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
            var bytes = new byte[12];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
        }

        // ------------------------------------------------------------ スマホのページ

        const string Icon = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'><rect width='64' height='64' rx='14' fill='#2f6b45'/><path d='M32 50V28M32 36c-10 0-16-6-16-16 10 0 16 6 16 16zm0-4c0-10 6-16 16-16 0 10-6 16-16 16z' stroke='#e9f5ec' stroke-width='4' fill='none' stroke-linecap='round'/></svg>";

        const string Page = @"<!DOCTYPE html>
<html lang=""ja""><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1,viewport-fit=cover"">
<meta name=""theme-color"" content=""#1b2a20""><meta name=""apple-mobile-web-app-capable"" content=""yes"">
<meta name=""apple-mobile-web-app-title"" content=""ガーデニング図鑑"">
<link rel=""icon"" href=""icon.svg""><link rel=""apple-touch-icon"" href=""icon.svg"">
<title>ガーデニング図鑑</title>
<style>
:root{--bg:#141a16;--panel:#1d2620;--line:#2c3a30;--text:#e8efe9;--sub:#9fb2a4;--accent:#5fbf7f;--amber:#e0a84a;--red:#e07a6a;--blue:#6aaee0;--dim:#6d7d71}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:16px/1.5 system-ui,-apple-system,'Hiragino Sans','Noto Sans JP',sans-serif;padding:0 14px calc(24px + env(safe-area-inset-bottom))}
.tabs{position:sticky;top:0;z-index:5;display:flex;gap:6px;background:var(--bg);padding:calc(10px + env(safe-area-inset-top)) 0 10px;margin-bottom:4px}
.tabs button{flex:1;font:bold 15px inherit;font-family:inherit;padding:10px;border-radius:10px;border:1px solid var(--line);background:var(--panel);color:var(--sub)}
.tabs button.on{background:var(--accent);border-color:var(--accent);color:#0d1a12}
h1{font-size:19px;margin:6px 0 4px}p.note{color:var(--sub);font-size:13px;margin:0 0 12px}
textarea{width:100%;min-height:110px;font:18px/1.5 inherit;font-family:inherit;color:var(--text);background:var(--panel);border:1px solid var(--line);border-radius:12px;padding:12px;resize:vertical}
textarea:focus,input:focus{outline:2px solid var(--accent);border-color:transparent}
.items{margin:12px 0;display:flex;flex-direction:column;gap:8px}
.item{background:var(--panel);border:1px solid var(--line);border-radius:12px;padding:10px;display:grid;grid-template-columns:32px 1fr;gap:6px 8px;align-items:center}
.item.off{opacity:.55}.item input[type=checkbox]{width:24px;height:24px;accent-color:var(--accent)}
.fields{display:grid;grid-template-columns:1fr 1fr;gap:6px}.fields input,.fields select{width:100%;font:15px inherit;font-family:inherit;color:var(--text);background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:7px}
.fields select{grid-column:1/3}.entry{grid-column:2;font-size:13px;color:var(--accent)}.entry.none{color:var(--dim)}.entry.dup{color:var(--amber)}
.big{position:sticky;bottom:calc(10px + env(safe-area-inset-bottom));box-shadow:0 4px 18px #0008;width:100%;font:bold 18px inherit;font-family:inherit;padding:14px;border:0;border-radius:12px;background:var(--accent);color:#0d1a12}
.big:disabled{background:var(--line);color:var(--dim)}
.sub{width:100%;margin-top:10px;font:15px inherit;font-family:inherit;padding:11px;border-radius:12px;border:1px solid var(--line);background:var(--panel);color:var(--text)}
.choices{display:flex;flex-wrap:wrap;gap:6px;margin:8px 0}.choices button{font:14px inherit;font-family:inherit;padding:6px 10px;border-radius:16px;border:1px solid var(--line);background:var(--panel);color:var(--text)}
.msg{position:fixed;left:12px;right:12px;bottom:calc(76px + env(safe-area-inset-bottom));z-index:9;padding:10px 12px;border-radius:10px;background:#21402c;color:#cfeed9;font-size:14px;display:none;box-shadow:0 4px 18px #000a}.msg.err{background:#4a2323;color:#f3cccc}
.hist{margin-top:16px;color:var(--sub);font-size:13px}.hist div{padding:4px 0;border-top:1px solid var(--line)}
.search{width:100%;font:16px inherit;font-family:inherit;color:var(--text);background:var(--panel);border:1px solid var(--line);border-radius:10px;padding:9px 12px}
.locs{display:flex;gap:6px;overflow-x:auto;padding:8px 0;scrollbar-width:none}.locs::-webkit-scrollbar{display:none}
.locs button{flex:none;font:14px inherit;font-family:inherit;padding:6px 12px;border-radius:16px;border:1px solid var(--line);background:var(--panel);color:var(--sub)}.locs button.on{background:#21402c;border-color:var(--accent);color:var(--text)}
.bulk{display:none;width:100%;margin:2px 0 8px;font:bold 15px inherit;font-family:inherit;padding:10px;border-radius:10px;border:1px solid var(--blue);background:#1b2c3a;color:#d6eaf8}
.count{color:var(--sub);font-size:13px;margin:2px 0 6px}
.row{display:grid;grid-template-columns:56px 1fr auto;gap:10px;align-items:center;padding:8px 0;border-top:1px solid var(--line)}
.row.dead{opacity:.5}.thumb{width:56px;height:56px;border-radius:10px;background:var(--panel) center/cover no-repeat;display:flex;align-items:center;justify-content:center;font-size:24px}
.nm{font-weight:600;line-height:1.3;word-break:break-all}.nm small{font-weight:400;color:var(--sub)}.meta{font-size:12px;color:var(--sub)}.meta .w{color:var(--amber)}
.acts{display:flex;gap:6px}.acts button{width:44px;height:44px;border-radius:12px;border:1px solid var(--line);background:var(--panel);font-size:19px;color:var(--text);padding:0}
.acts button.done{background:#1b2c3a;border-color:var(--blue)}.acts button.bloom.done{background:#3a2232;border-color:#d77fb0}
.empty{color:var(--sub);text-align:center;padding:30px 0}
.two{display:grid;grid-template-columns:1fr 1fr;gap:8px}.tagpic{grid-column:1/3;display:flex;gap:10px;align-items:center;font-size:14px;color:var(--sub)}.tagpic img{width:72px;height:72px;object-fit:cover;border-radius:8px}.item .choices{grid-column:1/3;margin:0}
.search.cv{margin:10px 0 0}.choices button small{color:var(--sub)}
[hidden]{display:none!important}
</style></head><body>
<div class=""tabs""><button id=""tabAdd"" class=""on"">🎤 登録</button><button id=""tabList"">🌿 一覧・水やり</button></div>
<section id=""pAdd"">
<h1>話して登録</h1>
<p class=""note"">入力欄をタップして、キーボードの <b>🎤 マイク</b>で「アジサイのアナベルと、バラのアイスバーグと、ミモザ」のように話してください。「と」「、」で区切ると、いくつでもまとめて登録できます。</p>
<textarea id=""t"" maxlength=""2000"" placeholder=""ここをタップしてマイクで話す""></textarea>
<input class=""search cv"" id=""cv"" type=""search"" maxlength=""60"" autocomplete=""off"" placeholder=""品種名だけで探す（例: アイスバーグ）"">
<div class=""choices"" id=""cvHits""></div>
<div class=""two""><button class=""sub"" id=""tagBtn"">📷 名札を続けて撮る</button><button class=""sub"" id=""tagPick"">🖼 写真からまとめて</button></div>
<div class=""items"" id=""items""></div>
<button class=""big"" id=""add"" disabled>登録する</button>
<div class=""hist"" id=""hist""></div>
</section>
<section id=""pList"" hidden>
<input class=""search"" id=""q"" type=""search"" placeholder=""名前でさがす"">
<div class=""locs"" id=""locs""></div>
<button class=""bulk"" id=""bulk""></button>
<div class=""count"" id=""count""></div>
<div id=""rows""></div>
</section>
<p class=""note"" id=""app"" hidden style=""margin-top:24px""><a id=""pair"" style=""color:var(--accent)"">📱 Android アプリとつなぐ</a><br>アプリがまだのときは、先に<a href=""https://github.com/oka3po/garden_zukan/releases/latest"" style=""color:var(--accent)"">配布ページ</a>の GardenZukan.apk を入れてください</p>
<div class=""msg"" id=""msg""></div>
<input type=""file"" id=""tagFile"" accept=""image/*"" capture=""environment"" hidden>
<input type=""file"" id=""tagFiles"" accept=""image/*"" multiple hidden>
<input type=""file"" id=""photoFile"" accept=""image/*"" hidden>
<script>
const base=location.pathname.replace(/\/$/,''),genres=__GENRES__;
const $=id=>document.getElementById(id);
const t=$('t'),box=$('items'),btn=$('add'),msg=$('msg'),hist=$('hist');
let items=[],picked=[],timer=null,seq=0,msgTimer=null;
function show(text,err){msg.textContent=text;msg.className='msg'+(err?' err':'');msg.style.display='block';clearTimeout(msgTimer);msgTimer=setTimeout(()=>msg.style.display='none',err?7000:3500)}
const offline='パソコンのアプリにつながりません。パソコンでガーデニング図鑑が起動しているか、スマホが同じ Wi-Fi につながっているか確かめてください。';
async function api(path,opt){const r=await fetch(base+path,opt);const j=await r.json();if(j.error)throw new Error(j.error);return j}
function fail(e){show(e instanceof TypeError?offline:e.message,true)}
// ---- タブ
function tab(list){$('pAdd').hidden=list;$('pList').hidden=!list;$('tabAdd').classList.toggle('on',!list);$('tabList').classList.toggle('on',list);if(list)loadList();history.replaceState(null,'',list?'#list':'#')}
$('tabAdd').onclick=()=>tab(false);$('tabList').onclick=()=>tab(true);
// ---- 話して登録
t.addEventListener('input',()=>{clearTimeout(timer);timer=setTimeout(preview,450)});
async function preview(){
  const text=t.value.trim(),my=++seq;
  if(!text){items=picked.slice();render();return}
  try{const j=await api('/parse',{method:'POST',body:text});if(my!==seq)return;items=picked.concat(j.items.map(x=>Object.assign(x,{on:!x.dup})));render()}
  catch(e){fail(e)}
}
function render(){
  box.innerHTML='';
  items.forEach(it=>box.appendChild(make(it)));
  count();
}
// 1 件分だけ作り直す（ほかの行を直している途中でも、入力を消さない）
function redraw(it){const old=it.el;if(old&&old.isConnected)old.replaceWith(make(it));count()}
function make(it){
  const d=document.createElement('div');it.el=d;d.className='item'+(it.on?'':' off');
  if(it.url){
    const p=document.createElement('div');p.className='tagpic';const im=new Image();im.src=it.url;const s=document.createElement('span');
    s.textContent=it.state==='wait'?'文字を読んでいます…':it.state==='err'?'送れませんでした。':it.name?'':it.canRead===false?'このパソコンでは文字を読めません。植物名を入れてください':'植物名が分かりません。下から選ぶか、入れてください';
    p.append(im,s);
    if(it.state==='err'){const r=document.createElement('button');r.className='sub';r.style.width='auto';r.style.margin='0';r.textContent='もう一度';r.onclick=()=>{it.state='wait';redraw(it);queue.push(it);work()};p.append(r)}
    d.append(p);if(it.state)return d;
  }
  const cb=document.createElement('input');cb.type='checkbox';cb.checked=it.on;cb.onchange=()=>{it.on=cb.checked;d.classList.toggle('off',!it.on);count()};
  const f=document.createElement('div');f.className='fields';
  const n=document.createElement('input');n.value=it.name;n.placeholder='植物名';n.oninput=()=>{it.name=n.value;it.key='';count()};
  const c=document.createElement('input');c.value=it.cultivar;c.placeholder='品種名';c.oninput=()=>it.cultivar=c.value;
  const g=document.createElement('select');genres.forEach(x=>{const o=document.createElement('option');o.textContent=x;o.selected=x===it.genre;g.appendChild(o)});g.onchange=()=>it.genre=g.value;
  f.append(n,c,g);
  const e=document.createElement('div');e.className='entry'+(it.dup?' dup':it.entry?'':' none');
  e.textContent=(it.same?'取り込み済み？・':it.dup?(it.url?'登録済み（写真と購入の記録を追加）・':'登録済み・'):'')+(it.entry?'図鑑: '+it.entry:'図鑑にありません（名前だけ登録します）');
  d.append(cb,f,document.createElement('span'),e);
  if(it.lines&&it.lines.length>1||it.lines&&!it.name&&it.lines.length){const ch=document.createElement('div');ch.className='choices';
    it.lines.forEach(l=>{const b=document.createElement('button');b.textContent=l;b.onclick=()=>useLine(it,l);ch.appendChild(b)});d.append(ch)}
  return d;
}
function count(){const n=items.filter(x=>x.on&&!x.state&&x.name.trim()).length,w=items.filter(x=>x.state==='wait').length;btn.disabled=n===0||w>0;btn.textContent=w?'読み取り中…（残り '+w+' 枚）':n?n+' 件を登録する':'登録する'}
btn.onclick=async()=>{
  clearTimeout(timer);
  const list=items.filter(x=>x.on&&!x.state&&x.name.trim());
  if(!list.length)return;
  btn.disabled=true;
  try{
    // 一度に送るのは 40 件まで。送れた分から一覧を外すので、途中で切れても二重に登録しない
    let last='';
    for(let i=0;i<list.length;i+=40){
      const part=list.slice(i,i+40);
      const j=await api('/add',{method:'POST',body:JSON.stringify({items:part.map(x=>({name:x.name,cultivar:x.cultivar,genre:x.genre,key:x.key||'',photo:x.photo||''}))})});
      last=j.message;drop(part);
      const h=document.createElement('div');h.textContent=new Date().toLocaleTimeString('ja-JP',{hour:'2-digit',minute:'2-digit'})+'  '+part.map(x=>x.name+(x.cultivar?'「'+x.cultivar+'」':'')).join('、');hist.prepend(h);
    }
    show('✓ '+(list.length>40?list.length+' 件を送りました':last)+'。続けて登録できます。');
    // 名前がまだの名札だけ残す
    drop(items.filter(x=>!(x.url&&x.on)));t.value='';render();listData=null;
  }catch(e){fail(e);render()}
};
function drop(list){const s=new Set(list);list.forEach(x=>{if(x.url)URL.revokeObjectURL(x.url)});items=items.filter(x=>!s.has(x));picked=picked.filter(x=>!s.has(x))}
// ---- 品種名だけで探して、候補をタップで下の一覧に足す
const cv=$('cv');let cvTimer=null,cvSeq=0,lastName='';
cv.addEventListener('input',()=>{clearTimeout(cvTimer);cvTimer=setTimeout(suggest,250)});
async function suggest(){
  const my=++cvSeq,w=cv.value.trim(),ch=$('cvHits');if(!w){ch.innerHTML='';return}
  try{
    const j=await api('/suggest',{method:'POST',body:w+'\n'+lastName});if(my!==cvSeq)return;ch.innerHTML='';
    j.items.forEach(it=>{const b=document.createElement('button');b.textContent=it.name+(it.cultivar?'「'+it.cultivar+'」':'');
      if(it.dup||it.guess){const s=document.createElement('small');s.textContent=it.dup?' 登録済み':' として';b.appendChild(s)}
      b.onclick=()=>pick(it);ch.appendChild(b)});
    if(!j.items.length)ch.textContent='候補がありません';
  }catch(e){fail(e)}
}
function pick(it){
  lastName=it.name;cvSeq++;clearTimeout(cvTimer);cv.value='';$('cvHits').innerHTML='';cv.focus();
  if(picked.some(x=>x.name===it.name&&x.cultivar===it.cultivar)){show('もう下の一覧に入っています');return}
  it.on=true;picked.push(it);items.splice(picked.length-1,0,it);render();
}
// ---- 写真を小さくして送る（スマホの写真は大きいので）
function shrink(file,max){return new Promise((ok,ng)=>{const u=URL.createObjectURL(file),img=new Image();
  img.onload=()=>{const s=Math.min(1,max/Math.max(img.width,img.height)),c=document.createElement('canvas');c.width=Math.round(img.width*s);c.height=Math.round(img.height*s);
    c.getContext('2d').drawImage(img,0,0,c.width,c.height);URL.revokeObjectURL(u);c.toBlob(b=>b?ok(b):ng(new Error('画像を読めませんでした')),'image/jpeg',.85)};
  img.onerror=()=>{URL.revokeObjectURL(u);ng(new Error('画像を読めませんでした'))};img.src=u})}
// ---- 名札を何枚でも読む（続けて撮る・写真からまとめて選ぶ）。1 枚ずつ順に送る
$('tagBtn').onclick=()=>$('tagFile').click();$('tagPick').onclick=()=>$('tagFiles').click();
$('tagFile').onchange=$('tagFiles').onchange=e=>{
  const fs=[...e.target.files];e.target.value='';if(!fs.length)return;
  fs.forEach(f=>{const it={file:f,url:URL.createObjectURL(f),state:'wait',on:true,name:'',cultivar:'',genre:genres[genres.length-1]};picked.push(it);items.splice(picked.length-1,0,it);
    const next=items[picked.length];if(next&&next.el&&next.el.isConnected)next.el.before(make(it));else box.appendChild(make(it));queue.push(it)});
  count();show(fs.length>1?fs.length+' 枚を読んでいます…':'読んでいます。続けて次の名札を撮れます');work();
};
const queue=[];let working=false;
async function work(){
  if(working)return;working=true;
  while(queue.length){
    const it=queue.shift();
    try{const j=await api('/tag?t='+(it.file.lastModified||Date.now()),{method:'POST',body:await shrink(it.file,2400)});Object.assign(it,j,{state:'',on:!j.same,file:null})}
    catch(e){it.state='err';fail(e)}
    redraw(it);
  }
  working=false;
}
async function useLine(it,l){
  try{const j=await api('/line',{method:'POST',body:l+'\n'+it.name});Object.assign(it,j,{key:'',on:true});redraw(it)}catch(e){fail(e)}
}
// ---- 一覧・水やり
let listData=null,loc='',photoFor=null;
async function loadList(){try{listData=await api('/plants');drawLocs();drawRows()}catch(e){fail(e)}}
function drawLocs(){const box=$('locs');box.innerHTML='';['',...listData.locations].forEach(l=>{const b=document.createElement('button');b.textContent=l||'すべて';b.className=l===loc?'on':'';b.onclick=()=>{loc=l;drawLocs();drawRows()};box.appendChild(b)})}
function visible(){const q=$('q').value.trim().toLowerCase();return listData.plants.filter(p=>(!loc||p.location===loc)&&(!q||(p.name+' '+p.cultivar+' '+p.genre+' '+p.location).toLowerCase().includes(q)))}
$('q').addEventListener('input',()=>listData&&drawRows());
function drawRows(){
  const rows=$('rows'),vis=visible();rows.innerHTML='';
  $('count').textContent=vis.length+' 種類';
  const alive=vis.filter(p=>p.alive&&!p.waterToday);const bulk=$('bulk');
  bulk.style.display=loc&&alive.length>1?'block':'none';bulk.textContent='💧 「'+loc+'」の '+alive.length+' 件にまとめて水やり';
  bulk.onclick=()=>log(alive.map(p=>p.id),'水やり');
  if(!vis.length){rows.innerHTML='<div class=""empty"">当てはまる植物がありません</div>';return}
  vis.forEach(p=>{
    const r=document.createElement('div');r.className='row'+(p.alive?'':' dead');
    const th=document.createElement('div');th.className='thumb';th.textContent='🌱';
    const im=new Image();im.onload=()=>{th.textContent='';th.style.backgroundImage='url('+im.src+')'};
    io.observe(th);th._src=base+'/thumb/'+encodeURIComponent(p.id)+'?n='+p.photos;th._img=im;
    const tx=document.createElement('div');
    const nm=document.createElement('div');nm.className='nm';nm.textContent=p.name;if(p.cultivar){const s=document.createElement('small');s.textContent=' '+p.cultivar;nm.appendChild(s)}
    const mt=document.createElement('div');mt.className='meta';
    mt.textContent=[p.location,p.water?'💧 '+p.water:'💧 記録なし'].filter(x=>x).join(' · ');
    if(p.warn){const w=document.createElement('span');w.className='w';w.textContent=' · '+p.warn;mt.appendChild(w)}
    tx.append(nm,mt);
    const a=document.createElement('div');a.className='acts';
    if(p.alive){
      a.append(act('💧',p.waterToday,'',()=>log([p.id],'水やり'),'水やり'),act('✿',p.bloomToday,'bloom',()=>log([p.id],'咲いた'),'今日咲いた'));
    }
    a.append(act('📷',false,'',()=>{photoFor=p;$('photoFile').click()},'写真を入れる'));
    r.append(th,tx,a);rows.appendChild(r);
  });
}
const io=new IntersectionObserver(es=>es.forEach(e=>{if(e.isIntersecting){io.unobserve(e.target);e.target._img.src=e.target._src}}),{rootMargin:'200px'});
function act(icon,done,cls,fn,label){const b=document.createElement('button');b.textContent=icon;b.className=(cls+' '+(done?'done':'')).trim();b.setAttribute('aria-label',label);b.title=label;b.onclick=fn;return b}
async function log(ids,kind){try{const j=await api('/log',{method:'POST',body:JSON.stringify({ids,kind})});show('✓ '+j.message);await loadList()}catch(e){fail(e)}}
$('photoFile').onchange=async e=>{
  const f=e.target.files[0];e.target.value='';const p=photoFor;if(!f||!p)return;
  show('写真を送っています…');
  try{const j=await api('/photo/'+encodeURIComponent(p.id)+'?t='+(f.lastModified||Date.now()),{method:'POST',body:await shrink(f,2400)});show('✓ '+j.message);await loadList()}catch(e){fail(e)}
};
if(/Android/.test(navigator.userAgent)){$('app').hidden=false;$('pair').href='gardenzukan://pair?u='+encodeURIComponent(location.origin+base)}
if(location.hash==='#list')tab(true);
</script></body></html>";
    }

    /// <summary>パソコン側の画面: 受け付けのオン・オフと、スマホで読み取る QR コード</summary>
    public class PhoneForm : Form
    {
        readonly Settings settings;
        readonly Func<string> start;
        readonly Action stop;
        readonly Func<PhoneServer> server;
        readonly CheckBox chkOn;
        readonly PictureBox pic;
        readonly ComboBox cmbIp;
        readonly TextBox txtUrl;
        readonly Label lblState;
        readonly ListBox log;
        PhoneServer hooked;

        /// <param name="start">受け付けを始める（だめなら理由の文を返す）</param>
        public PhoneForm(Settings settings, Func<string> start, Action stop, Func<PhoneServer> server)
        {
            this.settings = settings;
            this.start = start;
            this.stop = stop;
            this.server = server;
            Ui.Setup(this, "スマホで使う（話して登録・一覧・水やり・写真）", new Size(620, 840));
            var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16, 12, 16, 4) };
            var note = Ui.Note("スマホのブラウザで、話して植物を登録したり、庭で一覧を見て水やり・咲いた日を記録したり、撮った写真をギャラリーに入れたりできます。名札を撮って登録もできます。スマホの QR コードの読み取り（カメラ）で下のコードを読むと、ページが開きます。\n" +
                "・スマホとこのパソコンが同じ Wi-Fi（家のネットワーク）につながっていて、このアプリが起動している間だけ使えます。\n" +
                "・ページを開いたら、キーボードのマイクで話します。ホーム画面に追加しておくと、次からすぐ開けます。\n" +
                "・初めて受け付けを始めるとき、Windows のファイアウォールの確認が出たら「プライベート ネットワーク」で許可してください。");
            note.MaximumSize = new Size(570, 0);
            p.Controls.Add(note);
            chkOn = new CheckBox { Text = "スマホから使えるようにする（このアプリが起動している間）", AutoSize = true, Checked = settings.PhoneOn, Margin = new Padding(3, 8, 3, 6) };
            chkOn.CheckedChanged += (s, e) => Toggle();
            p.Controls.Add(chkOn);
            lblState = new Label { AutoSize = true, MaximumSize = new Size(570, 0), ForeColor = Theme.P.Sub, Margin = new Padding(3, 0, 3, 6) };
            p.Controls.Add(lblState);
            pic = new PictureBox { Size = new Size(260, 260), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Margin = new Padding(3, 4, 3, 6) };
            p.Controls.Add(pic);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = "このパソコンのアドレス", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 7, 6, 3) });
            cmbIp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
            cmbIp.SelectedIndexChanged += (s, e) => ShowUrl();
            row.Controls.Add(cmbIp);
            p.Controls.Add(row);
            txtUrl = new TextBox { ReadOnly = true, Width = 560, Font = Ui.F(10f), Margin = new Padding(3, 4, 3, 4) };
            p.Controls.Add(txtUrl);
            var btns = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            var btnOpen = Ui.Button("このパソコンで開いてみる");
            btnOpen.Click += (s, e) => { if (txtUrl.Text != "") Ui.OpenUrl(txtUrl.Text.Replace(cmbIp.Text, "localhost")); };
            var btnNew = Ui.Button("アドレスを作り直す");
            btnNew.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "アドレス（合言葉）を新しくします。スマホでは QR コードを読み直してください（ホーム画面に追加したものも作り直し）。", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                settings.PhoneToken = PhoneServer.NewToken();
                settings.Save();
                if (settings.PhoneOn) { stop(); Toggle(); } else ShowUrl();
            };
            btns.Controls.Add(btnOpen);
            btns.Controls.Add(btnNew);
            p.Controls.Add(btns);
            p.Controls.Add(new Label { Text = "スマホから登録した植物", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 6, 3, 2) });
            log = new ListBox { Width = 560, Height = 110, IntegralHeight = false };
            p.Controls.Add(log);

            var close = Ui.Button("閉じる", true);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(close));

            foreach (var ip in PhoneServer.LocalAddresses()) cmbIp.Items.Add(ip);
            if (cmbIp.Items.Count > 0) cmbIp.SelectedIndex = 0;
            Hook();
            ShowState(null);
            FormClosed += (s, e) => { if (hooked != null) hooked.Logged -= OnLogged; };
        }

        void Toggle()
        {
            settings.PhoneOn = chkOn.Checked;
            settings.Save();
            string err = null;
            if (chkOn.Checked) err = start(); else stop();
            if (err != null)
            {
                settings.PhoneOn = false;
                settings.Save();
                chkOn.Checked = false;
            }
            Hook();
            ShowState(err);
        }

        void Hook()
        {
            if (hooked != null) hooked.Logged -= OnLogged;
            hooked = server();
            if (hooked != null) hooked.Logged += OnLogged;
        }

        void OnLogged(string msg)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((Action)(() => log.Items.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + msg)));
        }

        void ShowState(string err)
        {
            if (err != null) lblState.Text = "受け付けを始められませんでした: " + err;
            else if (server() == null) lblState.Text = "受け付けていません。上のチェックを付けると QR コードが出ます。";
            else if (cmbIp.Items.Count == 0) lblState.Text = "このパソコンの家のネットワークのアドレスが見つかりません。Wi-Fi か有線につながっているか確かめてください。";
            else lblState.Text = "受け付けています（ポート " + server().Port + "）。スマホのカメラで QR コードを読み取ってください。";
            lblState.ForeColor = err != null ? Theme.P.Amber : server() != null ? Theme.P.Accent : Theme.P.Sub;
            ShowUrl();
        }

        void ShowUrl()
        {
            var on = server() != null && cmbIp.SelectedItem != null;
            txtUrl.Text = on ? "http://" + cmbIp.SelectedItem + ":" + server().Port + "/" + settings.PhoneToken : "";
            pic.Image?.Dispose();
            pic.Image = on ? Qr.Image(txtUrl.Text, 8) : null;
            pic.Visible = on;
        }
    }
}
