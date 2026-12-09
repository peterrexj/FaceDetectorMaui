using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.ViewModels;

namespace FaceVault.App.Controls;

/// <summary>
/// A "working…" scrim with a spinner. <see cref="Attach"/> wraps a page's content and watches its view model:
/// any async command that runs longer than a moment (and the view model's own <see cref="BusyViewModel.IsWorking"/>)
/// shows the overlay, so every slow tap gives feedback without each command having to ask for it.
/// Paging commands ("LoadMore…") and ones that show their own progress are left out.
/// </summary>
public sealed class BusyOverlay : Grid
{
    private const int ShowAfterMs = 250;
    private readonly Label _text = new() { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, TextColor = Colors.White };
    private int _running;
    private string? _label;
    private CancellationTokenSource? _delay;

    private BusyOverlay()
    {
        IsVisible = false; InputTransparent = false;
        Resumed += () => MainThread.BeginInvokeOnMainThread(() => { if (_running > 0) Refresh(); });
        BackgroundColor = Color.FromArgb("#73000000");
        var spinner = new ActivityIndicator { IsRunning = true, Color = Colors.White, HeightRequest = 32, WidthRequest = 32, HorizontalOptions = LayoutOptions.Center };
        Children.Add(new Border
        {
            StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 },
            BackgroundColor = Color.FromArgb("#EB16222B"), Padding = new Thickness(26, 20),
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout { Spacing = 10, Children = { spinner, _text } }
        });
    }

    private static readonly string[] Ignored = ["LoadMore", "Scan", "Start", "Pause", "Resume", "Stop", "Open", "Select", "Toggle", "Jump", "Dismiss", "Cleanup"];

    /// <summary>Wrap <paramref name="page"/>'s content with the overlay and hook it to the page's view model.</summary>
    public static void Attach(ContentPage page)
    {
        if (page.Content == null || page.Content is Grid { Children: [_, BusyOverlay] }) return;
        var overlay = new BusyOverlay();
        var root = new Grid();
        var content = page.Content;
        page.Content = null;
        root.Children.Add(content);
        root.Children.Add(overlay);
        page.Content = root;
        void Hook() => overlay.Hook(page.BindingContext);
        page.BindingContextChanged += (_, _) => Hook();
        Hook();
    }

    private object? _hooked;
    private void Hook(object? vm)
    {
        if (vm == null || ReferenceEquals(vm, _hooked)) return;
        _hooked = vm;
        if (vm is BusyViewModel busy)
            busy.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(BusyViewModel.IsWorking) or nameof(BusyViewModel.WorkingText))
                { _label = busy.WorkingText; if (busy.IsWorking) Begin(); else End(); }
            };
        foreach (var p in vm.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!typeof(IAsyncRelayCommand).IsAssignableFrom(p.PropertyType) || Ignored.Any(p.Name.StartsWith)) continue;
            if (p.GetValue(vm) is not IAsyncRelayCommand cmd) continue;
            var was = false;
            ((INotifyPropertyChanged)cmd).PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(IAsyncRelayCommand.IsRunning) || cmd.IsRunning == was) return;
                was = cmd.IsRunning;
                if (was) Begin(); else End();
            };
        }
    }

    private static int _paused;
    private static event Action? Resumed;
    private sealed class PauseToken : IDisposable
    {
        private bool _done;
        public void Dispose() { if (_done) return; _done = true; _paused--; if (_paused == 0) Resumed?.Invoke(); }
    }
    /// <summary>Hide every overlay while a dialog is open; they come back afterwards if work is still running.</summary>
    public static IDisposable Pause() { _paused++; return new PauseToken(); }

    private void Refresh()
    {
        var show = _running > 0 && _paused == 0;
        if (show) _text.Text = _label ?? "Working…";
        IsVisible = show;
    }

    private void Begin()
    {
        if (++_running != 1) return;
        _delay?.Cancel();
        var cts = _delay = new CancellationTokenSource();
        _ = Task.Delay(ShowAfterMs, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            MainThread.BeginInvokeOnMainThread(() => { Refresh(); });
        });
    }

    private void End()
    {
        if (_running > 0) _running--;
        if (_running > 0) return;
        _delay?.Cancel();
        MainThread.BeginInvokeOnMainThread(() => IsVisible = false);
    }
}
