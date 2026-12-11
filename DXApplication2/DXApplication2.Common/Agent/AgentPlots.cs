using DXApplication2.Common.Plotting;
using DXApplication2.Common.Processing;
using ScottPlot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DXApplication2.Common.Agent
{
    public static class AgentPlot
    {
        public static byte[] RenderSeriesPng(JsonObject spec)
        {
            var plot = new Plot();
            var data = BuildData(spec);
            var cfg = PlotConfigStore.Load();

            string type = ((string?)spec["type"] ?? "line").ToLowerInvariant();
            IPlotRenderer r = type switch
            {
                "scatter" => new ScatterPlotRenderer(),
                "polar" => new PolarPlotRenderer(false),
                "polar_filled" => new PolarPlotRenderer(true),
                _ => new LinePlotRenderer()
            };
            r.Render(plot, data, cfg);

            if ((string?)spec["title"] is { Length: > 0 } t) plot.Title(t);

            int w = 820, h = 500;
            if (type.StartsWith("polar")) { w = 600; h = 600; }   // 极坐标正方,圆不变形
            return plot.GetImage(w, h).GetImageBytes();
        }
        public static byte[] RenderMatrixPng(JsonObject spec)
        {
            var plot = new Plot();
            var cfg = PlotConfigStore.Load();                    // 复用面板参数(字体/颜色映射/等)

            // 可选覆盖
            if ((string?)spec["colormap"] is { Length: > 0 } cm &&
                Enum.TryParse<ColormapKind>(cm, true, out var ck)) cfg.Colormap = ck;
            if (spec["levels"] is JsonValue lv && lv.TryGetValue<int>(out var lvl)) cfg.ContourLevels = lvl;
            if (spec["zmin"] is JsonValue zl && zl.TryGetValue<double>(out var zmn)) cfg.ZMinOverride = zmn;
            if (spec["zmax"] is JsonValue zh && zh.TryGetValue<double>(out var zmx)) cfg.ZMaxOverride = zmx;

            var data = BuildData2D(spec);
            string type = ((string?)spec["type"] ?? "heatmap").ToLowerInvariant();
            IPlotRenderer r = type switch
            {
                "contour" => new ContourRenderer(),
                "polar_heatmap" => new PolarHeatmapRenderer(),
                "polar_contour" => new PolarContourRenderer(),
                _ => new HeatmapRenderer()          // "heatmap"
            };
            r.Render(plot, data, cfg);

            if ((string?)spec["title"] is { Length: > 0 } t) plot.Title(t);

            int w = 820, h = 500;
            if (type.StartsWith("polar")) { w = 600; h = 600; }   // 极坐标出方图不变形
            return plot.GetImage(w, h).GetImageBytes();
        }

        private static ProcessedData BuildData2D(JsonObject spec)
        {
            var x = ToDoubles(spec["x"]);     // 笛卡尔:横轴;极坐标:半径
            var y = ToDoubles(spec["y"]);     // 笛卡尔:纵轴;极坐标:角度(度)
            var zrows = spec["z"]?.AsArray() ?? new JsonArray();
            int ny = y.Length, nx = x.Length;
            var m = new double[Math.Max(ny, 1), Math.Max(nx, 1)];
            for (int i = 0; i < ny; i++)
            {
                var row = i < zrows.Count ? ToDoubles(zrows[i]) : Array.Empty<double>();
                for (int j = 0; j < nx; j++)
                    m[i, j] = j < row.Length ? row[j] : double.NaN;    // Matrix[y_idx, x_idx],和渲染器约定一致
            }
            double zmin = double.MaxValue, zmax = double.MinValue;
            foreach (var v in m)
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (v < zmin) zmin = v;
                if (v > zmax) zmax = v;
            }
            if (zmin > zmax) { zmin = 0; zmax = 1; }

            return new ProcessedData
            {
                Matrix = m,
                HeatmapXValues = x,
                HeatmapYValues = y,
                XLabel = (string?)spec["xlabel"] ?? "",
                YLabel = (string?)spec["ylabel"] ?? "",
                ZLabel = (string?)spec["zlabel"] ?? "",
                ZMin = zmin,
                ZMax = zmax
            };
        }
        private static ProcessedData BuildData(JsonObject spec)
        {
            var data = new ProcessedData
            {
                XLabel = (string?)spec["xlabel"] ?? "",
                YLabel = (string?)spec["ylabel"] ?? ""
            };

            foreach (var sn in spec["series"]?.AsArray() ?? new JsonArray())
            {
                var so = sn!.AsObject();
                var xs = ToDoubles(so["x"]);
                var ys = ToDoubles(so["y"]);
                int n = Math.Min(xs.Length, ys.Length);
                if (n == 0) continue;

                var idx = Enumerable.Range(0, n).OrderBy(i => xs[i]).ToArray();  // 按 x 排序
                data.Curves.Add(new Curve
                {
                    X = idx.Select(i => xs[i]).ToArray(),
                    Y = idx.Select(i => ys[i]).ToArray(),
                    Label = (string?)so["label"] ?? ""
                });
            }
            return data;
        }

        private static double[] ToDoubles(JsonNode? n)
        {
            if (n is not JsonArray a) return Array.Empty<double>();
            var list = new List<double>();
            foreach (var e in a)
            {
                if (e == null) continue;
                try
                {
                    if (e.GetValueKind() == JsonValueKind.String)
                    { if (double.TryParse(e.GetValue<string>(), out var v)) list.Add(v); }
                    else list.Add(e.GetValue<double>());
                }
                catch { }
            }
            return list.ToArray();
        }
    }
}