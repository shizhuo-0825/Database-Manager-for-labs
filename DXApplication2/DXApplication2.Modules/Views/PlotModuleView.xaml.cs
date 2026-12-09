using DXApplication2.Common.Plotting;
using DXApplication2.Modules.ViewModels;
using System.Windows.Controls;
using System.Windows.Input;


namespace DXApplication2.Modules.Views
{

    public partial class PlotModuleView : UserControl
    {
        private readonly HeatmapRenderer _heatmapRenderer = new();
        private readonly PolarHeatmapRenderer _polarHeatmapRenderer = new();
        private readonly LinePlotRenderer _lineRenderer = new();
        private readonly PolarPlotRenderer _polarRenderer = new(withFill: false);
        private readonly PolarPlotRenderer _polarFilledRenderer = new(withFill: true);
        private readonly ContourRenderer _contourRenderer = new();
        private readonly PolarContourRenderer _polarContourRenderer = new();
        private PlotModuleViewModel? _vm;

        public PlotModuleView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            PlotControl.MouseMove += OnPlotMouseMove;
            PlotControl.MouseDoubleClick += OnPlotDoubleClick;
        }

        private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
        {
            if (_vm != null) _vm.RenderRequested -= OnRenderRequested;
            _vm = DataContext as PlotModuleViewModel;
            if (_vm != null) _vm.RenderRequested += OnRenderRequested;
        }

        private void OnRenderRequested(object? sender, System.EventArgs e) => RenderCurrent();

        private readonly ScatterPlotRenderer _scatterRenderer = new();

        private void RenderCurrent()
        {
            if (_vm?.CurrentData == null)
            {
                PlotControl.Plot.Clear();
                PlotControl.Refresh();
                return;
            }

            System.Diagnostics.Debug.WriteLine($"RenderCurrent: PlotType={_vm.CurrentPlotType}, Curves={_vm.CurrentData?.Curves.Count}");
            _crosshair.Clear();     // 旧准线属于旧 Plot,引用作废
            PlotControl.Reset();    // 完整重建,避免切换残留的轴/刻度/SquareUnits
            IPlotRenderer renderer = _vm.CurrentPlotType switch
            {
                "Scatter" => _scatterRenderer,
                "Heatmap" => _heatmapRenderer,
                "PolarHeatmap" => _polarHeatmapRenderer,
                "Polar" => _polarRenderer,
                "PolarFilled" => _polarFilledRenderer,
                "Contour" => _contourRenderer,
                "PolarContour" => _polarContourRenderer,
                _ => _lineRenderer
            };
            System.Diagnostics.Debug.WriteLine($"Using renderer: {renderer.PlotType}");
            renderer.Render(PlotControl.Plot, _vm.CurrentData, _vm.Config);
            PlotControl.Refresh();
        }

        private bool _crosshairOn;
        private readonly System.Collections.Generic.List<ScottPlot.IPlottable> _crosshair = new();
        private static readonly ScottPlot.Color CrosshairColor = new(255, 230, 0); // 亮黄

        private static bool IsRadial(string? t) =>
            t is "Polar" or "PolarFilled" or "PolarHeatmap" or "PolarContour";

        private void OnPlotDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _crosshairOn = !_crosshairOn;
            if (!_crosshairOn) RemoveCrosshair();
            PlotControl.Plot.Benchmark.IsVisible = false;   // 兜底:确保渲染时间不显示
            PlotControl.Refresh();
            e.Handled = true;
        }

        private void OnPlotMouseMove(object sender, MouseEventArgs e)
        {
            if (_vm == null) return;

            var pos = e.GetPosition(PlotControl);
            float scale = (float)PlotControl.DisplayScale;   // ← 关键:DPI 缩放
            var pixel = new ScottPlot.Pixel((float)pos.X * scale, (float)pos.Y * scale);
            var coord = PlotControl.Plot.GetCoordinates(pixel);

            bool radial = IsRadial(_vm.CurrentPlotType);
            if (radial)
            {
                var (r, th) = ToPolar(coord, _vm.CurrentPlotType);
                _vm.MouseCoordinate = $"r: {r:F3}   θ: {th:F1}°";
            }
            else
            {
                _vm.MouseCoordinate = $"X: {coord.X:F3}   Y: {coord.Y:F3}";
            }

            if (_crosshairOn) UpdateCrosshair(coord, radial);
        }

        // cartesian coord → 物理 (r, θ)
        private (double r, double theta) ToPolar(ScottPlot.Coordinates c, string? type)
        {
            double mag = System.Math.Sqrt(c.X * c.X + c.Y * c.Y);
            double th = System.Math.Atan2(c.Y, c.X) * 180.0 / System.Math.PI;
            if (th < 0) th += 360;

            double r = mag;  // Polar / PolarFilled: r 直接就是距离
            if (type is "PolarHeatmap" or "PolarContour")
            {
                var radius = _vm?.CurrentData?.HeatmapXValues;
                if (radius != null && radius.Length >= 2)
                {
                    double rMin = radius[0], rMax = radius[^1];
                    if (rMax > 1e-12)
                    {
                        double rNorm = System.Math.Min(1.0, mag / rMax);
                        r = rMin + rNorm * (rMax - rMin);
                    }
                }
            }
            return (r, th);
        }

        private void RemoveCrosshair()
        {
            foreach (var it in _crosshair) PlotControl.Plot.Remove(it);
            _crosshair.Clear();
        }

        private void UpdateCrosshair(ScottPlot.Coordinates c, bool radial)
        {
            RemoveCrosshair();

            if (!radial)
            {
                var v = PlotControl.Plot.Add.VerticalLine(c.X);
                var h = PlotControl.Plot.Add.HorizontalLine(c.Y);
                v.Color = CrosshairColor; v.LineWidth = 1.5f;
                h.Color = CrosshairColor; h.LineWidth = 1.5f;
                _crosshair.Add(v); _crosshair.Add(h);
            }
            else
            {
                double mag = System.Math.Sqrt(c.X * c.X + c.Y * c.Y);
                var lim = PlotControl.Plot.Axes.GetLimits();
                double maxR = System.Math.Max(
                    System.Math.Max(System.Math.Abs(lim.Left), System.Math.Abs(lim.Right)),
                    System.Math.Max(System.Math.Abs(lim.Top), System.Math.Abs(lim.Bottom)));

                double u = (mag < 1e-9) ? 1 : mag;
                double ux = c.X / u, uy = c.Y / u;

                // 过原点的径向直线
                var line = PlotControl.Plot.Add.Line(-ux * maxR, -uy * maxR, ux * maxR, uy * maxR);
                line.Color = CrosshairColor; line.LineWidth = 1.5f;

                // 鼠标所在半径的环线(用可视 cartesian 距离,不是物理 r)
                var ring = PlotControl.Plot.Add.Ellipse(0, 0, mag, mag, (ScottPlot.Angle?)null);
                ring.LineStyle.Color = CrosshairColor;
                ring.LineStyle.Width = 1.5f;
                ring.FillStyle.Color = ScottPlot.Colors.Transparent;

                _crosshair.Add(line); _crosshair.Add(ring);
            }
            PlotControl.Refresh();
        }
    }
}