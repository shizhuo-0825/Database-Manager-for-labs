using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace DXApplication2.Common.Processing
{
    /// <summary>在若干片段(每个片段=一组 record 的 ExptParams)之间,挑“片段均值差异最大”的数值变量。</summary>
    public static class LegendVariableSelector
    {
        /// <summary>返回最能区分各片段的字段名;没有合适的返回 null。</summary>
        public static string? PickDiscriminatingField(
            IReadOnlyList<IReadOnlyList<string>> segments, ISet<string> exclude)
        {
            if (segments == null || segments.Count < 2) return null;

            // field -> 每个片段的均值(仅当该片段有值)
            var fieldSegMeans = new Dictionary<string, List<double>>();
            foreach (var seg in segments)
            {
                var perField = new Dictionary<string, List<double>>();
                foreach (var json in seg)
                    foreach (var kv in Parse(json))
                    {
                        if (exclude.Contains(kv.Key)) continue;
                        if (!double.TryParse(kv.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var v)) continue;
                        if (!perField.TryGetValue(kv.Key, out var l)) { l = new(); perField[kv.Key] = l; }
                        l.Add(v);
                    }
                foreach (var kv in perField)
                {
                    if (!fieldSegMeans.TryGetValue(kv.Key, out var ms)) { ms = new(); fieldSegMeans[kv.Key] = ms; }
                    ms.Add(kv.Value.Average());
                }
            }

            string? best = null; double bestScore = 0;
            foreach (var kv in fieldSegMeans)
            {
                var means = kv.Value;
                if (means.Count < segments.Count) continue;        // 某片段缺这个字段 → 不能用
                if (means.Distinct().Count() < 2) continue;         // 片段间无变化
                double m = means.Average();
                double denom = Math.Abs(m) < 1e-12 ? 1.0 : Math.Abs(m);
                double sd = Math.Sqrt(means.Select(x => (x - m) * (x - m)).Average());
                double score = sd / denom;                          // 归一化离散度
                if (score > bestScore) { bestScore = score; best = kv.Key; }
            }
            return best;
        }

        public static double? SegmentMean(IReadOnlyList<string> segment, string field)
        {
            var vals = new List<double>();
            foreach (var json in segment)
                if (Parse(json).TryGetValue(field, out var s) &&
                    double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                    vals.Add(v);
            return vals.Count > 0 ? vals.Average() : (double?)null;
        }

        public static string Format(double v)
            => Math.Abs(v - Math.Round(v)) < 1e-9
               ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
               : v.ToString("0.###", CultureInfo.InvariantCulture);

        private static Dictionary<string, string> Parse(string? json)
        {
            var r = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(json)) return r;
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var p in doc.RootElement.EnumerateObject())
                    r[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString();
            }
            catch { }
            return r;
        }
    }
}