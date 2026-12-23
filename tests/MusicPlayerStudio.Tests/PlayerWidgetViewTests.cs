using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Widget;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

/// <summary>
/// The widget's tree, rendered headlessly. Every render also checks that the tree is valid (the materializer
/// rejects a malformed responsive layout or a duplicate id) and that every patch it produces applies.
/// </summary>
[TestFixture]
public sealed class PlayerWidgetViewTests
{
	private static readonly PlayerViewState _playing = PlayerWidgetSample.State with
	{
		Title = "Spooky", Artist = "Chanceko, Sadandsolo et thaHomey", Album = "Demo"
	};

	/// <summary>Deck shapes in cells: wide, medium, square, tall, one cell, a column, and unknown.</summary>
	private static readonly (double? Width, double? Height)[] _boxes =
		[(4, 2), (3, 2), (2, 2), (2, 3), (1, 1), (1, 2), (6, 3), (null, null)];

	private static IEnumerable<TestCaseData> EveryLayoutAtEveryShape()
	{
		foreach (var layout in PlayerLayouts.All)
		{
			foreach (var (width, height) in _boxes)
			{
				yield return new TestCaseData(layout, width, height)
					.SetName(FormattableString.Invariant($"{layout} at {width}x{height}"));
			}
		}
	}

	[TestCaseSource(nameof(EveryLayoutAtEveryShape))]
	public void Every_layout_shows_the_track_and_the_buttons_at_every_shape(string layout, double? width, double? height)
	{
		var host = Render(WidgetOptions.Default with { Layout = layout }, _playing, width, height);

		Assert.Multiple(() =>
		{
			Assert.That(host.ByText("Spooky"), Has.Count.EqualTo(1), "the title, once");
			Assert.That(host.ByText("Chanceko, Sadandsolo et thaHomey"), Has.Count.EqualTo(1), "the artist, once");
			Assert.That(host.ByText("Spotify"), Has.Count.EqualTo(1), "the app name, once");
			Assert.That(host.ByType("ui.button").Count(IsTransportButton), Is.EqualTo(3), "three transport buttons");
			Assert.That(host.ByType("macrodeck.progress-bar"), Has.Count.EqualTo(1));
			Assert.That(host.ByText("3:41"), Has.Count.EqualTo(1));
		});
	}

	[TestCase(PlayerLayouts.Auto, 4, 2, "coverLeftWide")]
	[TestCase(PlayerLayouts.Auto, 3, 2, "coverLeftMedium")]
	[TestCase(PlayerLayouts.Auto, 2, 2, "coverBackground")]
	[TestCase(PlayerLayouts.Auto, 2, 3, "coverTop")]
	[TestCase(PlayerLayouts.Auto, 1, 2, "coverTop")]
	[TestCase(PlayerLayouts.CoverLeft, 4, 2, "coverLeftWide")]
	[TestCase(PlayerLayouts.CoverLeft, 2, 2, "coverLeftCompact")]
	[TestCase(PlayerLayouts.CoverLeft, 1, 2, "coverLeftCompact")]
	[TestCase(PlayerLayouts.CoverTop, 2, 3, "coverTop")]
	[TestCase(PlayerLayouts.CoverTop, 4, 2, "coverLeftWide")]
	[TestCase(PlayerLayouts.CoverTop, 2, 2, "coverLeftCompact")]
	[TestCase(PlayerLayouts.CoverBackground, 4, 2, "coverBackground")]
	[TestCase(PlayerLayouts.TextOnly, 2, 2, "textOnly")]
	public void The_layout_adapts_to_the_shape_of_the_tile(string layout, double width, double height, string drawn)
	{
		var host = Render(WidgetOptions.Default with { Layout = layout }, _playing, width, height);

		Assert.That(host.ByText("Spooky").Single().Id, Does.StartWith($"layout.{drawn}"));
	}

	[Test]
	public void A_square_tile_puts_the_buttons_on_their_own_row_under_a_small_cover()
	{
		var host = Render(WidgetOptions.Default with { Layout = PlayerLayouts.CoverLeft }, _playing, 2, 2);

		var playPause = host.ByType("ui.button").Single(node => node.Id.EndsWith(".playPause", StringComparison.Ordinal));
		Assert.That(playPause.Id, Is.EqualTo("layout.coverLeftCompactLarge.controls.playPause"));
	}

	[TestCase(1, 1, false)]
	[TestCase(2, 1, false)]
	[TestCase(2, 2, true)]
	[TestCase(4, 2, true)]
	[TestCase(2, 4, true)]
	public void Tiles_two_cells_or_more_on_each_side_use_the_large_variant(double width, double height, bool large)
	{
		var host = Render(WidgetOptions.Default, _playing, width, height);

		Assert.That(host.ByText("Spooky").Single().Id.Split('.')[1].EndsWith("Large", StringComparison.Ordinal), Is.EqualTo(large));
	}

