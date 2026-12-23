using MacroDeck.Ui.Model.References;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class ColorMathTests
{
	[TestCase("#ABC", "#aabbcc")]
	[TestCase(" #A1B2C3 ", "#a1b2c3")]
	[TestCase("#a1b2c3d4", "#a1b2c3d4")]
	[TestCase("red", null)]
	[TestCase("#12345", null)]
	[TestCase("", null)]
	[TestCase(null, null)]
	public void Normalize_accepts_only_hex(string? input, string? expected)
	{
		Assert.That(ColorMath.Normalize(input), Is.EqualTo(expected));
	}

	[Test]
	public void The_accent_keeps_the_cover_hue_and_stands_out_on_a_dark_face()
	{
		var accent = ColorMath.Accent("#65354f");

		Assert.That(ColorMath.TryParse(accent, out var red, out var green, out var blue), Is.True);
		var (hue, saturation, lightness) = ColorMath.ToHsl(red, green, blue);
		Assert.That(ColorMath.TryParse("#65354f", out var coverRed, out var coverGreen, out var coverBlue), Is.True);
		var coverHue = ColorMath.ToHsl(coverRed, coverGreen, coverBlue).Hue;

		Assert.That(hue, Is.EqualTo(coverHue).Within(2));
		Assert.That(saturation, Is.GreaterThanOrEqualTo(0.5));
		Assert.That(lightness, Is.EqualTo(0.68).Within(0.01));
	}

	[Test]
	public void A_grey_cover_gives_a_neutral_accent_rather_than_a_tinted_grey()
	{
		Assert.That(ColorMath.Accent("#777777"), Is.EqualTo("#e8e8ec"));
		Assert.That(ColorMath.Accent("#777777", onLight: true), Is.EqualTo("#3a3a40"));
	}

	[Test]
	public void An_accent_on_a_light_face_is_dark_enough_to_read()
	{
		Assert.That(ColorMath.Luminance(ColorMath.Accent("#3b82f6", onLight: true)), Is.LessThan(0.3));
	}

	[TestCase(0, 0.7, 0.5)]
	[TestCase(120, 0.4, 0.3)]
	[TestCase(250, 0.9, 0.7)]
	[TestCase(330, 0.6, 0.45)]
	public void Hsl_round_trips(double hue, double saturation, double lightness)
	{
		Assert.That(ColorMath.TryParse(ColorMath.FromHsl(hue, saturation, lightness), out var red, out var green, out var blue),
			Is.True);
		var back = ColorMath.ToHsl(red, green, blue);

		Assert.That(back.Hue, Is.EqualTo(hue).Within(1.5));
		Assert.That(back.Saturation, Is.EqualTo(saturation).Within(0.02));
		Assert.That(back.Lightness, Is.EqualTo(lightness).Within(0.01));
	}

	[Test]
	public void The_backdrop_is_dark_and_text_on_it_is_light()
	{
		var backdrop = ColorMath.Backdrop("#ffcc00");

		Assert.That(ColorMath.IsDark(backdrop), Is.True);
		Assert.That(ColorMath.OnColor("#ffffff"), Is.EqualTo("#000000"));
		Assert.That(ColorMath.OnColor(backdrop), Is.EqualTo("#ffffff"));
	}

	[Test]
	public void Hex_for_a_background_turns_transparent_into_clear_black()
	{
		Assert.That(ColorMath.ToHex(ColorMath.Transparent), Is.EqualTo("#00000000"));
		Assert.That(ColorMath.ToHex("#ABCDEF"), Is.EqualTo("#abcdef"));
	}

	[Test]
	public void Opacity_is_written_as_the_alpha_channel()
	{
		Assert.That(ColorMath.WithOpacity("#ffffff", 0.5), Is.EqualTo("#ffffff80"));
		Assert.That(ColorMath.Opaque("#11223344"), Is.EqualTo("#112233"));
	}
}

[TestFixture]
public sealed class PlayerPaletteTests
{
	private static readonly PlayerViewState _playing = PlayerWidgetSample.State with { CoverColor = "#a33b2c" };

	[Test]
	public void By_default_the_face_is_tinted_with_the_cover_and_the_text_is_light()
	{
		var palette = PlayerPalette.For(WidgetOptions.Default, _playing);

		Assert.That(palette.Background, Is.EqualTo(ColorMath.Backdrop("#a33b2c")));
		Assert.That(palette.Title, Is.EqualTo("#ffffff"));
	}

	[Test]
	public void A_light_background_gets_dark_text()
	{
		var palette = PlayerPalette.For(WidgetOptions.Default with { BackgroundColor = "#f4f1ea" }, _playing);

		Assert.That(palette.Title, Is.EqualTo("#111113"));
	}

	[Test]
	public void Over_the_cover_the_text_is_light_whatever_the_background()
	{
		var palette = PlayerPalette.For(WidgetOptions.Default with { BackgroundColor = "#f4f1ea" }, _playing,
			overCover: true);

		Assert.That(palette.Title, Is.EqualTo("#ffffff"));
	}

