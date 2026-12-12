using DXApplication2.Common.Data;
using DXApplication2.Common.IO;
using DXApplication2.Common.Models;
using DXApplication2.Common.Processing;
using DXApplication2.Common.Roi;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    public static class AgentImageTools
    {
        static async Task<(double[,]? m, string? path, string? err)> LoadMatrixAsync(int recordId)
        {
            using var db = new AppDbContext();
            var rec = await db.Set<DataRecord>().FindAsync(recordId);
            if (rec == null) return (null, null, $"record {recordId} not found");
            if (string.IsNullOrEmpty(rec.ImageFilePath)) return (null, null, $"record {recordId} has no ImageFilePath");
            if (!File.Exists(rec.ImageFilePath)) return (null, rec.ImageFilePath, $"file missing: {rec.ImageFilePath}");
            try { return (await AscMatrixReader.ReadAsync(rec.ImageFilePath), rec.ImageFilePath, null); }
            catch (Exception ex) { return (null, rec.ImageFilePath, ex.Message); }
        }
        static JsonArray Grid(double[,] g) { var o = new JsonArray(); int R = g.GetLength(0), C = g.GetLength(1); for (int i = 0; i < R; i++) { var r = new JsonArray(); for (int j = 0; j < C; j++) r.Add(Math.Round(g[i, j], 1)); o.Add(r); } return o; }
        static string Err(string? m) => new JsonObject { ["error"] = m ?? "unknown" }.ToJsonString();
        public static string ListRois()
        {
            var arr = new JsonArray();
            foreach (var tag in RoiTags.All)
            {
                var tss = RoiStore.ListTimestamps(tag);
                arr.Add(new JsonObject
                {
                    ["tag"] = tag,
                    ["active"] = ActiveRoiState.Get(tag),
                    ["timestamps"] = new JsonArray(tss.Select(t => (JsonNode)t).ToArray())
                });
            }
            return new JsonObject { ["rois"] = arr }.ToJsonString();
        }
        public static async Task<string> LoadFrameAsync(int recordId)
        {
            var (m, path, err) = await LoadMatrixAsync(recordId); if (m == null) return Err(err);
            var s = FrameAnalysis.Stats(m); int b8 = Math.Max(1, m.GetLength(0) / 8), b16 = Math.Max(1, m.GetLength(0) / 16);
            return new JsonObject
            {
                ["record_id"] = recordId,
                ["path"] = path,
                ["rows"] = m.GetLength(0),
                ["cols"] = m.GetLength(1),
                ["median_bg"] = Math.Round(s.Median, 1),
                ["sigma"] = Math.Round(s.Mad, 1),
                ["mean"] = Math.Round(s.Mean, 1),
                ["max"] = Math.Round(s.Max, 1),
                ["dynamic_range"] = Math.Round(s.DynamicRange, 1),
                ["saturated_frac"] = Math.Round(s.SatFrac, 5),
                ["fill_frac"] = Math.Round(s.FillFrac, 5),
                ["fingerprint_8"] = Grid(FrameAnalysis.Bin(m, b8, false).Mean),
                ["fingerprint_16"] = Grid(FrameAnalysis.Bin(m, b16, false).Mean),
                ["note"] = "原始计数(未预处理)。fingerprint 每格=块均值,行从上到下。"
            }.ToJsonString();
        }
        public static async Task<string> ProcessRecordsAsync(int[] recordIds, bool reprocess)
        {
            using var db = new AppDbContext();
            var recs = await db.Set<DataRecord>()
                .Where(r => recordIds.Contains(r.Id) && !r.IsDeleted).ToListAsync();
            if (recs.Count == 0)
                return JsonSerializer.Serialize(new { error = "no records" });

            var groupIds = recs.Select(r => r.DataGroupId).Distinct().ToList();
            bool isPshg = await db.DataGroups.Where(g => groupIds.Contains(g.Id))
                .SelectMany(g => g.GroupExperimentTypes)
                .AnyAsync(get => get.ExperimentType != null &&
                                 get.ExperimentType.Category == "Source" &&
                                 get.ExperimentType.Name == "PSHG");

            if (isPshg)   // 和 ribbon 一致:PSHG 必须有 PSHG + Background ROI
            {
                var pshg = RoiStore.ListTimestamps(RoiTags.PSHG);
                var bg = RoiStore.ListTimestamps(RoiTags.Background);
                if (pshg.Count == 0 || bg.Count == 0)
                {
                    var miss = new List<string>();
                    if (pshg.Count == 0) miss.Add("PSHG");
                    if (bg.Count == 0) miss.Add("Background");
                    return JsonSerializer.Serialize(new
                    {
                        error = $"cannot process PSHG: missing ROI {string.Join(" and ", miss)}. " +
                                "让用户在 Preview → Select ROI 画,或用 list_rois 选一个已有的。"
                    });
                }
            }

            var noop = new Progress<(int current, int total, string status)>(_ => { });
            var ct = System.Threading.CancellationToken.None;

            int processed, skipped; bool cancelled; List<string> errors;
            if (isPshg)
            {
                var r = await PshgRawService.ProcessAsync(recs, !reprocess, noop, ct);
                processed = r.ProcessedCount; skipped = r.SkippedCount; cancelled = r.WasCancelled; errors = r.Errors;
            }
            else
            {
                var r = await RawProcessingDispatcher.ProcessAsync(recs, !reprocess, noop, ct);
                processed = r.ProcessedCount; skipped = r.SkippedCount; cancelled = r.WasCancelled; errors = r.Errors;
            }

            AgentHooks.RefreshUi?.Invoke();
            return JsonSerializer.Serialize(new
            {
                ok = true,
                pipeline = isPshg ? "PSHG" : "default",
                processed,
                skipped,
                cancelled,
                errors = errors.Take(5)
            });
        }
        public static async Task<string> FrameStatsAsync(int recordId, int? r0, int? r1, int? c0, int? c1)
        {
            var (m, _, err) = await LoadMatrixAsync(recordId); if (m == null) return Err(err);
            var s = FrameAnalysis.Stats(m, r0, r1, c0, c1);
            return new JsonObject
            {
                ["record_id"] = recordId,
                ["region_rows"] = s.Rows,
                ["region_cols"] = s.Cols,
                ["n"] = s.N,
                ["median_bg"] = Math.Round(s.Median, 1),
                ["sigma"] = Math.Round(s.Mad, 1),
                ["mean"] = Math.Round(s.Mean, 1),
                ["min"] = Math.Round(s.Min, 1),
                ["max"] = Math.Round(s.Max, 1),
                ["dynamic_range"] = Math.Round(s.DynamicRange, 1),
                ["saturated_frac"] = Math.Round(s.SatFrac, 5),
                ["fill_frac"] = Math.Round(s.FillFrac, 5)
            }.ToJsonString();
        }
        public static async Task<string> FrameBinningAsync(int recordId, int bin)
        {
            var (m, _, err) = await LoadMatrixAsync(recordId); if (m == null) return Err(err);
            var b = FrameAnalysis.Bin(m, Math.Max(1, bin), true);
            return new JsonObject
            {
                ["record_id"] = recordId,
                ["bin"] = b.Bin,
                ["grid_rows"] = b.BinRows,
                ["grid_cols"] = b.BinCols,
                ["mean"] = Grid(b.Mean),
                ["median"] = Grid(b.Median),
                ["std"] = Grid(b.Std)
            }.ToJsonString();
        }
        public static async Task<string> FrameAnomalyAsync(int recordId, int? bin)
        {
            var (m, _, err) = await LoadMatrixAsync(recordId); if (m == null) return Err(err);
            int B = bin ?? Math.Max(1, m.GetLength(0) / 16); var a = FrameAnalysis.SelfAnomaly(m, B);
            var cells = new JsonArray();
            foreach (var c in a.Cells.OrderByDescending(x => Math.Abs(x.Z)).Take(20))
                cells.Add(new JsonObject { ["row"] = c.BinRow, ["col"] = c.BinCol, ["value"] = Math.Round(c.Value, 1), ["z"] = Math.Round(c.Z, 2), ["kind"] = c.Kind });
            return new JsonObject
            {
                ["record_id"] = recordId,
                ["bin"] = a.Bin,
                ["cell_median"] = Math.Round(a.CellMedian, 1),
                ["cell_mad"] = Math.Round(a.CellMad, 1),
                ["structure_mad"] = Math.Round(a.StructureMad, 1),
                ["noise_floor"] = Math.Round(a.NoiseFloor, 1),
                ["spike_count"] = a.SpikeCount,
                ["raw_max"] = Math.Round(a.RawMax, 1),
                ["raw_max_at"] = new JsonArray { a.RawMaxRow, a.RawMaxCol },
                ["anomaly_cells"] = cells,
                ["hint"] = "z 是相对本帧其它格子;本帧自带结构会误报,判定'变化'用基线对比。structure_mad≈noise_floor 近似无结构(可能没信号)。spike_count>0 多为宇宙线。"
            }.ToJsonString();
        }
        public static async Task<string> RoiSignalAsync(int recordId, string? tag, string? timestamp,
                                               int? r0, int? r1, int? c0, int? c1)
        {
            var (m, _, err) = await LoadMatrixAsync(recordId); if (m == null) return Err(err);

            FrameAnalysis.RoiResult r; string source;
            if (r0.HasValue && r1.HasValue && c0.HasValue && c1.HasValue)   // ← agent 自己裁的矩形
            {
                r = FrameAnalysis.Roi(m, r0.Value, r1.Value, c0.Value, c1.Value);
                source = "custom-rect";
            }
            else
            {
                string t = string.IsNullOrEmpty(tag) ? RoiTags.SHGImage : tag!;
                string? ts = !string.IsNullOrEmpty(timestamp) ? timestamp
                             : (ActiveRoiState.Get(t) ?? RoiStore.ListTimestamps(t).FirstOrDefault());
                if (ts == null) return Err($"no ROI for tag {t}; 或传 r0/r1/c0/c1 用自定义矩形");
                var roi = RoiStore.Load(t, ts); if (roi == null) return Err($"ROI load failed {t}@{ts}");
                r = FrameAnalysis.Roi(m, roi.RowStart, roi.RowEnd, roi.ColStart, roi.ColEnd);
                source = $"{t}@{ts}";
            }
            return new JsonObject
            {
                ["record_id"] = recordId,
                ["roi_source"] = source,
                ["roi"] = new JsonArray { r.RowStart, r.RowEnd, r.ColStart, r.ColEnd },
                ["area"] = r.Area,
                ["peak"] = Math.Round(r.Peak, 1),
                ["roi_mean"] = Math.Round(r.RoiMean, 1),
                ["bg_median"] = Math.Round(r.BgMedian, 1),
                ["bg_sigma"] = Math.Round(r.BgSigma, 1),
                ["signal"] = Math.Round(r.Signal, 1),
                ["snr"] = Math.Round(r.Snr, 2)
            }.ToJsonString();
        }
        public static async Task<string> ShowPlotAsync(string kind, int[] recordIds)
        {
            if (AgentHooks.ShowPlot == null) return "{\"error\":\"plot UI not available\"}";
            using var db = new AppDbContext();
            var recs = await db.Set<DataRecord>()
                .Where(r => recordIds.Contains(r.Id) && !r.IsDeleted && !r.IsHidden).ToListAsync();
            if (recs.Count == 0) return "{\"error\":\"no records\"}";
            AgentHooks.ShowPlot(kind, recs);
            return JsonSerializer.Serialize(new
            {
                ok = true,
                kind,
                n = recs.Count,
                note = $"Opened {kind} plot of {recs.Count} records in the plot panel."
            });
        }
        public static async Task<string> MakeGifAsync(int? groupId, int[]? recordIds, int fps)
        {
            fps = Math.Clamp(fps, 1, 60);
            using var db = new AppDbContext();

            if (recordIds != null && recordIds.Length > 0)
            {
                var map = await db.Set<DataRecord>().Where(r => recordIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id);
                var recs = recordIds.Where(map.ContainsKey).Select(id => map[id]).ToList();   // 按 agent 给的顺序
                if (recs.Count == 0) return Err("no records");
                var path = await VideoService.GenerateSingleAsync(recs, "custom", fps);
                return new JsonObject { ["gif"] = path, ["frames"] = recs.Count }.ToJsonString();
            }
            if (groupId != null)
            {
                var recs = await db.Set<DataRecord>().Where(r => r.DataGroupId == groupId.Value).ToListAsync();
                if (recs.Count == 0) return Err("no records");
                var res = await VideoService.GenerateAsync(recs, null, default, fps);   // 自动 co/cross
                return new JsonObject
                {
                    ["co_gif"] = res.CoGifPath,
                    ["cross_gif"] = res.CrossGifPath,
                    ["output_dir"] = res.OutputDir,
                    ["co_frames"] = res.CoFrameCount,
                    ["cross_frames"] = res.CrossFrameCount,
                    ["errors"] = new JsonArray(res.Errors.Select(e => (JsonNode)e!).ToArray())
                }.ToJsonString();
            }
            return Err("give group_id or record_ids");
        }
        public static async Task<string> StartMonitorAsync(string? folder, int? groupId, int? recordId,
                                                   string? roiTag, string? roiTimestamp)
        {
            string? dir = folder;
            if (string.IsNullOrEmpty(dir))
            {
                using var db = new AppDbContext();
                DataRecord? rec = null;
                if (recordId != null) rec = await db.Set<DataRecord>().FindAsync(recordId.Value);
                else if (groupId != null) rec = await db.Set<DataRecord>()
                    .Where(r => r.DataGroupId == groupId.Value && r.ImageFilePath != null && r.ImageFilePath != "")
                    .OrderByDescending(r => r.Id).FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(rec?.ImageFilePath)) dir = Path.GetDirectoryName(rec!.ImageFilePath);
            }
            if (string.IsNullOrEmpty(dir)) return Err("no folder (give folder, or group_id/record_id that has an image)");

            var result = DataMonitor.Start(dir!, roiTag, roiTimestamp);   // ← 传 ROI
            var cfg = MonitorConfigStore.Load();
            bool hasMail = !string.IsNullOrWhiteSpace(cfg.SmtpHost) && !string.IsNullOrWhiteSpace(cfg.MailTo);
            bool hasWecom = !string.IsNullOrWhiteSpace(cfg.WeComWebhookUrl);

            // 和 DataMonitor.Start/Metric 同样的解析:参数 > config > active/最新
            string tag = !string.IsNullOrEmpty(roiTag) ? roiTag!
                       : (string.IsNullOrEmpty(cfg.RoiTag) ? RoiTags.SHGImage : cfg.RoiTag);
            string? ts = !string.IsNullOrEmpty(roiTimestamp) ? roiTimestamp
                       : (!string.IsNullOrEmpty(cfg.RoiTimestamp) ? cfg.RoiTimestamp
                          : (ActiveRoiState.Get(tag) ?? RoiStore.ListTimestamps(tag).FirstOrDefault()));

            return new JsonObject
            {
                ["result"] = result,
                ["folder"] = dir,
                ["channels"] = (hasMail || hasWecom)
                    ? string.Join("+", new[] { hasWecom ? "wecom" : null, hasMail ? "email" : null }.Where(x => x != null))
                    : "NONE — no alert channel configured, edit monitor_config.json first",
                ["roi"] = ts != null ? $"{tag}@{ts}" : $"{tag} (none saved; whole-frame fallback metric)",
                ["thresholds"] = $"poll={cfg.PollSeconds}s, noData={cfg.NoDataMinutes}min, drop<{cfg.SpotDropRatio:P0}, baseline={cfg.BaselineFrames}, consecLow={cfg.ConsecutiveLowToAlarm}"
            }.ToJsonString();
        }
        public static string StopMonitor() => new JsonObject { ["result"] = DataMonitor.Stop() }.ToJsonString();
        public static string MonitorStatus() => new JsonObject { ["status"] = DataMonitor.Status }.ToJsonString();
    }
}