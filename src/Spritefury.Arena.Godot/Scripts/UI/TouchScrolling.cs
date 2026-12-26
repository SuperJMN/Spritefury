using Godot;

namespace Spritefury.Arena.Godot.UI;

/// <summary>
/// Makes every <see cref="ScrollContainer"/> scrollable by dragging a finger over its content.
/// Godot only starts a touch scroll when the press reaches the container, but buttons and panels stop pointer events by default,
/// so a list filled with them can only be scrolled from the gaps. Nodes are adjusted as they enter the tree because most lists are rebuilt at runtime.
/// </summary>
public static class TouchScrolling
{
    /// <summary>Movement, in canvas units, below which a touch is still a tap. A drag beyond it cancels the press of the button underneath.</summary>
    private const int TapSlop = 16;

    public static void Enable(SceneTree tree) => tree.NodeAdded += Adapt;

    private static void Adapt(Node node)
    {
        if (node is ScrollContainer scroll)
        {
            scroll.ScrollDeadzone = TapSlop;
            return;
        }

        if (node is not Control { MouseFilter: Control.MouseFilterEnum.Stop } control
            || HandlesDragItself(control)
            || !IsInsideScroll(control))
        {
            return;
        }

        control.MouseFilter = Control.MouseFilterEnum.Pass;
        if (control is OptionButton picker)
        {
            // It opens on press by default, which would pop the menu up at the start of every scroll.
            picker.ActionMode = BaseButton.ActionModeEnum.Release;
        }
    }

    private static bool HandlesDragItself(Control control) =>
        control is global::Godot.Range or LineEdit or TextEdit;

    private static bool IsInsideScroll(Control control)
    {
        for (var parent = control.GetParent(); parent is not null and not Window; parent = parent.GetParent())
        {
            if (parent is ScrollContainer)
            {
                return true;
            }
        }

        return false;
    }
}
