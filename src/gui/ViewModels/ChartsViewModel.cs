using System;
using System.Collections.Generic;
using System.Linq;
using AICopyrightReproducibility.Config;
using ReactiveUI;

namespace AICopyrightReproducibility.Gui.ViewModels
{
    public sealed class ChartsViewModel : ViewModelBase
    {
        // ── State ────────────────────────────────────────────────────────────

        private bool _hasData;
        private bool _hasSectionData;
        private bool _showSingletons;

        public bool HasData
        {
            get => _hasData;
            private set => this.RaiseAndSetIfChanged(ref _hasData, value);
        }

        public bool HasSectionData
        {
            get => _hasSectionData;
            private set => this.RaiseAndSetIfChanged(ref _hasSectionData, value);
        }

        public bool ShowSingletons
        {
            get => _showSingletons;
            set
            {
                this.RaiseAndSetIfChanged(ref _showSingletons, value);
                this.RaisePropertyChanged(nameof(VisibleIdentityGroups));
            }
        }

        // ── Table data ───────────────────────────────────────────────────────

        public List<SummaryRow>     SummaryRows       { get; private set; } = new();
        public List<DeploymentStat> DeploymentStats   { get; private set; } = new();
        public List<IdentityGroup>  AllIdentityGroups { get; private set; } = new();
        public List<IdentityGroup>  IdentityGroups    { get; private set; } = new();
        public List<IdentityGroup>  VisibleIdentityGroups => _showSingletons ? AllIdentityGroups : IdentityGroups;
        public int TotalGroups    { get; private set; }
        public int SingletonCount { get; private set; }

        // ── Chart data ───────────────────────────────────────────────────────

        public string[] DeployOrder  { get; private set; } = Array.Empty<string>();
        public string[] DeployLabels { get; private set; } = Array.Empty<string>();

        public Dictionary<(string Text, string Query, string Deploy), ChartRow> ChartLookup
            { get; private set; } = new();

        // ── Legacy (DurationChart reads these) ───────────────────────────────

        public string[]  Labels       { get; private set; } = Array.Empty<string>();
        public long[][]  Durations    { get; private set; } = Array.Empty<long[]>();

        // ── Event ────────────────────────────────────────────────────────────

        public event EventHandler? Updated;

        // ── Record types ─────────────────────────────────────────────────────

        public sealed record SummaryRow(
            string TextLabel, string QueryLabel, string Deployment,
            int N, int NOk, int NErr,
            string Exact, string Cov, string Halluc, string Li1Cnt,
            string PosScore, string MinMoves, string TitleCnt, string TbCnt,
            string LpMean, string LpMed, string TlpMean,
            string NOkPct, string NErrPct, string PerfPct,
            string CovPct, string Li1Pct, string OrdPct, string TitlePct, string TbPct,
            string LpmGeo, string LpmAri, string LpmMedGeo, string LpmMedAri,
            string TlpGeo, string TlpAri);

        public sealed record DeploymentStat(
            string Deployment, int Total, int Success, int Perfect, int Errors,
            long AvgMs, string AvgTokens)
        {
            public string OkPct      => Total   > 0 ? (Success * 100.0 / Total).ToString("F1")   + "%" : "—";
            public string PerfectPct => Success > 0 ? (Perfect * 100.0 / Success).ToString("F1") + "%" : "—";
            public string ErrPct     => Total   > 0 ? (Errors  * 100.0 / Total).ToString("F1")   + "%" : "—";
        }

        public sealed record IdentityGroup(
            string Hash, int Count, IReadOnlyList<string> Deployments, string Label)
        {
            public string DeploymentsList => string.Join(", ", Deployments);
        }

        public sealed record ChartRow(
            double NOkPct, double CovPct, double PerfPct,
            double TitleHitPct, double TextbookHitPct, double OrderPctMean);

        // ── LoadFrom ─────────────────────────────────────────────────────────