	[TestCaseSource(nameof(Layouts))]
	public void The_tree_stays_well_inside_Macro_Decks_limits(string layout)
	{
		var host = Render(WidgetOptions.Default with { Layout = layout, ShowAlbum = true }, _playing);
		var json = host.ToCanonicalJson();

		Assert.That(json.Length, Is.LessThan(MacroDeck.Plugin.Protocol.Limits.ProtocolLimits.MaxUiTreeBytes / 2));
		Assert.That(CountNodes(json), Is.LessThan(MacroDeck.Plugin.Protocol.Limits.ProtocolLimits.MaxUiNodesPerTree / 2));
	}

	private static IEnumerable<string> Layouts() => PlayerLayouts.All;

	private static int CountNodes(string json)
	{
		using var document = System.Text.Json.JsonDocument.Parse(json);
		var count = 0;
		Walk(document.RootElement);
		return count;

		void Walk(System.Text.Json.JsonElement element)
		{
			if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
			{
				if (element.TryGetProperty("id", out _) && element.TryGetProperty("type", out _))
				{
					count++;
				}

				foreach (var property in element.EnumerateObject())
				{
					Walk(property.Value);
				}
			}
			else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
			{
				foreach (var item in element.EnumerateArray())
				{
					Walk(item);
				}
			}
		}
	}

	[Test]
	public void Every_text_size_follows_its_own_percentage()
	{
		var host = Render(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, ShowAlbum = true, ShowControls = false,
			TitleSize = 130, ArtistSize = 50, AlbumSize = 110, AppNameSize = 120, TimeSize = 80
		}, _playing, 3, 3);

