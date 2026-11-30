namespace FaceVault.App.Services;

public static class AppPaths
{
    public static string Root => FileSystem.AppDataDirectory;
    public static string Database => Path.Combine(Root, "facevault.db3");
    public static string FaceThumbs => Directory.CreateDirectory(Path.Combine(Root, "faces")).FullName;
    public static string PhotoThumbs => Directory.CreateDirectory(Path.Combine(Root, "photothumbs")).FullName;
    public static string Picked => Directory.CreateDirectory(Path.Combine(Root, "picked")).FullName;
}
