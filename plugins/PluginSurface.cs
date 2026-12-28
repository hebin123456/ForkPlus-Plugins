using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;

namespace ForkPlus.Plugins
{
	/// <summary>
	/// Shared source, not a new runtime dependency. These selectors stay on the
	/// view, so unloading a plugin never leaves global styles or event handlers.
	/// </summary>
	internal static class PluginSurface
	{
		internal const string Frame = "pluginFrame";
		internal const string Divider = "pluginDivider";
		internal const string Note = "pluginNote";

		// Chart marks stay independent from the foreground used for table text.
		internal static readonly IBrush Added = new SolidColorBrush(Color.Parse("#2E9E5B"));
		internal static readonly IBrush Removed = new SolidColorBrush(Color.Parse("#C0392B"));
		internal static readonly IBrush Modified = new SolidColorBrush(Color.Parse("#B05A00"));

		internal static void Install(Grid root, TextBlock status = null)
		{
			root.Classes.Add("pluginSurface");
			root.Bind(TextElement.ForegroundProperty, root.GetResourceObservable("ForegroundBrush"));
			root.Bind(Panel.BackgroundProperty, root.GetResourceObservable("BackgroundBrush"));
			root.Styles.Add(new Style(s => s.OfType<Border>().Class(Frame))
			{
				Setters =
				{
					new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrush")),
					new Setter(Border.CornerRadiusProperty, new CornerRadius(10)),
					new Setter(Border.ClipToBoundsProperty, true)
				}
			});
			root.Styles.Add(new Style(s => s.OfType<Border>().Class(Divider))
			{
				Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BorderBrush")) }
			});
			root.Styles.Add(new Style(s => s.OfType<TextBlock>().Class(Note))
			{
				Setters = { new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryLabelBrush")) }
			});

			root.Styles.Add(new Style(s => s.OfType<Border>().Class("pluginTitleFrame"))
			{
				Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("PanelBackgroundBrush")) }
			});
			root.Styles.Add(new Style(s => s.OfType<Button>().Class("pluginMode"))
			{
				Setters =
				{
					new Setter(Button.BackgroundProperty, new DynamicResourceExtension("PanelBackgroundBrush")),
					new Setter(Button.ForegroundProperty, new DynamicResourceExtension("ForegroundBrush")),
					new Setter(Button.BorderBrushProperty, new DynamicResourceExtension("BorderBrush"))
				}
			});
			root.Styles.Add(new Style(s => s.OfType<Button>().Class("pluginMode").Class("current"))
			{
				Setters =
				{
					new Setter(Button.BackgroundProperty, new DynamicResourceExtension("TextBox.Selection.Background")),
					new Setter(Button.ForegroundProperty, new DynamicResourceExtension("TextBox.Selection.Foreground")),
					new Setter(Button.BorderBrushProperty, new DynamicResourceExtension("TextBox.Selection.Background"))
				}
			});
			if (status != null)
			{
				status.Classes.Add(Note);
				status.Opacity = 1;
				status.TextWrapping = TextWrapping.Wrap;
				status.Margin = new Thickness(16, 2, 16, 12);
			}
		}

		internal static Grid Header(TextBlock left, TextBlock right)
		{
			var row = new Grid
			{
				ColumnDefinitions = new ColumnDefinitions("*,*"),
				ColumnSpacing = 12,
				Margin = new Thickness(14, 12, 14, 8)
			};
			var second = Title(right);
			Grid.SetColumn(second, 1);
			row.Children.Add(Title(left));
			row.Children.Add(second);
			return row;
		}

		private static Border Title(TextBlock text)
		{
			text.Classes.Add("pluginTitle");
			text.FontWeight = FontWeight.SemiBold;
			text.FontSize = 13;
			text.VerticalAlignment = VerticalAlignment.Center;
			text.TextTrimming = TextTrimming.CharacterEllipsis;
			text.TextWrapping = TextWrapping.NoWrap;
			text.Bind(ToolTip.TipProperty, text.GetObservable(TextBlock.TextProperty));
			return new Border
			{
				Classes = { "pluginTitleFrame" },
				Padding = new Thickness(12, 5),
				BorderThickness = new Thickness(3, 0, 0, 0),
				CornerRadius = new CornerRadius(7),
				MinHeight = 36,
				Child = text
			};
		}

		// A side color chosen for a graph marker may not be readable as text.
		internal static void SetTitleAccent(TextBlock text, IBrush accent)
		{
			if (text.Parent is Border title)
				title.BorderBrush = accent;
		}

		internal static WrapPanel Modes(bool embedded = false) => new WrapPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = embedded ? default : new Thickness(14, 0, 8, 6)
		};

		internal static void SetMode(Button button, bool active)
		{
			button.Classes.Set("pluginMode", true);
			button.Classes.Set("current", active);
			button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
			button.MinHeight = 32;
			button.FontSize = 13;
			button.VerticalContentAlignment = VerticalAlignment.Center;
			button.CornerRadius = new CornerRadius(8);
			button.Padding = new Thickness(13, 4);
			button.Margin = new Thickness(0, 0, 6, 5);
		}

		// Let the host supply its interface typeface. Only paths and literal
		// values use a monospace family.
		internal static TextBlock TableCell(string text, bool header, FontFamily mono, IBrush ink, bool wrap)
		{
			var cell = new TextBlock
			{
				Text = text ?? string.Empty,
				FontSize = header ? 12 : 13,
				Margin = new Thickness(11, 8),
				VerticalAlignment = VerticalAlignment.Center,
				TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
				FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal
			};
			if (mono != null && !header) cell.FontFamily = mono;
			if (header) cell.Classes.Add(Note);
			StyleCell(cell, ink);
			return cell;
		}

		// Regular cells inherit the foreground, including custom palettes. Only
		// annotated cells need a theme role. Avoid a resource listener per cell.
		internal static void StyleCell(TextBlock cell, IBrush brush)
		{
			if (brush == null) return;
			if (brush == Brushes.Gray)
				cell.Classes.Add(Note);
			else if (brush == Added || brush == Removed || brush == Modified)
			{
				cell.FontWeight = FontWeight.SemiBold;
				cell.Classes.Add(brush == Added ? "pluginAdded" : brush == Removed ? "pluginRemoved" : "pluginModified");
			}
			else
				cell.Foreground = brush;
		}
	}
}
