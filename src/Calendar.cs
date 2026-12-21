using System;
using System.Collections.Generic;
using System.Linq;

namespace GardenZukan
{
    /// <summary>植物ごとの作業（作業カレンダー）</summary>
    public class PlantTask
    {
        public string Kind, Text, Label;   // Label: 「バラ」「クリスマスローズ」など、だれ向けの作業か
        public int[] Months = new int[0];
        public string Group => Kind + "\n" + Label + "\n" + Text;
    }

    public static class Calendar
    {
        /// <summary>植物の作業（図鑑の項目の作業 → ジャンルの作業 → 寒さ・暑さの注意）</summary>
        public static List<PlantTask> For(Plant p, Settings s)
        {
            var list = new List<PlantTask>();
            var e = p.Entry;
            var flower = p.FlowerMonths;
            PlantTask Make(Catalog.CareTask t, string label) => new PlantTask
            {
                Kind = t.Kind, Text = t.Text, Label = label,
                Months = t.InFlower ? flower : t.Months,
            };
            var own = e == null ? new List<Catalog.CareTask>() : Catalog.Tasks.Where(t => t.Target == e.Key).ToList();
            foreach (var t in own) list.Add(Make(t, e.Name.Split('（')[0]));
            var genre = e?.Genre ?? p.Genre;
            if (!Catalog.Care.ContainsKey(genre)) genre = Catalog.Care.ContainsKey(p.Genre) ? p.Genre : "その他";
            foreach (var t in Catalog.Tasks.Where(t => t.ByGenre && t.Target == genre))
                if (!own.Any(o => o.Kind == t.Kind)) list.Add(Make(t, genre));
            if (p.Cold.HasValue && p.Cold.Value > s.WinterMin && !list.Any(t => t.Kind == "防寒"))
                list.Add(new PlantTask
                {
                    Kind = "防寒", Label = "寒さに弱い植物", Months = new[] { 11, 12, 1, 2 },
                    Text = "地域の最低気温（" + Catalog.Temp(s.WinterMin) + "）より寒さに弱い植物です。鉢は軒下や室内へ、地植えは不織布やマルチングで防寒します。",
                });
            if (p.Heat >= 1 && p.Heat <= 2 && !list.Any(t => t.Kind == "夏の対策"))
                list.Add(new PlantTask
                {
                    Kind = "夏の対策", Label = "暑さに弱い植物", Months = new[] { 7, 8 },
                    Text = "西日を避けた風通しのよい半日陰へ。鉢は地面の照り返しを避けて置きます。",
                });
            return list.Where(t => t.Months.Length > 0).ToList();
        }

        public static IEnumerable<PlantTask> InMonth(Plant p, int month, Settings s) => For(p, s).Where(t => t.Months.Contains(month));

        /// <summary>その年月に、その種類の記録があれば済み</summary>
        public static bool Done(Plant p, PlantTask t, int year, int month) =>
            p.Logs.Any(l => l.Kind == t.Kind && l.When.Year == year && l.When.Month == month);

        /// <summary>その月の作業を、同じ作業ごとにまとめる（育てている植物だけ）</summary>
        public static List<(PlantTask task, List<Plant> plants)> Groups(IEnumerable<Plant> plants, int month, Settings s)
        {
            var map = new Dictionary<string, (PlantTask, List<Plant>)>();
            var order = new List<string>();
            foreach (var p in plants.Where(x => x.Alive))
                foreach (var t in InMonth(p, month, s))
                {
                    if (!map.TryGetValue(t.Group, out var g)) { g = (t, new List<Plant>()); map[t.Group] = g; order.Add(t.Group); }
                    g.Item2.Add(p);
                }
            var kinds = CareLog.Kinds.ToList();
            return order.Select(k => map[k])
                .OrderBy(g => kinds.IndexOf(g.Item1.Kind) is var i && i < 0 ? 99 : i)
                .ThenByDescending(g => g.Item2.Count)
                .ToList();
        }

        /// <summary>今月まだ済んでいない作業のある植物の数</summary>
        public static int Pending(IEnumerable<Plant> plants, Settings s, DateTime today) =>
            plants.Count(p => p.Alive && InMonth(p, today.Month, s).Any(t => !Done(p, t, today.Year, today.Month)));
    }
}
