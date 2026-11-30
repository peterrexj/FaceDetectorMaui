using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

/// <summary>DBSCAN over cosine distance (eps = 1 - ClusterThreshold). Noise faces stay unclustered.</summary>
public sealed class DbscanClusterer(RecognitionOptions options) : IFaceClusterer
{
    public IReadOnlyList<IReadOnlyList<int>> Cluster(IReadOnlyList<float[]> embeddings)
    {
        var n = embeddings.Count;
        var minSim = options.ClusterThreshold;
        var minPts = Math.Max(1, options.ClusterMinPoints);
        var label = new int[n];                  // 0 = unvisited, -1 = noise, >0 = cluster id
        var clusters = new List<List<int>>();

        List<int> Neighbours(int i)
        {
            var res = new List<int>();
            for (var j = 0; j < n; j++)
                if (VectorMath.Dot(embeddings[i], embeddings[j]) >= minSim) res.Add(j);
            return res;
        }

        for (var i = 0; i < n; i++)
        {
            if (label[i] != 0) continue;
            var nb = Neighbours(i);
            if (nb.Count < minPts) { label[i] = -1; continue; }
            var cluster = new List<int>();
            clusters.Add(cluster);
            var id = clusters.Count;
            var queue = new Queue<int>(nb);
            label[i] = id; cluster.Add(i);
            while (queue.Count > 0)
            {
                var q = queue.Dequeue();
                if (label[q] == -1) { label[q] = id; cluster.Add(q); continue; }
                if (label[q] != 0) continue;
                label[q] = id; cluster.Add(q);
                var qn = Neighbours(q);
                if (qn.Count >= minPts) foreach (var k in qn) if (label[k] <= 0) queue.Enqueue(k);
            }
        }
        return clusters;
    }
}
