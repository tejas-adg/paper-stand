using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using System.IO;

namespace FileShelf;

public sealed partial class MainWindow
{
    private sealed record DemoMedia(string Kind, string Caption, string Path);

    private StackPanel? MakeDemoShelf()
    {
        var config = Path.Combine(AppContext.BaseDirectory, "demo-shelf.json");
        if (!File.Exists(config)) return null;

        DemoMedia[]? demos;
        try { demos = JsonSerializer.Deserialize<DemoMedia[]>(File.ReadAllText(config)); }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(error);
            return null;
        }
        if (demos == null || demos.Length == 0) return null;

        var group = new StackPanel { Spacing = 5, Margin = new Thickness(0, 5, 0, 0) };
        group.Children.Add(Label("FROM THE ARCHIVE", 10, Dim, false, true, spacing: 115));
        foreach (var demo in demos)
        {
            if (demo is null || string.IsNullOrWhiteSpace(demo.Path) || !Path.IsPathFullyQualified(demo.Path) ||
                demo.Path.StartsWith(@"\\", StringComparison.Ordinal) ||
                demo.Kind is not ("Audio" or "Video" or "Image")) continue;
            var title = demo.Kind + " demo";
            var button = new Button
            {
                Content = title, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(8), MinHeight = 28, Padding = new Thickness(10, 3, 7, 3),
                Background = Brush("F1E2CD"), Foreground = Brush(Ink)
            };
            AutomationProperties.SetName(button, title);
            ToolTipService.SetToolTip(button, demo.Caption);
            button.Click += async (_, _) => await OpenArgumentAsync(demo.Path);
            group.Children.Add(button);
        }
        return group.Children.Count > 1 ? group : null;
    }
}