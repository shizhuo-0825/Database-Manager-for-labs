using DXApplication2.Common.Data;
using DXApplication2.Common.IO;
using DXApplication2.Common.Models;
using DXApplication2.Common.Roi;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    public static class DataMonitor
    {
        static readonly object _lock = new();
        static System.Threading.Timer? _timer;
        static string? _folder;
        static DateTime _lastDataAt;
        static bool _running, _stopNotified, _signalAlarmed;
        static int _lowStreak;
        static readonly HashSet<string> _seen = new();
        static readonly List<double> _baseline = new();
        static string _lastStatus = "stopped";
        static string _roiTag = "", _roiTs = "";
        public static bool IsRunning { get { lock (_lock) return _running; } }
        public static string Status
        {
            get
            {
                lock (_lock) return _running
            ? $"monitoring '{_folder}' | lastData {_lastDataAt:HH:mm:ss} | baseline n={_baseline.Count} | {_lastStatus}"
            : "stopped";
            }
        }

        public static string Start(string folder, string? roiTag = null, string? roiTs = null)
        {
            lock (_lock)
            {
                var cfg = MonitorConfigStore.Load();
                _roiTag = string.IsNullOrEmpty(roiTag) ? cfg.RoiTag : roiTag!;
                _roiTs = string.IsNullOrEmpty(roiTs) ? cfg.RoiTimestamp : roiTs!;
                if (!Directory.Exists(folder)) return $"folder not found: {folder}";
                _folder = folder; _lastDataAt = DateTime.Now;
                _running = true; _stopNotified = false; _signalAlarmed = false; _lowStreak = 0;
                _seen.Clear(); _baseline.Clear();
                foreach (var f in Directory.GetFiles(folder, "*.asc")) _seen.Add(f);  // 历史文件忽略
                _timer?.Dispose();
                _timer = new System.Threading.Timer(_ => Poll(), null, 1000, Math.Max(5, cfg.PollSeconds) * 1000);
                _lastStatus = "armed";
                return $"monitor armed on {folder}";
            }
        }

        public static string Stop()
        {
            lock (_lock) { _running = false; _timer?.Dispose(); _timer = null; _lastStatus = "stopped"; return "monitor stopped"; }
        }

        static void Poll()
        {
            string folder; MonitorConfig cfg;
            lock (_lock) { if (!_running || _folder == null) return; folder = _folder; }
            cfg = MonitorConfigStore.Load();
            try
            {
                var newFiles = new List<string>();
                lock (_lock) foreach (var f in Directory.GetFiles(folder, "*.asc")) if (_seen.Add(f)) newFiles.Add(f);
                newFiles.Sort((a, b) => File.GetLastWriteTime(a).CompareTo(File.GetLastWriteTime(b)));

                if (newFiles.Count > 0)
                {
                    lock (_lock) { _lastDataAt = DateTime.Now; _stopNotified = false; }
                    foreach (var f in newFiles)
                    {
                        double metric; try { metric = Metric(f); } catch { continue; }
                        int n; double baseMed;
                        lock (_lock)
                        {
                            _baseline.Add(metric);
                            while (_baseline.Count > cfg.BaselineFrames) _baseline.RemoveAt(0);
                            n = _baseline.Count; baseMed = Med(_baseline);
                        }
                        if (n >= Math.Min(cfg.BaselineFrames, 3) && baseMed > 0)
                        {
                            if (metric < baseMed * cfg.SpotDropRatio)
                            {
                                int streak; lock (_lock) { _lowStreak++; streak = _lowStreak; }
                                if (streak >= cfg.ConsecutiveLowToAlarm)
                                {
                                    bool fire; lock (_lock) { fire = !_signalAlarmed; if (fire) _signalAlarmed = true; }
                                    if (fire)
                                    {
                                        List<double> seriesCopy; lock (_lock) seriesCopy = new List<double>(_baseline);
                                        _ = AdjudicateAndSendAsync(cfg, folder, f, metric, baseMed, seriesCopy); // 不阻塞 Poll
                                    }
                                }
                            }
                            else lock (_lock) { _lowStreak = 0; _signalAlarmed = false; }  // 恢复
                        }
                    }
                    lock (_lock) _lastStatus = $"ok (+{newFiles.Count} frames)";
                }
                else
                {
                    DateTime last; bool notified;
                    lock (_lock) { last = _lastDataAt; notified = _stopNotified; }
                    if (!notified && (DateTime.Now - last).TotalMinutes >= cfg.NoDataMinutes)
                    {
                        lock (_lock) _stopNotified = true;
                        _ = Notifier.SendAllAsync(cfg, "测量已结束",
                            $"已经 {cfg.NoDataMinutes} 分钟没有新数据写入,这一轮应该测完了(或已停止)。\n目录:{folder}\n如果不是你主动停的,检查采集程序和激光。");
                        lock (_lock) _lastStatus = "no-data: notified";
                    }
                }
            }
            catch (Exception ex) { lock (_lock) _lastStatus = "poll error: " + ex.Message; }
        }

        static async Task AdjudicateAndSendAsync(MonitorConfig cfg, string folder, string file, double metric, double baseMed, List<double> series)
        {
            var ctx = await BuildDropContextAsync(folder, file, metric, baseMed, series);
            var fb = $"SHG 信号持续偏低:{Path.GetFileName(file)} 信号 {metric:G4},基线 {baseMed:G4},连续未恢复,可能激光/光路出问题。目录:{folder}";
            var (alert, msg) = await AlertComposer.AdjudicateAsync(ctx, fb);
            if (alert) await Notifier.SendAllAsync(cfg, "⚠ SHG 监控", msg);
            else lock (_lock) _signalAlarmed = false;   // AI 判为正常:撤防,别卡住后续真报警
        }

        static async Task<string> BuildDropContextAsync(string folder, string file, double metric, double baseMed, List<double> series)
        {
            double[,] m; try { m = AscMatrixReader.Read(file); } catch { m = new double[1, 1]; }
            var s = FrameAnalysis.Stats(m);
            var a = FrameAnalysis.SelfAnomaly(m, Math.Max(1, m.GetLength(0) / 16));
            int? recId = null, groupId = null;
            try { using var db = new AppDbContext(); var rec = await db.Set<DataRecord>().FirstOrDefaultAsync(r => r.ImageFilePath == file); if (rec != null) { recId = rec.Id; groupId = rec.DataGroupId; } } catch { }
            var seriesStr = string.Join(", ", series.ConvertAll(x => x.ToString("G4")));
            return
                $"事件:信号连续偏低。\n目录:{folder}\n文件:{Path.GetFileName(file)}\n" +
                (recId != null ? $"record_id={recId}, group_id={groupId}(可用 get_series/find_groups 查相邻角度或历史)\n" : "该帧尚未入库,只能据下列数值判断。\n") +
                $"当前信号:{metric:G4},基线中位:{baseMed:G4},比值:{metric / baseMed:P0}\n" +
                $"最近信号轨迹(旧→新):{seriesStr}\n" +
                $"整帧:本底中位 {s.Median:G4},σ {s.Mad:G4},最大 {s.Max:G4},亮区占比 {s.FillFrac:P2}\n" +
                $"结构指标:structure_mad {a.StructureMad:G4} vs noise_floor {a.NoiseFloor:G4}(接近=无结构/可能无信号),孤立尖峰 {a.SpikeCount}";
        }

        static double Metric(string ascPath)
        {
            var m = AscMatrixReader.Read(ascPath);
            string tag = string.IsNullOrEmpty(_roiTag) ? RoiTags.SHGImage : _roiTag;
            string? ts = !string.IsNullOrEmpty(_roiTs) ? _roiTs
                         : (ActiveRoiState.Get(tag) ?? RoiStore.ListTimestamps(tag).FirstOrDefault());
            if (ts != null) { var roi = RoiStore.Load(tag, ts); if (roi != null) return Math.Max(0, FrameAnalysis.Roi(m, roi.RowStart, roi.RowEnd, roi.ColStart, roi.ColEnd).Signal); }
            var s = FrameAnalysis.Stats(m); return Math.Max(0, s.Max - s.Median);
        }

        static double Med(List<double> a)
        { if (a.Count == 0) return 0; var b = a.ToArray(); Array.Sort(b); int n = b.Length; return n % 2 == 1 ? b[n / 2] : 0.5 * (b[n / 2 - 1] + b[n / 2]); }
    }
}