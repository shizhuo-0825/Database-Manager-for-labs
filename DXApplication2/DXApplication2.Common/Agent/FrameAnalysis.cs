using System;
using System.Collections.Generic;

namespace DXApplication2.Common.Agent
{
    /// <summary>纯矩阵分析原语:binning/统计/自异常/基线残差/ROI。坐标系同 AscMatrixReader(未翻转)。</summary>
    public static class FrameAnalysis
    {
        public const double Sat16 = 65535.0;

        static double[] Region(double[,] m, int r0, int r1, int c0, int c1)
        {
            var list = new List<double>(Math.Max(0, (r1 - r0) * (c1 - c0)));
            for (int i = r0; i < r1; i++) for (int j = c0; j < c1; j++)
                { double v = m[i, j]; if (double.IsNaN(v) || double.IsInfinity(v)) continue; list.Add(v); }
            return list.ToArray();
        }
        static double Median(double[] a)
        {
            if (a.Length == 0) return double.NaN;
            var b = (double[])a.Clone(); Array.Sort(b); int n = b.Length;
            return (n % 2 == 1) ? b[n / 2] : 0.5 * (b[n / 2 - 1] + b[n / 2]);
        }
        static double Mad(double[] a, double med)
        {
            if (a.Length == 0) return double.NaN;
            var d = new double[a.Length]; for (int i = 0; i < a.Length; i++) d[i] = Math.Abs(a[i] - med);
            return Median(d) * 1.4826;
        }

        public class StatResult { public int Rows, Cols, N; public double Median, Mad, Mean, Min, Max, DynamicRange, SatFrac, FillFrac; }
        public static StatResult Stats(double[,] m, int? r0 = null, int? r1 = null, int? c0 = null, int? c1 = null)
        {
            int R = m.GetLength(0), C = m.GetLength(1);
            int a0 = Math.Clamp(r0 ?? 0, 0, R), a1 = Math.Clamp(r1 ?? R, 0, R), b0 = Math.Clamp(c0 ?? 0, 0, C), b1 = Math.Clamp(c1 ?? C, 0, C);
            var v = Region(m, a0, a1, b0, b1);
            var res = new StatResult { Rows = a1 - a0, Cols = b1 - b0, N = v.Length };
            if (v.Length == 0) return res;
            double med = Median(v), mad = Mad(v, med), sum = 0, min = double.MaxValue, max = double.MinValue, thr = med + 5 * mad;
            int sat = 0, fill = 0;
            foreach (var x in v) { sum += x; if (x < min) min = x; if (x > max) max = x; if (x >= Sat16) sat++; if (x > thr) fill++; }
            res.Median = med; res.Mad = mad; res.Mean = sum / v.Length; res.Min = min; res.Max = max; res.DynamicRange = max - min;
            res.SatFrac = (double)sat / v.Length; res.FillFrac = (double)fill / v.Length; return res;
        }

        public class BinResult { public int Bin, BinRows, BinCols; public double[,] Mean, Median, Std; }
        public static BinResult Bin(double[,] m, int bin, bool withMedian = true)
        {
            if (bin < 1) bin = 1; int R = m.GetLength(0), C = m.GetLength(1), br = R / bin, bc = C / bin;
            var res = new BinResult { Bin = bin, BinRows = br, BinCols = bc, Mean = new double[br, bc], Std = new double[br, bc] };
            if (withMedian) res.Median = new double[br, bc];
            var buf = new double[bin * bin];
            for (int bi = 0; bi < br; bi++) for (int bj = 0; bj < bc; bj++)
                {
                    int k = 0; double sum = 0;
                    for (int i = 0; i < bin; i++) for (int j = 0; j < bin; j++)
                        { double v = m[bi * bin + i, bj * bin + j]; if (double.IsNaN(v) || double.IsInfinity(v)) v = 0; buf[k++] = v; sum += v; }
                    double mean = sum / k; res.Mean[bi, bj] = mean;
                    double ss = 0; for (int t = 0; t < k; t++) ss += (buf[t] - mean) * (buf[t] - mean); res.Std[bi, bj] = Math.Sqrt(ss / k);
                    if (withMedian) { var tmp = (double[])buf.Clone(); Array.Sort(tmp); res.Median[bi, bj] = (k % 2 == 1) ? tmp[k / 2] : 0.5 * (tmp[k / 2 - 1] + tmp[k / 2]); }
                }
            return res;
        }
        static double[] Flat(double[,] g) { int R = g.GetLength(0), C = g.GetLength(1); var a = new double[R * C]; int k = 0; for (int i = 0; i < R; i++) for (int j = 0; j < C; j++) a[k++] = g[i, j]; return a; }

