using System.Diagnostics;

namespace FaceVault.App.Services;

/// <summary>Lightweight timing log. Lines start with "[FV-PERF]" (Xcode / adb logcat console) and are also kept in perf.log in the app's data folder.</summary>
public sealed class Perf
{
    private static readonly object Gate = new();
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private long _last;
    private readonly string _name;
    public Perf(string name) { _name = name; Write($"{name} start (thread {Environment.CurrentManagedThreadId})"); }

    /// <summary>Logs the time since the previous step and since the start.</summary>
    public void Step(string what)
    {
        var now = _sw.ElapsedMilliseconds;
        Write($"{_name} · {what}: +{now - _last} ms (total {now} ms)");
        _last = now;
    }

    private static void Write(string line)
    {
        var text = $"[FV-PERF] {DateTime.Now:HH:mm:ss.fff} {line}";
        Debug.WriteLine(text); Console.WriteLine(text);
        try { lock (Gate) File.AppendAllText(Path.Combine(FileSystem.AppDataDirectory, "perf.log"), text + Environment.NewLine); } catch { }
    }
}
