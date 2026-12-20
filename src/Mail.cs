using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GardenZukan
{
    /// <summary>メール 1 通（取り込みに使う分だけ）</summary>
    public class MailMessage
    {
        public string From = "", Subject = "", Body = "";
        public DateTime Date;
        public string FromName => Regex.Replace(From, @"\s*<[^>]*>\s*", "").Trim('"', ' ') is var n && n != "" ? n : From;
    }

    /// <summary>メールの中身（MIME）を読む。.eml ファイルと IMAP の両方で使う</summary>
    public static class Mime
    {
        public static MailMessage Parse(byte[] raw)
        {
            var m = new MailMessage();
            var (headers, body) = Split(raw);
            m.From = DecodeWords(Header(headers, "From"));
            m.Subject = DecodeWords(Header(headers, "Subject"));
            var date = Header(headers, "Date");
            date = Regex.Replace(date, @"\s*\([^)]*\)\s*$", "");
            if (DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) m.Date = d.LocalDateTime;
            var plain = new List<string>();
            var html = new List<string>();
            Walk(headers, body, plain, html, 0);
            m.Body = plain.Count > 0 ? string.Join("\n", plain) : string.Join("\n", html.Select(HtmlToText));
            return m;
        }

        static (string headers, byte[] body) Split(byte[] raw)
        {
            // 空行（CRLFCRLF または LFLF）でヘッダーと本文に分ける
            for (var i = 0; i < raw.Length - 1; i++)
            {
                if (raw[i] == '\n' && raw[i + 1] == '\n') return (Latin(raw, 0, i), Sub(raw, i + 2));
                if (i < raw.Length - 3 && raw[i] == '\r' && raw[i + 1] == '\n' && raw[i + 2] == '\r' && raw[i + 3] == '\n') return (Latin(raw, 0, i), Sub(raw, i + 4));
            }
            return (Latin(raw, 0, raw.Length), new byte[0]);
        }

        static string Latin(byte[] b, int start, int len) => Encoding.GetEncoding(28591).GetString(b, start, len);
        static byte[] Sub(byte[] b, int start) { var r = new byte[b.Length - start]; Array.Copy(b, start, r, 0, r.Length); return r; }

        static string Header(string headers, string name)
        {
            // 折り返しをつなげてから探す
            var unfolded = Regex.Replace(headers, @"\r?\n[ \t]+", " ");
            var m = Regex.Match(unfolded, "^" + Regex.Escape(name) + @":[ \t]*(.*)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            var v = m.Groups[1].Value.TrimEnd('\r');
            // 8bit のまま UTF-8 で書かれたヘッダー
            var bytes = Encoding.GetEncoding(28591).GetBytes(v);
            if (bytes.Any(b => b >= 0x80)) { try { v = new UTF8Encoding(false, true).GetString(bytes); } catch { } }
            return v;
        }

        static string Param(string header, string name)
        {
            var m = Regex.Match(header, name + @"\s*=\s*(?:""([^""]*)""|([^;\s]+))", RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "";
        }

        static void Walk(string headers, byte[] body, List<string> plain, List<string> html, int depth)
        {
            if (depth > 8) return;
            var type = Header(headers, "Content-Type");
            var lower = type.ToLowerInvariant();
            if (lower.StartsWith("multipart/"))
            {
                var boundary = Param(type, "boundary");
                if (boundary == "") return;
                var text = Latin(body, 0, body.Length);
                var parts = text.Split(new[] { "--" + boundary }, StringSplitOptions.None);
                for (var i = 1; i < parts.Length; i++)
                {
                    var p = parts[i];
                    if (p.StartsWith("--")) break;
                    var bytes = Encoding.GetEncoding(28591).GetBytes(p.TrimStart('\r', '\n'));
                    var (h, b) = Split(bytes);
                    Walk(h, b, plain, html, depth + 1);
                }
                return;
            }
            if (lower.StartsWith("message/rfc822"))
            {
                var (h, b) = Split(body);
                Walk(h, b, plain, html, depth + 1);
                return;
            }
            if (lower != "" && !lower.StartsWith("text/")) return;
            if (Header(headers, "Content-Disposition").ToLowerInvariant().StartsWith("attachment")) return;
            var enc = Header(headers, "Content-Transfer-Encoding").Trim().ToLowerInvariant();
            byte[] data = body;
            if (enc == "base64") data = Base64(Latin(body, 0, body.Length));
            else if (enc == "quoted-printable") data = QuotedPrintable(Latin(body, 0, body.Length), false);
            var s = Decode(data, Param(type, "charset"));
            if (lower.StartsWith("text/html")) html.Add(s); else plain.Add(s);
        }

        static byte[] Base64(string s)
        {
            var clean = Regex.Replace(s, @"[^A-Za-z0-9+/=]", "");
            clean = clean.TrimEnd('=');
            clean = clean.PadRight(clean.Length + (4 - clean.Length % 4) % 4, '=');
            try { return Convert.FromBase64String(clean); } catch { return new byte[0]; }
        }

        static byte[] QuotedPrintable(string s, bool underscoreIsSpace)
        {
            var o = new List<byte>(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '=' && i + 1 < s.Length && (s[i + 1] == '\r' || s[i + 1] == '\n'))
                {
                    i++; if (s[i] == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
                    continue;
                }
                if (c == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
                {
                    o.Add(Convert.ToByte(s.Substring(i + 1, 2), 16)); i += 2; continue;
                }
                if (c == '_' && underscoreIsSpace) { o.Add(0x20); continue; }
                o.Add((byte)c);
            }
            return o.ToArray();
        }

        public static string Decode(byte[] data, string charset)
        {
            charset = (charset ?? "").Trim().ToLowerInvariant();
            if (charset == "" )
            {
                // 文字コードの指定がない: UTF-8 として読めればそれ、だめなら Shift_JIS
                try { return new UTF8Encoding(false, true).GetString(data); } catch { charset = "shift_jis"; }
            }
            if (charset == "x-sjis" || charset == "sjis" || charset == "cp932" || charset == "windows-31j") charset = "shift_jis";
            try { return Encoding.GetEncoding(charset).GetString(data); }
            catch { return Encoding.UTF8.GetString(data); }
        }

        /// <summary>=?ISO-2022-JP?B?...?= の形の言葉を戻す</summary>
        public static string DecodeWords(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // 続いている encoded-word の間の空白は消す
            s = Regex.Replace(s, @"(\?=)\s+(=\?)", "$1$2");
            return Regex.Replace(s, @"=\?([^?]+)\?([BbQq])\?([^?]*)\?=", m =>
            {
                var charset = m.Groups[1].Value.Split('*')[0];
                var bytes = m.Groups[2].Value.ToUpperInvariant() == "B" ? Base64(m.Groups[3].Value) : QuotedPrintable(m.Groups[3].Value, true);
                return Decode(bytes, charset);
            });
        }

        public static string HtmlToText(string html)
        {
            var s = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<\s*(br|/p|/div|/tr|/li|/h\d|/td|/th)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<\s*(td|th)\b[^>]*>", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", "");
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"[ \t\u00a0]+", " ");
            s = Regex.Replace(s, @"\n\s*\n+", "\n");
            return s.Trim();
        }

        public static MailMessage ReadFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".txt" || ext == ".html" || ext == ".htm")
            {
                var text = Decode(bytes, "");
                return new MailMessage { Subject = Path.GetFileNameWithoutExtension(path), Body = ext == ".txt" ? text : HtmlToText(text), Date = File.GetLastWriteTime(path) };
            }
            return Parse(bytes);
        }
    }

    /// <summary>最小限の IMAP（SSL）。購入のメールを探して読むだけ</summary>
    public class Imap : IDisposable
    {
        TcpClient tcp;
        SslStream ssl;
        int tag;
        public bool IsGmail { get; private set; }
        readonly List<byte> buffer = new List<byte>();

        public void Connect(string host, int port, string user, string password)
        {
            tcp = new TcpClient();
            var ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(15000)) throw new IOException(host + " に接続できませんでした");
            tcp.EndConnect(ar);
            tcp.ReceiveTimeout = 60000;
            ssl = new SslStream(tcp.GetStream());
            ssl.AuthenticateAsClient(host);
            ReadLine();   // あいさつ
            var cap = Command("CAPABILITY");
            IsGmail = cap.Any(l => l.Contains("X-GM-EXT-1"));
            var r = Command("LOGIN " + Quote(user) + " " + Quote(password), throwOnError: false);
            if (!r.Last().Contains(" OK"))
                throw new IOException("ログインできませんでした。Gmail の場合は「アプリ パスワード」を使ってください。\n" + r.Last());
        }

        /// <summary>購入に関係しそうなメールの番号を探す（新しい順）</summary>
        public List<int> Search(int years, IEnumerable<string> words)
        {
            var since = DateTime.Today.AddYears(-years).ToString("d-MMM-yyyy", CultureInfo.InvariantCulture);
            List<string> r;
            if (IsGmail)
            {
                Command("SELECT \"[Gmail]/All Mail\"", throwOnError: false, fallback: "SELECT INBOX");
                var q = "(" + string.Join(" OR ", words.Select(w => w.Contains(" ") ? "\"" + w + "\"" : w)) + ") (注文 OR 購入 OR 発送 OR 出荷 OR お買い上げ OR order) after:" + DateTime.Today.AddYears(-years).ToString("yyyy/MM/dd");
                r = CommandWithLiteral("SEARCH CHARSET UTF-8 X-GM-RAW", q);
            }
            else
            {
                Command("SELECT INBOX");
                r = Command("SEARCH SINCE " + since);
            }
            var ids = new List<int>();
            foreach (var line in r.Where(l => l.StartsWith("* SEARCH")))
                ids.AddRange(line.Substring(8).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0));
            ids.Reverse();
            return ids;
        }

        /// <summary>件名・差出人だけ読む（大量にあるときの絞り込み用）</summary>
        public MailMessage FetchHeader(int id)
        {
            var raw = FetchRaw(id, "BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)]");
            return raw == null ? null : Mime.Parse(raw);
        }

        public MailMessage Fetch(int id)
        {
            var raw = FetchRaw(id, "BODY.PEEK[]");
            return raw == null ? null : Mime.Parse(raw);
        }

        byte[] FetchRaw(int id, string item)
        {
            var t = "a" + (++tag);
            Send(t + " FETCH " + id + " (" + item + ")");
            byte[] data = null;
            while (true)
            {
                var line = ReadLine();
                var m = Regex.Match(line, @"\{(\d+)\}$");
                if (m.Success && data == null) data = ReadBytes(int.Parse(m.Groups[1].Value));
                if (line.StartsWith(t + " ")) break;
            }
            return data;
        }

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        void Send(string line)
        {
            var b = Encoding.UTF8.GetBytes(line + "\r\n");
            ssl.Write(b, 0, b.Length);
            ssl.Flush();
        }

        List<string> Command(string cmd, bool throwOnError = true, string fallback = null)
        {
            var t = "a" + (++tag);
            Send(t + " " + cmd);
            var lines = new List<string>();
            while (true)
            {
                var line = ReadLine();
                var m = Regex.Match(line, @"\{(\d+)\}$");
                if (m.Success) ReadBytes(int.Parse(m.Groups[1].Value));
                lines.Add(line);
                if (line.StartsWith(t + " ")) break;
            }
            if (!lines.Last().StartsWith(t + " OK"))
            {
                if (fallback != null) return Command(fallback, throwOnError);
                if (throwOnError) throw new IOException("メールサーバーがエラーを返しました: " + lines.Last());
            }
            return lines;
        }

        List<string> CommandWithLiteral(string cmd, string literal)
        {
            var bytes = Encoding.UTF8.GetBytes(literal);
            var t = "a" + (++tag);
            Send(t + " " + cmd + " {" + bytes.Length + "}");
            var cont = ReadLine();
            if (!cont.StartsWith("+")) throw new IOException("メールサーバーが検索を受け付けませんでした: " + cont);
            ssl.Write(bytes, 0, bytes.Length);
            Send("");
            var lines = new List<string>();
            while (true)
            {
                var line = ReadLine();
                lines.Add(line);
                if (line.StartsWith(t + " ")) break;
            }
            if (!lines.Last().StartsWith(t + " OK")) throw new IOException("検索できませんでした: " + lines.Last());
            return lines;
        }

        void Fill()
        {
            var b = new byte[16384];
            var n = ssl.Read(b, 0, b.Length);
            if (n <= 0) throw new IOException("メールサーバーとの接続が切れました");
            for (var i = 0; i < n; i++) buffer.Add(b[i]);
        }

        string ReadLine()
        {
            while (true)
            {
                var i = buffer.IndexOf((byte)'\n');
                if (i >= 0)
                {
                    var s = Encoding.UTF8.GetString(buffer.GetRange(0, i).ToArray()).TrimEnd('\r');
                    buffer.RemoveRange(0, i + 1);
                    return s;
                }
                Fill();
            }
        }

        byte[] ReadBytes(int n)
        {
            while (buffer.Count < n) Fill();
            var r = buffer.GetRange(0, n).ToArray();
            buffer.RemoveRange(0, n);
            return r;
        }

        public void Dispose()
        {
            try { if (ssl != null) Command("LOGOUT", throwOnError: false); } catch { }
            ssl?.Dispose();
            tcp?.Close();
        }
    }
}
