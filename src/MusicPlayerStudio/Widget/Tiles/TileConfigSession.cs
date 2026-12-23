using System.Text.Json;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Media;
using Serilog;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>
/// The settings of a small widget: which apps it follows, what is particular to the widget, then the sizes and
/// colours every tile shares. The app list follows the media source while the editor is open.
/// </summary>
public sealed class TileConfigSession : LiveSession
{
	private readonly IMediaSessionSource _source;
	private readonly UiState<IReadOnlyList<UiOption>> _apps;
	private readonly IReadOnlyList<string> _storedApps;

	public TileConfigSession(
		UiSurface surface,
		IMediaSessionSource source,
		Func<JsonElement, IReadOnlyList<UiElement>> specific,
		ILogger logger,
		TileConfigParts parts = TileConfigParts.All)
		: base(logger)
	{
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(specific);

		_source = source;
		var data = UiWidgetSurface.Data(surface);
		_storedApps = TileOptions.Parse(data).Filter.Apps;
		_apps = new UiState<IReadOnlyList<UiOption>>(PlayerConfigSession.AppOptions(_source, _storedApps));
		Attach(new UiView(surface, Build(data, _apps, specific(data), parts)));

		_source.Changed += OnSourceChanged;
		_source.EnsureStarted();
	}

	internal static UiElement Build(
		JsonElement data,
		UiState<IReadOnlyList<UiOption>> appOptions,
		IReadOnlyList<UiElement> specific,
		TileConfigParts parts = TileConfigParts.All)
	{
		var options = TileOptions.Parse(data);
		var apps = new UiState<IReadOnlyList<string>>(options.Filter.Apps);
		var showIcon = new UiState<bool>(options.ShowIcon);
		var iconShown = new UiVisibleWhen
		{
			ParameterName = TileKeys.ShowIcon,
			Values = ["true"],
			SiblingValue = () => showIcon.Value ? "true" : "false"
		};

		var children = new List<UiElement>
		{
			new UiHeading { Key = "sourceHeading", Text = Strings.Config.Source.Heading() },
			PlayerConfigSession.AppsInput(apps, appOptions),
			new UiBooleanInput
			{
				Key = WidgetKeys.FallbackToPlaying,
				Label = Strings.Config.FallbackToPlaying.Label(),
				Binding = Bind.To(new UiState<bool>(options.Filter.FallbackToPlaying))
			}
		};

		children.AddRange(specific);

		if (parts.HasFlag(TileConfigParts.Text))
		{
			children.Add(new UiHeading { Key = "textHeading", Text = Strings.Config.Text.Heading() });
			children.Add(PlayerConfigSession.Toggle(WidgetKeys.ShowAppName, Strings.Config.ShowAppName.Label(), options.ShowAppName));
			children.Add(PlayerConfigSession.Percent(WidgetKeys.TitleSize, Strings.Tiles.Config.MainSize(), options.TitleSize));
			children.Add(PlayerConfigSession.Percent(TileKeys.SubtitleSize, Strings.Tiles.Config.SecondSize(), options.SubtitleSize));
			children.Add(TextInput(TileKeys.CustomTitle, Strings.Tiles.Config.CustomTitle(), options.CustomTitle));
			children.Add(TextInput(TileKeys.CustomSubtitle, Strings.Tiles.Config.CustomSubtitle(), options.CustomSubtitle));
		}

		if (parts.HasFlag(TileConfigParts.Icon))
		{
			children.Add(new UiBooleanInput
			{
				Key = TileKeys.ShowIcon,
				Label = Strings.Tiles.Config.ShowIcon(),
				Binding = Bind.To(showIcon)
			});
			children.Add(PlayerConfigSession.Percent(TileKeys.IconSize, Strings.Tiles.Config.IconSize(), options.IconSize)
				with { VisibleWhen = iconShown });
			children.Add(new UiChoiceInput
			{
				Key = TileKeys.Icon,
				Label = Strings.Tiles.Config.Icon(),
				Binding = Bind.To(new UiState<string>(options.Icon)),
				DefaultValue = TileIcons.Auto,
				SupportsReset = true,
				Options = UiValue.Of<IReadOnlyList<UiOption>>(
					[.. TileIcons.Choices.Select(icon => UiOption.Of(icon, TileIcons.Label(icon)))]),
				VisibleWhen = iconShown
			});
			children.Add(PlayerConfigSession.Color(TileKeys.IconColor, Strings.Tiles.Config.IconColor(), options.IconColor)
				with { VisibleWhen = iconShown });
			children.Add(new UiImageInput
			{
				Key = TileKeys.IconFile,
				Label = Strings.Tiles.Config.IconFile(),
				Description = Strings.Tiles.Config.IconFileDescription(),
				Binding = Bind.To(new UiState<string>(options.IconFile ?? string.Empty)),
				DefaultValue = string.Empty,
				SupportsReset = true,
				FileExtensions = UiValue.Of<IReadOnlyList<string>>(["png", "jpg", "jpeg", "gif", "webp"]),
				VisibleWhen = iconShown
			});
		}

		children.Add(new UiHeading { Key = "colorsHeading", Text = Strings.Config.Colors.Heading() });
		children.Add(PlayerConfigSession.Color(WidgetKeys.AccentColor, Strings.Tiles.Config.Accent(), options.AccentColor));
		children.Add(PlayerConfigSession.Color(WidgetKeys.TextColor, Strings.Config.TextColor.Label(), options.TextColor));
		children.Add(UiWidgetAppearance.Section(data,
			UiWidgetAppearanceFields.BackgroundColor
			| UiWidgetAppearanceFields.TransparentBackground
			| UiWidgetAppearanceFields.ColorVariables
			| UiWidgetAppearanceFields.Border));

		return new UiWidgetConfiguration
		{
			Key = "root",
			Properties = new UiWidgetProperties { Key = "properties", Children = children }
		};
	}

	internal static UiStringInput TextInput(string key, MacroDeck.Localization.LocalizedString label, string? value)
	{
		return new UiStringInput
		{
			Key = key,
			Label = label,
			Description = Strings.Tiles.Config.CustomTextDescription("{app}", "{track}", "{artist}", "{output}"),
			Placeholder = Strings.Tiles.Config.Automatic(),
			Binding = Bind.To(new UiState<string>(value ?? string.Empty)),
			DefaultValue = string.Empty,
			SupportsReset = true
		};
	}

	protected override void OnDisposing()
	{
		_source.Changed -= OnSourceChanged;
	}

	private void OnSourceChanged(object? sender, EventArgs args)
	{
		var next = PlayerConfigSession.AppOptions(_source, _storedApps);
		Update(() =>
		{
			if (!next.Select(option => option.Value)
				.SequenceEqual(_apps.Peek().Select(option => option.Value), StringComparer.Ordinal))
			{
				_apps.Set(next);
			}
		});
	}
}

[Flags]
public enum TileConfigParts
{
	None = 0,
	Text = 1,
	Icon = 2,
	All = Text | Icon
}
