using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GardenZukan
{
    /// <summary>天気予報（Open-Meteo。登録不要・無料）と、寒さ・暑さの注意</summary>
    public static class Weather
    {
        public class Day
        {
            public DateTime Date;
            public double Min, Max;
        }

        public class Place
        {
            public string Name;
            public double Lat, Lon;
            public override string ToString() => Name;
        }

        public class Forecast
        {
            public List<Day> Days = new List<Day>();
            public DateTime Fetched;

            /// <summary>今日から n 日のうち、いちばん寒い日・暑い日</summary>
            public Day Coldest(int days) => Upcoming(days).OrderBy(d => d.Min).FirstOrDefault();
            public Day Hottest(int days) => Upcoming(days).OrderByDescending(d => d.Max).FirstOrDefault();
            public IEnumerable<Day> Upcoming(int days) => Days.Where(d => d.Date >= DateTime.Today && d.Date < DateTime.Today.AddDays(days));
        }

        /// <summary>注意する日数（今日から）</summary>
        public const int WatchDays = 3;

        static string CacheFile => Path.Combine(Store.CacheDir, "weather.json");

        /// <summary>予報を取る（2 時間はキャッシュを使う）。取れなければ null</summary>
        public static Task<Forecast> Get(Settings s) => Task.Run(() =>
        {
            if (!s.HasPlace) return null;
            var key = s.Latitude.ToString("0.###", CultureInfo.InvariantCulture) + "," + s.Longitude.ToString("0.###", CultureInfo.InvariantCulture);
            try
            {
                if (File.Exists(CacheFile) && DateTime.Now - File.GetLastWriteTime(CacheFile) < TimeSpan.FromHours(2))
                {
                    var lines = File.ReadAllText(CacheFile, Encoding.UTF8).Split(new[] { '\n' }, 2);
                    if (lines.Length == 2 && lines[0].Trim() == key)
                    {
                        var f = Parse(lines[1]);
                        if (f != null) { f.Fetched = File.GetLastWriteTime(CacheFile); return f; }
                    }
                }
            }
            catch { }
            if (Images.Offline) return null;
            try
            {
                var url = "https://api.open-meteo.com/v1/forecast?latitude=" + s.Latitude.ToString("0.####", CultureInfo.InvariantCulture)
                    + "&longitude=" + s.Longitude.ToString("0.####", CultureInfo.InvariantCulture)
                    + "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=7";
                var json = Images.Get(url);
                var f = Parse(json);
                if (f == null) return null;
                f.Fetched = DateTime.Now;
                Directory.CreateDirectory(Store.CacheDir);
                File.WriteAllText(CacheFile, key + "\n" + json, new UTF8Encoding(false));
                return f;
            }
            catch { return null; }
        });

        public static Forecast Parse(string json)
        {
            if (!(Json.Parse(json) is Dictionary<string, object> root) || !(root.TryGetValue("daily", out var dv) && dv is Dictionary<string, object> daily)) return null;
            List<object> L(string k) => daily.TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
            var time = L("time"); var max = L("temperature_2m_max"); var min = L("temperature_2m_min");
            var f = new Forecast();
            for (var i = 0; i < time.Count && i < max.Count && i < min.Count; i++)
            {
                if (!(max[i] is double hi) || !(min[i] is double lo)) continue;
                if (!DateTime.TryParseExact(Convert.ToString(time[i]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                f.Days.Add(new Day { Date = d, Min = lo, Max = hi });
            }
            return f.Days.Count == 0 ? null : f;
        }

        /// <summary>地名から場所を探す</summary>
        public static List<Place> Search(string name)
        {
            var url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=ja&format=json&name=" + Uri.EscapeDataString(name.Trim());
            return ParsePlaces(Images.Get(url));
        }

        public static List<Place> ParsePlaces(string json)
        {
            var list = new List<Place>();
            if (!(Json.Parse(json) is Dictionary<string, object> root) || !(root.TryGetValue("results", out var rv) && rv is List<object> results)) return list;
            foreach (var r in results.OfType<Dictionary<string, object>>())
            {
                if (!(r.TryGetValue("latitude", out var la) && la is double lat) || !(r.TryGetValue("longitude", out var lo) && lo is double lon)) continue;
                var parts = new[] { "name", "admin2", "admin1", "country" }.Select(k => Plant.Str(r, k)).Where(x => x != "").Distinct();
                list.Add(new Place { Name = string.Join("・", parts), Lat = lat, Lon = lon });
            }
            return list;
        }

        /// <summary>屋外にある植物か（室内・温室は注意の対象にしない）</summary>
        public static bool Outdoors(Plant p) => !(p.Location ?? "").Contains("室内") && !(p.Location ?? "").Contains("温室");

        /// <summary>予報の最低気温が、耐寒温度を下回る植物</summary>
        public static List<Plant> ColdRisk(IEnumerable<Plant> plants, Forecast f)
        {
            var d = f?.Coldest(WatchDays);
            if (d == null) return new List<Plant>();
            return plants.Where(p => p.Alive && Outdoors(p) && p.Cold.HasValue && d.Min <= p.Cold.Value + 1).ToList();
        }

        /// <summary>猛暑の予報のとき、暑さに弱い植物</summary>
        public static List<Plant> HeatRisk(IEnumerable<Plant> plants, Forecast f, Settings s)
        {
            var d = f?.Hottest(WatchDays);
            if (d == null || d.Max < s.HotDay) return new List<Plant>();
            return plants.Where(p => p.Alive && Outdoors(p) && p.Heat >= 1 && p.Heat <= 2).ToList();
        }

        public static string DayName(DateTime d)
        {
            var days = (d.Date - DateTime.Today).Days;
            if (days == 0) return "今日";
            if (days == 1) return "明日";
            if (days == 2) return "あさって";
            return d.ToString("M/d") + "（" + "日月火水木金土"[(int)d.DayOfWeek] + "）";
        }
    }
}
