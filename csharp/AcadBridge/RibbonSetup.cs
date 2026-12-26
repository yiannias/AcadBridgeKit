using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Autodesk.Windows;

namespace AcadBridge;

// What the product's Add-ins ribbon panel and button look like.
internal sealed class RibbonOptions
{
    // Panel title, also the key used to find an existing panel (no duplicates).
    public required string PanelTitle { get; init; }

    // Button name and label. The label may contain "\n" for a second line.
    public required string ButtonName { get; init; }
    public required string ButtonText { get; init; }
    public required string ToolTip { get; init; }

    // Command run when the button is pressed.
    public required ICommand CommandHandler { get; init; }

    // Embedded resource names, looked up as "<ResourcePrefix><file>", for example
    // "AcLayerStandardizer.Resources." + "ribbon32.png".
    public required string ResourcePrefix { get; init; }
    public required string LargeIconFile { get; init; }
    public required string SmallIconFile { get; init; }
}

internal static class RibbonSetup
{
    // Adds the product's panel to the Add-ins tab. Returns false only when the
    // ribbon is not ready; a panel already present is left alone.
    public static bool Setup(RibbonOptions options)
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon is null) return false;

            var addinsTab = FindAddInsTab(ribbon);
            if (addinsTab is null) return false;

            foreach (var panel in addinsTab.Panels)
            {
                if (panel.Source?.Title == options.PanelTitle)
                    return true;
            }

            var panelSource = new RibbonPanelSource
            {
                Title = options.PanelTitle
            };
            var newPanel = new RibbonPanel
            {
                Source = panelSource
            };
            addinsTab.Panels.Add(newPanel);

            var largeIcon = LoadIcon(options.ResourcePrefix, options.LargeIconFile);
            var smallIcon = LoadIcon(options.ResourcePrefix, options.SmallIconFile);
            var button = new RibbonButton
            {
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
            panelSource.Items.Add(button);

            return true;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"{BridgeServer.ProductName} ribbon setup failed: {ex}");
            return false;
        }
    }

    // Loaded from embedded resources rather than WPF pack URIs -- pack URI
    // resolution depends on WPF application-level state we don't control
    // inside AutoCAD's process.
    internal static BitmapImage? LoadIcon(string resourcePrefix, string fileName)
    {
        try
        {
            using var stream = typeof(RibbonSetup).Assembly
                .GetManifestResourceStream(resourcePrefix + fileName);
            if (stream is null) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"{BridgeServer.ProductName} ribbon icon load failed: {ex}");
            return null;
        }
    }

    internal static RibbonTab? FindAddInsTab(RibbonControl ribbon)
    {
        foreach (var tab in ribbon.Tabs)
        {
            if (tab.Id == "ID_TabAddIns" || tab.Title == "Add-ins")
                return tab;
        }
        return null;
    }
}
