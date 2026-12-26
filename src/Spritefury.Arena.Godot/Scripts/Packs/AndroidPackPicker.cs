using Godot;

namespace Spritefury.Arena.Godot.Packs;

/// <summary>
/// The Android document picker from addons/pack_file_picker. It gives a private copy of the chosen file, because
/// Android does not let the app open the original through its path.
/// </summary>
public sealed class AndroidPackPicker
{
    private const string PluginName = "PackFilePicker";
    private readonly GodotObject plugin;

    private AndroidPackPicker(GodotObject plugin, Action<string> picked, Action<string> failed)
    {
        this.plugin = plugin;
        plugin.Connect("file_picked", Callable.From(picked));
        plugin.Connect("pick_failed", Callable.From(failed));
    }

    public static AndroidPackPicker? TryCreate(Action<string> picked, Action<string> failed) =>
        Engine.HasSingleton(PluginName) ? new AndroidPackPicker(Engine.GetSingleton(PluginName), picked, failed) : null;

    public void Open() => plugin.Call("pick");
}
