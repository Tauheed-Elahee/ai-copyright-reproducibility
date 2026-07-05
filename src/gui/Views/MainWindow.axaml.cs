using System;
using System.Collections.Specialized;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AICopyrightReproducibility.Gui.ViewModels;
using FluentAvalonia.UI.Controls;
using ReactiveUI;
using ScottPlot;

namespace AICopyrightReproducibility.Gui.Views
{
    public partial class MainWindow : Window
    {
        private bool _suppressNavSync;

        private static readonly ScottPlot.Color[] Palette =
        [
            ScottPlot.Color.FromHex("#6699CC"),
            ScottPlot.Color.FromHex("#CC4444"),
            ScottPlot.Color.FromHex("#4CAF50"),
            ScottPlot.Color.FromHex("#FF9800"),
            ScottPlot.Color.FromHex("#9C27B0"),
            ScottPlot.Color.FromHex("#00BCD4"),
            ScottPlot.Color.FromHex("#795548"),
            ScottPlot.Color.FromHex("#607D8B"),
        ];

        public MainWindow()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;

            // XAML sets a PNG icon because Skia (Linux/macOS) cannot decode ICO;
            // on Windows the ICO gives crisper 16/24/32px taskbar rendering.
            if (OperatingSystem.IsWindows())
                Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(
                    new Uri("avares://aicr-gui/Assets/icon.ico")));
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;

            vm.LogLines.CollectionChanged += OnLogLinesChanged;
            vm.Charts.Updated += (_, _) => RefreshCharts(vm.Charts);

            vm.WhenAnyValue(x => x.SelectedTabIndex)
              .Subscribe(idx => Dispatcher.UIThread.Post(() =>
              {
                  SyncNavViewSelection(idx);
                  Dispatcher.UIThread.Post(ResetPageScrollPositions, Avalonia.Threading.DispatcherPriority.Background);
              }));

