using System.Globalization;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Widget.Tiles;

namespace MusicPlayerStudio.Widget.Volume;

/// <summary>What the volume widget draws.</summary>
public sealed record VolumeState
{
	public TileText Title { get; init; } = TileText.None;

	/// <summary>Why there is no slider, shown in its place.</summary>
	public TileText Message { get; init; } = TileText.None;

	/// <summary>The in-app volume, 0 to 1; <c>null</c> while it cannot be controlled.</summary>
	public double? Level { get; init; }

	public string Accent { get; init; } = TileColors.Neutral;

	public bool Inactive { get; init; }

	/// <summary>Where the slider acts, which picks the icon: the mixer's sliders or a speaker for the app's own.</summary>
	public Accounts.VolumeSource Source { get; init; }

	public bool HasSlider => Level is not null;

	public static VolumeState Initial { get; } = new() { Title = new TileText(TileTexts.Starting), Inactive = true };
}

/// <summary>
/// A header with the app and its volume over a slider, or, on a tall tile, a vertical slider between the
/// percentage and the icon. Without a volume to control, the slider gives way to the reason.
/// </summary>
public static class VolumeView
{
	private const double TitleBase = 0.1;
	private const double PercentBase = 0.09;

	public static UiElement Build(
		UiState<VolumeState> state,
		VolumeOptions options,
		Func<TileText, UiText> localize,
		IReadOnlyList<UiEventHandler> sliderEvents,
		int cornerRadius = UiWidgetSafeArea.DefaultCornerRadius,
		UiState<MacroDeck.Ui.Model.Resources.UiResource?>? customIcon = null)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(options);

		var context = new Context(state, options, localize, sliderEvents, UiWidgetSafeArea.For(cornerRadius), customIcon);
		var background = options.Tile.BackgroundColor ?? TileColors.Background;
		UiElement content = options.Orientation switch
		{
			VolumeOrientations.Horizontal => Horizontal(context, "horizontal"),
			VolumeOrientations.Vertical => Vertical(context, "vertical"),
			_ => new UiResponsive
			{
				Key = "layout",
				Default = Horizontal(context, "horizontal"),
				Variants = [new UiResponsiveVariant { MaxAspect = 0.75, Content = Vertical(context, "vertical") }]
			}
		};