        public class AnomalyCell { public int BinRow, BinCol; public double Value, Z; public string Kind = ""; }
        public class AnomalyResult { public int Bin; public double CellMedian, CellMad, StructureMad, NoiseFloor, RawMax; public int SpikeCount, RawMaxRow, RawMaxCol; public List<AnomalyCell> Cells = new(); }
        public static AnomalyResult SelfAnomaly(double[,] m, int bin, double zThresh = 4.0)
        {
            var b = Bin(m, bin, false); var cells = Flat(b.Mean); double med = Median(cells), mad = Mad(cells, med);
            var res = new AnomalyResult { Bin = bin, CellMedian = med, CellMad = mad, StructureMad = mad };
            if (mad > 0) for (int i = 0; i < b.BinRows; i++) for (int j = 0; j < b.BinCols; j++)
                    { double z = (b.Mean[i, j] - med) / mad; if (Math.Abs(z) > zThresh) res.Cells.Add(new AnomalyCell { BinRow = i, BinCol = j, Value = b.Mean[i, j], Z = z, Kind = z > 0 ? "high" : "low" }); }
            var all = Region(m, 0, m.GetLength(0), 0, m.GetLength(1)); double gmed = Median(all), gmad = Mad(all, gmed);
            res.NoiseFloor = gmad / Math.Max(1, bin);
            res.SpikeCount = Spikes(m, gmed, gmad, 8.0, out int rr, out int cc, out double rmax); res.RawMax = rmax; res.RawMaxRow = rr; res.RawMaxCol = cc;
            return res;
        }
        static int Spikes(double[,] m, double gmed, double gmad, double k, out int mr, out int mc, out double rawMax)
        {
            int R = m.GetLength(0), C = m.GetLength(1), count = 0; mr = 0; mc = 0; rawMax = double.MinValue; double thr = gmed + k * gmad; var win = new double[9];
            for (int i = 0; i < R; i++) for (int j = 0; j < C; j++)
                {
                    double v = m[i, j]; if (v > rawMax) { rawMax = v; mr = i; mc = j; }
                    if (v <= thr) continue; int n = 0;
                    for (int di = -1; di <= 1; di++) for (int dj = -1; dj <= 1; dj++) { int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= R || jj >= C) continue; double w = m[ii, jj]; if (double.IsNaN(w) || double.IsInfinity(w)) continue; if (di == 0 && dj == 0) continue; win[n++] = w; }
                    if (n == 0) continue; var tmp = new double[n]; Array.Copy(win, tmp, n); Array.Sort(tmp);
                    double nb = (n % 2 == 1) ? tmp[n / 2] : 0.5 * (tmp[n / 2 - 1] + tmp[n / 2]);
                    if (nb < thr) count++;   // 邻域仍在本底 → 孤立尖峰(宇宙线)
                }
            return count;
        }

        public class ResidualCell { public int BinRow, BinCol; public double Target, Base, Z; }
        public class ResidualResult { public int Bin; public double MaxAbsZ; public List<ResidualCell> Cells = new(); }
        public static ResidualResult Residual(double[,] target, IList<double[,]> baseline, int bin, double zThresh = 4.0)
        {
            var bt = Bin(target, bin, false); int R = bt.BinRows, C = bt.BinCols; var bg = new List<double[,]>();
            foreach (var bm in baseline) bg.Add(Bin(bm, bin, false).Mean);
            var res = new ResidualResult { Bin = bin };
            for (int i = 0; i < R; i++) for (int j = 0; j < C; j++)
                {
                    var col = new double[bg.Count];
                    for (int t = 0; t < bg.Count; t++) col[t] = (i < bg[t].GetLength(0) && j < bg[t].GetLength(1)) ? bg[t][i, j] : double.NaN;
                    double med = Median(col), mad = Mad(col, med); if (double.IsNaN(med)) continue;
                    double z = mad > 0 ? (bt.Mean[i, j] - med) / mad : 0;
                    if (Math.Abs(z) > zThresh) res.Cells.Add(new ResidualCell { BinRow = i, BinCol = j, Target = bt.Mean[i, j], Base = med, Z = z });
                    if (Math.Abs(z) > res.MaxAbsZ) res.MaxAbsZ = Math.Abs(z);
                }
            return res;
        }

        public class RoiResult { public int RowStart, RowEnd, ColStart, ColEnd, Area; public double Peak, RoiMean, RoiMedian, BgMedian, BgSigma, Signal, Snr; }
        public static RoiResult Roi(double[,] m, int rs, int re, int cs, int ce)
        {
            int R = m.GetLength(0), C = m.GetLength(1);
            rs = Math.Clamp(rs, 0, R); re = Math.Clamp(re, 0, R); cs = Math.Clamp(cs, 0, C); ce = Math.Clamp(ce, 0, C);
            var inside = Region(m, rs, re, cs, ce); var outside = new List<double>();
            for (int i = 0; i < R; i++) for (int j = 0; j < C; j++) { if (i >= rs && i < re && j >= cs && j < ce) continue; double v = m[i, j]; if (double.IsNaN(v) || double.IsInfinity(v)) continue; outside.Add(v); }
            var res = new RoiResult { RowStart = rs, RowEnd = re, ColStart = cs, ColEnd = ce, Area = inside.Length };
            if (inside.Length == 0) return res;
            double bgMed = Median(outside.ToArray()), bgSig = Mad(outside.ToArray(), bgMed), peak = double.MinValue, sum = 0;
            foreach (var x in inside) { if (x > peak) peak = x; sum += x; }
            res.Peak = peak; res.RoiMean = sum / inside.Length; res.RoiMedian = Median(inside); res.BgMedian = bgMed; res.BgSigma = bgSig;
            res.Signal = (res.RoiMean - bgMed) * inside.Length; res.Snr = bgSig > 0 ? (peak - bgMed) / bgSig : double.NaN; return res;
        }
    }
}