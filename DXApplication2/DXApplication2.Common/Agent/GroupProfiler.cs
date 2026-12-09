using DXApplication2.Common.Data;
using DXApplication2.Common.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    // ============ 输出 DTO(可直接 System.Text.Json 序列化给 agent) ============
    public class MaterialParsed
    {
        public string? BatchTime { get; set; }          // HHMMSS
        public List<string> ResidualTokens { get; set; } = new();  // 不分类,交给 agent
    }
    public class TypeSets
    {
        public List<string> Source { get; set; } = new();
        public List<string> Method { get; set; } = new();
        public List<string> Pump { get; set; } = new();
    }
    public class ParamStat
    {
        public string Name { get; set; } = "";
        public string? DisplayName { get; set; }
        public string? Unit { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public int DistinctCount { get; set; }
        public bool IsConstant { get; set; }
        public double? ConstantValue { get; set; }
    }
    public class SweepInfo
    {
        public string? InnerVar { get; set; }
        public string? OuterVar { get; set; }
        public int InnerSteps { get; set; }
        public int OuterSteps { get; set; }
        public List<string> RankByTransitions { get; set; } = new(); // 内层在前
        public string OrderDesc { get; set; } = "";
    }
    public class Coverage
    {
        public int NRecords { get; set; }
        public Dictionary<string, double[]> SweptRanges { get; set; } = new(); // var -> [min,max]
        public double ResultFilledRatio { get; set; }
        public bool LooksComplete { get; set; }
        public bool LastCycleComplete { get; set; }
        public int HiddenRecords { get; set; }   // NRecords 里有多少是 IsHidden
    }
    public class NeighborRef
    {
        public int? PrevId { get; set; }
        public int? NextId { get; set; }
    }
    public class GroupProfile
    {
        public int GroupId { get; set; }
        public DateTime DateTime { get; set; }
        public string MaterialRaw { get; set; } = "";
        public MaterialParsed Material { get; set; } = new();
        public TypeSets Types { get; set; } = new();
        public string SeriesKey { get; set; } = "";
        public List<ParamStat> Params { get; set; } = new();
        public SweepInfo Sweep { get; set; } = new();
        public Coverage Coverage { get; set; } = new();
        public NeighborRef Neighbors { get; set; } = new();
    }

    // ============ Profiler ============
    public static class GroupProfiler
    {
        private static readonly Regex BatchRx = new(@"\bBatch(\d{6})\b", RegexOptions.Compiled);

        /// <summary>单组画像(含邻居和 LooksComplete,内部会取整条序列比对)。</summary>
        public static async Task<GroupProfile?> BuildProfileAsync(int groupId)
        {
            var series = await BuildSeriesAsync(groupId);
            return series.FirstOrDefault(p => p.GroupId == groupId);
        }

        /// <summary>同序列的所有组,按 datetime 排序,邻居和完整度都算好。</summary>
        public static async Task<List<GroupProfile>> BuildSeriesAsync(int groupId)
        {
            using var db = new AppDbContext();

            var catalog = await db.ExperimentParamss.AsNoTracking().ToListAsync();
            var catByName = catalog
                .GroupBy(p => p.FieldName)
                .ToDictionary(g => g.Key, g => g.First());

            // 轻量加载所有组(只要 material + 类型)算 series_key
            var allGroups = await db.DataGroups
                .Where(g => !g.IsDeleted)
                .Include(g => g.GroupExperimentTypes).ThenInclude(get => get.ExperimentType)
                .AsNoTracking().ToListAsync();

            var target = allGroups.FirstOrDefault(g => g.Id == groupId);
            if (target == null) return new();

            string targetKey = SeriesKey(target);
            var seriesGroups = allGroups.Where(g => SeriesKey(g) == targetKey).ToList();

            // 为序列内每组加载 records + 建核心画像
            var profiles = new List<GroupProfile>();
            foreach (var g in seriesGroups)
            {
                var recs = await db.DataRecords
                    .Where(r => r.DataGroupId == g.Id && !r.IsDeleted)
                    .OrderBy(r => r.RowIndex)      // RowIndex = CSV 顺序 = 测量时间顺序
                    .AsNoTracking().ToListAsync();
                profiles.Add(BuildCore(g, recs, catByName, targetKey));
            }

            // 按时间排序 → 邻居
            profiles = profiles.OrderBy(p => p.DateTime).ThenBy(p => p.GroupId).ToList();
            for (int i = 0; i < profiles.Count; i++)
            {
                profiles[i].Neighbors.PrevId = i > 0 ? profiles[i - 1].GroupId : (int?)null;
                profiles[i].Neighbors.NextId = i < profiles.Count - 1 ? profiles[i + 1].GroupId : (int?)null;
            }

            // 完整度:和序列里最全的比
            foreach (var p in profiles)
                p.Coverage.LooksComplete = p.Coverage.LastCycleComplete;  // 本地信号,不跨组比记录数
            return profiles;
        }

        // ---------- 核心画像(单组,不含邻居/完整度) ----------
        private static GroupProfile BuildCore(
            DataGroup g, List<DataRecord> recs,
            Dictionary<string, ExperimentParams> catByName, string seriesKey)
        {
            var p = new GroupProfile
            {
                GroupId = g.Id,
                MaterialRaw = g.Material ?? "",
                SeriesKey = seriesKey,
                Types = TypesOf(g),
                Material = ParseMaterial(g.Material ?? ""),
                DateTime = ComputeDateTime(g),
            };

            // 收集每个 record 的数值字段
            var ordered = recs.Select(r => ParseNumeric(r.ExptParams)).ToList();
            var allFields = ordered.SelectMany(d => d.Keys).Distinct().ToList();

            // 参数统计
            foreach (var f in allFields)
            {
                var vals = ordered.Where(d => d.ContainsKey(f)).Select(d => d[f]).ToList();
                if (vals.Count == 0) continue;
                var distinct = vals.Distinct().ToList();
                catByName.TryGetValue(f, out var meta);
                p.Params.Add(new ParamStat
                {
                    Name = f,
                    DisplayName = meta?.DisplayName,
                    Unit = meta?.Unit,
                    Min = vals.Min(),
                    Max = vals.Max(),
                    DistinctCount = distinct.Count,
                    IsConstant = distinct.Count == 1,
                    ConstantValue = distinct.Count == 1 ? distinct[0] : (double?)null
                });
            }

            // Sweep:按“相邻变化次数”排名
            var swept = p.Params.Where(ps => ps.DistinctCount >= 2).Select(ps => ps.Name).ToList();
            var transitions = swept.ToDictionary(f => f, f => CountTransitions(ordered, f));
            var ranked = transitions.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();

            p.Sweep.RankByTransitions = ranked;
            if (ranked.Count >= 1)
            {
                p.Sweep.InnerVar = ranked[0];
                p.Sweep.InnerSteps = p.Params.First(x => x.Name == ranked[0]).DistinctCount;
            }
            // 回绕计数 → 真实外层步数(扫描次数),而不是 distinct
            int cycles = 0; bool lastComplete = true; int innerLen = 0;
            if (p.Sweep.InnerVar != null)
            {
                var innerSeq = ordered
                    .Where(d => d.ContainsKey(p.Sweep.InnerVar))
                    .Select(d => d[p.Sweep.InnerVar]).ToList();
                (cycles, lastComplete, innerLen) = DetectCycles(innerSeq);
            }
            p.Sweep.OuterSteps = cycles;
            if (innerLen > 0) p.Sweep.InnerSteps = innerLen;  // ← 真实每扫点数,覆盖被灌水的 distinct
            if (ranked.Count >= 2) p.Sweep.OuterVar = ranked[^1];

            p.Coverage.LastCycleComplete = lastComplete;
            p.Sweep.OrderDesc = DescribeSweep(p.Sweep);

            // Coverage
            p.Coverage.NRecords = recs.Count;
            p.Coverage.HiddenRecords = recs.Count(r => r.IsHidden);
            foreach (var f in swept)
            {
                var st = p.Params.First(x => x.Name == f);
                p.Coverage.SweptRanges[f] = new[] { st.Min, st.Max };
            }
            p.Coverage.ResultFilledRatio = recs.Count == 0
                ? 0 : (double)recs.Count(r => r.ResultQuantity.HasValue) / recs.Count;

            return p;
        }

        // ---------- helpers ----------
        private static TypeSets TypesOf(DataGroup g)
        {
            string[] Cat(string c) => g.GroupExperimentTypes
                .Where(x => x.ExperimentType != null && x.ExperimentType.Category == c)
                .Select(x => x.ExperimentType!.Name).OrderBy(n => n).ToArray();
            return new TypeSets { Source = Cat("Source").ToList(), Method = Cat("Method").ToList(), Pump = Cat("Pump").ToList() };
        }

        private static MaterialParsed ParseMaterial(string material)
        {
            var mp = new MaterialParsed();
            var m = BatchRx.Match(material);
            if (m.Success) mp.BatchTime = m.Groups[1].Value;
            var residual = BatchRx.Replace(material, " ");
            mp.ResidualTokens = residual
                .Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();
            return mp;
        }

        private static string SeriesKey(DataGroup g)
        {
            var residual = BatchRx.Replace(g.Material ?? "", " ");
            var tokens = residual.Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries)
                                 .Select(t => t.Trim()).OrderBy(t => t, StringComparer.OrdinalIgnoreCase);
            var t = TypesOf(g);
            return string.Join(" ", tokens) + "|" +
                   string.Join(",", t.Source) + "|" +
                   string.Join(",", t.Method) + "|" +
                   string.Join(",", t.Pump);
        }

        private static DateTime ComputeDateTime(DataGroup g)
        {
            var date = g.ExperimentDate.Date;
            var m = BatchRx.Match(g.Material ?? "");
            if (m.Success)
            {
                var s = m.Groups[1].Value;
                if (int.TryParse(s.Substring(0, 2), out var hh) &&
                    int.TryParse(s.Substring(2, 2), out var mm) &&
                    int.TryParse(s.Substring(4, 2), out var ss) &&
                    hh < 24 && mm < 60 && ss < 60)
                    return date.AddHours(hh).AddMinutes(mm).AddSeconds(ss);
            }
            return date; // 无 Batch 退回当天 0 点
        }

        private static int CountTransitions(List<Dictionary<string, double>> ordered, string field)
        {
            int n = 0; bool has = false; double prev = 0;
            foreach (var d in ordered)
            {
                if (!d.TryGetValue(field, out var v)) continue;
                if (has && v != prev) n++;
                prev = v; has = true;
            }
            return n;
        }
        // 数 inner 变量回绕(350→0)几次 = 几次扫描;并判断最后一段是否完整
        private static (int cycles, bool lastComplete, int modeLen) DetectCycles(List<double> innerSeq)
        {
            if (innerSeq.Count == 0) return (0, false, 0);
            double min = innerSeq.Min(), max = innerSeq.Max();
            double drop = (max - min) * 0.5;
            if (drop <= 0) return (1, true, innerSeq.Count);

            var segLens = new List<int>();
            int cur = 1;
            for (int i = 1; i < innerSeq.Count; i++)
            {
                if (innerSeq[i] < innerSeq[i - 1] - drop) { segLens.Add(cur); cur = 1; }
                else cur++;
            }
            segLens.Add(cur);

            int mode = segLens.GroupBy(x => x)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key)
                .First().Key;

            if (segLens.Count == 1) return (1, true, segLens[0]);
            bool lastComplete = segLens[^1] >= 0.9 * mode;
            return (segLens.Count, lastComplete, mode);
        }
        private static string DescribeSweep(SweepInfo s)
        {
            if (s.InnerVar == null) return "No variable scanned";
            if (s.OuterVar == null) return s.OuterSteps > 1 ? $"Single scan {s.InnerVar}({s.InnerSteps} steps), repeat {s.OuterSteps} times" : $"Single scan {s.InnerVar}({s.InnerSteps} steps)";
            return $"First scan {s.InnerVar}(inner, {s.InnerSteps} steps), then vary {s.OuterVar}(outer, {s.OuterSteps} steps)";
        }

        private static Dictionary<string, double> ParseNumeric(string? json)
        {
            var r = new Dictionary<string, double>();
            if (string.IsNullOrWhiteSpace(json)) return r;
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var s = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.ToString();
                    if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                        r[prop.Name] = v;
                }
            }
            catch { }
            return r;
        }
    }
}