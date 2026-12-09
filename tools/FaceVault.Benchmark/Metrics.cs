using System.Text;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.Benchmark;

public sealed record ModelResult(
    EmbeddingModelSpec Spec, int Faces, int Identities, long SamePairs, long DiffPairs,
    double SameMean, double DiffMean, double SameP05, double SameP50, double DiffP50, double DiffP95, double DiffP99,
    double Eer, double Thr_Far1e2, double Thr_Far1e3, double Thr_Far1e4, double Tar_Far1e2, double Tar_Far1e3, double Tar_Far1e4,
    double Rank1, int Queries, (double Precision, double Recall) AssignAtStrong, (double Precision, double Recall) AssignAtSuggested,
    ClusterScore ClusterApp, ClusterScore ClusterSuggested, double MedianMs, double LoadMs, long FileBytes);

public sealed record ClusterScore(float Threshold, int Clusters, double NoisePct, double PairPrecision, double PairRecall);

public static class Metrics
{
    public static ModelResult Compute(EmbeddingModelSpec spec, List<string> labels, List<float[]> e, List<double> times, double loadMs, long bytes)
    {
        var n = e.Count; var same = new List<float>(); var diff = new List<float>();
        var rng = new Random(11);
        // All same-person pairs; different-person pairs (all of them when small, a fixed random sample of 2M otherwise).
        long totalDiff = 0; var cap = 2_000_000; long seen = 0;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                var d = VectorMath.Dot(e[i], e[j]);
                if (labels[i] == labels[j]) same.Add(d);
                else
                {
                    totalDiff++;
                    if (diff.Count < cap) diff.Add(d);
                    else { var k = rng.NextInt64(++seen + cap); if (k < cap) diff[(int)k] = d; }
                }
            }
        same.Sort(); diff.Sort();
        double Q(List<float> s, double p) => s.Count == 0 ? double.NaN : s[Math.Clamp((int)(p * (s.Count - 1)), 0, s.Count - 1)];
        double ThrAtFar(double far) => Q(diff, 1 - far);                                   // score that only `far` of different-person pairs reach
        double TarAt(double thr) { if (same.Count == 0) return double.NaN; var idx = same.BinarySearch((float)thr); if (idx < 0) idx = ~idx; return (same.Count - idx) / (double)same.Count; }
        // EER: where the share of different pairs above t equals the share of same pairs below t.
        double eer = 1, best = double.MaxValue;
        for (var q = 0; q <= 2000 && diff.Count > 0; q++)
        {
            var t = Q(diff, q / 2000.0); var far = 1 - q / 2000.0; var frr = 1 - TarAt(t);
            if (Math.Abs(far - frr) < best) { best = Math.Abs(far - frr); eer = (far + frr) / 2; }
        }
        double t2 = ThrAtFar(1e-2), t3 = ThrAtFar(1e-3), t4 = ThrAtFar(1e-4);

        // Identification, the way the app is used: name a person from a few photos, then find them in the rest.
        var byLabel = Enumerable.Range(0, n).GroupBy(i => labels[i]).Where(g => g.Count() >= 4).ToList();
        var protos = new Dictionary<string, List<int>>(); var queries = new List<int>();
        foreach (var g in byLabel) { var idx = g.OrderBy(_ => rng.Next()).ToList(); protos[g.Key] = idx.Take(3).ToList(); queries.AddRange(idx.Skip(3)); }
        (double, double) Assign(double thr)
        {
            int assigned = 0, correct = 0;
            foreach (var q in queries)
            {
                string? bestL = null; var bestS = float.MinValue;
                foreach (var (l, ids) in protos) foreach (var p in ids) { var s = VectorMath.Dot(e[q], e[p]); if (s > bestS) { bestS = s; bestL = l; } }
                if (bestS >= thr) { assigned++; if (bestL == labels[q]) correct++; }
            }
            return (assigned == 0 ? double.NaN : correct / (double)assigned, queries.Count == 0 ? double.NaN : correct / (double)queries.Count);
        }
        double rank1 = double.NaN;
        if (queries.Count > 0)
        {
            var ok = 0;
            foreach (var q in queries)
            {
                string? bl = null; var bs = float.MinValue;
                foreach (var (l, ids) in protos) foreach (var p in ids) { var s = VectorMath.Dot(e[q], e[p]); if (s > bs) { bs = s; bl = l; } }
                if (bl == labels[q]) ok++;
            }
            rank1 = ok / (double)queries.Count;
        }

        var app = RecognitionOptions.For(spec);
        var cApp = Cluster(labels, e, app);
        var sugg = RecognitionOptions.For(spec); sugg.ClusterThreshold = (float)t3;
        var cSug = Cluster(labels, e, sugg);

