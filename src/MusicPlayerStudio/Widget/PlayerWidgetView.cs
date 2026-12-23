using MacroDeck.Localization;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.References;
using MacroDeck.Ui.Model.Resources;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;

namespace MusicPlayerStudio.Widget;

/// <summary>What the transport buttons do. <c>null</c> draws them without a press, as in a picker sample.</summary>
public interface IPlayerCommands
{
	void SkipToPrevious();

	void TogglePlayPause();

	void SkipToNext();
}

/// <summary>
/// The widget's tree. The configuration is fixed for a session (Macro Deck reopens a plugin widget's session
/// when its stored data changes), so it decides the structure; everything that moves while music plays is a
/// lazy closure over <see cref="PlayerViewState" />, so a new track or a pause is a property patch on a few
/// nodes, and the timeline costs nothing at all because the reader advances it on its own clock.
///
/// <para>
/// Every length is a fraction of the widget's basis (its shorter side), scaled by the user's percentage for
/// that element, so one configuration looks the same at every tile size.
/// </para>
/// </summary>
public static class PlayerWidgetView
{
	private const double TitleBase = 0.15;
	private const double ArtistBase = 0.115;
	private const double AlbumBase = 0.095;
	private const double AppNameBase = 0.082;
	private const double TimeBase = 0.078;
	private const double ControlBase = 0.15;
	private const double PlayScale = 1.45;
	private const double ShrinkFloor = 0.62;

	private const double Gap = 0.05;
	private const double SmallGap = 0.022;
	private const double TrackThickness = 0.028;

	private const double PausedBrightness = 0.6;
	private const double PausedSaturation = 0.55;

	private const string PreviousPath = "M0.84 0.18 L0.36 0.5 L0.84 0.82 Z M0.16 0.18 L0.29 0.18 L0.29 0.82 L0.16 0.82 Z";
	private const string NextPath = "M0.16 0.18 L0.64 0.5 L0.16 0.82 Z M0.71 0.18 L0.84 0.18 L0.84 0.82 L0.71 0.82 Z";
	private const string PlayPath = "M0.34 0.22 L0.8 0.5 L0.34 0.78 Z";
	private const string PausePath = "M0.3 0.24 L0.44 0.24 L0.44 0.76 L0.3 0.76 Z M0.56 0.24 L0.7 0.24 L0.7 0.76 L0.56 0.76 Z";

	/// <param name="clock">The instant the elapsed time is shown for. The session moves it once a second while
	/// music plays; the progress bar needs no clock, the reader advances it.</param>
	public static UiElement Build(
		UiState<PlayerViewState> state,
		UiState<DateTimeOffset> clock,
		WidgetOptions options,
		IPlayerCommands? commands,
		int cornerRadius = UiWidgetSafeArea.DefaultCornerRadius)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(clock);
		ArgumentNullException.ThrowIfNull(options);

		var context = new ViewContext(state, clock, options, commands, UiWidgetSafeArea.For(cornerRadius));

