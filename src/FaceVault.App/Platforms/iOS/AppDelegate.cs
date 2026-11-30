using Foundation;
using UIKit;

namespace FaceVault.App;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
    {
        var result = base.FinishedLaunching(application, launchOptions);
        // Paint the window with the brand colour so there is no flash before MAUI renders.
        if (Window != null) Window.BackgroundColor = UIColor.FromRGB(0x0A, 0x1A, 0x20);

        // Recognition data must never reach iCloud backups (plan §78).
        try { new NSUrl(FileSystem.AppDataDirectory, true).SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out _); } catch { }
        return result;
    }
}
