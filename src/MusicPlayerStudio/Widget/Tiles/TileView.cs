using MacroDeck.Ui.Model.Resources;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>A tile's text: a literal, or one of the widget's messages with an argument.</summary>
public sealed record TileText(string Key, string Argument = "")
{
	public static readonly TileText None = new(string.Empty);

	public static TileText Literal(string text)
	{
		return new TileText(string.Empty, text);
	}

	public bool IsEmpty => Key.Length == 0 && Argument.Length == 0;
}

/// <summary>What a small widget shows: an icon in a coloured badge, a title and a subtitle.</summary>
public sealed record TileState
{
	public string Icon { get; init; } = UiIcons.MusicNote;

	/// <summary>The badge's colour, <c>#rrggbb</c>, before the user's accent override.</summary>
	public string Accent { get; init; } = TileColors.Neutral;

	public TileText Title { get; init; } = TileText.None;

	public TileText Subtitle { get; init; } = TileText.None;

	/// <summary>Nothing to act on: the tile is drawn dimmed and presses do nothing.</summary>
	public bool Inactive { get; init; }

	/// <summary>A press is being carried out.</summary>
	public bool Busy { get; init; }
}

public static class TileColors
{
	public const string Neutral = "#8b8b96";
	public const string Spotify = "#1ed760";
	public const string YouTubeMusic = "#ff3355";
	public const string Jellyfin = "#aa5cc3";
	public const string Output = "#5b9dff";
	public const string Success = "#3ddc84";
	public const string Warning = "#ffb020";
	public const string Background = "#1c1c1f";
}

/// <summary>
/// The tile the audio output and playlist widgets draw. Wide tiles put the badge beside the text, square and
/// tall ones above it. Text and badge sizes follow the user's percentages and shrink together, never overflow,
/// when the tile is too small for them.
/// </summary>
public static class TileView
{
	private const double TitleBase = 0.14;
	private const double SubtitleBase = 0.1;
	private const double LineHeight = 1.3;

	public static UiElement Build(
		UiState<TileState> state,
		TileOptions options,
		Func<TileText, UiText> localize,
		Action? press,
		int cornerRadius = UiWidgetSafeArea.DefaultCornerRadius,
		PickerBinding? picker = null,
		UiState<UiResource?>? customIcon = null,
		Func<UiResource?>? facePicture = null)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(options);
		ArgumentNullException.ThrowIfNull(localize);

		var safeArea = UiWidgetSafeArea.For(cornerRadius);
		var background = options.BackgroundColor ?? TileColors.Background;
		IReadOnlyList<UiEventHandler> events = press is null ? [] : [UiEventHandler.On(UiComponentEvents.Press, press)];
		var context = new Context(state, options, localize, safeArea, events, facePicture ?? (() => customIcon?.Value));

		var face = new UiResponsive
			{
				Key = "layout",
				Default = Square(context, "square", Fit(options, square: true, large: false)),
				Variants =
				[
					new UiResponsiveVariant
					{
						MinAspect = 1.4, MinHeight = 2, Content = Wide(context, "wideLarge", Fit(options, square: false, large: true))
					},
					new UiResponsiveVariant
					{
						MinAspect = 1.4, Content = Wide(context, "wide", Fit(options, square: false, large: false))
					},
					new UiResponsiveVariant
					{
						MinWidth = 2, MinHeight = 2, Content = Square(context, "squareLarge", Fit(options, square: true, large: true))
					}
				]
			};

