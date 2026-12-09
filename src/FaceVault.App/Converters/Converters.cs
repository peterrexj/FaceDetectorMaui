using System.Globalization;

namespace FaceVault.App.Converters;

public sealed class InvertedBoolConverter : IValueConverter
{
    public object? Convert(object? v, Type t, object? p, CultureInfo c) => v is bool b ? !b : true;
    public object? ConvertBack(object? v, Type t, object? p, CultureInfo c) => v is bool b ? !b : false;
}
public sealed class StringToBoolConverter : IValueConverter
{
    public object? Convert(object? v, Type t, object? p, CultureInfo c) => !string.IsNullOrWhiteSpace(v as string);
    public object? ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
public sealed class ObjectToBoolConverter : IValueConverter
{
    public object? Convert(object? v, Type t, object? p, CultureInfo c) => v != null;
    public object? ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
public sealed class MergeTextConverter : IValueConverter
{
    public object? Convert(object? v, Type t, object? p, CultureInfo c) => v is true ? "Cancel" : "Select";
    public object? ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
/// <summary>Height for a non-scrolling 3-column grid of 112pt tiles with 6pt gaps.</summary>
public sealed class GridHeightConverter : IValueConverter
{
    public object? Convert(object? v, Type t, object? p, CultureInfo c)
    {
        var n = v is int i ? i : 0;
        var rows = (int)Math.Ceiling(n / 3.0);
        return Math.Max(40, rows * 118);
    }
    public object? ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}