		return new UiModifier
		{
			Key = "volume",
			Background = UiBackgroundValue.From(() => UiBackground.Solid(ColorMath.ToHex(background))),
			Child = content
		};
	}

	internal static string Percent(double level)
	{
		return Math.Round(level * 100).ToString(CultureInfo.InvariantCulture) + " %";
	}

	private static UiStack Horizontal(Context context, string key)
	{
		var state = context.State;
		var options = context.Options;
		var titleSize = TitleBase * options.Tile.TitleSize / 100.0;
		var iconSize = 0.11 * options.Tile.IconSize / 100.0;

		var header = new List<UiElement>();
		if (options.Tile.ShowIcon)
		{
			header.Add(Icon(context, iconSize));
		}

		header.Add(new UiTextRun
		{
			Key = "title",
			Fill = true,
			Text = UiText.Optional(() => context.Localize(state.Value.Title)),
			Size = UiLength.OfBasis(titleSize),
			MaxLines = 1,
			Weight = UiComponentTextWeights.SemiBold,
			Color = UiValue.From(() => context.Ink(0.95))
		});

		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Justify = UiComponentJustify.Center,
			Padding = context.SafeArea,
			Gap = UiLength.OfBasis(0.08),
			Children =
			[
				new UiStack
				{
					Key = "header",
					Direction = UiComponentDirections.Horizontal,
					Align = UiComponentAlignments.Center,
					Gap = UiLength.OfBasis(0.035),
					Children = header
				},
				Body(context, vertical: false)
			]
		};
	}

	private static UiStack Vertical(Context context, string key)
	{
		var state = context.State;
		var options = context.Options;
		var percentSize = PercentBase * 1.1 * options.Tile.SubtitleSize / 100.0;
		var children = new List<UiElement>();
		if (options.ShowPercent)
		{
			children.Add(new UiTextRun
			{
				Key = "percent",
				Text = UiText.From(() => state.Value.HasSlider ? Percent(state.Value.Level ?? 0) : "–"),
				Size = UiLength.OfBasis(percentSize),
				Digits = 5,
				Weight = UiComponentTextWeights.SemiBold,
				Align = UiComponentAlignments.Center,
				Color = UiValue.From(() => context.Ink(0.9))
			});
		}

		children.Add(Body(context, vertical: true));
		if (options.Tile.ShowIcon)
		{
			children.Add(Icon(context, 0.16 * options.Tile.IconSize / 100.0));
		}

		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Align = UiComponentAlignments.Center,
			Padding = context.SafeArea,
			Gap = UiLength.OfBasis(0.06),
			Children = children
		};
	}

	/// <summary>The slider, or the reason there is none. Beside a horizontal slider sits the percentage, in a box of
	/// fixed width: a box sized by its text would push past the tile's edge wherever the client's font runs wider
	/// (a tablet's WebView), and the slider takes whatever is left.</summary>
	private static UiStack Body(Context context, bool vertical)
	{
		var state = context.State;
		var options = context.Options;
		var messageSize = 0.085 * options.Tile.SubtitleSize / 100.0;
		var percentSize = PercentBase * options.Tile.SubtitleSize / 100.0;
		var thickness = vertical ? UiSize.FromBasis(0.085, 0.3) : UiSize.FromBasis(0.075, 0.3);
		var slider = new UiSlider
		{
			Key = "slider",
			Fill = true,
			Direction = vertical ? UiValue.Of(UiComponentDirections.Vertical) : UiValue.None<string>(),
			Level = UiValue.From(() => state.Value.Level ?? 0),
			Step = UiValue.Of(options.Step / 100.0),
			LevelColor = UiValue.From(context.Accent),
			Thickness = thickness,
			Events = context.SliderEvents,
			Fallback = new UiRangeBar
			{
				Key = "sliderFallback",
				Thickness = thickness,
				Start = 0,
				End = UiValue.From(() => state.Value.Level ?? 0),
				StartColor = UiValue.From(context.Accent),
				EndColor = UiValue.From(context.Accent)
			}
		};

		UiElement control = vertical || !options.ShowPercent
			? slider
			: new UiStack
			{
				Key = "row",
				Fill = true,
				Direction = UiComponentDirections.Horizontal,
				Align = UiComponentAlignments.Center,
				Gap = UiLength.OfBasis(0.05),
				Children =
				[
					slider,
					new UiModifier
					{
						Key = "percentBox",
						Frame = new UiFrame { Width = UiLength.OfBasis(percentSize * 3.0) },
						Child = new UiTextRun
						{
							Key = "percent",
							Text = UiText.From(() => Percent(state.Value.Level ?? 0)),
							Size = UiLength.OfBasis(percentSize),
							MinSize = UiLength.OfBasis(percentSize * 0.6),
							MaxLines = 1,
							Align = UiComponentAlignments.End,
							Weight = UiComponentTextWeights.Medium,
							Color = UiValue.From(() => context.Ink(0.75))
						}
					}
				]
			};

		return new UiStack
		{
			Key = "body",
			Fill = vertical,
			Direction = UiComponentDirections.Vertical,
			Justify = UiComponentJustify.Center,
			Align = vertical ? UiComponentAlignments.Center : UiComponentAlignments.Stretch,
			Children =
			[
				new UiWhen
				{
					Key = "sliderWhen",
					Condition = () => state.Value.HasSlider,
					Content = () => control
				},
				new UiWhen
				{
					Key = "messageWhen",
					Condition = () => !state.Value.HasSlider,
					Content = () => new UiTextRun
					{
						Key = "message",
						Text = UiText.Optional(() => context.Localize(state.Value.Message)),
						Size = UiLength.OfBasis(messageSize),
						MinSize = UiLength.OfBasis(messageSize * 0.7),
						MaxLines = vertical ? 4 : 2,
						Wrap = true,
						Align = UiComponentAlignments.Center,
						Color = UiValue.From(() => context.Ink(0.62))
					}
				}
			]
		};
	}

	private static UiStack Icon(Context context, double size)
	{
		var state = context.State;
		return new UiStack
		{
			Key = "iconBox",
			Children =
			[
				new UiWhen
				{
					Key = "iconWhen",
					Condition = () => context.CustomIcon?.Value is null,
					Content = () => Glyph(context, size)
				},
				new UiWhen
				{
					Key = "imageWhen",
					Condition = () => context.CustomIcon?.Value is not null,
					Content = () => new UiImage
					{
						Key = "image",
						Source = UiValue.Optional(() => context.CustomIcon?.Value is { } picture
							? UiValue.Of(picture)
							: UiValue.None<MacroDeck.Ui.Model.Resources.UiResource>()),
						Size = UiSize.FromBasis(size),
						Opacity = UiValue.From(() => state.Value.Inactive ? 0.5 : 1.0)
					}
				}
			]
		};
	}

	private static UiIcon Glyph(Context context, double size)
	{
		var state = context.State;
		return new UiIcon
		{
			Key = "icon",
			Icon = UiValue.From(() => TileIcons.Resolve(context.Options.Tile,
				state.Value.Source == Accounts.VolumeSource.Mixer ? UiIcons.Sliders : UiIcons.DeviceSpeaker, false)),
			Size = UiLength.OfBasis(size),
			Color = UiValue.From(() => state.Value.Inactive ? context.Ink(0.5)
				: context.Options.Tile.IconColor is { } chosen ? ColorMath.Opaque(chosen) : context.Accent())
		};
	}

	private sealed class Context(
		UiState<VolumeState> state,
		VolumeOptions options,
		Func<TileText, UiText> localize,
		IReadOnlyList<UiEventHandler> sliderEvents,
		UiSize safeArea,
		UiState<MacroDeck.Ui.Model.Resources.UiResource?>? customIcon)
	{
		public UiState<MacroDeck.Ui.Model.Resources.UiResource?>? CustomIcon { get; } = customIcon;

		public UiState<VolumeState> State { get; } = state;

		public VolumeOptions Options { get; } = options;

		public IReadOnlyList<UiEventHandler> SliderEvents { get; } = sliderEvents;

		public UiSize SafeArea { get; } = safeArea;

		public UiText Localize(TileText text)
		{
			return localize(text);
		}

		/// <summary>The slider's colour, already chosen per platform by the session.</summary>
		public string Accent()
		{
			return State.Value.Accent;
		}

		public string Ink(double opacity)
		{
			var tile = Options.Tile;
			if (tile.TextColor is { } chosen)
			{
				return opacity >= 0.9 ? ColorMath.Opaque(chosen) : ColorMath.WithOpacity(ColorMath.Opaque(chosen), opacity);
			}

			var face = tile.BackgroundColor is { } background && background != ColorMath.Transparent
				? ColorMath.Opaque(background)
				: TileColors.Background;
			var ink = ColorMath.IsDark(face) ? "#ffffff" : "#111113";
			return opacity >= 0.9 ? ink : ColorMath.WithOpacity(ink, opacity);
		}
	}
}