		Assert.Multiple(() =>
		{
			Assert.That(Basis(host, "Spooky"), Is.EqualTo(0.15 * 1.3).Within(1e-9));
			Assert.That(Basis(host, "Chanceko, Sadandsolo et thaHomey"), Is.EqualTo(0.115 * 0.5).Within(1e-9));
			Assert.That(Basis(host, "Demo"), Is.EqualTo(0.095 * 1.1).Within(1e-9));
			Assert.That(Basis(host, "Spotify"), Is.EqualTo(0.082 * 1.2).Within(1e-9));
			Assert.That(Basis(host, "3:41"), Is.EqualTo(0.078 * 0.8).Within(1e-9));
		});
	}

	[Test]
	public void Sizes_that_do_not_fit_are_reduced_instead_of_overflowing()
	{
		var host = Render(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, TitleSize = 300, ArtistSize = 300, TitleLines = 3
		}, _playing, 1, 1);

		var title = host.ByText("Spooky").Single();
		Assert.That(title.Property("size")!.Value.GetProperty("basis").GetDouble(), Is.LessThan(0.15 * 3));
		Assert.That(title.Number("maxLines"), Is.EqualTo(1), "extra lines are given up before the size");
	}

	[Test]
	public void Auto_shrink_can_be_turned_off()
	{
		var shrinking = Render(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly }, _playing);
		var fixedSize = Render(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly, AutoShrink = false }, _playing);

		Assert.That(shrinking.ByText("Spooky").Single().HasProperty("minSize"), Is.True);
		Assert.That(fixedSize.ByText("Spooky").Single().HasProperty("minSize"), Is.False);
	}

	[Test]
	public void Lines_fonts_and_weight_apply_to_the_title()
	{
		var host = Render(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, TitleLines = 2, TitleFont = "font-7", TitleWeight = TitleWeights.Medium,
			ShowControls = false
		}, _playing, 3, 3);

		var title = host.ByText("Spooky").Single();
		Assert.Multiple(() =>
		{
			Assert.That(title.Number("maxLines"), Is.EqualTo(2));
			Assert.That(title.Flag("wrap"), Is.True);
			Assert.That(title.Text("fontFace"), Is.EqualTo("font-7"));
			Assert.That(title.Text("weight"), Is.EqualTo("medium"));
		});
	}

	[Test]
	public void Each_element_can_be_hidden()
	{
		var host = Render(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, ShowTitle = false, ShowArtist = false, ShowAppName = false,
			ShowControls = false, ShowTimeline = false
		}, _playing);

		Assert.Multiple(() =>
		{
			Assert.That(host.ByText("Spooky"), Is.Empty);
			Assert.That(host.ByText("Chanceko, Sadandsolo et thaHomey"), Is.Empty);
			Assert.That(host.ByText("Spotify"), Is.Empty);
			Assert.That(host.ByType("ui.button"), Is.Empty);
			Assert.That(host.ByType("macrodeck.progress-bar"), Is.Empty);
		});
	}

	[Test]
	public void The_times_can_be_hidden_while_the_bar_stays()
	{
		var host = Render(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly, ShowTimes = false }, _playing);

		Assert.That(host.ByType("macrodeck.progress-bar"), Has.Count.EqualTo(1));
		Assert.That(host.ByText("3:41"), Is.Empty);
	}

	[Test]
	public void The_album_shows_only_when_asked()
	{
		Assert.That(Render(WidgetOptions.Default, _playing).ByText("Demo"), Is.Empty);
		Assert.That(Render(WidgetOptions.Default with { ShowAlbum = true }, _playing).ByText("Demo"), Has.Count.EqualTo(1));
	}

	[Test]
	public void Chosen_colours_reach_the_tree()
	{
		var host = Render(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, TitleColor = "#fde68a", TextColor = "#93c5fd"
		}, _playing);

		Assert.That(host.ByText("Spooky").Single().Text("color"), Is.EqualTo("#fde68a"));
		Assert.That(host.ByText("Chanceko, Sadandsolo et thaHomey").Single().Text("color"), Is.EqualTo("#93c5fd"));
	}

	[Test]
	public void A_transparent_background_draws_no_face()
	{
		var host = Render(WidgetOptions.Default with { BackgroundColor = ColorMath.Transparent }, _playing);

		Assert.That(host.Describe(), Does.Contain("\"background\":\"#00000000\""));
	}

	[Test]
	public void The_play_button_shows_pause_while_playing_and_play_while_paused()
	{
		var playing = Render(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly }, _playing);
		var paused = Render(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly }, _playing with { IsPlaying = false });

		Assert.That(PlayPauseShape(playing).Text("path"), Does.StartWith("M0.3 0.24"), "pause bars");
		Assert.That(PlayPauseShape(paused).Text("path"), Does.StartWith("M0.34 0.22"), "play triangle");
	}

	[Test]
	public void Without_a_session_there_are_no_buttons()
	{
		var host = Render(WidgetOptions.Default, new PlayerViewState { Phase = PlayerPhase.NothingPlaying });

		Assert.That(host.ByType("ui.button").Count(IsTransportButton), Is.Zero);
	}

	[Test]
	public void The_cover_is_drawn_when_there_is_one()
	{
		var cover = new MacroDeck.Ui.Model.Resources.UiResource
		{
			ResourceId = "cover-1", ContentHash = "abc", MediaType = "image/jpeg", ByteLength = 10
		};
		var host = Render(WidgetOptions.Default with { Layout = PlayerLayouts.CoverLeft }, _playing with { Artwork = cover }, 4, 2);

		var artwork = host.ByType("ui.button").Single(node => node.Id.EndsWith(".artwork", StringComparison.Ordinal));
		Assert.That(artwork.Property("source")?.GetProperty("resourceId").GetString(), Is.EqualTo("cover-1"));
	}

	[Test]
	public void A_state_change_patches_the_tree_in_place()
	{
		var state = new UiState<PlayerViewState>(_playing);
		var view = new UiView(Surfaces.Widget(), PlayerWidgetView.Build(state,
			new UiState<DateTimeOffset>(PlayerWidgetSample.Clock), WidgetOptions.Default, null));
		var host = UiTestHost.Render(view);

		state.Set(_playing with { Title = "Next song", IsPlaying = false });

		Assert.That(host.ByText("Next song"), Has.Count.EqualTo(1));
		Assert.That(host.ByText("Spooky"), Is.Empty);
	}

	internal static UiTestHost Render(WidgetOptions options, PlayerViewState state, double? width = null, double? height = null)
	{
		var element = PlayerWidgetView.Build(new UiState<PlayerViewState>(state),
			new UiState<DateTimeOffset>(PlayerWidgetSample.Clock), options, null);
		var host = UiTestHost.Render(element, Surfaces.Widget());
		host.SetBox(width, height);
		return host;
	}

	private static bool IsTransportButton(UiTestNode node)
	{
		return node.Id.EndsWith(".previous", StringComparison.Ordinal)
			|| node.Id.EndsWith(".playPause", StringComparison.Ordinal)
			|| node.Id.EndsWith(".next", StringComparison.Ordinal);
	}

	private static UiTestNode PlayPauseShape(UiTestHost host)
	{
		return host.ById("layout.textOnly.column.controls.playPause.playPauseIcon.playPauseShape");
	}

	private static double Basis(UiTestHost host, string text)
	{
		return host.ByText(text).Single().Property("size")!.Value.GetProperty("basis").GetDouble();
	}
}
