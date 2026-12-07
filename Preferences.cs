using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace DirectoryRivet;

internal enum Appearance { Dark, Oled, Light }

internal sealed record Preferences(DirectoryProfile Profile, Appearance Theme = Appearance.Dark)
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Directory Rivet", "settings.json");

    public static Preferences Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) is { } saved)
            {
                var profile = saved.Profile ?? new DirectoryProfile();
                return new(
                    new DirectoryProfile(profile.Domain ?? "", profile.Controller ?? "", profile.SyncServer ?? "", profile.SyncOnCreate),
                    Enum.IsDefined(saved.Theme) ? saved.Theme : Appearance.Dark);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new(new DirectoryProfile());
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var pending = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(this));
            File.Move(pending, FilePath, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    public void ApplyTheme()
    {
        var theme = Theme switch
        {
            Appearance.Oled => new[] { "#000000", "#050505", "#0B0B0B", "#111111", "#262626", "#171717", "#F5F5F5", "#909098",
                "#FF7955", "#302119", "#111111", "#FAFAFA", "#51CE89", "#F6757D", "#ECAF60", "#464649" },
            Appearance.Light => new[] { "#FAFAFA", "#F4F4F4", "#FFFFFF", "#F6F6F7", "#E1E1E4", "#EFEFF1", "#222225", "#656570",
                "#B34127", "#F8E7E1", "#FFFFFF", "#252528", "#14804C", "#BC3442", "#975805", "#A9A9B1" },
            _ => new[] { "#0C0C0D", "#101011", "#141415", "#19191B", "#28282B", "#1F1F21", "#F4F4F5", "#A0A0AA",
                "#FF886C", "#33241F", "#111113", "#F3F3F4", "#65D69B", "#FC7A84", "#F2B266", "#515156" }
        };
        string[] names = ["Canvas", "Rail", "Surface", "Inset", "Line", "Hover", "Text", "Muted",
            "Brand", "BrandBg", "PrimaryInk", "PrimaryFill", "Accent", "Danger", "Alert", "ScrollThumb"];
        for (var index = 0; index < names.Length; index++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme[index]));
            brush.Freeze();
            Application.Current.Resources[names[index]] = brush;
        }
        Application.Current.Resources["Backdrop"] = new SolidColorBrush(Theme == Appearance.Light
            ? Color.FromArgb(115, 18, 19, 24) : Color.FromArgb(156, 0, 0, 0));
    }
}
