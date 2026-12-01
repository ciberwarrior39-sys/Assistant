using System.IO;
using System.Text.Json;
using System.Windows;
using Assistant.Core;

namespace Assistant.App;

/// <summary>Where the character sits on screen, kept in placement.json in the data folder.</summary>
public sealed class CharacterPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }

    /// <summary>
    /// The saved position, or null when there is none or not enough of a window this size would show on any screen
    /// (a monitor was unplugged, or the screens were rearranged).
    /// </summary>
    public static Point? Load(string path, double width, double height)
    {
        try
        {
            if (!File.Exists(path)) return null;
            CharacterPlacement? saved = JsonSerializer.Deserialize<CharacterPlacement>(File.ReadAllText(path));
            if (saved is not null && IsOnScreen(new ScreenRect(saved.Left, saved.Top, width, height))) return new Point(saved.Left, saved.Top);
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }
        return null;
    }

    public static void Save(string path, double left, double top)
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new CharacterPlacement { Left = left, Top = top }));
        }
        catch (IOException)
        {
            // Losing the position is harmless: the character starts in the corner next time.
        }
    }

    /// <summary>Whether a monitor shows enough of the character to see and drag it (each monitor's own work area).</summary>
    public static bool IsOnScreen(ScreenRect window) => ScreenAreas.IsOnAny(Screens.WorkAreas(), window);
}
