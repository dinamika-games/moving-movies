using Avalonia.Controls;
using Avalonia.Platform;

namespace MovingMovies.Ui.Views;

/// <summary>
/// Names the connected screens for the settings (the display name if it is unique, else
/// "#1", "#2", …) and finds a saved one again.
/// </summary>
public static class ScreenChoice
{
    public static IReadOnlyList<(string Key, Screen Screen)> List(Screens screens)
    {
        var all = screens.All;
        var list = new List<(string, Screen)>();
        for (int i = 0; i < all.Count; i++)
        {
            string? name = all[i].DisplayName;
            bool unique = !string.IsNullOrWhiteSpace(name) && all.Count(s => s.DisplayName == name) == 1;
            list.Add((unique ? name! : $"#{i + 1}", all[i]));
        }

        return list;
    }

    /// <summary>
    /// The screen saved as <paramref name="key"/>; if it isn't connected, the first secondary
    /// screen (<paramref name="preferSecondary"/>, where the movie usually plays) or the primary one.
    /// </summary>
    public static Screen? Resolve(Screens screens, string key, bool preferSecondary)
    {
        var list = List(screens);
        if (list.Count == 0) return null;
        var match = list.FirstOrDefault(s => s.Key == key).Screen;
        if (match is not null) return match;
        return preferSecondary
            ? list.FirstOrDefault(s => !s.Screen.IsPrimary).Screen ?? list[0].Screen
            : list.FirstOrDefault(s => s.Screen.IsPrimary).Screen ?? list[0].Screen;
    }

    public static string KeyOf(Screens screens, Screen? screen) =>
        List(screens).FirstOrDefault(s => ReferenceEquals(s.Screen, screen) || s.Screen.Bounds == screen?.Bounds).Key ?? "";

    /// <summary>"HDMI-1 – 1920×1080 (primary)".</summary>
    public static string Label(string key, Screen screen) =>
        $"{key} – {screen.Bounds.Width}×{screen.Bounds.Height}{(screen.IsPrimary ? " (primary)" : "")}";
}