		// A modifier rather than a stack: it hands the layout the tile's whole box, which is what the layout
		// picks its variant from.
		return new UiModifier
		{
			Key = "player",
			Background = UiBackgroundValue.From(() => UiBackground.Solid(ColorMath.ToHex(context.Palette.Background))),
			Child = Layout(context)
		};
	}

	/// <summary>
	/// The chosen layout, made to fit the tile. The reader picks the variant from the tile's real size and aspect
	/// ratio and picks again on every resize, so a widget can be made wider or taller without its contents being
	/// squeezed: a cover on the left shrinks and moves the buttons to their own row on a square tile, a cover on
	/// top only draws where the tile is tall enough for it. Every shape comes in two sizes, because a tile two or
	/// more cells on its shorter side has proportionally thinner margins and so room for bigger text.
	/// </summary>
	private static UiResponsive Layout(ViewContext context)
	{
		(Shape Shape, double? MinAspect, double? MaxAspect)[] shapes;
		Shape fallback;
		switch (context.Options.Layout)
		{
			case PlayerLayouts.TextOnly:
				shapes = [];
				fallback = Shape.TextOnly;
				break;
			case PlayerLayouts.CoverBackground:
				shapes = [];
				fallback = Shape.CoverBackground;
				break;
			case PlayerLayouts.CoverLeft:
				shapes =
				[
					(Shape.CoverLeftWide, PlayerLayouts.WideAspect, null),
					(Shape.CoverLeftMedium, PlayerLayouts.MediumAspect, null)
				];
				fallback = Shape.CoverLeftCompact;
				break;
			case PlayerLayouts.CoverTop:
				shapes =
				[
					(Shape.CoverTop, null, PlayerLayouts.TallAspect),
					(Shape.CoverLeftWide, PlayerLayouts.WideAspect, null),
					(Shape.CoverLeftMedium, PlayerLayouts.MediumAspect, null)
				];
				fallback = Shape.CoverLeftCompact;
				break;
			default:
				shapes =
				[
					(Shape.CoverTop, null, PlayerLayouts.TallAspect),
					(Shape.CoverLeftWide, PlayerLayouts.WideAspect, null),
					(Shape.CoverLeftMedium, PlayerLayouts.MediumAspect, null)
				];
				fallback = Shape.CoverBackground;
				break;
		}

		var variants = new List<UiResponsiveVariant>();
		foreach (var (shape, minAspect, maxAspect) in shapes)
		{
			variants.Add(new UiResponsiveVariant
			{
				MinWidth = LargeCells, MinHeight = LargeCells, MinAspect = minAspect, MaxAspect = maxAspect,
				Content = Build(context, shape, PlayerFit.Large)
			});
			variants.Add(new UiResponsiveVariant
			{
				MinAspect = minAspect, MaxAspect = maxAspect, Content = Build(context, shape, PlayerFit.Small)
			});
		}

		variants.Add(new UiResponsiveVariant
		{
			MinWidth = LargeCells, MinHeight = LargeCells, Content = Build(context, fallback, PlayerFit.Large)
		});

		return new UiResponsive
		{
			Key = "layout", Default = Build(context, fallback, PlayerFit.Small), Variants = variants
		};
	}

	/// <summary>The shorter side, in cells, from which a tile counts as large: two cells.</summary>
	private const double LargeCells = 2;

	private enum Shape
	{
		CoverLeftWide,
		CoverLeftMedium,
		CoverLeftCompact,
		CoverTop,
		CoverBackground,
		TextOnly
	}

	private static UiElement Build(ViewContext context, Shape shape, PlayerFit.Room room)
	{
		var suffix = room.IsLarge ? "Large" : string.Empty;
		return shape switch
		{
			Shape.CoverLeftWide => CoverLeft(context, "coverLeftWide" + suffix, CoverTier.Wide, room),
			Shape.CoverLeftMedium => CoverLeft(context, "coverLeftMedium" + suffix, CoverTier.Medium, room),
			Shape.CoverLeftCompact => CoverLeft(context, "coverLeftCompact" + suffix, CoverTier.Compact, room),
			Shape.CoverTop => CoverTop(context, "coverTop" + suffix, room),
			Shape.CoverBackground => CoverBackground(context, "coverBackground" + suffix, room),
			_ => TextOnly(context, "textOnly" + suffix, room)
		};
	}

	private enum CoverTier
	{
		/// <summary>The cover takes the full height of its row; the buttons sit under the text.</summary>
		Wide,

		/// <summary>A smaller cover, so the text column still has room for the buttons.</summary>
		Medium,

		/// <summary>A small cover beside the text, and the buttons on their own row underneath.</summary>
		Compact
	}

	private static UiStack CoverLeft(ViewContext baseContext, string key, CoverTier tier, PlayerFit.Room room)
	{
		var share = tier switch
		{
			CoverTier.Wide => 1.0,
			CoverTier.Medium => 0.52,
			_ => 0.42
		};
		var buttonsBelow = tier == CoverTier.Compact;
		var context = baseContext.Planned(tier switch
		{
			CoverTier.Wide => PlayerFit.CoverLeft(baseContext.Options, room, PlayerLayouts.WideAspect, share),
			CoverTier.Medium => PlayerFit.CoverLeft(baseContext.Options, room, PlayerLayouts.MediumAspect, share),
			_ => PlayerFit.ButtonsBelow(baseContext.Options, room)
		});
		var align = context.Options.EffectiveAlign;

		var column = new UiStack
		{
			Key = "column",
			Fill = true,
			Direction = UiComponentDirections.Vertical,
			Justify = UiComponentJustify.Center,
			Gap = SmallGap,
			Children = buttonsBelow ? [.. Info(context)] : [.. Info(context), Controls(context, align)]
		};

		var mainRow = new UiStack
		{
			Key = "mainRow",
			Fill = true,
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Gap = UiLength.OfBasis(0.07),
			Children = [Cover(context, UiLength.OfBasis(share * context.Options.CoverSize / 100.0, 1.0)), column]
		};

		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Padding = context.SafeArea,
			Gap = Gap,
			Children = buttonsBelow
				? [mainRow, Controls(context, align == TextAlignments.Start ? TextAlignments.Center : align), Timeline(context)]
				: [mainRow, Timeline(context)]
		};
	}

	private static UiStack TextOnly(ViewContext baseContext, string key, PlayerFit.Room room)
	{
		var context = baseContext.Planned(PlayerFit.TextOnly(baseContext.Options, room));
		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Padding = context.SafeArea,
			Gap = Gap,
			Children =
			[
				new UiStack
				{
					Key = "column",
					Fill = true,
					Direction = UiComponentDirections.Vertical,
					Justify = UiComponentJustify.Center,
					Gap = SmallGap,
					Children = [.. Info(context), Controls(context, context.Options.EffectiveAlign)]
				},
				Timeline(context)
			]
		};
	}

	private static UiStack CoverTop(ViewContext baseContext, string key, PlayerFit.Room room)
	{
		var context = baseContext.Planned(PlayerFit.CoverTop(baseContext.Options, room));
		var align = context.Options.Align == TextAlignments.Auto ? TextAlignments.Center : context.Options.Align;
		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Padding = context.SafeArea,
			Gap = Gap,
			Children =
			[
				new UiStack
				{
					Key = "coverRow",
					Fill = true,
					Direction = UiComponentDirections.Horizontal,
					Justify = UiComponentJustify.Center,
					Align = UiComponentAlignments.Center,
					Children = [Cover(context, UiLength.OfBasis(0.9 * context.Options.CoverSize / 100.0, 1.0))]
				},
				new UiStack
				{
					Key = "column",
					Direction = UiComponentDirections.Vertical,
					Gap = SmallGap,
					Children = [.. Info(context, align), Controls(context, align)]
				},
				Timeline(context)
			]
		};
	}

	private static UiLayer CoverBackground(ViewContext baseContext, string key, PlayerFit.Room room)
	{
		// Everything over the cover reads on the dark scrim, whatever colours the other layouts use.
		var context = baseContext.Planned(PlayerFit.Overlay(baseContext.Options, room)).OverCoverContext();
		var state = context.State;
		return new UiLayer
		{
			Key = key,
			Children =
			[
				new UiWhen
				{
					Key = "backdropGate",
					Condition = () => state.Value.Artwork is not null,
					Content = () => new UiButton
					{
						Key = "backdrop",
						Fill = true,
						Corner = UiComponentButtonCorners.Tile,
						Background = UiValue.From(() => context.Palette.Background == ColorMath.Transparent
							? "#000000"
							: ColorMath.Opaque(context.Palette.Background)),
						Fit = UiComponentImageFits.Cover,
						Transition = UiComponentImageTransitions.Crossfade,
						Source = Artwork(state),
						Brightness = Dimmed(context, PausedBrightness),
						Saturation = Dimmed(context, PausedSaturation)
					}
				},
				new UiWhen
				{
					Key = "placeholderBackdropGate",
					Condition = () => state.Value.Artwork is null,
					Content = () => new UiStack
					{
						Key = "placeholderBackdrop",
						Fill = true,
						Direction = UiComponentDirections.Horizontal,
						Justify = UiComponentJustify.End,
						Align = UiComponentAlignments.Start,
						Padding = context.SafeArea,
						Children =
						[
							new UiIcon
							{
								Key = "placeholderBackdropIcon",
								Icon = UiIcons.MusicNote,
								Size = UiLength.OfBasis(0.22),
								Color = "#ffffff26"
							}
						]
					}
				},
				new UiModifier
				{
					Key = "scrim",
					Background = UiGradient.Linear(180,
						new UiGradientStop { Offset = 0, Color = "#00000033" },
						new UiGradientStop { Offset = 0.3, Color = "#00000052" },
						new UiGradientStop { Offset = 0.65, Color = "#000000a6" },
						new UiGradientStop { Offset = 1, Color = "#000000db" }),
					Child = new UiStack { Key = "scrimFace", Fill = true }
				},
				new UiStack
				{
					Key = "overlay",
					Fill = true,
					Direction = UiComponentDirections.Vertical,
					Justify = UiComponentJustify.End,
					Padding = context.SafeArea,
					Gap = SmallGap,
					Children = [.. Info(context), Controls(context, context.Options.EffectiveAlign), Timeline(context)]
				}
			]
		};
	}

	private static UiModifier Cover(ViewContext context, UiLength edge)
	{
		var state = context.State;
		var radius = UiLength.OfParent(context.Options.CoverRadius / 100.0, edge.Basis * context.Options.CoverRadius / 100.0);

		return new UiModifier
		{
			Key = "cover",
			Frame = new UiFrame { Width = edge, Height = edge },
			Radius = radius,
			Clip = UiComponentClips.Bounds,
			Child = new UiStack
			{
				Key = "coverFace",
				Children =
				[
					new UiWhen
					{
						Key = "artworkGate",
						Condition = () => state.Value.Artwork is not null,
						Content = () => new UiButton
						{
							Key = "artwork",
							Fill = true,
							Background = "#000000",
							Fit = UiComponentImageFits.Cover,
							Transition = UiComponentImageTransitions.Crossfade,
							Source = Artwork(state),
							Brightness = Dimmed(context, PausedBrightness),
							Saturation = Dimmed(context, PausedSaturation)
						}
					},
					new UiWhen
					{
						Key = "placeholderGate",
						Condition = () => state.Value.Artwork is null,
						Content = () => new UiModifier
						{
							Key = "placeholderTint",
							Background = UiBackgroundValue.From(() => PlaceholderGradient(state.Value)),
							Child = new UiStack
							{
								Key = "placeholder",
								Fill = true,
								Justify = UiComponentJustify.Center,
								Align = UiComponentAlignments.Center,
								Children =
								[
									new UiIcon
									{
										Key = "placeholderIcon",
										Icon = UiIcons.MusicNote,
										Size = UiLength.OfParent(0.46, edge.Basis * 0.46),
										Color = "#ffffffd9"
									}
								]
							}
						}
					}
				]
			}
		};
	}

	private static UiElement[] Info(ViewContext context, string? alignOverride = null)
	{
		var options = context.Options;
		var state = context.State;
		var align = alignOverride ?? options.EffectiveAlign;

		var elements = new List<UiElement>();

		if (options.ShowAppName)
		{
			elements.Add(new UiWhen
			{
				Key = "appNameGate",
				Condition = () => state.Value.AppName.Length > 0,
				Content = () => AppNameRow(context, align)
			});
		}

		if (options.ShowTitle)
		{
			elements.Add(Text(context, "title", () => TitleText(state.Value), TitleBase * context.Plan.Primary,
				options.TitleSize, options.TitleWeight, context.Plan.TitleLines, options.TitleFont,
				() => context.Palette.Title, align));
		}

		if (options.ShowArtist)
		{
			elements.Add(new UiWhen
			{
				Key = "artistGate",
				Condition = () => SubtitleText(state.Value) is not null,
				Content = () => Text(context, "artist", () => SubtitleText(state.Value)!.Value,
					ArtistBase * context.Plan.Primary, options.ArtistSize, UiComponentTextWeights.Regular,
					context.Plan.ArtistLines, options.TextFont,
					() => context.Palette.Secondary, align)
			});
		}

		if (options.ShowAlbum)
		{
			elements.Add(new UiWhen
			{
				Key = "albumGate",
				Condition = () => state.Value.HasTrack && state.Value.Album.Length > 0,
				Content = () => Text(context, "album", () => UiText.Of(state.Value.Album),
					AlbumBase * context.Plan.Secondary, options.AlbumSize,
					UiComponentTextWeights.Regular, 1, options.TextFont, () => context.Palette.Muted, align)
			});
		}

		return [.. elements];
	}

	private static UiStack AppNameRow(ViewContext context, string align)
	{
		var state = context.State;
		var size = UiLength.OfBasis(AppNameBase * context.Options.AppNameSize / 100.0 * context.Plan.Secondary);
		var dot = UiLength.OfBasis(AppNameBase * 0.55 * context.Options.AppNameSize / 100.0 * context.Plan.Secondary);

		return new UiStack
		{
			Key = "appNameRow",
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Justify = Justify(align),
			Gap = UiLength.OfBasis(AppNameBase * 0.45 * context.Options.AppNameSize / 100.0 * context.Plan.Secondary),
			Children =
			[
				new UiModifier
				{
					Key = "statusDot",
					Frame = new UiFrame { Width = dot, Height = dot },
					Child = new UiShape
					{
						Key = "statusDotShape",
						Shape = UiComponentShapes.Circle,
						Color = UiValue.From(() => state.Value.IsPlaying
							? ColorMath.Opaque(context.Palette.Accent)
							: PlayerPalette.PausedProgress)
					}
				},
				new UiTextRun
				{
					Key = "appName",
					Text = UiText.From(() => state.Value.AppName),
					Size = size,
					MinSize = context.Options.AutoShrink ? UiLength.OfBasis(AppNameBase * ShrinkFloor * context.Options.AppNameSize / 100.0 * context.Plan.Secondary) : UiSize.None(),
					Weight = UiComponentTextWeights.SemiBold,
					Color = UiValue.From(() => context.Palette.Muted),
					FontFace = Font(context.Options.TextFont),
					Align = align,
					MaxLines = 1,
					Fill = align == TextAlignments.Start,
					Shadow = false
				}
			]
		};
	}

	private static UiTextRun Text(
		ViewContext context,
		string key,
		Func<UiText> text,
		double baseSize,
		double percent,
		string weight,
		int lines,
		string? font,
		Func<string> color,
		string align)
	{
		var size = baseSize * percent / 100.0;
		return new UiTextRun
		{
			Key = key,
			Text = UiText.Optional(text),
			Size = UiLength.OfBasis(size),
			MinSize = context.Options.AutoShrink ? UiLength.OfBasis(size * ShrinkFloor) : UiSize.None(),
			Weight = weight,
			Color = UiValue.From(color),
			FontFace = Font(font),
			Align = align,
			MaxLines = lines,
			Wrap = lines > 1,
			Shadow = context.OverCover ? UiValue.None<bool>() : false
		};
	}

	private static UiWhen Controls(ViewContext context, string align)
	{
		var state = context.State;
		var options = context.Options;
		var icon = ControlBase * options.ControlsSize / 100.0 * context.Plan.Controls;
		var play = icon * PlayScale;

		return new UiWhen
		{
			Key = "controlsGate",
			Condition = () => options.ShowControls && state.Value.HasSession,
			Content = () => new UiStack
			{
				Key = "controls",
				Direction = UiComponentDirections.Horizontal,
				Align = UiComponentAlignments.Center,
				Justify = Justify(align),
				Gap = UiLength.OfBasis(icon * 0.45),
				Children =
				[
					TransportButton(context, "previous", PreviousPath, icon, () => state.Value.CanSkipPrevious,
						commands => commands.SkipToPrevious()),
					PlayButton(context, play),
					TransportButton(context, "next", NextPath, icon, () => state.Value.CanSkipNext,
						commands => commands.SkipToNext())
				]
			}
		};
	}

	private static UiModifier TransportButton(
		ViewContext context,
		string key,
		string path,
		double size,
		Func<bool> enabled,
		Action<IPlayerCommands> press)
	{
		var commands = context.Commands;
		var edge = UiLength.OfBasis(size);

		return new UiModifier
		{
			Key = key + "Modifier",
			Disabled = UiValue.From(() => !enabled()),
			Radius = UiLength.OfBasis(size / 2),
			Child = new UiButton
			{
				Key = key,
				MainSize = UiLength.OfBasis(size * 1.25),
				Background = ColorMath.Transparent,
				Justify = UiComponentJustify.Center,
				Align = UiComponentAlignments.Center,
				Events = commands is null ? [] : [UiEventHandler.On(UiComponentEvents.Press, () => press(commands))],
				Children =
				[
					new UiModifier
					{
						Key = key + "Icon",
						Frame = new UiFrame { Width = edge, Height = edge },
						Child = new UiShape
						{
							Key = key + "Shape",
							Shape = UiComponentShapes.Path,
							Path = path,
							Color = UiValue.From(() => enabled()
								? context.Palette.Controls
								: ColorMath.Mix(context.Palette.Controls, PlayerPalette.PausedProgress, 0.6))
						}
					}
				]
			}
		};
	}

	private static UiModifier PlayButton(ViewContext context, double size)
	{
		var state = context.State;
		var commands = context.Commands;
		var edge = UiLength.OfBasis(size);
		var glyph = UiLength.OfBasis(size * 0.62);

		return new UiModifier
		{
			Key = "playPauseModifier",
			Disabled = UiValue.From(() => !state.Value.CanTogglePlayPause),
			Radius = UiLength.OfBasis(size / 2),
			Child = new UiButton
			{
				Key = "playPause",
				MainSize = edge,
				Background = UiValue.From(() => context.Palette.PlayFace),
				Justify = UiComponentJustify.Center,
				Align = UiComponentAlignments.Center,
				Events = commands is null ? [] : [UiEventHandler.On(UiComponentEvents.Press, commands.TogglePlayPause)],
				Children =
				[
					new UiModifier
					{
						Key = "playPauseIcon",
						Frame = new UiFrame { Width = edge, Height = edge },
						Padding = UiLength.OfBasis((size - size * 0.62) / 2),
						Child = new UiShape
						{
							Key = "playPauseShape",
							Shape = UiComponentShapes.Path,
							Path = UiValue.From(() => state.Value.IsPlaying ? PausePath : PlayPath),
							Color = UiValue.From(() => context.Palette.PlayIcon)
						}
					}
				]
			}
		};
	}

	private static UiWhen Timeline(ViewContext context)
	{
		var state = context.State;
		var options = context.Options;

		return new UiWhen
		{
			Key = "timelineGate",
			Condition = () => options.ShowTimeline && state.Value.HasTrack && state.Value.Progress is not null,
			Content = () => new UiStack
			{
				Key = "timeline",
				Direction = UiComponentDirections.Vertical,
				Gap = SmallGap * 0.6,
				Children =
				[
					new UiProgressBar
					{
						Key = "progress",
						MainSize = TrackThickness,
						Thickness = TrackThickness,
						StartColor = UiValue.From(() => context.Palette.Progress),
						EndColor = UiValue.From(() => context.Palette.Progress),
						Value = Progress(state)
					},
					new UiWhen
					{
						Key = "timesGate",
						Condition = () => options.ShowTimes,
						Content = () => new UiStack
						{
							Key = "times",
							Direction = UiComponentDirections.Horizontal,
							Justify = UiComponentJustify.SpaceBetween,
							Children =
							[
								Time(context, "elapsed", () => TimeFormat.Elapsed(context.State.Value.Progress, context.Clock.Value),
									UiComponentAlignments.Start),
								Time(context, "duration", () => TimeFormat.Duration(context.State.Value.Progress),
									UiComponentAlignments.End)
							]
						}
					}
				]
			}
		};
	}

	private static UiTextRun Time(ViewContext context, string key, Func<string> text, string align)
	{
		var size = TimeBase * context.Options.TimeSize / 100.0;
		return new UiTextRun
		{
			Key = key,
			Text = UiText.From(text),
			Size = UiLength.OfBasis(size),
			Color = UiValue.From(() => context.Palette.Muted),
			FontFace = Font(context.Options.TextFont),
			Align = align,
			Digits = 4.5,
			MaxLines = 1,
			Shadow = false
		};
	}

	private static UiValue<UiProgressReference> Progress(UiState<PlayerViewState> state)
	{
		return UiValue.Optional(() => state.Value.Progress is { } progress
			? UiValue.Of(progress)
			: UiValue.None<UiProgressReference>());
	}

	private static UiValue<UiResource> Artwork(UiState<PlayerViewState> state)
	{
		return UiValue.Optional(() => state.Value.Artwork is { } artwork
			? UiValue.Of(artwork)
			: UiValue.None<UiResource>());
	}

	private static UiValue<double> Dimmed(ViewContext context, double factor)
	{
		var state = context.State;
		var enabled = context.Options.DimWhenPaused;
		return UiValue.Optional(() => enabled && state.Value.IsPaused ? UiValue.Of(factor) : UiValue.None<double>());
	}

	private static UiValue<string> Font(string? fontFaceId)
	{
		return fontFaceId is { Length: > 0 } font ? UiValue.Of(font) : UiValue.None<string>();
	}

	private static string Justify(string align)
	{
		return align switch
		{
			TextAlignments.Center => UiComponentJustify.Center,
			TextAlignments.End => UiComponentJustify.End,
			_ => UiComponentJustify.Start
		};
	}

	private static UiBackground PlaceholderGradient(PlayerViewState state)
	{
		var (from, to) = state.CoverColor is { } cover
			? (ColorMath.Accent(cover), ColorMath.Backdrop(cover))
			: state.HasTrack
				? ("#7c5cff", "#ff5c8a")
				: ("#3a3a40", "#26262b");

		return UiGradient.Linear(135,
			new UiGradientStop { Offset = 0, Color = from },
			new UiGradientStop { Offset = 1, Color = to });
	}

	internal static UiText TitleText(PlayerViewState state)
	{
		return state.Phase switch
		{
			PlayerPhase.Starting => Strings.Widget.State.Starting(),
			PlayerPhase.Unsupported => Strings.Widget.State.WindowsOnly(),
			PlayerPhase.Failed => Strings.Widget.State.Failed(),
			PlayerPhase.AppNotRunning when state.MissingAppCount > 1 => Strings.Widget.State.AppsNotRunning(),
			PlayerPhase.AppNotRunning => Strings.Widget.State.AppNotRunning(state.MissingAppName),
			PlayerPhase.NothingPlaying => Strings.Widget.State.NothingPlaying(),
			_ when state.Title.Length > 0 => UiText.Of(state.Title),
			_ when state.Artist.Length > 0 => UiText.Of(state.Artist),
			_ => Strings.Widget.State.NothingPlaying()
		};
	}

	internal static UiText? SubtitleText(PlayerViewState state)
	{
		return state.Phase switch
		{
			PlayerPhase.Starting => null,
			PlayerPhase.Unsupported => Strings.Widget.State.WindowsOnlyDetail(),
			PlayerPhase.Failed => Strings.Widget.State.FailedDetail(),
			PlayerPhase.AppNotRunning when state.MissingAppCount > 1 => Strings.Widget.State.OpenOneOf(state.MissingAppName),
			PlayerPhase.AppNotRunning => Strings.Widget.State.OpenApp(),
			PlayerPhase.NothingPlaying => Strings.Widget.State.StartSomething(),
			_ when state.Title.Length > 0 && state.Artist.Length > 0 => UiText.Of(state.Artist),
			_ when state.Title.Length > 0 || state.Artist.Length > 0 => null,
			_ => Strings.Widget.State.StartSomething()
		};
	}

	private sealed class ViewContext(
		UiState<PlayerViewState> state,
		UiState<DateTimeOffset> clock,
		WidgetOptions options,
		IPlayerCommands? commands,
		UiSize safeArea,
		bool overCover = false,
		PlayerFit.Plan? plan = null)
	{
		private readonly Lock _gate = new();
		private PlayerViewState? _paletteFor;
		private PlayerPalette? _palette;

		/// <summary>Whether what is built with this context is drawn over the cover, on the scrim.</summary>
		public bool OverCover { get; } = overCover;

		/// <summary>How the layout being built fits its text and buttons into its tile.</summary>
		public PlayerFit.Plan Plan { get; } = plan ?? PlayerFit.Plan.Unchanged(options);

		/// <summary>The same context for the parts drawn over the cover.</summary>
		public ViewContext OverCoverContext()
		{
			return OverCover ? this : new ViewContext(State, Clock, Options, Commands, SafeArea, overCover: true, Plan);
		}

		/// <summary>The same context with the layout's fitting plan.</summary>
		public ViewContext Planned(PlayerFit.Plan fitted)
		{
			return new ViewContext(State, Clock, Options, Commands, SafeArea, OverCover, fitted);
		}

		public UiState<PlayerViewState> State { get; } = state;

		public UiState<DateTimeOffset> Clock { get; } = clock;

		public WidgetOptions Options { get; } = options;

		public IPlayerCommands? Commands { get; } = commands;

		public UiSize SafeArea { get; } = safeArea;

		/// <summary>The palette for the current state. Reads <see cref="State" />, so every closure using it
		/// re-evaluates when the state changes; computed once per state rather than once per node.</summary>
		public PlayerPalette Palette
		{
			get
			{
				var current = State.Value;
				lock (_gate)
				{
					if (!ReferenceEquals(current, _paletteFor) || _palette is null)
					{
						_palette = PlayerPalette.For(Options, current, OverCover);
						_paletteFor = current;
					}

					return _palette;
				}
			}
		}
	}
}

