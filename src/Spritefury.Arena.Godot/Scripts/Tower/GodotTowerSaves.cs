using Godot;
using Spritefury.Arena.Game.Tower;

namespace Spritefury.Arena.Godot.Tower;

/// <summary>Opens the Tower save store in the folder this host has always used.</summary>
public static class GodotTowerSaves
{
    public static TowerSaveStore Open() => new(ResolveRoot(), message => GD.PushWarning(message));

    private static string ResolveRoot()
    {
        if (OS.HasFeature("mobile"))
        {
            return Path.Combine(OS.GetUserDataDir(), "tower-saves");
        }

        var localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = OS.GetUserDataDir();
        }

        // The game's former name: existing saves live here.
        return Path.Combine(localAppData, "SuppaBattle.Arena", "tower-saves");
    }
}
