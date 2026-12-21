using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace GardenZukan
{
    /// <summary>GitHub のリリース 1 つ分</summary>
    public class ReleaseInfo
    {
        public Version Version;
        public string Tag = "", Name = "", Notes = "", PageUrl = "", ExeUrl = "", Sha256 = "";
        public long Size;
        public string VersionText => Updater.Text(Version);
    }

    /// <summary>
    /// アプリの更新。GitHub の最新リリースを調べ、新しい GardenZukan.exe を落として入れ替える。
    /// 動いている exe は上書きできないが名前は変えられるので、「今の exe → .old」「新しい exe → 元の名前」にしてから起動し直す
    /// </summary>
    public static class Updater
    {
        public const string Repo = "oka3po/garden_zukan";
        public const string ExeName = "GardenZukan.exe";
        public static string ReleasesPage => "https://github.com/" + Repo + "/releases";

        public static Version Current => typeof(Updater).Assembly.GetName().Version;
        public static string Text(Version v) => v == null ? "?" : v.ToString(v.Build >= 0 ? 3 : 2);

        static string ExePath => Assembly.GetExecutingAssembly().Location;
        static string OldPath => ExePath + ".old";

        /// <summary>"v1.2.3" → 1.2.3（読めなければ null）</summary>
        public static Version ParseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            var t = tag.Trim().TrimStart('v', 'V');
            var cut = t.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) t = t.Substring(0, cut);
            if (!t.Contains('.')) t += ".0";
            return Version.TryParse(t, out var v) ? Normalize(v) : null;
        }

        // 1.2 と 1.2.0 を同じに扱う
        static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        public static bool IsNewer(Version remote, Version current) =>
            remote != null && (current == null || Normalize(remote) > Normalize(current));

        /// <summary>GitHub API の releases/latest の答えを読む（exe がなければ null）</summary>
        public static ReleaseInfo Parse(string json)
        {
            if (!(Json.Parse(json) is Dictionary<string, object> d)) return null;
            if (d.TryGetValue("draft", out var dr) && dr is bool db && db) return null;
            if (d.TryGetValue("prerelease", out var pr) && pr is bool pb && pb) return null;
            var r = new ReleaseInfo
            {
                Tag = Plant.Str(d, "tag_name"), Name = Plant.Str(d, "name"),
                Notes = Plant.Str(d, "body").Replace("\r\n", "\n").Trim(), PageUrl = Plant.Str(d, "html_url"),
            };
            r.Version = ParseTag(r.Tag);
            if (r.Version == null) return null;
            if (!(d.TryGetValue("assets", out var av) && av is List<object> assets)) return null;
            var exe = assets.OfType<Dictionary<string, object>>().FirstOrDefault(a => string.Equals(Plant.Str(a, "name"), ExeName, StringComparison.OrdinalIgnoreCase));
            if (exe == null) return null;
            r.ExeUrl = Plant.Str(exe, "browser_download_url");
            if (!r.ExeUrl.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
            if (exe.TryGetValue("size", out var sz) && sz is double sd) r.Size = (long)sd;
            var digest = Plant.Str(exe, "digest");
            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) r.Sha256 = digest.Substring(7).ToLowerInvariant();
            if (r.PageUrl == "") r.PageUrl = ReleasesPage;
            return r;
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "GardenZukan/" + Text(Current) + " (update check)";
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            return wc;
        }

        /// <summary>最新のリリースを調べる（通信できなければ例外）</summary>
        public static Task<ReleaseInfo> Latest() => Task.Run(() =>
        {
            using (var wc = Client())
            {
                try { return Parse(wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest")); }
                catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }   // まだリリースがない
            }
        });

        /// <summary>exe の置き場所に書き込めるか（Program Files などでは書けない）</summary>
        public static bool CanWriteHere()
        {
            try
            {
                var probe = Path.Combine(Path.GetDirectoryName(ExePath), ".update-test-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>新しい exe を落として確かめる。確かめた一時ファイルの場所を返す</summary>
        public static async Task<string> Download(ReleaseInfo r, IProgress<int> progress)
        {
            var file = ExePath + ".new";
            try { if (File.Exists(file)) File.Delete(file); } catch { }
            using (var wc = Client())
            {
                wc.Headers[HttpRequestHeader.Accept] = "application/octet-stream";
                wc.DownloadProgressChanged += (s, e) => progress?.Report(e.ProgressPercentage);
                await wc.DownloadFileTaskAsync(new Uri(r.ExeUrl), file);
            }
            var problem = Verify(file, r);
            if (problem != null) { try { File.Delete(file); } catch { } throw new InvalidDataException(problem); }
            return file;
        }

        /// <summary>落とした exe が本物か確かめる（大きさ・SHA-256・中身のアプリ名と版）。問題がなければ null</summary>
        public static string Verify(string file, ReleaseInfo r)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length < 10_000) return "ダウンロードしたファイルが小さすぎます";
            if (r.Size > 0 && info.Length != r.Size) return "ダウンロードしたファイルの大きさが合いません";
            if (r.Sha256 != "" && Sha256(file) != r.Sha256) return "ダウンロードしたファイルの SHA-256 が合いません";
            try
            {
                var name = AssemblyName.GetAssemblyName(file);
                if (name.Name != "GardenZukan") return "ガーデニング図鑑の exe ではありません";
                if (Normalize(name.Version) != Normalize(r.Version)) return "exe の版（" + Text(name.Version) + "）がリリース（" + r.VersionText + "）と合いません";
            }
            catch (Exception ex) { return "exe として読めませんでした: " + ex.Message; }
            return null;
        }

        public static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(file))
                return string.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2")));
        }

        /// <summary>入れ替える（呼んだあとはアプリを閉じる。閉じたら StartNew で新しい版を起動する）</summary>
        public static void Install(string newFile)
        {
            var exe = ExePath;
            if (File.Exists(OldPath)) File.Delete(OldPath);
            File.Move(exe, OldPath);
            try { File.Move(newFile, exe); }
            catch { File.Move(OldPath, exe); throw; }   // 失敗したら元に戻す
            RestartPending = true;
        }

        /// <summary>入れ替えが済んで、アプリを閉じたあとに新しい版を起動する</summary>
        public static bool RestartPending { get; private set; }

        /// <summary>新しい版を起動する（今のアプリが閉じて、設定などを書き終えてから呼ぶ）</summary>
        public static void StartNew()
        {
            var exe = ExePath;
            Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
        }

        /// <summary>前の版（.old）が残っていたら消す。起動時に呼ぶ</summary>
        public static void CleanUp()
        {
            for (var i = 0; i < 10; i++)
            {
                try { if (File.Exists(OldPath)) File.Delete(OldPath); return; }
                catch { System.Threading.Thread.Sleep(300); }   // 前の版がまだ終わりきっていないことがある
            }
        }
    }
}