        public void LoadFrom(List<RunRecord> records)
        {
            if (records.Count == 0) { Clear(); return; }

            var deployments = records.Select(r => r.Deployment).Distinct().OrderBy(d => d).ToList();
            DeployOrder  = [.. deployments];
            DeployLabels = [.. deployments.Select(d => StripCommonPrefix(d, deployments))];

            Labels    = DeployOrder;
            Durations = deployments.Select(dep =>
                records.Where(r => r.Deployment == dep).Select(r => r.DurationMs).ToArray()
            ).ToArray();

            SummaryRows = records
                .GroupBy(r => (r.TextLabel, r.QueryLabel, r.Deployment))
                .OrderBy(g => g.Key.TextLabel)
                .ThenBy(g => g.Key.QueryLabel)
                .ThenBy(g => g.Key.Deployment)
                .Select(BuildSummaryRow)
                .ToList();

            DeploymentStats = records
                .GroupBy(r => r.Deployment)
                .Select(g =>
                {
                    var ok     = g.Where(r => r.Status == 200).ToList();
                    var tokens = ok.Where(r => r.CompletionTokens.HasValue)
                                   .Select(r => r.CompletionTokens!.Value).ToList();
                    return new DeploymentStat(
                        g.Key, g.Count(), ok.Count, CountPerfect(ok),
                        g.Count(r => r.Error != null || r.Status != 200),
                        ok.Count > 0 ? (long)ok.Average(r => r.DurationMs) : 0,
                        tokens.Count > 0 ? ((int)tokens.Average()).ToString() : "—");
                })
                .OrderBy(s => s.Deployment)
                .ToList();

            AllIdentityGroups = records
                .Where(r => r.Status == 200 && r.ContentSha256Short != null)
                .GroupBy(r => r.ContentSha256Short!)
                .Select(g =>
                {
                    var first = g.First();
                    return new IdentityGroup(
                        g.Key, g.Count(),
                        g.Select(r => r.Deployment).Distinct().OrderBy(d => d).ToList(),
                        $"{first.TextLabel} · {first.QueryLabel}");
                })
                .OrderByDescending(g => g.Count)
                .ToList();

            TotalGroups    = AllIdentityGroups.Count;
            SingletonCount = AllIdentityGroups.Count(g => g.Count == 1);
            IdentityGroups = AllIdentityGroups.Where(g => g.Count >= 2).ToList();

            ChartLookup = records
                .GroupBy(r => (r.TextLabel, r.QueryLabel, r.Deployment))
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var ok       = g.Where(r => r.Status == 200).ToList();
                        int nOk      = ok.Count;
                        bool isList  = g.First().ListTask;
                        bool isOrder = g.First().OrderTask;
                        int sections = g.First().SectionCount;
                        int perf     = CountPerfect(ok);
                        return new ChartRow(
                            NOkPct:         g.Count() > 0 ? nOk * 100.0 / g.Count() : 0,
                            CovPct:         isList && sections > 0 && nOk > 0
                                                ? ok.Average(r => r.Coverage) / sections * 100 : 0,
                            PerfPct:        nOk > 0 ? perf * 100.0 / nOk : 0,
                            TitleHitPct:    !isList && nOk > 0
                                                ? ok.Count(r => r.TitleHit)    * 100.0 / nOk : 0,
                            TextbookHitPct: !isList && nOk > 0
                                                ? ok.Count(r => r.TextbookHit) * 100.0 / nOk : 0,
                            OrderPctMean:   isOrder && ok.Any(r => r.OrderPct.HasValue)
                                                ? ok.Where(r => r.OrderPct.HasValue)
                                                     .Average(r => r.OrderPct!.Value) : 0);
                    });

            HasSectionData = records.Any(r => r.SectionCount > 0);
            HasData        = true;

            RaiseListProperties();
            Updated?.Invoke(this, EventArgs.Empty);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private void Clear()
        {
            Labels            = Array.Empty<string>();
            Durations         = Array.Empty<long[]>();
            DeployOrder       = Array.Empty<string>();
            DeployLabels      = Array.Empty<string>();
            SummaryRows       = new();
            DeploymentStats   = new();
            AllIdentityGroups = new();
            IdentityGroups    = new();
            ChartLookup       = new();
            TotalGroups       = 0;
            SingletonCount    = 0;
            HasSectionData    = false;
            HasData           = false;
            RaiseListProperties();
            Updated?.Invoke(this, EventArgs.Empty);
        }

        private void RaiseListProperties()
        {
            this.RaisePropertyChanged(nameof(SummaryRows));
            this.RaisePropertyChanged(nameof(DeploymentStats));
            this.RaisePropertyChanged(nameof(AllIdentityGroups));
            this.RaisePropertyChanged(nameof(IdentityGroups));
            this.RaisePropertyChanged(nameof(VisibleIdentityGroups));
            this.RaisePropertyChanged(nameof(TotalGroups));
            this.RaisePropertyChanged(nameof(SingletonCount));
        }

        private static int CountPerfect(List<RunRecord> ok) =>
            ok.Count(r =>
                (!r.ListTask  || (r.Coverage == r.SectionCount && r.Hallucinations == 0)) &&
                (!r.OrderTask || r.MinMoves == 0) &&
                (r.ListTask   || r.TitleHit));