		// With a picker, a layer holds the face and the list in the same box, one of them drawn at a time; a
		// layer hands the tile's whole box on, so the face still picks its layout from the tile's size.
		UiElement content = picker is null
			? face
			: new UiLayer
			{
				Key = "layers",
				Children =
				[
					// Face and list cross-fade: the list grows in slightly as it appears and shrinks as it goes.
					new UiWhen
					{
						Key = "faceWhen",
						Condition = () => picker.RevealOf() < 1,
						Content = () => new UiModifier
						{
							Key = "faceFade",
							Opacity = UiValue.From(() => 1 - picker.RevealOf()),
							Child = face
						}
					},
					new UiWhen
					{
						Key = "pickerWhen",
						Condition = () => picker.RevealOf() > 0,
						Content = () => new UiTransform
						{
							Key = "pickerMotion",
							Zoom = UiValue.From(() => 0.9 + 0.1 * picker.RevealOf()),
							Children =
							[
								new UiModifier
								{
									Key = "pickerFade",
									Opacity = UiValue.From(picker.RevealOf),
									Child = TilePicker.Build(picker, context.Accent, context.TextColor, localize, safeArea,
										PickerControl.ScaleFor(options), options)
								}
							]
						}
					}
				]
			};

		return new UiModifier
		{
			Key = "tile",
			Background = UiBackgroundValue.From(() => UiBackground.Solid(ColorMath.ToHex(background))),
			Child = content
		};
	}

	// The press is declared on every layout's own stack, never on the ui.responsive that picks among them:
	// the client binds presses only on stacks, modifiers, layers, transforms and buttons, and a responsive that
	// declares one claims the tile's press without ever answering it - the tile would simply not react.

	/// <summary>The factor that keeps the badge and both texts inside the tile at the user's sizes.</summary>
	internal static double Fit(TileOptions options, bool square, bool large)
	{
		var content = 1 - 2 * (large ? 0.05 : 0.1);
		var title = TitleBase * options.TitleSize / 100.0 * 2 * LineHeight;
		var subtitle = SubtitleBase * options.SubtitleSize / 100.0 * LineHeight;
		var badge = options.ShowIcon ? BadgeSize(options, square) : 0;

		// Square: badge, title and subtitle stacked; wide: the texts stacked beside the badge.
		var required = square ? badge + title + subtitle + 0.1 : Math.Max(badge, title + subtitle + 0.04);
		return required <= content ? 1 : Math.Max(0.3, content / required);
	}

	private static double BadgeSize(TileOptions options, bool square)
	{
		return (square ? 0.34 : 0.62) * options.IconSize / 100.0;
	}

	private static UiStack Square(Context context, string key, double scale)
	{
		return new UiStack
		{
			Key = key,
			Events = context.Events,
			Direction = UiComponentDirections.Vertical,
			Justify = UiComponentJustify.Center,
			Align = UiComponentAlignments.Center,
			Padding = context.SafeArea,
			Gap = UiLength.OfBasis(0.04 * scale),
			Children = [.. Badge(context, BadgeSize(context.Options, true) * scale), .. Texts(context, scale, center: true)]
		};
	}

	private static UiStack Wide(Context context, string key, double scale)
	{
		return new UiStack
		{
			Key = key,
			Events = context.Events,
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Padding = context.SafeArea,
			Gap = UiLength.OfBasis(0.07),
			Children =
			[
				.. Badge(context, BadgeSize(context.Options, false) * scale),
				new UiStack
				{
					Key = "texts",
					Fill = true,
					Direction = UiComponentDirections.Vertical,
					Justify = UiComponentJustify.Center,
					Gap = UiLength.OfBasis(0.03 * scale),
					Children = Texts(context, scale, center: false)
				}
			]
		};
	}

	private static UiElement[] Badge(Context context, double size)
	{
		if (!context.Options.ShowIcon)
		{
			return [];
		}

		var state = context.State;
		return
		[
			new UiModifier
			{
				Key = "badge",
				Frame = new UiFrame { Width = UiLength.OfBasis(size), Height = UiLength.OfBasis(size) },
				Radius = UiLength.OfParent(0.5, size * 0.5),
				Clip = UiComponentClips.Bounds,
				Background = UiBackgroundValue.From(() => UiBackground.Solid(ColorMath.WithOpacity(context.IconInk(), 0.2))),
				Opacity = UiValue.From(() => state.Value.Inactive ? 0.55 : 1.0),
				Child = new UiStack
				{
					Key = "badgeFace",
					Justify = UiComponentJustify.Center,
					Align = UiComponentAlignments.Center,
					Children =
					[
						new UiWhen
						{
							Key = "iconWhen",
							Condition = () => context.Picture() is null || state.Value.Busy || state.Value.Icon == UiIcons.Check,
							Content = () => new UiIcon
							{
								Key = "icon",
								Icon = UiValue.From(() => TileIcons.Resolve(context.Options, state.Value.Icon, state.Value.Busy)),
								Size = UiLength.OfBasis(size * 0.5),
								Color = UiValue.From(context.IconInk)
							}
						},
						new UiWhen
						{
							Key = "imageWhen",
							Condition = () => context.Picture() is not null && !state.Value.Busy && state.Value.Icon != UiIcons.Check,
							Content = () => new UiImage
							{
								Key = "image",
								Source = UiValue.Optional(() => context.Picture() is { } picture
									? UiValue.Of(picture)
									: UiValue.None<UiResource>()),
								Size = UiSize.FromBasis(size * 0.62)
							}
						}
					]
				}
			}
		];
	}

	private static UiElement[] Texts(Context context, double scale, bool center)
	{
		var state = context.State;
		var align = center ? UiComponentAlignments.Center : UiComponentAlignments.Start;
		var titleSize = TitleBase * context.Options.TitleSize / 100.0 * scale;
		var subtitleSize = SubtitleBase * context.Options.SubtitleSize / 100.0 * scale;
		return
		[
			new UiTextRun
			{
				Key = "title",
				Text = UiText.Optional(() => context.Localize(state.Value.Title)),
				Size = UiLength.OfBasis(titleSize),
				MinSize = UiLength.OfBasis(titleSize * 0.62),
				MaxLines = 2,
				Wrap = true,
				Weight = UiComponentTextWeights.SemiBold,
				Align = align,
				Color = UiValue.From(() => context.TextColor(0.95))
			},
			new UiWhen
			{
				Key = "subtitleGate",
				Condition = () => !state.Value.Subtitle.IsEmpty,
				Content = () => new UiTextRun
				{
					Key = "subtitle",
					Text = UiText.Optional(() => context.Localize(state.Value.Subtitle)),
					Size = UiLength.OfBasis(subtitleSize),
					MinSize = UiLength.OfBasis(subtitleSize * 0.7),
					MaxLines = 1,
					Align = align,
					Color = UiValue.From(() => context.TextColor(0.62))
				}
			}
		];
	}

	private sealed class Context(
		UiState<TileState> state,
		TileOptions options,
		Func<TileText, UiText> localize,
		UiSize safeArea,
		IReadOnlyList<UiEventHandler> events,
		Func<UiResource?> picture)
	{
		public IReadOnlyList<UiEventHandler> Events { get; } = events;

		/// <summary>The picture shown in place of the icon, read reactively; <c>null</c> for the icon.</summary>
		public Func<UiResource?> Picture { get; } = picture;

		public UiState<TileState> State { get; } = state;

		public TileOptions Options { get; } = options;

		public UiSize SafeArea { get; } = safeArea;

		public UiText Localize(TileText text)
		{
			return localize(text);
		}

		public string Accent()
		{
			return Options.AccentColor is { } chosen ? ColorMath.Opaque(chosen) : State.Value.Accent;
		}

		/// <summary>The icon's colour: the user's icon colour, else the accent. A confirmation keeps its green.</summary>
		public string IconInk()
		{
			return Options.IconColor is { } chosen && State.Value.Icon != UiIcons.Check ? ColorMath.Opaque(chosen) : Accent();
		}

		public string TextColor(double opacity)
		{
			if (Options.TextColor is { } chosen)
			{
				return opacity >= 0.9 ? ColorMath.Opaque(chosen) : ColorMath.WithOpacity(ColorMath.Opaque(chosen), opacity);
			}

			var face = Options.BackgroundColor is { } background && background != ColorMath.Transparent
				? ColorMath.Opaque(background)
				: TileColors.Background;
			var ink = ColorMath.IsDark(face) ? "#ffffff" : "#111113";
			return opacity >= 0.9 ? ink : ColorMath.WithOpacity(ink, opacity);
		}
	}
}
