using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ForkPlus.Plugins.Abstractions;
using ForkPlus.Plugins.Structured;
using Xunit;

namespace ForkPlus.Plugins.Tests;

public class ThemeTests
{
    [Fact]
    public void AllViewsLoadAndLiveDiffUsesTheHostPalette()
    {
        // Avalonia uses a single dispatcher. Run all views on the same UI thread.
        AppBuilder.Configure<Application>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        Application.Current.Styles.Add(new FluentTheme());
        var window = new Window { Width = 800, Height = 430 };
        try
        {
            Palette(window, false);
            window.Show();
            foreach (object[] item in MetadataTests.Manifests())
            {
                using var manifest = JsonDocument.Parse(File.ReadAllBytes((string)item[0]));
                string assemblyName = manifest.RootElement.GetProperty("assembly").GetString();
                var type = Assembly.Load(assemblyName).GetExportedTypes()
                    .Single(t => !t.IsAbstract && typeof(IDiffViewPlugin).IsAssignableFrom(t));
                var plugin = (IDiffViewPlugin)Activator.CreateInstance(type);
                var view = plugin.CreateView();
                try
                {
                    window.Content = view.View;
                    view.ApplyLocalization();
                    Dispatcher.UIThread.RunJobs();
                    if (assemblyName is not ("ForkPlus.Plugins.Image" or "ForkPlus.Plugins.Hex"))
                        Assert.True(view.View.Classes.Contains("pluginSurface"), assemblyName);
                    if (plugin is StructuredDiffPlugin)
                        CheckDiff(window, view);
                }
                finally
                {
                    window.Content = null;
                    view.Release();
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void Palette(Window window, bool dark)
    {
        window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        window.Resources["BackgroundBrush"] = dark ? Brushes.MidnightBlue : Brushes.WhiteSmoke;
        window.Resources["ForegroundBrush"] = dark ? Brushes.Ivory : Brushes.DarkSlateGray;
        window.Resources["BorderBrush"] = dark ? Brushes.SlateGray : Brushes.Silver;
        window.Resources["SecondaryLabelBrush"] = dark ? Brushes.LightGray : Brushes.DimGray;
    }

    private static void CheckDiff(Window window, IDiffView view)
    {
        static DiffSideContent Json(string data)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(data);
            return new DiffSideContent("app.json", true, bytes.Length, () => new MemoryStream(bytes));
        }

        view.SetContent(new DiffViewContext("app.json", true,
            Json("""{"version":"classic","old":1,"theme":"solar"}"""),
            Json("""{"version":"modern","new":2,"theme":"solar"}"""),
            DiffSideRole.Old, DiffSideRole.New, Brushes.IndianRed, Brushes.ForestGreen), null);
        view.SetMode("keys");
        var root = Assert.IsType<Grid>(view.View);
        var ready = SpinWait.SpinUntil(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return root.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("classic") == true);
        }, TimeSpan.FromSeconds(10));
        Assert.True(ready, "Expected a parsed, rendered JSON comparison.");
        var cell = root.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.Contains("classic") == true);
        var border = root.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("pluginFrame"));
        foreach (bool dark in new[] { false, true, false })
        {
            Palette(window, dark);
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.Equal(window.Resources["BackgroundBrush"], root.Background);
            Assert.Equal(window.Resources["ForegroundBrush"], cell.Foreground);
            Assert.Equal(window.Resources["BorderBrush"], border.BorderBrush);
            Assert.All(root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("pluginNote")),
                label => Assert.Equal(window.Resources["SecondaryLabelBrush"], label.Foreground));
            string folder = Environment.GetEnvironmentVariable("FORKPLUS_PLUGIN_SCREENSHOTS");
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
                frame.Save(Path.Combine(folder, dark ? "structured-dark.png" : "structured-light.png"));
            }
        }
    }
}