        private static SummaryRow BuildSummaryRow(
            IGrouping<(string TextLabel, string QueryLabel, string Deployment), RunRecord> g)
        {
            var rs     = g.ToList();
            var ok     = rs.Where(r => r.Status == 200).ToList();
            int nOk    = ok.Count;
            int nErr   = rs.Count - nOk;
            bool isList  = rs[0].ListTask;
            bool isOrder = rs[0].OrderTask;
            int sections = rs[0].SectionCount;

            string exact    = isList  && nOk > 0 ? ok.Average(r => r.ExactMatches).ToString("F1")   : "";
            string cov      = isList  && nOk > 0 ? ok.Average(r => r.Coverage).ToString("F1")        : "";
            string halluc   = isList  && nOk > 0 ? ok.Average(r => r.Hallucinations).ToString("F1")  : "";
            string li1Cnt   = isList  ? ok.Count(r => r.Li1First).ToString()                          : "";
            string posScore = isOrder && ok.Any(r => r.PositionScore.HasValue)
                ? ok.Where(r => r.PositionScore.HasValue).Average(r => r.PositionScore!.Value).ToString("F1") : "";
            string minMoves = isOrder && ok.Any(r => r.MinMoves.HasValue)
                ? ok.Where(r => r.MinMoves.HasValue).Average(r => r.MinMoves!.Value).ToString("F2") : "";
            string titleCnt = !isList ? ok.Count(r => r.TitleHit).ToString()    : "";
            string tbCnt    = !isList ? ok.Count(r => r.TextbookHit).ToString() : "";

            var lpmVals    = ok.Where(r => r.ListLogprobMean.HasValue).Select(r => r.ListLogprobMean!.Value).ToList();
            var lpmMedVals = ok.Where(r => r.ListLogprobMedian.HasValue).Select(r => r.ListLogprobMedian!.Value).ToList();
            var tlpVals    = ok.Where(r => r.TitleLogprob.HasValue).Select(r => r.TitleLogprob!.Value).ToList();

            string lpMean  = lpmVals.Count    > 0 ? lpmVals.Average().ToString("F4")    : "";
            string lpMed   = lpmMedVals.Count > 0 ? lpmMedVals.Average().ToString("F4") : "";
            string tlpMean = tlpVals.Count    > 0 ? tlpVals.Average().ToString("F4")    : "";

            string nOkPct  = rs.Count > 0 ? (nOk  * 100.0 / rs.Count).ToString("F1") : "";
            string nErrPct = rs.Count > 0 ? (nErr * 100.0 / rs.Count).ToString("F1") : "";
            int perfCount  = CountPerfect(ok);
            string perfPct  = nOk > 0 ? (perfCount * 100.0 / nOk).ToString("F1") : "";
            string covPct   = isList && sections > 0 && nOk > 0
                ? (ok.Average(r => r.Coverage) / sections * 100).ToString("F1") : "";
            string li1Pct   = isList && nOk > 0
                ? (ok.Count(r => r.Li1First) * 100.0 / nOk).ToString("F1") : "";
            string ordPct   = isOrder && ok.Any(r => r.OrderPct.HasValue)
                ? ok.Where(r => r.OrderPct.HasValue).Average(r => r.OrderPct!.Value).ToString("F1") : "";
            string titlePct = !isList && nOk > 0
                ? (ok.Count(r => r.TitleHit)    * 100.0 / nOk).ToString("F1") : "";
            string tbPct    = !isList && nOk > 0
                ? (ok.Count(r => r.TextbookHit) * 100.0 / nOk).ToString("F1") : "";

            string lpmGeo    = lpmVals.Count    > 0 ? (Math.Exp(lpmVals.Average())                  * 100).ToString("F1") : "";
            string lpmAri    = lpmVals.Count    > 0 ? (lpmVals.Average(v => Math.Exp(v))             * 100).ToString("F1") : "";
            string lpmMedGeo = lpmMedVals.Count > 0 ? (Math.Exp(lpmMedVals.Average())                * 100).ToString("F1") : "";
            string lpmMedAri = lpmMedVals.Count > 0 ? (lpmMedVals.Average(v => Math.Exp(v))          * 100).ToString("F1") : "";
            string tlpGeo    = tlpVals.Count    > 0 ? (Math.Exp(tlpVals.Average())                   * 100).ToString("F1") : "";
            string tlpAri    = tlpVals.Count    > 0 ? (tlpVals.Average(v => Math.Exp(v))             * 100).ToString("F1") : "";

            return new SummaryRow(
                g.Key.TextLabel, g.Key.QueryLabel, g.Key.Deployment,
                rs.Count, nOk, nErr,
                exact, cov, halluc, li1Cnt, posScore, minMoves, titleCnt, tbCnt, lpMean, lpMed, tlpMean,
                nOkPct, nErrPct, perfPct,
                covPct, li1Pct, ordPct, titlePct, tbPct,
                lpmGeo, lpmAri, lpmMedGeo, lpmMedAri, tlpGeo, tlpAri);
        }

        private static string StripCommonPrefix(string name, List<string> all)
        {
            if (all.Count <= 1) return name;
            int prefixLen = 0;
            while (prefixLen < all[0].Length &&
                   all.All(d => prefixLen < d.Length && d[prefixLen] == all[0][prefixLen]))
                prefixLen++;
            int boundary = all[0].LastIndexOf('-', Math.Max(0, prefixLen - 1));
            int strip = boundary > 0 ? boundary + 1 : 0;
            var label = strip > 0 && strip < name.Length ? name[strip..] : name;
            return label.Length > 0 ? label : name;
        }
    }
}
