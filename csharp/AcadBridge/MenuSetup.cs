using Autodesk.AutoCAD.ApplicationServices;

namespace AcadBridge;

// What the product's top-level menu looks like.
internal sealed class MenuOptions
{
    // Menu title on the menu bar.
    public required string MenuTitle { get; init; }

    // Menu a previous release added. Taken off the menu bar so upgraded installs
    // don't show both. Null when there is nothing to remove.
    public string? LegacyMenuTitle { get; init; }

    // Label of the single menu item.
    public required string ItemLabel { get; init; }

    // Command the item runs, without the leading "_" or trailing Enter.
    public required string CommandName { get; init; }
}

internal static class MenuSetup
{
    // COM access is late-bound (dynamic) rather than via the versioned
    // Autodesk.AutoCAD.Interop assemblies, so one body serves every
    // AutoCAD release we target without per-version interop references.
    public static bool Setup(MenuOptions options, bool install)
    {
        RemoveLegacyMenu(options);
        if (!install) return true;

        try
        {
            dynamic acadApp = Application.AcadApplication;
            dynamic baseGroup = acadApp.MenuGroups.Item(0);

            // COM menu macros take raw characters, not CUI caret notation: "^C^C"
            // set through AcadPopupMenuItem.Macro is sent literally and garbles the
            // command. The classic COM/VBA convention is ASCII 3 (the cancel
            // character) twice, then the command with a trailing space acting as Enter.
            var macro = "\x03\x03" + options.CommandName + " ";

            dynamic? popupMenu = null;
            foreach (dynamic existing in baseGroup.Menus)
            {
                if (existing.Name == options.MenuTitle)
                {
                    popupMenu = existing;
                    break;
                }
            }

            popupMenu ??= baseGroup.Menus.Add(options.MenuTitle);

            if (popupMenu.Count == 0)
            {
                popupMenu.AddMenuItem(0, options.ItemLabel, macro);
            }
            else
            {
                // Self-heal: keep the item's macro current even if the menu
                // group already existed from an earlier run (e.g. an older
                // build that shipped a different macro string).
                dynamic item = popupMenu.Item(0);
                if (item.Macro != macro)
                    item.Macro = macro;
            }

            if (!popupMenu.OnMenuBar)
                popupMenu.InsertInMenuBar(acadApp.MenuBar.Count);

            return true;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"{BridgeServer.ProductName} menu setup failed: {ex}");
            return false;
        }
    }

    // Best effort: a failure here must not stop the product's menu.
    private static void RemoveLegacyMenu(MenuOptions options)
    {
        if (options.LegacyMenuTitle is null) return;
        try
        {
            dynamic acadApp = Application.AcadApplication;
            dynamic baseGroup = acadApp.MenuGroups.Item(0);
            foreach (dynamic existing in baseGroup.Menus)
            {
                if (existing.Name == options.LegacyMenuTitle && existing.OnMenuBar)
                {
                    existing.RemoveFromMenuBar();
                    break;
                }
            }
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"{BridgeServer.ProductName} legacy menu removal failed: {ex}");
        }
    }
}
