using CommunityToolkit.Maui;
using FaceVault.App.Services;
using FaceVault.App.ViewModels;
using FaceVault.App.Views;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;
using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace FaceVault.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .UseMauiCommunityToolkit()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Lato-Regular.ttf", "Lato");
                fonts.AddFont("Lato-Bold.ttf", "LatoBold");
            });

        var s = builder.Services;

        // Infrastructure — everything is local; there is no networking code in this app.
        s.AddSingleton<ThemeService>();
        s.AddSingleton(new RecognitionOptions());
        s.AddSingleton(new FaceDatabase(AppPaths.Database));
        s.AddSingleton<PhotoRepository>();
        s.AddSingleton<FaceRepository>();
        s.AddSingleton<PersonRepository>();
        s.AddSingleton<ScanJobRepository>();
        s.AddSingleton<SettingsRepository>();
        s.AddSingleton<IPhotoThumbnailStore, FileThumbnailStore>();

        // Platform + AI
        s.AddSingleton<PlatformPhotoLibrary>();
        s.AddSingleton<IPhotoLibrary, CompositePhotoLibrary>();
        s.AddSingleton<PlatformFaceDetector>();
        s.AddSingleton<IFaceDetector>(sp => new TiledFaceDetector(sp.GetRequiredService<PlatformFaceDetector>()));
        s.AddSingleton<IFacePreprocessor, SkiaFacePreprocessor>();
        s.AddSingleton<IFaceEmbedder, OnnxFaceEmbedder>();
        s.AddSingleton<PhotoImageService>();

        // Core services
        s.AddSingleton<IFaceMatcher>(sp => new FaceMatcher(sp.GetRequiredService<RecognitionOptions>()));
        s.AddSingleton<IFaceClusterer>(sp => new DbscanClusterer(sp.GetRequiredService<RecognitionOptions>()));
        s.AddSingleton<FaceProcessingService>();
        s.AddSingleton<PersonService>();
        s.AddSingleton<MergeSuggestionService>();
        s.AddSingleton<NamingService>();
        s.AddSingleton<DeepMatchService>(); s.AddSingleton<QuickConfirmService>(); s.AddSingleton<PersonMatchService>();
        s.AddSingleton<TaggingService>();
        s.AddSingleton<ScanCoordinator>();

        // UI
        s.AddSingleton<AppShell>();
        s.AddSingleton<PhotosViewModel>(); s.AddSingleton<PhotosPage>();
        s.AddSingleton<PeopleViewModel>(); s.AddSingleton<PeoplePage>();
        s.AddSingleton<ScanViewModel>(); s.AddSingleton<ScanPage>();
        s.AddSingleton<SettingsViewModel>(); s.AddSingleton<SettingsPage>();
        s.AddTransient<PhotoTagViewModel>(); s.AddTransient<PhotoTagPage>();
        s.AddTransient<PersonViewModel>(); s.AddTransient<PersonPage>();
        s.AddTransient<MergeReviewViewModel>(); s.AddTransient<MergeReviewPage>();
        s.AddTransient<NamingViewModel>(); s.AddTransient<NamingPage>();
        s.AddTransient<FolderPickerViewModel>(); s.AddTransient<FolderPickerPage>();
        s.AddTransient<QuickConfirmViewModel>(); s.AddTransient<QuickConfirmPage>();
        s.AddTransient<DeepMatchViewModel>(); s.AddTransient<DeepMatchPage>();
        s.AddTransient<IgnoredPeopleViewModel>(); s.AddTransient<IgnoredPeoplePage>();
        s.AddTransient<PersonMatchesViewModel>(); s.AddTransient<PersonMatchesPage>();
        s.AddTransient<UnsortedFacesViewModel>(); s.AddTransient<UnsortedFacesPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
