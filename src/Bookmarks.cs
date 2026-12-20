using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GardenZukan
{
    public class Bookmark
    {
        public string Title = "", Url = "";
        public DateTime Added;
    }

    /// <summary>ブックマークのフォルダ（中のブックマークとサブフォルダ）</summary>
    public class BookmarkFolder
    {
        public string Name = "";
        public readonly List<Bookmark> Items = new List<Bookmark>();
        public readonly List<BookmarkFolder> Folders = new List<BookmarkFolder>();
        public int TotalCount => Items.Count + Folders.Sum(f => f.TotalCount);
        public IEnumerable<Bookmark> All() => Items.Concat(Folders.SelectMany(f => f.All()));
    }

    /// <summary>ブラウザのブックマークを読む（Chrome・Edge・Brave は直接、ほかは書き出した HTML から）</summary>
    public static class Bookmarks
    {
        public class Source
        {
            public string Browser, Profile, Path;
            public override string ToString() => Browser + (Profile == "Default" ? "" : "（" + Profile + "）");
        }

        /// <summary>この PC にあるブラウザのブックマークファイルを探す</summary>
        public static List<Source> Find()
        {
            var list = new List<Source>();
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var browsers = new[]
            {
                ("Google Chrome", @"Google\Chrome\User Data"),
                ("Microsoft Edge", @"Microsoft\Edge\User Data"),
                ("Brave", @"BraveSoftware\Brave-Browser\User Data"),
                ("Vivaldi", @"Vivaldi\User Data"),
            };
            foreach (var (name, rel) in browsers)
            {
                try
                {
                    var dir = Path.Combine(local, rel);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var profile in Directory.GetDirectories(dir))
                    {
                        var file = Path.Combine(profile, "Bookmarks");
                        if (File.Exists(file)) list.Add(new Source { Browser = name, Profile = ProfileName(profile), Path = file });
                    }
                }
                catch { }
            }
            return list;
        }

        static string ProfileName(string profileDir)
        {
            var name = Path.GetFileName(profileDir);
            try
            {
                // Preferences にあるプロフィールの表示名
                var pref = Path.Combine(profileDir, "Preferences");
                if (File.Exists(pref))
                {
                    var m = Regex.Match(File.ReadAllText(pref, Encoding.UTF8), "\"profile\"\\s*:\\s*\\{[^{}]*?\"name\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) return Regex.Unescape(m.Groups[1].Value);
                }
            }
            catch { }
            return name;
        }

        public static BookmarkFolder Load(string path)
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            if (text.TrimStart().StartsWith("{")) return FromChromeJson(text);
            return FromHtml(text);
        }

        static BookmarkFolder FromChromeJson(string text)
        {
            var root = new BookmarkFolder { Name = "ブックマーク" };
            if (!(Json.Parse(text) is Dictionary<string, object> d) || !(d.TryGetValue("roots", out var r) && r is Dictionary<string, object> roots)) return root;
            var names = new Dictionary<string, string> { ["bookmark_bar"] = "ブックマーク バー", ["other"] = "その他のブックマーク", ["synced"] = "モバイルのブックマーク" };
            foreach (var kv in roots)
                if (kv.Value is Dictionary<string, object> node)
                {
                    var f = ChromeNode(node);
                    if (names.TryGetValue(kv.Key, out var n)) f.Name = n;
                    if (f.TotalCount > 0) root.Folders.Add(f);
                }
            return root;
        }

        static BookmarkFolder ChromeNode(Dictionary<string, object> node)
        {
            var f = new BookmarkFolder { Name = node.TryGetValue("name", out var n) ? n as string ?? "" : "" };
            if (!(node.TryGetValue("children", out var c) && c is List<object> children)) return f;
            foreach (var ch in children.OfType<Dictionary<string, object>>())
            {
                var type = ch.TryGetValue("type", out var t) ? t as string : "";
                if (type == "folder") f.Folders.Add(ChromeNode(ch));
                else if (type == "url")
                {
                    var b = new Bookmark { Title = ch.TryGetValue("name", out var nm) ? nm as string ?? "" : "", Url = ch.TryGetValue("url", out var u) ? u as string ?? "" : "" };
                    // Chrome の日時は 1601 年 1 月 1 日からのマイクロ秒
                    if (ch.TryGetValue("date_added", out var da) && long.TryParse(da as string, out var us) && us > 0)
                        try { b.Added = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(us * 10).ToLocalTime(); } catch { }
                    f.Items.Add(b);
                }
            }
            return f;
        }

        /// <summary>Netscape 形式の HTML（Firefox・Safari・各ブラウザの「ブックマークをエクスポート」）</summary>
        static BookmarkFolder FromHtml(string html)
        {
            var root = new BookmarkFolder { Name = "ブックマーク" };
            var stack = new Stack<BookmarkFolder>();
            stack.Push(root);
            BookmarkFolder pendingFolder = null;
            foreach (Match m in Regex.Matches(html, @"<H3[^>]*>(?<f>.*?)</H3>|<A\s(?<attr>[^>]*)>(?<t>.*?)</A>|<DL>|</DL>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                var v = m.Value.ToUpperInvariant();
                if (m.Groups["f"].Success)
                {
                    pendingFolder = new BookmarkFolder { Name = System.Net.WebUtility.HtmlDecode(m.Groups["f"].Value) };
                    stack.Peek().Folders.Add(pendingFolder);
                }
                else if (v == "<DL>")
                {
                    if (pendingFolder != null) { stack.Push(pendingFolder); pendingFolder = null; }
                    else if (stack.Count > 1 || root.Folders.Count > 0 || root.Items.Count > 0) stack.Push(stack.Peek());
                }
                else if (v == "</DL>") { if (stack.Count > 1) stack.Pop(); }
                else if (m.Groups["t"].Success)
                {
                    var attr = m.Groups["attr"].Value;
                    var href = Regex.Match(attr, "HREF=\"([^\"]*)\"", RegexOptions.IgnoreCase);
                    var add = Regex.Match(attr, "ADD_DATE=\"(\\d+)\"", RegexOptions.IgnoreCase);
                    var b = new Bookmark
                    {
                        Title = System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups["t"].Value, "<[^>]+>", "")),
                        Url = href.Success ? System.Net.WebUtility.HtmlDecode(href.Groups[1].Value) : "",
                    };
                    if (add.Success && long.TryParse(add.Groups[1].Value, out var sec)) try { b.Added = DateTimeOffset.FromUnixTimeSeconds(sec).LocalDateTime; } catch { }
                    stack.Peek().Items.Add(b);
                }
            }
            return root;
        }
    }
}
