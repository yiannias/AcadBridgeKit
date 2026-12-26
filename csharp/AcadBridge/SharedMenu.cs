using System;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.AutoCAD.ApplicationServices;

namespace AcadBridge;

internal sealed class SharedMenuOptions
{
    public required string MenuTitle { get; init; }
    public required string FallbackMenuTitle { get; init; }
    public IReadOnlyList<string> LegacyMenuTitles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> LegacyCommandNames { get; init; } = Array.Empty<string>();
    public required string ItemLabel { get; init; }
    public required string CommandName { get; init; }
    public required int Order { get; init; }
}

internal static class SharedMenu
{
    // COM access is late-bound so the same source serves all supported releases.
    public static bool Setup(SharedMenuOptions options, bool install)
    {
        try
        {
            var tag = SharedOrder.MakeTag(options.Order, options.CommandName);
            // The COM macro uses two raw cancel characters and a space for Enter.
            var macro = "\x03\x03" + options.CommandName + " ";
            dynamic acadApp = Application.AcadApplication;
            object menus = acadApp.MenuGroups.Item(0).Menus;
            var shared = FindMenu(menus, options.MenuTitle);
            var fallback = string.Equals(options.MenuTitle, options.FallbackMenuTitle, StringComparison.OrdinalIgnoreCase)
                ? shared
                : FindMenu(menus, options.FallbackMenuTitle);

            if (install)
            {
                if (shared is null || SharedOrder.CanUseMenu(shared, macro))
                {
                    InstallItem(menus, shared, options.MenuTitle, options.ItemLabel, macro, tag, (object)acadApp);
                    // A title conflict may have cleared since the previous call.
                    if (!ReferenceEquals(fallback, shared))
                        RemoveItem(fallback, macro, tag);
                }
                else
                {
                    if (fallback is not null && !SharedOrder.CanUseMenu(fallback, macro))
                        throw new InvalidOperationException("The fallback menu title is in use by another add-in.");

                    InstallItem(menus, fallback, options.FallbackMenuTitle, options.ItemLabel, macro, tag, (object)acadApp);
                }
            }
            else
            {
                RemoveItem(shared, macro, tag);
                if (!ReferenceEquals(fallback, shared))
                    RemoveItem(fallback, macro, tag);
            }

            RemoveLegacyMenus(menus, options);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"{BridgeServer.ProductName} menu setup failed: {ex}");
            return false;
        }
    }

    private static ComMenu? FindMenu(object menus, string title)
    {
        foreach (dynamic existing in (dynamic)menus)
        {
            if (string.Equals((string)existing.NameNoMnemonic, title, StringComparison.OrdinalIgnoreCase))
                return new ComMenu((object)existing);
        }

        return null;
    }

    private static void InstallItem(
        object menus, ComMenu? menu, string title, string label, string macro, string tag, object acadApp)
    {
        menu ??= new ComMenu((object)((dynamic)menus).Add(title));
        SharedOrder.InstallMenuItem(menu, label, macro, tag, LogTagWriteFailure);
        if (!menu.OnMenuBar)
            menu.InsertInMenuBar((int)((dynamic)acadApp).MenuBar.Count);
    }

    private static void LogTagWriteFailure(Exception ex) =>
        Debug.WriteLine($"{BridgeServer.ProductName} menu item tag could not be set: {ex}");

    private static void RemoveItem(ComMenu? menu, string macro, string tag)
    {
        if (menu is not null && SharedOrder.RemoveMenuItem(menu, macro, tag) && menu.Count == 0 && menu.OnMenuBar)
            menu.RemoveFromMenuBar();
    }

    private static void RemoveLegacyMenus(object menus, SharedMenuOptions options)
    {
        if (options.LegacyMenuTitles.Count == 0) return;

        foreach (dynamic existing in (dynamic)menus)
        {
            var title = (string)existing.NameNoMnemonic;
            if (string.Equals(title, options.MenuTitle, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, options.FallbackMenuTitle, StringComparison.OrdinalIgnoreCase) ||
                !(bool)existing.OnMenuBar)
            {
                continue;
            }

            var menu = new ComMenu((object)existing);
            if (SharedOrder.IsLegacyMenu(menu, (string)existing.Name, options.LegacyMenuTitles,
                options.CommandName, options.LegacyCommandNames))
                menu.RemoveFromMenuBar();
        }
    }

    private sealed class ComMenu(object popup) : ISharedMenuItems
    {
        // AcMenuItemType.acMenuItem. Separators and submenus have no command macro.
        private const int CommandItemType = 0;
        private readonly dynamic popupMenu = popup;

        public int Count => popupMenu.Count;
        public bool OnMenuBar => popupMenu.OnMenuBar;
        public string? GetTag(int index) => popupMenu.Item(index).TagString;
        public string GetLabel(int index) => popupMenu.Item(index).Label;

        public string? GetMacro(int index)
        {
            dynamic item = popupMenu.Item(index);
            return (int)item.Type == CommandItemType ? (string?)item.Macro : null;
        }

        public void SetTag(int index, string tag) => popupMenu.Item(index).TagString = tag;
        public void SetMacro(int index, string macro) => popupMenu.Item(index).Macro = macro;
        public void SetLabel(int index, string label) => popupMenu.Item(index).Label = label;

        public void Insert(int index, string label, string macro, string tag, Action<Exception> reportTagWriteFailure)
        {
            // Tag the object AddMenuItem returns: AutoCAD may place it at a different index.
            dynamic item = popupMenu.AddMenuItem(index, label, macro);
            try
            {
                item.TagString = tag;
            }
            catch (Exception ex)
            {
                reportTagWriteFailure(ex);
            }
        }

        public void Delete(int index) => popupMenu.Item(index).Delete();
        public void InsertInMenuBar(int index) => popupMenu.InsertInMenuBar(index);
        public void RemoveFromMenuBar() => popupMenu.RemoveFromMenuBar();
    }
}
