namespace FaceVault.App.Services;

public enum ThemeChoice { Dark, Light }

/// <summary>Same approach as the Loan app: every colour is a DynamicResource key swapped at runtime.</summary>
public sealed class ThemeService
{
    public const string PrefKey = "theme";
    public ThemeChoice Current { get; private set; } = ThemeChoice.Dark;

    static readonly Dictionary<string, string> Dark = new()
    {
        ["FaceAppButton2"] = "#2E000000", ["FaceAppButton2Border"] = "#995EEAD4", ["FaceAppTileStart"] = "#2B5568", ["FaceAppTileEnd"] = "#3A3470", ["FaceAppRingStart"] = "#5EEAD4", ["FaceAppRingEnd"] = "#8B7CF6",
        ["FaceAppHeroScanStart"] = "#1F6B63", ["FaceAppHeroScanEnd"] = "#17304F",
        ["FaceAppHeroPeopleStart"] = "#4B3F8F", ["FaceAppHeroPeopleEnd"] = "#1D3150",
        ["FaceAppHeroPersonStart"] = "#7C4A3A", ["FaceAppHeroPersonEnd"] = "#352A55",
        ["FaceAppHeroPrivacyStart"] = "#1F5C45", ["FaceAppHeroPrivacyEnd"] = "#10303A",
        ["FaceAppBg"] = "#0A1A20", ["FaceAppFg"] = "#E6F1F5", ["FaceAppMuted"] = "#8FA3B3",
        ["FaceAppCardStart"] = "#13303A", ["FaceAppCardEnd"] = "#1B3F4B", ["FaceAppBorder"] = "#2C5663",
        ["FaceAppAccent"] = "#5EEAD4", ["FaceAppAccentTint"] = "#265EEAD4", ["FaceAppDangerTint"] = "#26E57373", ["FaceAppAccentFg"] = "#06231F", ["FaceAppSurface"] = "#102832",
        ["FaceAppDanger"] = "#E57373", ["FaceAppSuccess"] = "#6FD6A0", ["FaceAppWarning"] = "#F2B665",
        ["FaceAppTabBar"] = "#0A1A20", ["FaceAppTabSelected"] = "#5EEAD4", ["FaceAppTabUnselected"] = "#8FA3B3",
        ["FaceAppHeroStart"] = "#2C5A66", ["FaceAppHeroEnd"] = "#1D3150", ["FaceAppHeroBorderStart"] = "#4A8C93", ["FaceAppHeroBorderEnd"] = "#34557A", ["FaceAppOverlay"] = "#B3000000", ["FaceAppTile"] = "#0A222B",
    };
    static readonly Dictionary<string, string> Light = new()
    {
        ["FaceAppButton2"] = "#B3FFFFFF", ["FaceAppButton2Border"] = "#0F8F82", ["FaceAppTileStart"] = "#FFFFFF", ["FaceAppTileEnd"] = "#DCD8F4", ["FaceAppRingStart"] = "#0F8F82", ["FaceAppRingEnd"] = "#6A5AE0",
        ["FaceAppHeroScanStart"] = "#CFEFE6", ["FaceAppHeroScanEnd"] = "#C4DCF0",
        ["FaceAppHeroPeopleStart"] = "#DDD8F6", ["FaceAppHeroPeopleEnd"] = "#C6D6F0",
        ["FaceAppHeroPersonStart"] = "#F4DCCB", ["FaceAppHeroPersonEnd"] = "#E3D3F0",
        ["FaceAppHeroPrivacyStart"] = "#D3EEDD", ["FaceAppHeroPrivacyEnd"] = "#C2E3E6",
        ["FaceAppBg"] = "#F4F8FA", ["FaceAppFg"] = "#12262E", ["FaceAppMuted"] = "#5A6776",
        ["FaceAppCardStart"] = "#FFFFFF", ["FaceAppCardEnd"] = "#E6EFF3", ["FaceAppBorder"] = "#C5D5DC",
        ["FaceAppAccent"] = "#0F8F82", ["FaceAppAccentTint"] = "#1F0F8F82", ["FaceAppDangerTint"] = "#1FB3261E", ["FaceAppAccentFg"] = "#FFFFFF", ["FaceAppSurface"] = "#E2EBEF",
        ["FaceAppDanger"] = "#B3261E", ["FaceAppSuccess"] = "#1E8E5A", ["FaceAppWarning"] = "#B7701B",
        ["FaceAppTabBar"] = "#E2E8F0", ["FaceAppTabSelected"] = "#0F8F82", ["FaceAppTabUnselected"] = "#5A6776",
        ["FaceAppHeroStart"] = "#D9EEF0", ["FaceAppHeroEnd"] = "#BFE0E4", ["FaceAppHeroBorderStart"] = "#9CC6CC", ["FaceAppHeroBorderEnd"] = "#86AEB8", ["FaceAppOverlay"] = "#B3FFFFFF", ["FaceAppTile"] = "#E8F0F3",
    };

    public void Load()
    {
        var saved = Preferences.Get(PrefKey, nameof(ThemeChoice.Dark));
        Apply(Enum.TryParse<ThemeChoice>(saved, out var t) ? t : ThemeChoice.Dark);
    }

    public void Apply(ThemeChoice theme)
    {
        Current = theme;
        Preferences.Set(PrefKey, theme.ToString());
        var res = Application.Current?.Resources;
        if (res == null) return;
        var map = theme == ThemeChoice.Dark ? Dark : Light;
        foreach (var (k, v) in map) res[k] = Color.FromArgb(v);
        res["FaceAppCardBrush"] = Gradient("FaceAppCardStart", "FaceAppCardEnd", map);
        res["FaceAppTileBrush"] = Gradient("FaceAppTileStart", "FaceAppTileEnd", map);
        res["FaceAppRingBrush"] = Gradient("FaceAppRingStart", "FaceAppRingEnd", map);
        res["FaceAppHeroBrush"] = Gradient("FaceAppHeroStart", "FaceAppHeroEnd", map);
        foreach (var k in new[] { "Scan", "People", "Person", "Privacy" })
            res[$"FaceAppHero{k}Brush"] = Gradient($"FaceAppHero{k}Start", $"FaceAppHero{k}End", map);
        res["FaceAppHeroBorderBrush"] = Gradient("FaceAppHeroBorderStart", "FaceAppHeroBorderEnd", map);
        res["FaceAppBgBrush"] = new SolidColorBrush(Color.FromArgb(map["FaceAppBg"]));
        if (Application.Current != null)
            Application.Current.UserAppTheme = theme == ThemeChoice.Dark ? AppTheme.Dark : AppTheme.Light;
    }

    private static LinearGradientBrush Gradient(string a, string b, Dictionary<string, string> m) => new(
        [new GradientStop(Color.FromArgb(m[a]), 0f), new GradientStop(Color.FromArgb(m[b]), 1f)],
        new Point(0, 0), new Point(1, 1));
}
