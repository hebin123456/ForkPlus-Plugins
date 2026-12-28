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

		internal static void Install(Grid root, TextBlock left = null, TextBlock right = null, TextBlock status = null)
		{
			root.Classes.Add("pluginSurface");
			root.Bind(TextElement.ForegroundProperty, root.GetResourceObservable("ForegroundBrush"));
			root.Bind(Panel.BackgroundProperty, root.GetResourceObservable("BackgroundBrush"));
			root.Styles.Add(new Style(s => s.OfType<Border>().Class(Frame))
			{
				Setters =
				{
					new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrush")),
					new Setter(Border.CornerRadiusProperty, new CornerRadius(6))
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

			Title(left);
			Title(right);
			if (status != null)
			{
				status.Classes.Add(Note);
				status.Opacity = 1;
				status.TextWrapping = TextWrapping.Wrap;
				status.Margin = new Thickness(12, 2, 12, 8);
			}
		}

		private static void Title(TextBlock text)
		{
			if (text == null) return;
			text.Classes.Add("pluginTitle");
			text.FontWeight = FontWeight.SemiBold;
			text.MinHeight = 24;
			text.VerticalAlignment = VerticalAlignment.Center;
			text.TextTrimming = TextTrimming.CharacterEllipsis;
			text.TextWrapping = TextWrapping.NoWrap;
			ToolTip.SetShowDelay(text, 500);
			text.Bind(ToolTip.TipProperty, text.GetObservable(TextBlock.TextProperty));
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