/// <summary>
/// Keeps every layout inside its tile whatever sizes the user picks, while honouring those sizes as far as the
/// tile allows. Each layout knows the least room it can get (the narrowest shape its variant is drawn at, in
/// widget-basis units, with the margins of a small or a large tile) and adds up what the configured text, buttons
/// and timeline ask for. When that is more, it gives way in this order: extra title and artist lines become one,
/// then the app name, album and buttons shrink (to 60 % at most), and only then the title and artist themselves.
/// At sizes that fit, nothing changes.
/// </summary>
internal static class PlayerFit
{
	/// <summary>A line's height over its font size. Macro Deck's reader sets text tight (measured at about 1.0 on
	/// the rendered previews); the margin covers a viewer whose font runs taller.</summary>
	private const double LineHeight = 1.05;

	private const double Floor = 0.05;
	private const double PrimaryFloor = 0.33;
	private const double SecondaryFloor = 0.6;
	private const double KeepLinesFloor = 0.7;
	private const double GapUnits = 0.05;
	private const double SmallGapUnits = 0.022;
	private const double CoverGap = 0.07;
	private const double MinCoverOnTop = 0.33;

	/// <summary>One cell on its shorter side: the safe-area margin is a tenth of the basis.</summary>
	public static readonly Room Small = new(0.1, false);

