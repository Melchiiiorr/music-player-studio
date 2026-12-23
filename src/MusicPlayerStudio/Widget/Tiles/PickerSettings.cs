using MacroDeck.Ui.Config;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>The settings of the list a press opens, shared by the output and playlist widgets.</summary>
internal static class PickerSettings
{
	public static IReadOnlyList<UiElement> Inputs(TileOptions options, UiVisibleWhen? visibleWhen = null)
	{
		var when = visibleWhen is null ? default : UiValue.Of(visibleWhen);
		return
		[
			new UiWhen
			{
				Key = "pickerHeadingWhen",
				Condition = () => visibleWhen?.IsSatisfied() ?? true,
				Content = () => new UiHeading { Key = "pickerHeading", Text = Strings.Tiles.Config.PickerHeading() }
			},
			PlayerConfigSession.Percent(TileKeys.PickerSize, Strings.Tiles.Config.PickerSize(), options.PickerSize) with
			{
				Description = Strings.Tiles.Config.PickerSizeDescription(), VisibleWhen = when
			},
			PlayerConfigSession.Toggle(TileKeys.PickerTitle, Strings.Tiles.Config.PickerTitle(), options.PickerTitle) with { VisibleWhen = when },
			TileConfigSession.TextInput(TileKeys.CustomPickerTitle, Strings.Tiles.Config.CustomPickerTitle(), options.CustomPickerTitle)
				with { VisibleWhen = when },
			PlayerConfigSession.Toggle(TileKeys.PickerArrows, Strings.Tiles.Config.PickerArrows(), options.PickerArrows) with { VisibleWhen = when },
			PlayerConfigSession.Toggle(TileKeys.PickerClose, Strings.Tiles.Config.PickerClose(), options.PickerClose) with { VisibleWhen = when },
			PlayerConfigSession.Toggle(TileKeys.PickerAnimation, Strings.Tiles.Config.PickerAnimation(), options.PickerAnimation) with { VisibleWhen = when },
			new UiNumberInput
			{
				Key = TileKeys.PickerTimeout,
				Label = Strings.Tiles.Config.PickerTimeout(),
				Description = Strings.Tiles.Config.PickerTimeoutDescription(),
				Binding = Bind.To(new UiState<double>(options.PickerTimeout)),
				DefaultValue = 20,
				SupportsReset = true,
				Min = 3,
				Max = 120,
				Step = 1,
				ShowSlider = true,
				VisibleWhen = when
			}
		];
	}
}
