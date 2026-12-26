using System;
using System.Diagnostics;
using System.Windows.Input;
using Autodesk.Windows;

namespace AcadBridge;

internal sealed class SharedPanelOptions
{
    public required string PanelTitle { get; init; }
    public required int Order { get; init; }
    public required string ButtonName { get; init; }
    public required string ButtonText { get; init; }
    public required string ToolTip { get; init; }
    public required ICommand CommandHandler { get; init; }
    public required string ResourcePrefix { get; init; }
    public required string LargeIconFile { get; init; }
    public required string SmallIconFile { get; init; }
}

internal static class SharedPanel
{
    private const string PanelId = "AcadBridgeKit.SharedPanel";

    // Safe to call again, including after a workspace switch rebuilds the ribbon.
    // False asks the caller to retry once the ribbon and Add-ins tab are ready.
    public static bool Setup(SharedPanelOptions options)
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon is null) return false;

            var addInsTab = RibbonSetup.FindAddInsTab(ribbon);
            if (addInsTab is null) return false;

            var id = SharedOrder.MakeTag(options.Order, options.ButtonName);
            foreach (var panel in addInsTab.Panels)
            {
                var source = panel.Source;
                if (source is not null && source.Id == PanelId)
                {
                    InstallButton(source, options, id);
                    return true;
                }
            }

            var newSource = new RibbonPanelSource { Id = PanelId, Title = options.PanelTitle };
            newSource.Items.Add(CreateButton(options, id));
            addInsTab.Panels.Add(new RibbonPanel { Source = newSource });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"{BridgeServer.ProductName} ribbon setup failed: {ex}");
        }

        return true;
    }

    private static void InstallButton(RibbonPanelSource source, SharedPanelOptions options, string id)
    {
        var items = source.Items;
        var ids = new string?[items.Count];
        for (var index = 0; index < ids.Length; index++)
            ids[index] = (items[index] as RibbonButton)?.Id;

        var existingIndex = SharedOrder.FindButton(ids, id);
        var targetIndex = SharedOrder.FindTargetIndex(ids, id, existingIndex);
        if (existingIndex < 0)
        {
            items.Insert(targetIndex, CreateButton(options, id));
            return;
        }

        var button = (RibbonButton)items[existingIndex];
        if (button.Id != id)
            button.Id = id;
        if (existingIndex != targetIndex)
        {
            items.RemoveAt(existingIndex);
            items.Insert(targetIndex, button);
        }
    }

    private static RibbonButton CreateButton(SharedPanelOptions options, string id)
    {
        var largeIcon = RibbonSetup.LoadIcon(options.ResourcePrefix, options.LargeIconFile);
        var smallIcon = RibbonSetup.LoadIcon(options.ResourcePrefix, options.SmallIconFile);
        return new RibbonButton
        {
            Id = id,
            Name = options.ButtonName,
            Text = options.ButtonText,
            ToolTip = options.ToolTip,
            CommandHandler = options.CommandHandler,
            Size = RibbonItemSize.Large,
            Orientation = System.Windows.Controls.Orientation.Vertical,
            ShowText = true,
            ShowImage = largeIcon is not null,
            LargeImage = largeIcon,
            Image = smallIcon,
        };
    }
}
