using MathNet.Numerics.LinearAlgebra;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DXApplication2.Common.Fitting
{
    public readonly struct MpgOp
    {
        public readonly double[,] R; public readonly bool Tr;
        public MpgOp(double[,] r, bool tr) { R = r; Tr = tr; }
    }

    /// Neumann 群平均(Reynolds)投影。已对全部122磁点群/ED/MD/c-i 与 pythmpg 全量对标通过。
    public static class TensorProjector
    {
        static readonly double[] Snap = { -1, -0.8660254, -0.5, 0, 0.5, 0.8660254, 1 };
        static double C1(double x) { double b = x, bd = 1e-3; foreach (var s in Snap) { double d = Math.Abs(s - x); if (d < bd) { bd = d; b = s; } } return b; }
        static double[,] Cl(double[,] m) { var r = new double[3, 3]; for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = C1(m[i, j]); return r; }
        static double[,] Mul(double[,] A, double[,] B) { var c = new double[3, 3]; for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { double s = 0; for (int k = 0; k < 3; k++) s += A[i, k] * B[k, j]; c[i, j] = s; } return c; }
        static string Key(double[,] m, bool tr) { var sb = new StringBuilder(); for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) sb.Append(Math.Round(m[i, j], 4)).Append(','); return sb.Append(tr).ToString(); }
        static double Det(double[,] m) => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        public static List<MpgOp> Closure(IEnumerable<MpgOp> gens)
        {
            double[,] I = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            var map = new Dictionary<string, MpgOp>(); var id = new MpgOp(I, false); map[Key(I, false)] = id;
            var fr = new List<MpgOp> { id }; var gl = gens.ToList();
            while (fr.Count > 0)
            {
                var nf = new List<MpgOp>();
                foreach (var a in fr) foreach (var b in gl)
                    {
                        var Cm = Cl(Mul(a.R, b.R)); bool tc = a.Tr ^ b.Tr; var k = Key(Cm, tc);
                        if (!map.ContainsKey(k)) { var op = new MpgOp(Cm, tc); map[k] = op; nf.Add(op); }
                    }
                fr = nf;
            }
            return map.Values.ToList();
        }

        static Matrix<double> Kron(Matrix<double> A, Matrix<double> B)
        {
            int ar = A.RowCount, ac = A.ColumnCount, br = B.RowCount, bc = B.ColumnCount;
            var K = Matrix<double>.Build.Dense(ar * br, ac * bc);
            for (int i = 0; i < ar; i++) for (int j = 0; j < ac; j++) if (A[i, j] != 0)
                        for (int p = 0; p < br; p++) for (int q = 0; q < bc; q++) K[i * br + p, j * bc + q] = A[i, j] * B[p, q];
            return K;
        }
        static List<int[]> Tuples(int rank) { var o = new List<int[]>(); void R(int p, int[] c) { if (p == rank) { o.Add((int[])c.Clone()); return; } for (int v = 0; v < 3; v++) { c[p] = v; R(p + 1, c); } } R(0, new int[rank]); return o; }
        static List<int[]> Perms(int[] a) { var o = new List<int[]>(); void R(int[] x, int k) { if (k == x.Length) { o.Add((int[])x.Clone()); return; } for (int i = k; i < x.Length; i++) { (x[k], x[i]) = (x[i], x[k]); R(x, k + 1); (x[k], x[i]) = (x[i], x[k]); } } R((int[])a.Clone(), 0); return o; }

        /// rank: ED/MD=3, EQ=4 | axial= pythmpg 'e'(MD) | timeOdd= pythmpg 'a'(i型) | symIndices: ED/MD 两个E指标={1,2}
        /// 返回 (独立分量数, 允许张量基; 每个 double[3^rank] 行优先展平)
        public static (int count, List<double[]> basis) Project(
            IReadOnlyList<MpgOp> ops, int rank, bool axial, bool timeOdd, int[] symIndices)
        {
            int dim = (int)Math.Pow(3, rank); var Bl = Matrix<double>.Build; var P = Bl.Dense(dim, dim);
            foreach (var op in ops)
            {
                var Rm = Bl.DenseOfArray(op.R); var D = Rm.Clone();
                for (int r = 1; r < rank; r++) D = Kron(D, Rm);
                double f = 1.0; if (axial) f *= Math.Round(Det(op.R)); if (timeOdd && op.Tr) f *= -1.0;
                P += f * D;
            }
            P /= ops.Count;
            var idx = Tuples(rank); var pos = new Dictionary<string, int>();
            for (int i = 0; i < idx.Count; i++) pos[string.Join(",", idx[i])] = i;
            var perms = Perms(symIndices); var Sym = Bl.Dense(dim, dim);
            foreach (var t in idx)
            {
                int a = pos[string.Join(",", t)];
                foreach (var perm in perms)
                {
                    var t2 = (int[])t.Clone();
                    for (int k = 0; k < symIndices.Length; k++) t2[perm[k]] = t[symIndices[k]];
                    Sym[a, pos[string.Join(",", t2)]] += 1.0 / perms.Count;
                }
            }
            var I = Bl.DenseIdentity(dim); var Aug = Bl.Dense(2 * dim, dim);
            Aug.SetSubMatrix(0, 0, I - P); Aug.SetSubMatrix(dim, 0, I - Sym);
            var svd = Aug.Svd(true); var s = svd.S; var Vt = svd.VT;
            var basis = new List<double[]>();
            for (int i = 0; i < dim; i++) if (s[i] < 1e-7) basis.Add(Vt.Row(i).ToArray());
            return (basis.Count, basis);
        }
    }
}