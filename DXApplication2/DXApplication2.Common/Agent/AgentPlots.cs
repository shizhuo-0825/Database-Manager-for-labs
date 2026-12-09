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
            var cfg = PlotConfigStore.Load();                 // 复用面板里的参数

            string type = (string?)spec["type"] ?? "line";
            IPlotRenderer r = type == "scatter"
                ? new ScatterPlotRenderer()
                : new LinePlotRenderer();

            r.Render(plot, data, cfg);                        // 走现有渲染管线(样式一致)

            if ((string?)spec["title"] is { Length: > 0 } t)  // 渲染器不设标题,这里补
                plot.Title(t);

            return plot.GetImage(820, 500).GetImageBytes();   // PNG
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