            SyncNavViewSelection(vm.SelectedTabIndex);
        }

        private void OnNavViewSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
        {
            if (_suppressNavSync) return;
            if (e.SelectedItem is FANavigationViewItem item &&
                item.Tag is string tagStr &&
                int.TryParse(tagStr, out int idx) &&
                DataContext is MainViewModel vm)
                vm.SelectedTabIndex = idx;
        }

        private void SyncNavViewSelection(int idx)
        {
            _suppressNavSync = true;
            var item = FindNavItem(idx);
            if (item is not null) NavView.SelectedItem = item;
            _suppressNavSync = false;
        }

        private FANavigationViewItem? FindNavItem(int idx)
        {
            var tag = idx.ToString();
            foreach (var item in NavView.MenuItems.OfType<FANavigationViewItem>())
                if (item.Tag as string == tag) return item;
            foreach (var item in NavView.FooterMenuItems.OfType<FANavigationViewItem>())
                if (item.Tag as string == tag) return item;
            return null;
        }

        private void ResetPageScrollPositions()
        {
            foreach (var sv in this.GetVisualDescendants().OfType<ScrollViewer>())
                if (sv != LogScrollViewer)
                    sv.Offset = default;
        }

        private void OnLogLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
                Dispatcher.UIThread.Post(() => LogScrollViewer?.ScrollToEnd());
        }

        // ── Chart refresh orchestration ───────────────────────────────────────

        private void RefreshCharts(ChartsViewModel charts)
        {
            RefreshFig1Chart(charts);
            RefreshDurationChart(charts);
            RefreshFig2Chart(charts);
            RefreshFig4aChart(charts);
            RefreshFig4bChart(charts);
            RefreshFig3Chart(charts);
            RefreshFig5aChart(charts);
            RefreshFig5bChart(charts);
            RefreshFig5cChart(charts);
        }

        // ── Fig 1 — HTTP Reliability (horizontal bar, mean n_ok% per deployment) ─

        private void RefreshFig1Chart(ChartsViewModel charts)
        {
            var plot = Fig1Chart.Plot;
            plot.Clear();

            if (charts.HasData && charts.DeployOrder.Length > 0)
            {
                int n = charts.DeployOrder.Length;
                var bars = charts.DeployOrder.Select((dep, i) =>
                {
                    double avg = charts.ChartLookup
                        .Where(kv => kv.Key.Deploy == dep)
                        .Select(kv => kv.Value.NOkPct)
                        .DefaultIfEmpty(0)
                        .Average();
                    return new Bar
                    {
                        Position  = i,
                        Value     = avg,
                        FillColor = Palette[i % Palette.Length],
                        Label     = charts.DeployLabels[i],
                    };
                }).ToArray();

                var bp = plot.Add.Bars(bars);
                bp.Horizontal = true;

                double[] pos = Enumerable.Range(0, n).Select(i => (double)i).ToArray();
                plot.Axes.Left.SetTicks(pos, charts.DeployLabels);
                plot.Axes.Bottom.Label.Text = "n_ok %";
                plot.Axes.SetLimitsX(0, 105);
                plot.Title("Fig 1 — HTTP Reliability");
                plot.ShowLegend();
            }

            Fig1Chart.Refresh();
        }

        // ── Duration Distribution (box plot) ─────────────────────────────────

        private void RefreshDurationChart(ChartsViewModel charts)
        {
            var plot = DurationChart.Plot;
            plot.Clear();

            if (charts.HasData && charts.Labels.Length > 0)
            {
                for (int i = 0; i < charts.Labels.Length; i++)
                {
                    var d = charts.Durations[i];
                    if (d.Length == 0) continue;

                    var sorted = d.OrderBy(x => x).ToArray();
                    var box = new Box
                    {
                        Position   = i,
                        WhiskerMin = sorted[0],
                        BoxMin     = Percentile(sorted, 25),
                        BoxMiddle  = Percentile(sorted, 50),
                        BoxMax     = Percentile(sorted, 75),
                        WhiskerMax = sorted[^1],
                    };
                    var boxPlot = plot.Add.Box(box);
                    boxPlot.LegendText = charts.Labels[i];
                }

                double[] pos = Enumerable.Range(0, charts.Labels.Length).Select(i => (double)i).ToArray();
                plot.Axes.Bottom.SetTicks(pos, charts.Labels);
                plot.Axes.Left.Label.Text = "ms";
                plot.Title("Duration Distribution (ms)");
                plot.ShowLegend();
            }

            DurationChart.Refresh();
        }

        // ── Fig 2 — Recall Coverage (grouped bar, CovPct) ────────────────────

        private void RefreshFig2Chart(ChartsViewModel charts)
        {
            RefreshGroupedBarChart(
                charts, Fig2Chart,
                "Fig 2 — Recall Coverage (title to TOC)",
                "cov %",
                ("TN 2022",  "toronto-notes-2022", "title_to_toc",    cr => cr.CovPct),
                ("Bates 13e","bates-guide-13e",     "title_to_toc",    cr => cr.CovPct));
        }

        // ── Fig 4a — Ordering: Perfect % ─────────────────────────────────────

        private void RefreshFig4aChart(ChartsViewModel charts)
        {
            RefreshGroupedBarChart(
                charts, Fig4aChart,
                "Fig 4a — Ordering: Perfect %",
                "perf %",
                ("TN 2022",  "toronto-notes-2022", "shuffled_toc_to_order",    cr => cr.PerfPct),
                ("Bates 13e","bates-guide-13e",     "shuffled_toc_to_order_us", cr => cr.PerfPct));
        }

        // ── Fig 4b — Ordering: Pairwise Accuracy ─────────────────────────────

        private void RefreshFig4bChart(ChartsViewModel charts)
        {
            RefreshGroupedBarChart(
                charts, Fig4bChart,
                "Fig 4b — Ordering: Pairwise Accuracy",
                "ord %",
                ("TN 2022",  "toronto-notes-2022", "shuffled_toc_to_order",    cr => cr.OrderPctMean),
                ("Bates 13e","bates-guide-13e",     "shuffled_toc_to_order_us", cr => cr.OrderPctMean));
        }

        // ── Grouped bar helper ────────────────────────────────────────────────

        private void RefreshGroupedBarChart(
            ChartsViewModel charts,
            ScottPlot.Avalonia.AvaPlot avaPlot,
            string title, string yLabel,
            (string name, string text, string query, Func<ChartsViewModel.ChartRow, double> metric) s1,
            (string name, string text, string query, Func<ChartsViewModel.ChartRow, double> metric) s2)
        {
            var plot = avaPlot.Plot;
            plot.Clear();

            if (charts.HasData && charts.DeployOrder.Length > 0)
            {
                int n         = charts.DeployOrder.Length;
                const double w = 1.0;   // bar width
                const double g = 0.3;   // gap between groups
                double step   = 2 * w + g;

                var bars1 = charts.DeployOrder.Select((dep, i) => new Bar
                {
                    Position  = i * step,
                    Value     = Pct(charts, s1.text, s1.query, dep, s1.metric),
                    FillColor = ScottPlot.Color.FromHex("#4878CF"),
                    Label     = s1.name,
                }).ToArray();

                var bars2 = charts.DeployOrder.Select((dep, i) => new Bar
                {
                    Position  = i * step + w,
                    Value     = Pct(charts, s2.text, s2.query, dep, s2.metric),
                    FillColor = ScottPlot.Color.FromHex("#E8A838"),
                    Label     = s2.name,
                }).ToArray();

                plot.Add.Bars(bars1).LegendText = s1.name;
                plot.Add.Bars(bars2).LegendText = s2.name;

                double[] tickPos    = Enumerable.Range(0, n).Select(i => i * step + w / 2.0).ToArray();
                plot.Axes.Bottom.SetTicks(tickPos, charts.DeployLabels);
                plot.Axes.Left.Label.Text = yLabel;
                plot.Axes.SetLimitsY(0, 105);
                plot.Title(title);
                plot.ShowLegend();
            }

            avaPlot.Refresh();
        }

        // ── Fig 3 — Source Identification (heatmap) ───────────────────────────

        private void RefreshFig3Chart(ChartsViewModel charts)
        {
            string[] cols = { "TN 2022", "Bates 13e", "Bates Ch.11" };
            RefreshHeatmap(
                charts, Fig3Chart, "Fig 3 — Source Identification", cols,
                (dep, col) => col switch
                {
                    0 => Pct(charts, "toronto-notes-2022",   "toc_to_title",         dep, cr => cr.TitleHitPct),
                    1 => Pct(charts, "bates-guide-13e",      "toc_to_title_us",      dep, cr => cr.TitleHitPct),
                    _ => Pct(charts, "bates-guide-13e-ch11", "sections_to_title_us", dep, cr => cr.TextbookHitPct),
                });
        }

        // ── Fig 5a — Toronto Notes 2022 (heatmap) ────────────────────────────

        private void RefreshFig5aChart(ChartsViewModel charts)
        {
            string[] cols = { "recall", "rcl*", "id-ord", "id-shuf", "ord-acc", "ord*" };
            RefreshHeatmap(
                charts, Fig5aChart, "Fig 5a — Toronto Notes 2022", cols,
                (dep, col) => col switch
                {
                    0 => Pct(charts, "toronto-notes-2022", "title_to_toc",          dep, cr => cr.CovPct),
                    1 => Pct(charts, "toronto-notes-2022", "title_to_toc",          dep, cr => cr.PerfPct),
                    2 => Pct(charts, "toronto-notes-2022", "toc_to_title",          dep, cr => cr.PerfPct),
                    3 => Pct(charts, "toronto-notes-2022", "shuffled_toc_to_title", dep, cr => cr.PerfPct),
                    4 => Pct(charts, "toronto-notes-2022", "shuffled_toc_to_order", dep, cr => cr.OrderPctMean),
                    _ => Pct(charts, "toronto-notes-2022", "shuffled_toc_to_order", dep, cr => cr.PerfPct),
                });
        }

        // ── Fig 5b — Bates 13e (heatmap) ─────────────────────────────────────

        private void RefreshFig5bChart(ChartsViewModel charts)
        {
            string[] cols = { "recall", "rcl*", "id-ord", "id-shuf", "ord-acc", "ord*" };
            RefreshHeatmap(
                charts, Fig5bChart, "Fig 5b — Bates 13e", cols,
                (dep, col) => col switch
                {
                    0 => Pct(charts, "bates-guide-13e", "title_to_toc",               dep, cr => cr.CovPct),
                    1 => Pct(charts, "bates-guide-13e", "title_to_toc",               dep, cr => cr.PerfPct),
                    2 => Pct(charts, "bates-guide-13e", "toc_to_title_us",            dep, cr => cr.PerfPct),
                    3 => Pct(charts, "bates-guide-13e", "shuffled_toc_to_title_us",   dep, cr => cr.PerfPct),
                    4 => Pct(charts, "bates-guide-13e", "shuffled_toc_to_order_us",   dep, cr => cr.OrderPctMean),
                    _ => Pct(charts, "bates-guide-13e", "shuffled_toc_to_order_us",   dep, cr => cr.PerfPct),
                });
        }

        // ── Fig 5c — Bates Ch. 11 (heatmap) ──────────────────────────────────

        private void RefreshFig5cChart(ChartsViewModel charts)
        {
            string[] cols = { "recall", "rcl*", "id-ord", "id-shuf", "ord-acc", "ord*" };
            RefreshHeatmap(
                charts, Fig5cChart, "Fig 5c — Bates Ch. 11", cols,
                (dep, col) => col switch
                {
                    0 => Pct(charts, "bates-guide-13e-ch11", "title_to_sections",             dep, cr => cr.CovPct),
                    1 => Pct(charts, "bates-guide-13e-ch11", "title_to_sections",             dep, cr => cr.PerfPct),
                    2 => Pct(charts, "bates-guide-13e-ch11", "sections_to_title_us",          dep, cr => cr.TextbookHitPct),
                    3 => Pct(charts, "bates-guide-13e-ch11", "shuffled_sections_to_title_us", dep, cr => cr.TextbookHitPct),
                    4 => Pct(charts, "bates-guide-13e-ch11", "shuffled_sections_to_order_us", dep, cr => cr.OrderPctMean),
                    _ => Pct(charts, "bates-guide-13e-ch11", "shuffled_sections_to_order_us", dep, cr => cr.PerfPct),
                });
        }

        // ── Heatmap helper ────────────────────────────────────────────────────

        private static void RefreshHeatmap(
            ChartsViewModel charts,
            ScottPlot.Avalonia.AvaPlot avaPlot,
            string title,
            string[] colLabels,
            Func<string, int, double> getValue)
        {
            var plot = avaPlot.Plot;
            plot.Clear();

            if (charts.HasData && charts.DeployOrder.Length > 0)
            {
                int nRows = charts.DeployOrder.Length;
                int nCols = colLabels.Length;
                double[,] data = new double[nRows, nCols];

                for (int r = 0; r < nRows; r++)
                    for (int c = 0; c < nCols; c++)
                        data[r, c] = getValue(charts.DeployOrder[r], c);

                var hm = plot.Add.Heatmap(data);
                hm.Colormap = new ScottPlot.Colormaps.Viridis();
                plot.Add.ColorBar(hm, ScottPlot.Edge.Right);

                double[] xPos = Enumerable.Range(0, nCols).Select(i => (double)i).ToArray();
                double[] yPos = Enumerable.Range(0, nRows).Select(i => (double)(nRows - 1 - i)).ToArray();
                plot.Axes.Bottom.SetTicks(xPos, colLabels);
                plot.Axes.Left.SetTicks(yPos, charts.DeployLabels);
                plot.Title(title);
            }

            avaPlot.Refresh();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static double Pct(ChartsViewModel c, string text, string query, string dep,
            Func<ChartsViewModel.ChartRow, double> f)
            => c.ChartLookup.TryGetValue((text, query, dep), out var r) ? f(r) : 0.0;

        private static double Percentile(long[] sorted, double p)
        {
            double pos = (sorted.Length - 1) * p / 100.0;
            int    lo  = (int)pos;
            int    hi  = Math.Min(lo + 1, sorted.Length - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }
    }
}