        return new ModelResult(spec, n, labels.Distinct().Count(), same.Count, totalDiff, same.Average(x => x), diff.Count == 0 ? double.NaN : diff.Average(x => x),
            Q(same, 0.05), Q(same, 0.5), Q(diff, 0.5), Q(diff, 0.95), Q(diff, 0.99), eer, t2, t3, t4, TarAt(t2), TarAt(t3), TarAt(t4),
            rank1, queries.Count, Assign(spec.StrongMatch), Assign(t4), cApp, cSug,
            times.OrderBy(x => x).ElementAt(times.Count / 2), loadMs, bytes);
    }

    static ClusterScore Cluster(List<string> labels, List<float[]> e, RecognitionOptions opts)
    {
        var clusters = new DbscanClusterer(opts).Cluster(e);
        var assign = new int[e.Count]; Array.Fill(assign, -1);
        for (var c = 0; c < clusters.Count; c++) foreach (var i in clusters[c]) assign[i] = c;
        var next = clusters.Count; for (var i = 0; i < assign.Length; i++) if (assign[i] < 0) assign[i] = next++;   // noise = alone
        long tp = 0, pc = 0, pl = 0;
        for (var i = 0; i < e.Count; i++) for (var j = i + 1; j < e.Count; j++)
        {
            var sc = assign[i] == assign[j]; var sl = labels[i] == labels[j];
            if (sc) pc++; if (sl) pl++; if (sc && sl) tp++;
        }
        var noise = e.Count == 0 ? 0 : 100.0 * (e.Count - clusters.Sum(c => c.Count)) / e.Count;
        return new ClusterScore(opts.ClusterThreshold, clusters.Count, noise, pc == 0 ? double.NaN : tp / (double)pc, pl == 0 ? double.NaN : tp / (double)pl);
    }

    static string P(double v) => double.IsNaN(v) ? "n/a" : $"{v * 100:0.0}%";
    static string F(double v) => double.IsNaN(v) ? "n/a" : $"{v:0.000}";

    public static string Render(List<ModelResult> rs)
    {
        var sb = new StringBuilder();
        string Row(string name, Func<ModelResult, string> f) => $"| {name} | " + string.Join(" | ", rs.Select(f)) + " |";
        sb.AppendLine("| | " + string.Join(" | ", rs.Select(r => r.Spec.DisplayName + (r.Spec.ResearchOnly ? " ⚠ research-only" : ""))) + " |");
        sb.AppendLine("|---|" + string.Join("|", rs.Select(_ => "---")) + "|");
        sb.AppendLine("| **Separation (how apart same and different people score)** |" + string.Concat(rs.Select(_ => " |")));
        sb.AppendLine(Row("Same-person score, median / 5th pct", r => $"{F(r.SameP50)} / {F(r.SameP05)}"));
        sb.AppendLine(Row("Different-person score, median / 95th / 99th", r => $"{F(r.DiffP50)} / {F(r.DiffP95)} / {F(r.DiffP99)}"));
        sb.AppendLine(Row("Equal error rate (lower is better)", r => P(r.Eer)));
        sb.AppendLine(Row("Same people found at 1 in 100 false matches", r => $"{P(r.Tar_Far1e2)} (score ≥ {F(r.Thr_Far1e2)})"));
        sb.AppendLine(Row("… at 1 in 1,000", r => $"{P(r.Tar_Far1e3)} (score ≥ {F(r.Thr_Far1e3)})"));
        sb.AppendLine(Row("… at 1 in 10,000", r => $"{P(r.Tar_Far1e4)} (score ≥ {F(r.Thr_Far1e4)})"));
        sb.AppendLine("| **Naming a person from 3 photos, then finding the rest** |" + string.Concat(rs.Select(_ => " |")));
        sb.AppendLine(Row("Closest-person is correct", r => $"{P(r.Rank1)} of {r.Queries}"));
        sb.AppendLine(Row("Auto-assign at the app's Strong threshold: right / found", r => $"{P(r.AssignAtStrong.Precision)} / {P(r.AssignAtStrong.Recall)} (≥ {r.Spec.StrongMatch:0.00})"));
        sb.AppendLine(Row("Auto-assign at 1 in 10,000 threshold: right / found", r => $"{P(r.AssignAtSuggested.Precision)} / {P(r.AssignAtSuggested.Recall)} (≥ {F(r.Thr_Far1e4)})"));
        sb.AppendLine("| **Grouping (no names given)** |" + string.Concat(rs.Select(_ => " |")));
        sb.AppendLine(Row("Real people / groups made, at the app's threshold", r => $"{r.Identities} / {r.ClusterApp.Clusters} (≥ {r.ClusterApp.Threshold:0.00})"));
        sb.AppendLine(Row("  group purity (pair precision) / completeness (pair recall)", r => $"{P(r.ClusterApp.PairPrecision)} / {P(r.ClusterApp.PairRecall)}"));
        sb.AppendLine(Row("  left ungrouped", r => $"{r.ClusterApp.NoisePct:0.0}%"));
        sb.AppendLine(Row("At 1 in 1,000 threshold: groups made", r => $"{r.ClusterSuggested.Clusters} (≥ {r.ClusterSuggested.Threshold:0.00})"));
        sb.AppendLine(Row("  purity / completeness", r => $"{P(r.ClusterSuggested.PairPrecision)} / {P(r.ClusterSuggested.PairRecall)}"));
        sb.AppendLine("| **Cost** |" + string.Concat(rs.Select(_ => " |")));
        sb.AppendLine(Row("Model size", r => $"{r.FileBytes / 1048576.0:0.0} MB"));
        sb.AppendLine(Row("Dimensions", r => r.Spec.Dimensions.ToString()));
        sb.AppendLine(Row("Time per face (this computer, 2 threads)", r => $"{r.MedianMs:0.0} ms"));
        sb.AppendLine(Row("Faces / pairs tested", r => $"{r.Faces} / {r.SamePairs:N0} same, {r.DiffPairs:N0} different"));
        sb.AppendLine();
        sb.AppendLine("**How to read it.** A model separates people well when the different-person scores stay low and the same-person scores stay high. " +
                      "The \"found at 1 in 10,000 false matches\" line is the one that matters for the app: it is how many of a person's photos get recognised while almost never mixing people up. " +
                      "Set `StrongMatch` near the 1-in-10,000 score and the cluster threshold near the 1-in-1,000 score, then re-check grouping. " +
                      "Phone speed will differ from this computer: measure on a real device too.");
        return sb.ToString();
    }
}
