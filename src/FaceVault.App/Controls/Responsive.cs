using System.ComponentModel;
using FaceVault.Core.Services;

namespace FaceVault.App.Controls;

/// <summary>Whether the app window is wide (iPad landscape, desktop) or narrow (phone). Driven by the window's own width,
/// which is only known once it has its real size — measuring individual views inside CollectionView headers proved unreliable.</summary>
public sealed class LayoutState : INotifyPropertyChanged
{
    public const double WideBreakpoint = 900;
    public static LayoutState Current { get; } = new();

    public bool IsWide { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Changed;

    public void Update(double windowWidth)
    {
        if (windowWidth <= 0) return;
        var wide = ResponsiveLayout.IsWide(windowWidth, WideBreakpoint);
        if (wide == IsWide) return;
        IsWide = wide;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsWide)));
        Changed?.Invoke();
    }
}

public enum ResponsiveShow { Always, Wide, Narrow }

/// <summary>
/// Attached properties that rearrange a page's existing elements for wide windows, so each page keeps one tree
/// (named elements keep working from code-behind) instead of two copies:
/// <list type="bullet">
/// <item>On a Grid: <c>WideColumns</c>/<c>WideRows</c> and <c>NarrowColumns</c>/<c>NarrowRows</c> ("Auto,*,360").</item>
/// <item>On a Grid child: <c>WideCell</c>/<c>NarrowCell</c> as "row,col" or "row,col,rowSpan,colSpan".</item>
/// <item>On any element: <c>Show="Wide"</c> or <c>Show="Narrow"</c> to show it in one mode only.</item>
/// </list>
/// </summary>
public static class Responsive
{
    public static readonly BindableProperty WideColumnsProperty = Attached("WideColumns");
    public static readonly BindableProperty WideRowsProperty = Attached("WideRows");
    public static readonly BindableProperty NarrowColumnsProperty = Attached("NarrowColumns");
    public static readonly BindableProperty NarrowRowsProperty = Attached("NarrowRows");
    public static readonly BindableProperty WideCellProperty = Attached("WideCell");
    public static readonly BindableProperty NarrowCellProperty = Attached("NarrowCell");
    public static readonly BindableProperty ShowProperty = BindableProperty.CreateAttached("Show", typeof(ResponsiveShow), typeof(Responsive), ResponsiveShow.Always, propertyChanged: (b, _, _) => Register(b));

    public static string? GetWideColumns(BindableObject b) => (string?)b.GetValue(WideColumnsProperty);
    public static void SetWideColumns(BindableObject b, string? v) => b.SetValue(WideColumnsProperty, v);
    public static string? GetWideRows(BindableObject b) => (string?)b.GetValue(WideRowsProperty);
    public static void SetWideRows(BindableObject b, string? v) => b.SetValue(WideRowsProperty, v);
    public static string? GetNarrowColumns(BindableObject b) => (string?)b.GetValue(NarrowColumnsProperty);
    public static void SetNarrowColumns(BindableObject b, string? v) => b.SetValue(NarrowColumnsProperty, v);
    public static string? GetNarrowRows(BindableObject b) => (string?)b.GetValue(NarrowRowsProperty);
    public static void SetNarrowRows(BindableObject b, string? v) => b.SetValue(NarrowRowsProperty, v);
    public static string? GetWideCell(BindableObject b) => (string?)b.GetValue(WideCellProperty);
    public static void SetWideCell(BindableObject b, string? v) => b.SetValue(WideCellProperty, v);
    public static string? GetNarrowCell(BindableObject b) => (string?)b.GetValue(NarrowCellProperty);
    public static void SetNarrowCell(BindableObject b, string? v) => b.SetValue(NarrowCellProperty, v);
    public static ResponsiveShow GetShow(BindableObject b) => (ResponsiveShow)b.GetValue(ShowProperty);
    public static void SetShow(BindableObject b, ResponsiveShow v) => b.SetValue(ShowProperty, v);

    private static BindableProperty Attached(string name)
        => BindableProperty.CreateAttached(name, typeof(string), typeof(Responsive), null, propertyChanged: (b, _, _) => Register(b));

    private static readonly List<WeakReference<BindableObject>> Tracked = [];
    private static bool _hooked;

    private static void Register(BindableObject b)
    {
        if (!_hooked) { LayoutState.Current.Changed += ApplyAll; _hooked = true; }
        if (!Tracked.Any(w => w.TryGetTarget(out var t) && ReferenceEquals(t, b))) Tracked.Add(new WeakReference<BindableObject>(b));
        Apply(b);
    }

    private static void ApplyAll()
    {
        Tracked.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in Tracked.ToList())
            if (w.TryGetTarget(out var b)) Apply(b);
    }

    private static void Apply(BindableObject b)
    {
        var wide = LayoutState.Current.IsWide;
        if (b is Grid g)
        {
            var cols = wide ? GetWideColumns(g) : GetNarrowColumns(g);
            var rows = wide ? GetWideRows(g) : GetNarrowRows(g);
            if (cols != null) { g.ColumnDefinitions.Clear(); foreach (var l in ParseLengths(cols)) g.ColumnDefinitions.Add(new ColumnDefinition(l)); }
            if (rows != null) { g.RowDefinitions.Clear(); foreach (var l in ParseLengths(rows)) g.RowDefinitions.Add(new RowDefinition(l)); }
        }
        if (b is View v && (wide ? GetWideCell(v) : GetNarrowCell(v)) is { } cell)
        {
            var p = cell.Split(',').Select(s => int.Parse(s.Trim())).ToArray();
            Grid.SetRow(v, p[0]); Grid.SetColumn(v, p.Length > 1 ? p[1] : 0);
            Grid.SetRowSpan(v, p.Length > 2 ? p[2] : 1); Grid.SetColumnSpan(v, p.Length > 3 ? p[3] : 1);
        }
        if (b is VisualElement e && GetShow(e) is var show && show != ResponsiveShow.Always)
            e.IsVisible = show == (wide ? ResponsiveShow.Wide : ResponsiveShow.Narrow);
    }

    private static IEnumerable<GridLength> ParseLengths(string spec) => spec.Split(',').Select(s =>
    {
        s = s.Trim();
        if (s.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return GridLength.Auto;
        if (s.EndsWith('*')) return new GridLength(s.Length == 1 ? 1 : double.Parse(s[..^1], System.Globalization.CultureInfo.InvariantCulture), GridUnitType.Star);
        return new GridLength(double.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    });
}