	/// <summary>Two cells or more: the margin stops at a tenth of a cell, under a twentieth of the basis.</summary>
	public static readonly Room Large = new(0.05, true);

	public readonly record struct Room(double Padding, bool IsLarge)
	{
		public double Content => 1 - 2 * Padding;
	}

	/// <summary>How a layout draws its text and buttons: size factors and the lines it allows.</summary>
	public sealed record Plan(double Primary, double Secondary, double Controls, int TitleLines, int ArtistLines)
	{
		public static Plan Unchanged(WidgetOptions options)
		{
			return new Plan(1, 1, 1, options.TitleLines, options.ArtistLines);
		}
	}

	/// <summary>Cover on the left with the buttons under the text, at the tier's narrowest aspect.</summary>
	public static Plan CoverLeft(WidgetOptions options, Room room, double minAspect, double coverShare)
	{
		var available = room.Content - TimelineBlock(options);
		var cover = Math.Min(coverShare * options.CoverSize / 100.0, available);
		var columnWidth = minAspect - 2 * room.Padding - cover - CoverGap;
		return Solve(options, available, columnWidth, controlsInColumn: true);
	}

	/// <summary>Small cover beside the text, the buttons on their own row, the timeline under them.</summary>
	public static Plan ButtonsBelow(WidgetOptions options, Room room)
	{
		return Solve(options, room.Content - TimelineBlock(options), room.Content, controlsInColumn: false);
	}

