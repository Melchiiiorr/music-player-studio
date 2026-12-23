using Json.Schema;
using MusicPlayerStudio.Widget;
using NUnit.Framework;
using System.Text.Json;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class WidgetOptionsTests
{
	[Test]
	public void An_empty_configuration_reads_as_the_defaults()
	{
		var options = WidgetOptions.Parse(Surfaces.Data());

		Assert.That(options, Is.EqualTo(WidgetOptions.Default));
		Assert.That(options.Layout, Is.EqualTo(PlayerLayouts.Auto));
		Assert.That(options.FollowsPlayingApp, Is.True);
	}

	[Test]
	public void The_stored_default_data_reads_back_as_the_defaults()
	{
		using var document = JsonDocument.Parse(PlayerWidgetType.BuildDefaultData());

		Assert.That(WidgetOptions.Parse(document.RootElement), Is.EqualTo(WidgetOptions.Default));
	}

	[Test]
	public void Sizes_are_read_and_clamped_to_their_range()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new Dictionary<string, object?>
		{
			["titleSize"] = 180,
			["artistSize"] = 9999,
			["albumSize"] = -5,
			["timeSize"] = "150",
			["coverSize"] = 5,
			["coverRadius"] = 80,
			["titleLines"] = 2.6,
			["artistLines"] = 0
		}));

		Assert.Multiple(() =>
		{
			Assert.That(options.TitleSize, Is.EqualTo(180));
			Assert.That(options.ArtistSize, Is.EqualTo(WidgetOptions.MaxPercent));
			Assert.That(options.AlbumSize, Is.EqualTo(WidgetOptions.MinPercent));
			Assert.That(options.TimeSize, Is.EqualTo(150), "a number stored as text still reads");
			Assert.That(options.CoverSize, Is.EqualTo(20));
			Assert.That(options.CoverRadius, Is.EqualTo(50));
			Assert.That(options.TitleLines, Is.EqualTo(3));
			Assert.That(options.ArtistLines, Is.EqualTo(1));
		});
	}

	[Test]
	public void Malformed_values_fall_back_to_their_defaults()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new Dictionary<string, object?>
		{
			["layout"] = "spiral",
			["align"] = 3,
			["titleSize"] = "big",
			["showTitle"] = "yes",
			["titleWeight"] = "heavy",
			["titleColor"] = "red",
			["app"] = ""
		}));

		Assert.Multiple(() =>
		{
			Assert.That(options.Layout, Is.EqualTo(PlayerLayouts.Auto));
			Assert.That(options.Align, Is.EqualTo(TextAlignments.Auto));
			Assert.That(options.TitleSize, Is.EqualTo(100));
			Assert.That(options.ShowTitle, Is.True);
			Assert.That(options.TitleWeight, Is.EqualTo(TitleWeights.Bold));
			Assert.That(options.TitleColor, Is.Null);
			Assert.That(options.App, Is.EqualTo(WidgetKeys.AutoApp));
		});
	}

	[Test]
	public void Colours_are_normalized_and_an_empty_one_means_automatic()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new Dictionary<string, object?>
		{
			["titleColor"] = "#ABC",
			["textColor"] = "#11223344",
			["accentColorOverride"] = "",
			["backgroundColor"] = "transparent"
		}));

		Assert.Multiple(() =>
		{
			Assert.That(options.TitleColor, Is.EqualTo("#aabbcc"));
			Assert.That(options.TextColor, Is.EqualTo("#11223344"));
			Assert.That(options.AccentColor, Is.Null);
			Assert.That(options.BackgroundColor, Is.EqualTo(ColorMath.Transparent));
		});
	}

	[Test]
	public void A_chosen_app_is_followed_instead_of_whatever_plays()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new { app = "Spotify.exe", fallbackToPlaying = true }));

		Assert.That(options.FollowsPlayingApp, Is.False);
		Assert.That(options.FallbackToPlaying, Is.True);
	}

	[Test]
	public void Automatic_alignment_is_start_for_text_beside_or_over_a_cover()
	{
		Assert.That(WidgetOptions.Default.EffectiveAlign, Is.EqualTo(TextAlignments.Start));
		Assert.That((WidgetOptions.Default with { Align = TextAlignments.End }).EffectiveAlign,
			Is.EqualTo(TextAlignments.End));
	}
}

/// <summary>Macro Deck validates every save against the declared schema, so a configuration the editor can
/// produce must pass it, and the standard background colour must be accepted for the appearance actions.</summary>
[TestFixture]
public sealed class WidgetSchemaTests
{
	private static readonly JsonSchema _schema = JsonSchema.FromText(PlayerWidgetType.BuildSchema());

	[Test]
	public void The_default_data_is_valid()
	{
		Assert.That(Validate(PlayerWidgetType.BuildDefaultData()), Is.True);
	}

	[Test]
	public void A_fully_customized_configuration_is_valid()
	{
		var data = JsonSerializer.Serialize(new Dictionary<string, object?>
		{
			["app"] = "Spotify.exe",
			["layout"] = PlayerLayouts.CoverTop,
			["titleSize"] = 250,
			["titleLines"] = 2,
			["titleFont"] = "font-123",
			["titleColor"] = "#ffcc00",
			["textColor"] = null,
			["backgroundColor"] = "#000000",
			["border"] = new { style = "solid" },
			["flows"] = Array.Empty<object>(),
			["somethingNewer"] = 1
		});

		Assert.That(Validate(data), Is.True);
	}

	[Test]
	public void A_wrongly_typed_value_is_refused()
	{
		Assert.That(Validate("{\"titleSize\":\"huge\"}"), Is.False);
	}

	private static bool Validate(string json)
	{
		using var document = JsonDocument.Parse(json);
		return _schema.Evaluate(document.RootElement).IsValid;
	}
}