	[Test]
	public void Chosen_colours_win()
	{
		var palette = PlayerPalette.For(WidgetOptions.Default with
		{
			TitleColor = "#fde68a", TextColor = "#93c5fd", AccentColor = "#f472b6", ControlsColor = "#00ff00"
		}, _playing);

		Assert.Multiple(() =>
		{
			Assert.That(palette.Title, Is.EqualTo("#fde68a"));
			Assert.That(palette.Secondary, Is.EqualTo("#93c5fd"));
			Assert.That(palette.PlayFace, Is.EqualTo("#f472b6"));
			Assert.That(palette.Controls, Is.EqualTo("#00ff00"));
		});
	}

	[Test]
	public void A_paused_track_greys_the_progress()
	{
		var palette = PlayerPalette.For(WidgetOptions.Default, _playing with { IsPlaying = false });

		Assert.That(palette.Progress, Is.EqualTo(PlayerPalette.PausedProgress));
	}
}

[TestFixture]
public sealed class TimeFormatTests
{
	[TestCase(0, "0:00")]
	[TestCase(31_999, "0:31")]
	[TestCase(221_000, "3:41")]
	[TestCase(3_725_000, "1:02:05")]
	[TestCase(-500, "0:00")]
	public void Times_read_like_a_player(double milliseconds, string expected)
	{
		Assert.That(TimeFormat.Format(milliseconds), Is.EqualTo(expected));
	}

	[Test]
	public void The_elapsed_time_follows_the_clock_while_playing()
	{
		var anchor = Sessions.Now;
		var progress = UiProgressReference.Advancing(31_000, anchor, 221_000);

		Assert.That(TimeFormat.Elapsed(progress, anchor.AddSeconds(30)), Is.EqualTo("1:01"));
		Assert.That(TimeFormat.Elapsed(progress, anchor.AddMinutes(10)), Is.EqualTo("3:41"), "never past the end");
		Assert.That(TimeFormat.Duration(progress), Is.EqualTo("3:41"));
		Assert.That(TimeFormat.Elapsed(null, anchor), Is.Empty);
	}
}

[TestFixture]
public sealed class AppNamesTests
{
	[TestCase("Spotify.exe", "Spotify")]
	[TestCase("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
	[TestCase("Deezer.62021768415AF_q7m17pa7q8kj0!Deezer.Music", "Deezer")]
	[TestCase("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
	[TestCase("limusic-app.exe", "YouTube Music")]
	[TestCase("com.limusic.desktop", "YouTube Music")]
	[TestCase("MSEdge", "Microsoft Edge")]
	[TestCase("308046B0AF4A39CB", "308046B0AF4A39CB")]
	[TestCase("C:\\Program Files\\Cool Player\\coolplayer.exe", "Coolplayer")]
	[TestCase("", "")]
	public void Known_apps_get_their_usual_name(string appId, string expected)
	{
		Assert.That(AppNames.FromAppId(appId), Is.EqualTo(expected));
	}

	[TestCase("com.limusic.desktop", "limusic", "YouTube Music")]
	[TestCase("limusic-app.exe", null, "YouTube Music")]
	[TestCase("app.ytmdesktop.ytmdesktop", "YouTube Music Desktop App", "YouTube Music Desktop App")]
	[TestCase("Spotify.exe", " ", "Spotify")]
	public void Windows_names_the_app_except_Limusic(string appId, string? windowsName, string expected)
	{
		Assert.That(AppNames.Resolve(appId, windowsName), Is.EqualTo(expected));
	}
}

[TestFixture]
public sealed class ArtworkFormatTests
{
	[Test]
	public void Accepted_image_formats_are_recognized_by_their_signature()
	{
		Assert.Multiple(() =>
		{
			Assert.That(Sniff(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A), Is.EqualTo("image/png"));
			Assert.That(Sniff(0xFF, 0xD8, 0xFF, 0xE0), Is.EqualTo("image/jpeg"));
			Assert.That(Sniff(0x47, 0x49, 0x46, 0x38, 0x39, 0x61), Is.EqualTo("image/gif"));
			Assert.That(Sniff(0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50), Is.EqualTo("image/webp"));
			Assert.That(Sniff(0x42, 0x4D, 0, 0, 0, 0), Is.Null, "a bitmap is re-encoded");
		});
	}

	[Test]
	public void The_average_colour_ignores_transparent_pixels()
	{
		byte[] bgra = [0, 0, 255, 255, 255, 0, 0, 0];

		Assert.That(ArtworkBytes.AverageColor(bgra), Is.EqualTo("#ff0000"));
		Assert.That(ArtworkBytes.AverageColor([1, 2, 3, 0]), Is.Null);
	}

	private static string? Sniff(params byte[] bytes)
	{
		return ArtworkBytes.SniffMediaType(bytes);
	}
}
