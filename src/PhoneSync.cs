using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GardenZukan
{
    /// <summary>
    /// Android アプリとの同期（パソコン側）。まとめるのはアプリ側で、こちらは「今の中身（印 rev 付き）を渡す」「変更を受け取る」だけ。
    /// 変更は、アプリが見た中身から変わっていないときだけ受け付ける（途中でこちらを直していたら断り、アプリがまとめ直す）
    /// </summary>
    public static class PhoneSync
    {
        public const int Api = 1;

        /// <summary>植物の中身の印（少しでも変われば変わる）</summary>
        public static string Rev(Plant p)
        {
            p.Tidy();
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Serialize(p.ToJson()))).Take(12).Select(b => b.ToString("x2")));
        }

        public static Dictionary<string, object> State(IEnumerable<Plant> plants, Settings settings) => new Dictionary<string, object>
        {
            ["app"] = "GardenZukan", ["api"] = (double)Api, ["pc"] = Environment.MachineName,
            ["genres"] = settings.Genres.Cast<object>().ToList(), ["winterMin"] = settings.WinterMin,
            ["maps"] = settings.Maps.Select(m => (object)new Dictionary<string, object> { ["id"] = m.Id, ["name"] = m.Name }).ToList(),
            ["plants"] = plants.Select(p => (object)new Dictionary<string, object> { ["rev"] = Rev(p), ["plant"] = p.ToJson() }).ToList(),
        };

        /// <summary>写真の相対パスとして安全か（「植物の id/ファイル名」だけ。ほかのフォルダを指せないように）</summary>
        public static bool SafeRel(string rel) =>
            !string.IsNullOrEmpty(rel) && rel.Length <= 160 && !rel.Contains("..") && Regex.IsMatch(rel, @"^[0-9A-Za-z_\-]{1,64}/[0-9A-Za-z_\-.]{1,90}\z");

        /// <summary>アプリから送ってよい写真の名前（撮影日時.jpg、撮影日時_数字や英字.jpg）</summary>
        public static bool SafeUpload(string rel) => Regex.IsMatch(rel ?? "", @"^[0-9a-f]{32}/\d{8}_\d{6}(_[0-9a-z]{1,8})?\.jpg\z");

        static readonly FieldInfo[] fields = typeof(Plant).GetFields(BindingFlags.Public | BindingFlags.Instance);

        /// <summary>
        /// 変更（id, rev: アプリが見た印。新しい植物は空, plant: 新しい中身。null なら削除）を plants に入れる。
        /// 受け付けた id を返す（印が違うものは入れない）
        /// </summary>
        public static HashSet<string> Apply(List<Plant> plants, List<Dictionary<string, object>> changes)
        {
            var ok = new HashSet<string>();
            foreach (var c in changes)
            {
                var id = Plant.Str(c, "id");
                if (!Regex.IsMatch(id, @"^[0-9A-Za-z_\-]{1,64}\z") || !c.TryGetValue("plant", out var v)) continue;
                var have = plants.FirstOrDefault(p => p.Id == id);
                if ((have == null ? "" : Rev(have)) != Plant.Str(c, "rev")) continue;
                if (v == null)
                {
                    // 写真のファイルは消さない（間違えて消したときに戻せるように）
                    if (have != null) plants.Remove(have);
                    ok.Add(id);
                    continue;
                }
                if (!(v is Dictionary<string, object> d) || Plant.Str(d, "id") != id || Plant.Str(d, "name").Trim() == "") continue;
                var now = Plant.FromJson(d);
                var known = have == null ? new HashSet<string>() : new HashSet<string>(have.Photos);
                if (now.Photos.Any(x => !known.Contains(x) && !SafeRel(x))) continue;
                now.Tidy();
                // 画面が持っている植物をそのまま使い、中身だけ入れ替える
                if (have == null) plants.Add(now);
                else foreach (var f in fields) f.SetValue(have, f.GetValue(now));
                ok.Add(id);
            }
            return ok;
        }
    }
}
