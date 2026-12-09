using FaceVault.App.Services;

namespace FaceVault.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services, ThemeService theme)
    {
        InitializeComponent();
        _services = services;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrashLog("FATAL", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { WriteCrashLog("TASK", e.Exception); e.SetObserved(); };
        theme.Load();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _ = _services.GetRequiredService<FaceVault.Core.Services.FreeTierService>();   // applies the free-version photo cap before any list loads
        _ = LoadSavedOptionsAsync();
        _ = SilentRestoreAsync();
        var window = new Window(_services.GetRequiredService<AppShell>());
        window.SizeChanged += (_, _) => Controls.LayoutState.Current.Update(window.Width);
#if DEBUG
        _ = DebugHooksAsync();
#endif
        return window;
    }

#if DEBUG
    // Simulator test hooks: SIMCTL_CHILD_FACEVAULT_TAB=People, SIMCTL_CHILD_FACEVAULT_AUTOSCAN=1
    private async Task DebugHooksAsync()
    {
        await Task.Delay(1500);
        var tab = Environment.GetEnvironmentVariable("FACEVAULT_TAB");
        // FACEVAULT_IMPORT=/path/a.jpg;/path/b.jpg  FACEVAULT_TAG="0=Barack,1=Joe" (face index→name for the LAST import)
        if (Environment.GetEnvironmentVariable("FACEVAULT_IMPORT") is { Length: > 0 } imp)
        {
            string? last = null;
            foreach (var path in imp.Split(';'))
            try {
                var photo = await Services.CompositePhotoLibrary.ImportAsync(new FileResult(path));
                var photoRepo = _services.GetRequiredService<FaceVault.Core.Data.Repositories.PhotoRepository>();
                if (await photoRepo.GetAsync(photo.Id) == null) await photoRepo.UpsertAsync(new FaceVault.Core.Data.Entities.PhotoEntity
                { Id = photo.Id, FileName = photo.FileName, Width = photo.Width, Height = photo.Height, DateCreated = photo.DateCreated, DateModified = photo.DateModified });
                var lib = _services.GetRequiredService<FaceVault.Core.Interfaces.IPhotoLibrary>();
                var img = await lib.OpenPhotoAsync(photo.Id, 2800);
                var tagging = _services.GetRequiredService<FaceVault.Core.Services.TaggingService>();
                var res = await tagging.AnalyzeAsync(photo, img!);
                System.Diagnostics.Debug.WriteLine($"[FV] {Path.GetFileName(path)} faces={res.Faces.Count} embedded={res.Faces.Count(f => f.Face.Embedding != null)} names={string.Join(",", res.Faces.Select(f => f.PersonName ?? "-"))}");
                Console.WriteLine($"[FV] {Path.GetFileName(path)} faces={res.Faces.Count} embedded={res.Faces.Count(f => f.Face.Embedding != null)} names={string.Join(",", res.Faces.Select(f => f.PersonName ?? "-"))} q={string.Join(",", res.Faces.Select(f => f.Face.QualityScore.ToString("0.00")))}");
                last = photo.Id;
                if (Environment.GetEnvironmentVariable("FACEVAULT_TAGFIRST") == Path.GetFileName(path))
                    await tagging.TagFaceAsync(res.Faces[0].Face.Id, Environment.GetEnvironmentVariable("FACEVAULT_TAGNAME") ?? "Tester");
            } catch (Exception ex) { Console.WriteLine($"[FV] ERROR {Path.GetFileName(path)}: {ex}"); }
            if (last != null) await MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = last }));
            return;
        }
        if (Environment.GetEnvironmentVariable("FACEVAULT_AUTOSCAN") == "1")
        {
            await MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync("//Scan"));
            _ = _services.GetRequiredService<FaceVault.Core.Services.ScanCoordinator>().StartAsync();
            await Task.Delay(20000);
        }
        if (!string.IsNullOrEmpty(tab)) await MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync("//" + tab));
        // FACEVAULT_ROUTE=unsorted|merge opens a pushed page (after the tab, if any).
        if (Environment.GetEnvironmentVariable("FACEVAULT_ROUTE") is { Length: > 0 } route)
        {
            await Task.Delay(800);
            await MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync(route));
        }
    }
#endif

    /// <summary>New phone or reinstall: quietly pick the purchase back up from the store account.</summary>
    private async Task SilentRestoreAsync()
    {
        try
        {
            var premium = _services.GetRequiredService<FaceVault.App.Services.PremiumState>();
            await _services.GetRequiredService<FaceVault.App.Services.PurchaseService>().RestoreAsync(silent: true);
        }
        catch { }
    }

    private async Task LoadSavedOptionsAsync()
    {
        try
        {
            var settings = _services.GetRequiredService<FaceVault.Core.Data.Repositories.SettingsRepository>();
            var o = _services.GetRequiredService<FaceVault.Core.Models.RecognitionOptions>();
            var model = _services.GetRequiredService<FaceVault.Core.Models.EmbeddingModelSpec>();   // thresholds are saved per model: score scales differ
            o.StrongMatchThreshold = await settings.GetFloatAsync(model.SettingKey(FaceVault.Core.Data.SettingKeys.StrongThreshold), o.StrongMatchThreshold);
            o.PossibleMatchThreshold = Math.Max(0.2f, o.StrongMatchThreshold - 0.13f);
            o.ClusterThreshold = await settings.GetFloatAsync(model.SettingKey(FaceVault.Core.Data.SettingKeys.ClusterThreshold), o.ClusterThreshold);
            await _services.GetRequiredService<FaceVault.Core.Data.Repositories.ScanJobRepository>().RecoverInterruptedAsync();
        }
        catch (Exception ex) { WriteCrashLog("INIT", ex); }
    }

    // Crash logs hold only exception type/stack — never photo paths, names or embeddings.
    private static void WriteCrashLog(string tag, Exception? ex)
    {
        try
        {
            var path = Path.Combine(FileSystem.AppDataDirectory, "crash.log");
            File.AppendAllText(path, $"[{DateTime.Now:u}] [{tag}] {ex}\n\n");
        }
        catch { /* must not throw */ }
    }
}
