using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Widget.Tiles;

namespace MusicPlayerStudio.Widget.Output;

public static class OutputModes
{
	/// <summary>A press opens the list of outputs.</summary>
	public const string List = "list";

	/// <summary>A press moves the app to the next output of the chosen ones.</summary>
	public const string Cycle = "cycle";
}

/// <summary>The audio output widget's settings.</summary>
public sealed record OutputOptions
{
	public TileOptions Tile { get; init; } = TileOptions.Default;

	public string Mode { get; init; } = OutputModes.List;

	/// <summary>The outputs a press cycles through; empty cycles through all of them.</summary>
	public IReadOnlyList<string> CycleOutputs { get; init; } = [];

	/// <summary>The icon chosen for each output, by the output's key (<see cref="IconKey" />).</summary>
	public IReadOnlyDictionary<string, string> OutputIcons { get; init; } = new Dictionary<string, string>();

	/// <summary>The picture file chosen for each output, by the output's key (<see cref="PictureKey" />).</summary>
	public IReadOnlyDictionary<string, string> OutputPictures { get; init; } = new Dictionary<string, string>();

	/// <summary>The settings key holding an output's picture file.</summary>
	public static string PictureKey(string outputId)
	{
		return TileKeys.OutputPicturePrefix + TilePicker.KeyOf(outputId);
	}

	/// <summary>The picture file the user chose for an output, or <c>null</c>.</summary>
	public string? PictureFor(string outputId)
	{
		return OutputPictures.TryGetValue(PictureKey(outputId), out var path) && !string.IsNullOrWhiteSpace(path) ? path : null;
	}

	/// <summary>The settings key holding an output's icon.</summary>
	public static string IconKey(string outputId)
	{
		return TileKeys.OutputIconPrefix + TilePicker.KeyOf(outputId);
	}

	/// <summary>The icon the user chose for an output, or <c>null</c> for the automatic one.</summary>
	public string? IconFor(string outputId)
	{
		return OutputIcons.TryGetValue(IconKey(outputId), out var icon) && icon != TileIcons.Auto ? icon : null;
	}

	public static OutputOptions Parse(JsonElement data)
	{
		return new OutputOptions
		{
			Tile = TileOptions.Parse(data),
			Mode = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.OutputMode), [OutputModes.List, OutputModes.Cycle], OutputModes.List),
			CycleOutputs = ReadList(data, TileKeys.CycleOutputs),
			OutputIcons = ReadIcons(data),
			OutputPictures = ReadPictures(data)
		};
	}

	private static Dictionary<string, string> ReadPictures(JsonElement data)
	{
		var pictures = new Dictionary<string, string>(StringComparer.Ordinal);
		if (data.ValueKind != JsonValueKind.Object)
		{
			return pictures;
		}

		foreach (var property in data.EnumerateObject())
		{
			if (property.Name.StartsWith(TileKeys.OutputPicturePrefix, StringComparison.Ordinal)
				&& property.Value.ValueKind == JsonValueKind.String
				&& property.Value.GetString() is { Length: > 0 } path)
			{
				pictures[property.Name] = path;
			}
		}

		return pictures;
	}

	private static Dictionary<string, string> ReadIcons(JsonElement data)
	{
		var icons = new Dictionary<string, string>(StringComparer.Ordinal);
		if (data.ValueKind != JsonValueKind.Object)
		{
			return icons;
		}

		foreach (var property in data.EnumerateObject())
		{
			if (property.Name.StartsWith(TileKeys.OutputIconPrefix, StringComparison.Ordinal)
				&& property.Value.ValueKind == JsonValueKind.String
				&& property.Value.GetString() is { } icon
				&& TileIcons.Choices.Contains(icon))
			{
				icons[property.Name] = icon;
			}
		}

		return icons;
	}

	internal static List<string> ReadList(JsonElement data, string key)
	{
		var list = new List<string>();
		if (data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(key, out var stored)
			&& stored.ValueKind == JsonValueKind.Array)
		{
			foreach (var item in stored.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text && !list.Contains(text))
				{
					list.Add(text);
				}
			}
		}

		return list;
	}
}

public static class OutputWidgetType
{
	public const string LocalId = "audio-output";

	public const string QualifiedId = PlayerWidgetType.PluginId + "::" + LocalId;

	/// <summary>The dialog a press opens.</summary>
	public const string PickerViewId = "output-picker";

	/// <summary>The answer that sends the app back to the system default.</summary>
	public const string DefaultAnswer = "default";

	internal const string AppIdKey = "appId";
	internal const string AppNameKey = "appName";

	public static WidgetTypeDescriptor Descriptor { get; } = new(
		LocalId,
		Strings.Output.Name(),
		Strings.Output.Description(),
		DefaultData: BuildDefaultData(),
		DataSchema: TileOptions.Schema([TileKeys.OutputMode], [], [], [TileKeys.CycleOutputs]),
		HasConfiguration: true)
	{
		AppearanceProperties = [WidgetAppearanceProperty.BackgroundColor]
	};