	/// <summary>Text and buttons in one column the tile's full width.</summary>
	public static Plan TextOnly(WidgetOptions options, Room room)
	{
		return Solve(options, room.Content - TimelineBlock(options), room.Content, controlsInColumn: true);
	}

	/// <summary>Text, buttons and timeline over the cover, from the bottom up.</summary>
	public static Plan Overlay(WidgetOptions options, Room room)
	{
		var timeline = options.ShowTimeline ? TimelineHeight(options) + SmallGapUnits : 0;
		return Solve(options, room.Content - timeline, room.Content, controlsInColumn: true);
	}

	/// <summary>Cover on top: the column keeps room for a cover of at least a third of the tile's width.</summary>
	public static Plan CoverTop(WidgetOptions options, Room room)
	{
		var available = 1 / PlayerLayouts.TallAspect - 2 * room.Padding - MinCoverOnTop - GapUnits - TimelineBlock(options);
		return Solve(options, available, room.Content, controlsInColumn: true);
	}

	/// <param name="available">The height the text and buttons may take.</param>
	/// <param name="controlsWidth">The width the row of buttons may take.</param>
	/// <param name="controlsInColumn">Whether the buttons sit in the text column, or on a row of their own
	/// (one more gap).</param>
	internal static Plan Solve(WidgetOptions options, double available, double controlsWidth, bool controlsInColumn)
	{
		var horizontal = Fit(controlsWidth, ControlsWidth(options));

		// 1. The configured sizes and lines; the app name, album and buttons may give a little room for the lines
		//    the user asked for, since a long title on two lines reads better than one cut short. Then fewer lines.
		foreach (var (titleLines, artistLines) in LineChoices(options))
		{
			var multiLine = titleLines > 1 || artistLines > 1;
			if (TrySecondary(options, new Plan(1, 1, 1, titleLines, artistLines), available, controlsInColumn,
				multiLine ? KeepLinesFloor : 1, horizontal) is { } plan)
			{
				return plan;
			}
		}

		// 2. One line each; the app name, album and buttons shrink first.
		var single = new Plan(1, 1, 1, 1, 1);
		if (TrySecondary(options, single, available, controlsInColumn, SecondaryFloor, horizontal) is { } shrunk)
		{
			return shrunk;
		}

		var (fixedPart, primaryParts, secondaryParts) = Parts(options, single, controlsInColumn);

		// 3. Then the title and artist too, down to a third of their size.
		var primary = primaryParts > 0
			? Math.Clamp((available - fixedPart - secondaryParts * SecondaryFloor) / primaryParts, PrimaryFloor, 1)
			: 1;
		var secondaryScale = SecondaryFloor;

		// 4. Sizes no tile can hold (everything at 300 % on one cell): everything shrinks together until it fits.
		var scalable = primaryParts * primary + secondaryParts * secondaryScale;
		if (scalable > 0 && fixedPart + scalable > available)
		{
			var factor = Math.Clamp((available - fixedPart) / scalable, Floor, 1);
			primary *= factor;
			secondaryScale *= factor;
		}

		return single with
		{
			Primary = primary, Secondary = secondaryScale, Controls = Math.Min(secondaryScale, horizontal)
		};
	}

