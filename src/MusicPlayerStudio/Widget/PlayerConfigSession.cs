using System.Text.Json;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Patches;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MusicPlayerStudio.Media;

namespace MusicPlayerStudio.Widget;

/// <summary>
/// The widget's settings. The app list follows the media source while the editor is open, so an app started
/// after the editor opened appears without reopening it. Nothing here saves anything: Macro Deck collects the
/// edits and stores them on save.
/// </summary>
public sealed class PlayerConfigSession : IUiSession
{
	private readonly IMediaSessionSource _source;
	private readonly UiView _view;
	private readonly UiState<IReadOnlyList<UiOption>> _apps;
	private readonly Lock _sync = new();
	private readonly IReadOnlyList<string> _storedApps;
	private bool _disposed;

	public PlayerConfigSession(UiSurface surface, IMediaSessionSource source)
	{
		ArgumentNullException.ThrowIfNull(surface);

		_source = source;
		var data = MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface);
		_storedApps = WidgetOptions.Parse(data).Apps;
		_apps = new UiState<IReadOnlyList<UiOption>>(AppOptions());
		_view = new UiView(surface, Build(data, _apps));
		_view.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
		_view.HandlerFaulted += (_, fault)
			=> Faulted?.Invoke(this, new UiSessionFaultedEventArgs(fault.Exception.Message, fault.Exception));

