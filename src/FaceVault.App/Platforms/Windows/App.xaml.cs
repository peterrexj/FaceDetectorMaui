using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace FaceVault.App.WinUI;

/// <summary>WinUI 3 host for the MAUI app (Windows desktop).</summary>
public partial class App : MauiWinUIApplication
{
    public App() => InitializeComponent();

    protected override MauiApp CreateMauiApp() => FaceVault.App.MauiProgram.CreateMauiApp();
}