	public static bool IsWidget(UiSurface surface)
	{
		return UiWidgetSurface.IsFor(surface, QualifiedId);
	}

	public static bool IsConfiguration(UiSurface surface)
	{
		return UiWidgetSurface.IsConfigurationFor(surface, QualifiedId);
	}

	internal static string BuildDefaultData()
	{
		var data = new JsonObject();
		TileOptions.AddDefaults(data);
		data[TileKeys.OutputMode] = OutputModes.List;
		data[TileKeys.CycleOutputs] = new JsonArray();
		return data.ToJsonString();
	}

	/// <summary>The settings only this widget has: what a press does.</summary>
	internal static IReadOnlyList<UiElement> ConfigSection(JsonElement data, IAudioRouting routing)
	{
		var options = OutputOptions.Parse(data);
		var mode = new UiState<string>(options.Mode);
		var outputs = new List<UiOption>();
		var seen = new HashSet<string>(StringComparer.Ordinal);
		foreach (var output in Outputs(routing))
		{
			if (seen.Add(output.Id))
			{
				outputs.Add(UiOption.Of(output.Id, output.Name));
			}
		}

		foreach (var stored in options.CycleOutputs.Where(seen.Add))
		{
			outputs.Add(UiOption.Of(stored, Strings.Output.Config.Missing()));
		}

		var iconInputs = new List<UiElement> { new UiHeading { Key = "outputIconsHeading", Text = Strings.Output.Config.IconsHeading() } };
		foreach (var output in Outputs(routing))
		{
			var key = OutputOptions.IconKey(output.Id);
			iconInputs.Add(new UiChoiceInput
			{
				Key = key,
				Label = UiText.Of(output.Name),
				Binding = Bind.To(new UiState<string>(options.OutputIcons.GetValueOrDefault(key, TileIcons.Auto))),
				DefaultValue = TileIcons.Auto,
				SupportsReset = true,
				Options = UiValue.Of<IReadOnlyList<UiOption>>(
					[.. TileIcons.Choices.Select(icon => UiOption.Of(icon, TileIcons.Label(icon)))])
			});
			var pictureKey = OutputOptions.PictureKey(output.Id);
			iconInputs.Add(new UiImageInput
			{
				Key = pictureKey,
				Label = Strings.Output.Config.PictureLabel(output.Name),
				Description = Strings.Tiles.Config.IconFileDescription(),
				Binding = Bind.To(new UiState<string>(options.OutputPictures.GetValueOrDefault(pictureKey, string.Empty))),
				DefaultValue = string.Empty,
				SupportsReset = true,
				FileExtensions = UiValue.Of<IReadOnlyList<string>>(["png", "jpg", "jpeg", "gif", "webp"])
			});
		}

		return
		[
			.. iconInputs,
			new UiHeading { Key = "pressHeading", Text = Strings.Output.Config.Heading() },
			new UiChoiceInput
			{
				Key = TileKeys.OutputMode,
				Label = Strings.Output.Config.Mode(),
				Binding = Bind.To(mode),
				DefaultValue = OutputModes.List,
				Segmented = true,
				Options = UiValue.Of<IReadOnlyList<UiOption>>([
					UiOption.Of(OutputModes.List, Strings.Output.Config.ModeList()),
					UiOption.Of(OutputModes.Cycle, Strings.Output.Config.ModeCycle())
				])
			},
			.. PickerSettings.Inputs(options.Tile, new UiVisibleWhen
			{
				ParameterName = TileKeys.OutputMode,
				Values = [OutputModes.List],
				SiblingValue = () => mode.Value
			}),
			new UiMultiSelectInput
			{
				Key = TileKeys.CycleOutputs,
				Label = Strings.Output.Config.Cycle(),
				Description = Strings.Output.Config.CycleDescription(),
				Placeholder = Strings.Output.Config.CyclePlaceholder(),
				Binding = Bind.To(new UiState<IReadOnlyList<string>>(options.CycleOutputs)),
				DefaultValue = UiValue.Of<IReadOnlyList<string>>([]),
				SupportsReset = true,
				Options = UiValue.Of<IReadOnlyList<UiOption>>(outputs),
				VisibleWhen = new UiVisibleWhen
				{
					ParameterName = TileKeys.OutputMode,
					Values = [OutputModes.Cycle],
					SiblingValue = () => mode.Value
				}
			}
		];
	}

	internal static IReadOnlyList<AudioOutput> Outputs(IAudioRouting routing)
	{
		try
		{
			return routing.Status == AudioRoutingStatus.Unsupported ? [] : routing.GetOutputs();
		}
		catch (Exception)
		{
			return [];
		}
	}
}