	/// <summary>
	/// <paramref name="plan" />'s lines at full title and artist size, with the app name, album and buttons scaled
	/// down as far as <paramref name="floor" /> if needed; <c>null</c> when even that does not fit.
	/// </summary>
	private static Plan? TrySecondary(
		WidgetOptions options,
		Plan plan,
		double available,
		bool controlsInColumn,
		double floor,
		double horizontal)
	{
		var (fixedPart, primaryParts, secondaryParts) = Parts(options, plan, controlsInColumn);
		var room = available - fixedPart - primaryParts;
		if (room < -1e-9)
		{
			return null;
		}

		var secondary = secondaryParts <= 0 || secondaryParts <= room ? 1 : room / secondaryParts;
		return secondary + 1e-9 < floor
			? null
			: plan with { Secondary = secondary, Controls = Math.Min(secondary, horizontal) };
	}

	/// <summary>The column's height under <paramref name="plan" />'s lines, split into the gaps, the title and
	/// artist at full size, and the app name, album and buttons at full size.</summary>
	private static (double Fixed, double Primary, double Secondary) Parts(
		WidgetOptions options,
		Plan plan,
		bool controlsInColumn)
	{
		var fixedPart = Height(options, plan with { Primary = 0, Secondary = 0, Controls = 0 }, controlsInColumn);
		var secondary = Height(options, plan with { Primary = 0, Secondary = 1, Controls = 1 }, controlsInColumn) - fixedPart;
		var primary = Height(options, plan with { Primary = 1, Secondary = 0, Controls = 0 }, controlsInColumn) - fixedPart;
		return (fixedPart, primary, secondary);
	}

