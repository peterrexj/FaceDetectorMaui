namespace FaceVault.Core.Services;

public static class VectorMath
{
    public static void Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += x * x;
        var mag = Math.Sqrt(sum);
        if (mag == 0) return;
        for (var i = 0; i < v.Length; i++) v[i] /= (float)mag;
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Vectors must have equal length.");
        // SIMD (NEON on phones, AVX on desktops): every search and clustering step is a lot of these.
        var n = a.Length; var i = 0; float r = 0;
        if (System.Numerics.Vector.IsHardwareAccelerated && n >= System.Numerics.Vector<float>.Count)
        {
            var acc = System.Numerics.Vector<float>.Zero; var w = System.Numerics.Vector<float>.Count;
            for (; i <= n - w; i += w) acc += new System.Numerics.Vector<float>(a.Slice(i, w)) * new System.Numerics.Vector<float>(b.Slice(i, w));
            r = System.Numerics.Vector.Sum(acc);
        }
        for (; i < n; i++) r += a[i] * b[i];
        return r;
    }

    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Vectors must have equal length.");
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        var d = Math.Sqrt(na) * Math.Sqrt(nb);
        return d == 0 ? 0 : (float)(dot / d);
    }

    public static float CosineDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => 1f - CosineSimilarity(a, b);

    public static byte[] ToBytes(float[] v)
    {
        var bytes = new byte[v.Length * sizeof(float)];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static float[] FromBytes(byte[] bytes)
    {
        var v = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, v, 0, bytes.Length);
        return v;
    }
}
