namespace MusicPlayerStudio.Widget;

/// <summary>
/// The literal colours one frame of the widget is drawn with. The widget paints its own face (by default a
/// dark backdrop tinted with the cover), so every colour is literal: text and controls must read on that face
/// whatever theme the deck uses.
/// </summary>
public sealed record PlayerPalette
{
	public const string DefaultBackground = "#1c1c1f";
	public const string PausedProgress = "#8c8c92";

	private const string LightInk = "#ffffff";
	private const string DarkInk = "#111113";

	/// <summary>The face colour, <c>transparent</c> for none.</summary>
	public required string Background { get; init; }

	public required string Title { get; init; }

	public required string Secondary { get; init; }

	public required string Muted { get; init; }

	public required string Accent { get; init; }

	public required string Controls { get; init; }

	public required string PlayFace { get; init; }

	public required string PlayIcon { get; init; }

	public required string Progress { get; init; }

	/// <param name="overCover">Whether the colours are for text and buttons drawn over the cover, on its dark
	/// scrim, rather than on the widget's own face.</param>
	public static PlayerPalette For(WidgetOptions options, PlayerViewState state, bool overCover = false)
	{
		ArgumentNullException.ThrowIfNull(options);
		ArgumentNullException.ThrowIfNull(state);

		var cover = state.CoverColor;
		string background;
		if (options.BackgroundColor is { } configured)
		{
			background = configured;
		}
		else if (overCover)
		{
			background = cover is not null ? ColorMath.Backdrop(cover) : "#000000";
		}
		else
		{
			background = options.BackgroundFromCover && cover is not null ? ColorMath.Backdrop(cover) : DefaultBackground;
		}

		// Text over a cover is always on the dark scrim; on a transparent face the deck shows through and no
		// colour is known, so light text is the safer guess (decks are usually dark).
		var dark = overCover
			|| background == ColorMath.Transparent
			|| ColorMath.IsDark(background);
		var ink = dark ? LightInk : DarkInk;

		var title = options.TitleColor ?? ink;
		var secondary = options.TextColor ?? ColorMath.WithOpacity(ink, 0.72);
		var muted = options.TextColor is { } text ? ColorMath.WithOpacity(text, 0.62) : ColorMath.WithOpacity(ink, 0.5);

		var accent = options.AccentColor
			?? (cover is not null
				? ColorMath.Accent(cover, onLight: !dark)
				: ink);

		return new PlayerPalette
		{
			Background = background,
			Title = title,
			Secondary = secondary,
			Muted = muted,
			Accent = accent,
			Controls = ColorMath.Opaque(options.ControlsColor ?? title),
			PlayFace = ColorMath.Opaque(accent),
			PlayIcon = ColorMath.OnColor(ColorMath.Opaque(accent)),
			Progress = state.IsPaused ? PausedProgress : ColorMath.Opaque(accent)
		};
	}
}