		_source.Changed += OnSourceChanged;
		_source.EnsureStarted();
	}

	/// <summary>The session's view, for tests that render it headlessly.</summary>
	internal UiView View => _view;

	public event EventHandler? Changed;

	public event EventHandler<UiSessionFaultedEventArgs>? Faulted;

	public UiTree BuildTree()
	{
		return _view.Tree;
	}

	public IReadOnlyList<UiPatch> DrainPatches()
	{
		return _view.DrainPatches();
	}

	public void Dispatch(UiEvent uiEvent)
	{
		lock (_sync)
		{
			_view.Dispatch(uiEvent);
		}
	}

	public ValueTask DisposeAsync()
	{
		_source.Changed -= OnSourceChanged;
		lock (_sync)
		{
			_disposed = true;
		}

		_view.Dispose();
		return ValueTask.CompletedTask;
	}

	internal static UiElement Build(JsonElement data, UiState<IReadOnlyList<UiOption>> appOptions)
	{
		var options = WidgetOptions.Parse(data);

		var apps = new UiState<IReadOnlyList<string>>(options.Apps);
		var fallback = new UiState<bool>(options.FallbackToPlaying);
		var layout = new UiState<string>(options.Layout);
		var align = new UiState<string>(options.Align);
		var showControls = new UiState<bool>(options.ShowControls);
		var flows = new UiState<JsonElement>(data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(WidgetKeys.Flows, out var stored)
			&& stored.ValueKind == JsonValueKind.Array
				? stored.Clone()
				: JsonSerializer.SerializeToElement(Array.Empty<object>()));

		var hasCover = new UiVisibleWhen
		{
			ParameterName = WidgetKeys.Layout,
			Values = [PlayerLayouts.Auto, PlayerLayouts.CoverLeft, PlayerLayouts.CoverTop],
			SiblingValue = () => layout.Value
		};
		var controlsShown = new UiVisibleWhen
		{
			ParameterName = WidgetKeys.ShowControls,
			Values = ["true"],
			SiblingValue = () => showControls.Value ? "true" : "false"
		};

		return new UiWidgetConfiguration
		{
			Key = "root",
			Properties = new UiWidgetProperties
			{
				Key = "properties",
				Children =
				[
					new UiHeading { Key = "sourceHeading", Text = Strings.Config.Source.Heading() },
					AppsInput(apps, appOptions),
					new UiBooleanInput
					{
						Key = WidgetKeys.FallbackToPlaying,
						Label = Strings.Config.FallbackToPlaying.Label(),
						Binding = Bind.To(fallback)
					},
					new UiHeading { Key = "layoutHeading", Text = Strings.Config.Layout.Heading() },
					new UiChoiceInput
					{
						Key = WidgetKeys.Layout,
						Label = Strings.Config.Layout.Label(),
						Description = Strings.Config.Layout.Description(),
						Binding = Bind.To(layout),
						DefaultValue = PlayerLayouts.Auto,
						SupportsReset = true,
						Options = UiValue.Of<IReadOnlyList<UiOption>>([
							UiOption.Of(PlayerLayouts.Auto, Strings.Config.Layout.Auto()),
							UiOption.Of(PlayerLayouts.CoverLeft, Strings.Config.Layout.CoverLeft()),
							UiOption.Of(PlayerLayouts.CoverTop, Strings.Config.Layout.CoverTop()),
							UiOption.Of(PlayerLayouts.CoverBackground, Strings.Config.Layout.CoverBackground()),
							UiOption.Of(PlayerLayouts.TextOnly, Strings.Config.Layout.TextOnly())
						])
					},
					new UiChoiceInput
					{
						Key = WidgetKeys.Align,
						Label = Strings.Config.Align.Label(),
						Binding = Bind.To(align),
						DefaultValue = TextAlignments.Auto,
						Segmented = true,
						Options = UiValue.Of<IReadOnlyList<UiOption>>([
							UiOption.Of(TextAlignments.Auto, Strings.Config.Align.Auto()),
							UiOption.Of(TextAlignments.Start, Strings.Config.Align.Start()),
							UiOption.Of(TextAlignments.Center, Strings.Config.Align.Center()),
							UiOption.Of(TextAlignments.End, Strings.Config.Align.End())
						])
					},
					Percent(WidgetKeys.CoverSize, Strings.Config.CoverSize.Label(), options.CoverSize, 100, 20, 100)
						with { VisibleWhen = hasCover },
					Percent(WidgetKeys.CoverRadius, Strings.Config.CoverRadius.Label(), options.CoverRadius, 12, 0, 50)
						with { VisibleWhen = hasCover },

					new UiHeading { Key = "elementsHeading", Text = Strings.Config.Elements.Heading() },
					Toggle(WidgetKeys.ShowTitle, Strings.Config.ShowTitle.Label(), options.ShowTitle),
					Toggle(WidgetKeys.ShowArtist, Strings.Config.ShowArtist.Label(), options.ShowArtist),
					Toggle(WidgetKeys.ShowAlbum, Strings.Config.ShowAlbum.Label(), options.ShowAlbum),
					Toggle(WidgetKeys.ShowAppName, Strings.Config.ShowAppName.Label(), options.ShowAppName),
					Toggle(WidgetKeys.ShowTimeline, Strings.Config.ShowTimeline.Label(), options.ShowTimeline),
					Toggle(WidgetKeys.ShowTimes, Strings.Config.ShowTimes.Label(), options.ShowTimes),
					new UiBooleanInput
					{
						Key = WidgetKeys.ShowControls,
						Label = Strings.Config.ShowControls.Label(),
						Binding = Bind.To(showControls)
					},
					Percent(WidgetKeys.ControlsSize, Strings.Config.ControlsSize.Label(), options.ControlsSize)
						with { VisibleWhen = controlsShown },

					new UiHeading { Key = "textHeading", Text = Strings.Config.Text.Heading() },
					Percent(WidgetKeys.TitleSize, Strings.Config.TitleSize.Label(), options.TitleSize),
					Percent(WidgetKeys.ArtistSize, Strings.Config.ArtistSize.Label(), options.ArtistSize),
					Percent(WidgetKeys.AlbumSize, Strings.Config.AlbumSize.Label(), options.AlbumSize),
					Percent(WidgetKeys.AppNameSize, Strings.Config.AppNameSize.Label(), options.AppNameSize),
					Percent(WidgetKeys.TimeSize, Strings.Config.TimeSize.Label(), options.TimeSize),
					Lines(WidgetKeys.TitleLines, Strings.Config.TitleLines.Label(), options.TitleLines),
					Lines(WidgetKeys.ArtistLines, Strings.Config.ArtistLines.Label(), options.ArtistLines),
					new UiChoiceInput
					{
						Key = WidgetKeys.TitleWeight,
						Label = Strings.Config.TitleWeight.Label(),
						Binding = Bind.To(new UiState<string>(options.TitleWeight)),
						DefaultValue = TitleWeights.Bold,
						Options = UiValue.Of<IReadOnlyList<UiOption>>([
							UiOption.Of(TitleWeights.Regular, Strings.Config.TitleWeight.Regular()),
							UiOption.Of(TitleWeights.Medium, Strings.Config.TitleWeight.Medium()),
							UiOption.Of(TitleWeights.SemiBold, Strings.Config.TitleWeight.SemiBold()),
							UiOption.Of(TitleWeights.Bold, Strings.Config.TitleWeight.Bold())
						])
					},
					FontPicker(WidgetKeys.TitleFont, Strings.Config.TitleFont.Label(), options.TitleFont),
					FontPicker(WidgetKeys.TextFont, Strings.Config.TextFont.Label(), options.TextFont),
					new UiBooleanInput
					{
						Key = WidgetKeys.AutoShrink,
						Label = Strings.Config.AutoShrink.Label(),
						Description = Strings.Config.AutoShrink.Description(),
						Binding = Bind.To(new UiState<bool>(options.AutoShrink))
					},

					new UiHeading { Key = "colorsHeading", Text = Strings.Config.Colors.Heading() },
					new UiProse { Key = "colorsHint", Text = Strings.Config.Colors.Description() },
					Color(WidgetKeys.TitleColor, Strings.Config.TitleColor.Label(), options.TitleColor),
					Color(WidgetKeys.TextColor, Strings.Config.TextColor.Label(), options.TextColor),
					Color(WidgetKeys.AccentColor, Strings.Config.AccentColor.Label(), options.AccentColor),
					Color(WidgetKeys.ControlsColor, Strings.Config.ControlsColor.Label(), options.ControlsColor),
					new UiBooleanInput
					{
						Key = WidgetKeys.BackgroundFromCover,
						Label = Strings.Config.BackgroundFromCover.Label(),
						Description = Strings.Config.BackgroundFromCover.Description(),
						Binding = Bind.To(new UiState<bool>(options.BackgroundFromCover))
					},
					Toggle(WidgetKeys.DimWhenPaused, Strings.Config.DimWhenPaused.Label(), options.DimWhenPaused),

					UiWidgetAppearance.Section(data,
						UiWidgetAppearanceFields.BackgroundColor
						| UiWidgetAppearanceFields.TransparentBackground
						| UiWidgetAppearanceFields.ColorVariables
						| UiWidgetAppearanceFields.Border)
				]
			},
			Editor = new UiWidgetEditor
			{
				Key = "editor",
				Children = [new UiActionsListEditor { Key = WidgetKeys.Flows, Binding = Bind.To(flows), CanRun = true }]
			}
		};
	}

	internal static UiNumberInput Percent(string key, MacroDeck.Localization.LocalizedString label, double value,
		double defaultValue = 100, double min = WidgetOptions.MinPercent, double max = WidgetOptions.MaxPercent)
	{
		return new UiNumberInput
		{
			Key = key,
			Label = label,
			Binding = Bind.To(new UiState<double>(value)),
			DefaultValue = defaultValue,
			SupportsReset = true,
			Min = min,
			Max = max,
			Step = 5,
			ShowSlider = true
		};
	}

	private static UiNumberInput Lines(string key, MacroDeck.Localization.LocalizedString label, int value)
	{
		return new UiNumberInput
		{
			Key = key,
			Label = label,
			Binding = Bind.To(new UiState<double>(value)),
			DefaultValue = 1,
			Min = 1,
			Max = 3,
			Step = 1,
			Options = UiValue.Of<IReadOnlyList<UiOption>>([UiOption.Of("1"), UiOption.Of("2"), UiOption.Of("3")])
		};
	}

	internal static UiBooleanInput Toggle(string key, MacroDeck.Localization.LocalizedString label, bool value)
	{
		return new UiBooleanInput { Key = key, Label = label, Binding = Bind.To(new UiState<bool>(value)) };
	}

	internal static UiColorInput Color(string key, MacroDeck.Localization.LocalizedString label, string? value)
	{
		return new UiColorInput
		{
			Key = key,
			Label = label,
			Binding = Bind.To(new UiState<string>(value ?? string.Empty)),
			DefaultValue = string.Empty,
			SupportsReset = true
		};
	}

	private static UiDynamicChoiceInput FontPicker(string key, MacroDeck.Localization.LocalizedString label, string? value)
	{
		return new UiDynamicChoiceInput
		{
			Key = key,
			Label = label,
			Placeholder = Strings.Config.Font.Default(),
			Binding = Bind.To(new UiState<string>(value ?? string.Empty)),
			DefaultValue = string.Empty,
			SupportsReset = true,
			OptionsSourceId = UiWidgetAppearanceKeys.FontsOptionsSource,
			DynamicOptions = true
		};
	}

	/// <summary>The apps a widget follows, shared by every widget type of the plugin.</summary>
	internal static UiMultiSelectInput AppsInput(
		UiState<IReadOnlyList<string>> apps,
		UiState<IReadOnlyList<UiOption>> appOptions)
	{
		return new UiMultiSelectInput
		{
			Key = WidgetKeys.Apps,
			Label = Strings.Config.App.Label(),
			Description = Strings.Config.App.Description(),
			Placeholder = Strings.Config.App.Placeholder(),
			Binding = Bind.To(apps),
			DefaultValue = UiValue.Of<IReadOnlyList<string>>([]),
			SupportsReset = true,
			Options = UiValue.From(() => appOptions.Value)
		};
	}

	/// <summary>Every app with a media session now, then the chosen ones that are closed.</summary>
	internal static List<UiOption> AppOptions(IMediaSessionSource source, IReadOnlyList<string> stored)
	{
		var options = new List<UiOption>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var session in source.Sessions)
		{
			if (seen.Add(session.AppId))
			{
				options.Add(UiOption.Of(session.AppId, session.AppName));
			}
		}

		foreach (var app in stored)
		{
			if (seen.Add(app))
			{
				options.Add(UiOption.Of(app, Strings.Config.App.NotRunning(AppNames.FromAppId(app))));
			}
		}

		return options;
	}

	private List<UiOption> AppOptions()
	{
		return AppOptions(_source, _storedApps);
	}

	private void OnSourceChanged(object? sender, EventArgs args)
	{
		lock (_sync)
		{
			if (_disposed)
			{
				return;
			}

			var next = AppOptions();
			if (next.Select(option => option.Value).SequenceEqual(_apps.Peek().Select(option => option.Value), StringComparer.Ordinal))
			{
				return;
			}

			using (_view.Batch())
			{
				_apps.Set(next);
			}
		}
	}
}
