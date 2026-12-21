using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace GardenZukan
{
    /// <summary>同じ植物の重なり（2 回買った植物を 1 つにまとめる）</summary>
    public static class Dupes
    {
        public static string Key(string name, string cultivar) => Catalog.Normalize(name ?? "") + "|" + Catalog.Normalize(cultivar ?? "");
        public static string Key(Plant p) => Key(p.Name, p.Cultivar);

        /// <summary>同じ名前・品種の植物のまとまり（2 つ以上のもの）。品種名のない「おまかせ」なども出るので、まとめる前に確かめてもらう</summary>
        public static List<List<Plant>> Groups(IEnumerable<Plant> plants) =>
            plants.GroupBy(Key).Where(g => g.Count() > 1).Select(g => g.OrderBy(p => p.PurchasedOn == "" ? "9999" : p.PurchasedOn).ThenBy(p => p.Added).ToList()).ToList();

        public static Plant Find(IEnumerable<Plant> plants, string name, string cultivar)
        {
            var k = Key(name, cultivar);
            return plants.FirstOrDefault(p => Key(p) == k);
        }

        /// <summary>その日・その店の購入がもう記録されているか</summary>
        public static bool HasPurchase(Plant p, string date, string shop) => p.AllPurchases().Any(x => x.Same(date, shop));

        /// <summary>もう一度買った記録を足す（最初の購入の記録が空ならそこに入れる）</summary>
        public static void AddPurchase(Plant p, Purchase x)
        {
            if (p.PurchasedOn == "" && p.Shop == "" && p.Price == "" && p.Purchases.Count == 0)
            {
                p.PurchasedOn = x.Date; p.Shop = x.Shop; p.Price = x.Price;
                if (p.Url == "") p.Url = x.Url;
                return;
            }
            if (HasPurchase(p, x.Date, x.Shop)) return;
            // 最初の購入より古ければ入れ替える
            if (x.Date != "" && (p.PurchasedOn == "" || string.CompareOrdinal(x.Date, p.PurchasedOn) < 0))
            {
                p.Purchases.Add(new Purchase { Date = p.PurchasedOn, Shop = p.Shop, Price = p.Price, Url = p.Url });
                p.PurchasedOn = x.Date; p.Shop = x.Shop; p.Price = x.Price;
                if (x.Url != "") p.Url = x.Url;
            }
            else p.Purchases.Add(x);
            p.Purchases = p.Purchases.OrderBy(y => y.Date == "" ? "9999" : y.Date).ToList();
        }

        /// <summary>others を first にまとめる（写真・記録・メモも引き継ぐ）</summary>
        public static void Merge(Plant first, IEnumerable<Plant> others)
        {
            foreach (var o in others.Where(o => o != first))
            {
                AddPurchase(first, new Purchase { Date = o.PurchasedOn, Shop = o.Shop, Price = o.Price, Url = o.Url, Note = o.Note });
                foreach (var x in o.Purchases) AddPurchase(first, x);
                first.Photos.AddRange(o.Photos.Where(ph => !first.Photos.Contains(ph)));
                first.BloomPhotos.AddRange(o.BloomPhotos);
                first.Blooms.AddRange(o.Blooms);
                first.Logs.AddRange(o.Logs);
                if (first.Location == "") first.Location = o.Location;
                else if (o.Location != "" && !first.Location.Contains(o.Location)) first.Location += "・" + o.Location;
                if (o.Note != "" && !first.Note.Contains(o.Note)) first.Note = (first.Note + "\n" + o.Note).Trim();
                if (first.Genre == "") first.Genre = o.Genre;
                if (first.HeatOverride == 0) first.HeatOverride = o.HeatOverride;
                if (!first.ColdOverride.HasValue) first.ColdOverride = o.ColdOverride;
                if (!first.OnMap && o.OnMap) { first.MapX = o.MapX; first.MapY = o.MapY; first.MapId = o.MapId; }
                if (o.Added < first.Added) first.Added = o.Added;
                if (o.Alive && !first.Alive) { first.Status = ""; first.StatusDate = ""; }
            }
            first.Tidy();
        }
    }

    /// <summary>写真の位置（GPS）と、写真を植物に振り分ける候補</summary>
    public static class PhotoPlace
    {
        static readonly Dictionary<string, (double lat, double lon)?> cache = new Dictionary<string, (double, double)?>();

        /// <summary>写真の撮影場所（EXIF の GPS）。なければ null</summary>
        public static (double lat, double lon)? Gps(string path)
        {
            lock (cache) if (cache.TryGetValue(path, out var c)) return c;
            (double, double)? r = null;
            try
            {
                using (var img = Images.OpenForExif(path))
                {
                    var ids = img.PropertyIdList;
                    if (ids.Contains(2) && ids.Contains(4))
                    {
                        var lat = Dms(img.GetPropertyItem(2).Value);
                        var lon = Dms(img.GetPropertyItem(4).Value);
                        if (ids.Contains(1) && (char)img.GetPropertyItem(1).Value[0] == 'S') lat = -lat;
                        if (ids.Contains(3) && (char)img.GetPropertyItem(3).Value[0] == 'W') lon = -lon;
                        if (!double.IsNaN(lat) && !double.IsNaN(lon) && (lat != 0 || lon != 0)) r = (lat, lon);
                    }
                }
            }
            catch { }
            lock (cache) cache[path] = r;
            return r;
        }

        /// <summary>度・分・秒（有理数 3 つ）を度にする。バイト順（Intel / Motorola）はどちらでも読めるようにする</summary>
        public static double Dms(byte[] v)
        {
            if (v == null || v.Length < 24) return double.NaN;
            // 分母が小さく読めるほうのバイト順を使う（逆のバイト順で読むと、分母が 2^24 倍などの大きな数になる）
            uint U(bool big, int at) => big ? (uint)(v[at] << 24 | v[at + 1] << 16 | v[at + 2] << 8 | v[at + 3]) : BitConverter.ToUInt32(v, at);
            double DenSum(bool big) => U(big, 4) + (double)U(big, 12) + U(big, 20);
            var bigEndian = DenSum(true) < DenSum(false);
            var parts = new double[3];
            for (var i = 0; i < 3; i++)
            {
                var n = U(bigEndian, i * 8); var d = U(bigEndian, i * 8 + 4);
                parts[i] = d == 0 ? 0 : (double)n / d;
            }
            if (parts[0] > 180 || parts[1] >= 60 || parts[2] >= 60) return double.NaN;
            return parts[0] + parts[1] / 60 + parts[2] / 3600;
        }

        /// <summary>2 点の距離（メートル）</summary>
        public static double Meters((double lat, double lon) a, (double lat, double lon) b)
        {
            const double R = 6371000;
            double Rad(double d) => d * Math.PI / 180;
            var dLat = Rad(b.lat - a.lat); var dLon = Rad(b.lon - a.lon);
            var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.lat)) * Math.Cos(Rad(b.lat)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }

        public class Guess
        {
            public string File;
            public DateTime Taken;
            public (double lat, double lon)? Gps;
            public Plant Plant;
            public string Reason = "";
        }

        /// <summary>
        /// 写真ごとに植物の候補を出す。
        /// 1) 位置: 登録済みの写真で、いちばん近い場所（maxMeters 以内）で撮った植物
        /// 2) 時刻: 続けて撮った写真（前後 minutes 分以内）で候補が決まっている写真と同じ植物
        /// </summary>
        public static List<Guess> Suggest(IEnumerable<string> files, IEnumerable<Plant> plants, double maxMeters = 6, double minutes = 2)
        {
            var known = new List<(Plant p, (double, double) at)>();
            foreach (var p in plants.Where(x => x.Alive))
                foreach (var ph in p.Photos)
                {
                    var g = Gps(Store.PhotoPath(ph));
                    if (g.HasValue) known.Add((p, g.Value));
                }
            var list = files.Select(f => new Guess { File = f, Taken = Images.TakenAt(f), Gps = Gps(f) }).OrderBy(g => g.Taken).ToList();
            foreach (var g in list)
            {
                if (!g.Gps.HasValue || known.Count == 0) continue;
                var best = known.Select(k => (k.p, d: Meters(g.Gps.Value, k.at))).OrderBy(k => k.d).First();
                if (best.d <= maxMeters) { g.Plant = best.p; g.Reason = "位置（" + Math.Round(best.d, 1) + " m）"; }
            }
            // 時刻: 候補のない写真は、近い時刻に撮った候補ありの写真に合わせる
            foreach (var g in list.Where(x => x.Plant == null))
            {
                var near = list.Where(x => x.Plant != null && x.Reason.StartsWith("位置") && Math.Abs((x.Taken - g.Taken).TotalMinutes) <= minutes)
                    .OrderBy(x => Math.Abs((x.Taken - g.Taken).TotalSeconds)).FirstOrDefault();
                if (near != null) { g.Plant = near.Plant; g.Reason = "続けて撮った写真"; }
            }
            return list;
        }
    }
}