	/// <summary>The height the column asks for under <paramref name="plan" />, gaps included.</summary>
	internal static double Height(WidgetOptions options, Plan plan, bool controlsInColumn)
	{
		var parts = new List<double>();
		if (options.ShowAppName)
		{
			parts.Add(0.082 * options.AppNameSize / 100.0 * plan.Secondary * LineHeight);
		}

		if (options.ShowTitle)
		{
			parts.Add(0.15 * options.TitleSize / 100.0 * plan.TitleLines * plan.Primary * LineHeight);
		}

		if (options.ShowArtist)
		{
			parts.Add(0.115 * options.ArtistSize / 100.0 * plan.ArtistLines * plan.Primary * LineHeight);
		}

		if (options.ShowAlbum)
		{
			parts.Add(0.095 * options.AlbumSize / 100.0 * plan.Secondary * LineHeight);
		}

		var height = parts.Sum() + SmallGapUnits * Math.Max(0, parts.Count - 1);
		if (options.ShowControls)
		{
			height += ControlsHeight(options) * plan.Controls + (controlsInColumn ? parts.Count > 0 ? SmallGapUnits : 0 : GapUnits);
		}

		return height;
	}

	/// <summary>The configured lines first, then fewer: the artist's extra lines go before the title's.</summary>
	private static IEnumerable<(int Title, int Artist)> LineChoices(WidgetOptions options)
	{
		for (var title = options.TitleLines; title >= 1; title--)
		{
			for (var artist = title == options.TitleLines ? options.ArtistLines : 1; artist >= 1; artist--)
			{
				yield return (title, artist);
			}
		}
	}

	private static double ControlsHeight(WidgetOptions options)
	{
		return 0.15 * options.ControlsSize / 100.0 * 1.45;
	}

	/// <summary>Previous and next at 1.25 times the icon, play at 1.45, two gaps of 0.45.</summary>
	private static double ControlsWidth(WidgetOptions options)
	{
		return options.ShowControls ? 0.15 * options.ControlsSize / 100.0 * (1.25 + 1.45 + 1.25 + 2 * 0.45) : 0;
	}

	private static double TimelineHeight(WidgetOptions options)
	{
		if (!options.ShowTimeline)
		{
			return 0;
		}

		var times = options.ShowTimes ? SmallGapUnits * 0.6 + 0.078 * options.TimeSize / 100.0 * LineHeight : 0;
		return 0.028 + times;
	}

	private static double TimelineBlock(WidgetOptions options)
	{
		return options.ShowTimeline ? TimelineHeight(options) + GapUnits : 0;
	}

	/// <summary>The factor that makes <paramref name="required" /> fit <paramref name="available" />.</summary>
	private static double Fit(double available, double required)
	{
		return required <= 0 || required <= available ? 1 : Math.Clamp(available / required, Floor, 1);
	}
}
