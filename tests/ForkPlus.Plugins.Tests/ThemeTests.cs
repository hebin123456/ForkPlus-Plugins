using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
        AppBuilder.Configure<Application>().UseSkia().WithInterFont()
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
                    if (assemblyName is "ForkPlus.Plugins.Image" or "ForkPlus.Plugins.Hex")
                        CheckBinary(window, view, assemblyName == "ForkPlus.Plugins.Image");
                    else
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
        window.Resources["BackgroundBrush"] = new SolidColorBrush(Color.Parse(dark ? "#192336" : "#FFFFFF"));
        window.Resources["TextBox.Selection.Foreground"] = Brushes.White;
        window.Resources["TextBox.Selection.Background"] = new SolidColorBrush(Color.Parse("#236BD2"));
        window.Resources["PanelBackgroundBrush"] = new SolidColorBrush(Color.Parse(dark ? "#131E31" : "#F2F6FC"));
        window.Resources["ForegroundBrush"] = new SolidColorBrush(Color.Parse(dark ? "#EAF1FF" : "#182742"));
        window.Resources["BorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#344763" : "#D9E4F5"));
        window.Resources["SecondaryLabelBrush"] = new SolidColorBrush(Color.Parse(dark ? "#ABBDD8" : "#526681"));
    }

    private static void CheckBinary(Window window, IDiffView view, bool image)
    {
        static byte[] Pixel(IBrush color)
        {
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(20, 20));
            using (var drawing = bitmap.CreateDrawingContext())
                drawing.FillRectangle(color, new Rect(0, 0, 20, 20));
            using var bytes = new MemoryStream();
            bitmap.Save(bytes, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return bytes.ToArray();
        }

        string path = image ? "test.png" : "sample.bin";
        byte[] before = image ? Pixel(Brushes.Salmon) : new byte[] { 0, 0, 15, 2 };
        byte[] after = image ? Pixel(Brushes.MediumSeaGreen) : new byte[] { 0, 1, 15, 2 };
        DiffSideContent Side(byte[] data) => new(path, true, data.Length, () => new MemoryStream(data));
        var context = new DiffViewContext(path, true, Side(before), Side(after),
            DiffSideRole.Old, DiffSideRole.New, Brushes.IndianRed, Brushes.ForestGreen,
            new MemoryStream(before), new MemoryStream(after));
        window.Width = 340;
        window.Height = 510;
        view.SetContent(context, null);
        var root = view.View;
        foreach (bool dark in new[] { false, true })
        {
            Palette(window, dark);
            view.ApplyLocalization();
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var markers = root.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "RoleMarker").ToList();
            Assert.Equal(2, markers.Count);
            Assert.Equal(Brushes.IndianRed, markers[0].BorderBrush);
            Assert.Equal(Brushes.ForestGreen, markers[1].BorderBrush);
            foreach (var marker in markers)
            {
                var title = Assert.IsType<TextBlock>(marker.Child);
                Assert.Equal(window.Resources["ForegroundBrush"], title.Foreground);
                Assert.Equal(title.Text, ToolTip.GetTip(title));
            }
        }

        var modes = root.GetVisualDescendants().OfType<RadioButton>().Where(b => b.Classes.Contains("binaryMode")).ToArray();
        Assert.Equal(image ? 4 : 2, modes.Length);
        foreach (var button in modes) CheckBounds(button);
        Assert.Single(modes, b => b.IsChecked == true);
        if (image)
        {
            view.SetMode("swipe");
            Assert.Equal("SwipeRadioButton", Assert.Single(modes, b => b.IsChecked == true).Name);
            view.SetMode("onion");
            Assert.Equal("OnionSkinRadioButton", Assert.Single(modes, b => b.IsChecked == true).Name);
        }
        view.SetMode("hex");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("HexRadioButton", Assert.Single(modes, b => b.IsChecked == true).Name);
        var options = root.GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.Equal(3, options.Count);
        foreach (var option in options) CheckBounds(option);
        view.SetMode("side");
        Assert.Equal("SideBySideRadioButton", Assert.Single(modes, b => b.IsChecked == true).Name);
        window.Width = 800;
        window.Height = 430;
        Palette(window, false);

        void CheckBounds(Control control)
        {
            var origin = control.TranslatePoint(default, root).Value;
            Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
            Assert.InRange(origin.X, 0, root.Bounds.Width - control.Bounds.Width + 1);
            Assert.InRange(origin.Y, 0, root.Bounds.Height - control.Bounds.Height + 1);
        }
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
            Assert.True(cell.Margin.Top >= 6);
            Assert.Equal(cell.Margin.Top, cell.Margin.Bottom);
            var titles = root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("pluginTitle")).ToArray();
            Assert.Equal(2, titles.Length);
            Assert.Equal(Brushes.IndianRed, ((Border)titles[0].Parent).BorderBrush);
            Assert.All(titles, title => Assert.Equal(window.Resources["PanelBackgroundBrush"], ((Border)title.Parent).Background));
            Assert.Equal(Brushes.ForestGreen, ((Border)titles[1].Parent).BorderBrush);
            Assert.All(titles, title =>
            {
                Assert.Equal(title.Text, ToolTip.GetTip(title));
                Assert.Equal(window.Resources["ForegroundBrush"], title.Foreground);
            });
            var active = Assert.Single(root.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("current"));
            Assert.Equal(window.Resources["TextBox.Selection.Background"], active.Background);
            Assert.Equal(window.Resources["ForegroundBrush"], cell.Foreground);
            Assert.Equal(window.Resources["BorderBrush"], border.BorderBrush);
            Assert.All(root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("pluginNote")),
                label => Assert.Equal(window.Resources["SecondaryLabelBrush"], label.Foreground));
            string folder = Environment.GetEnvironmentVariable("FORKPLUS_PLUGIN_SCREENSHOTS");
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
                frame.Save(Path.Combine(folder, dark ? "structured-dark.png" : "structured-light.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }

        view.SetMode("tree");
        window.Width = 340;
        Dispatcher.UIThread.RunJobs();
        var buttons = root.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("pluginMode")).ToArray();
        Assert.True(buttons.Length >= 2);
        Assert.Single(buttons, b => b.Classes.Contains("current"));
        var modes = Assert.IsType<WrapPanel>(buttons[0].Parent);
        Assert.Equal(Orientation.Horizontal, modes.Orientation);
        Assert.All(modes.Children.Where(x => x.IsVisible), child => Assert.True(child.Bounds.Right <= modes.Bounds.Width + 1));
        window.Width = 800;
    }
}
