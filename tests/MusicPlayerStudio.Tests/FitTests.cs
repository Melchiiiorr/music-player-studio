using MusicPlayerStudio.Widget;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

/// <summary>Whatever sizes the user picks, the column never asks for more height than its layout has.</summary>
[TestFixture]
public sealed class PlayerFitTests
{
	private static readonly PlayerFit.Room[] _rooms = [PlayerFit.Small, PlayerFit.Large];

	private static IEnumerable<WidgetOptions> Extremes()
	{
		yield return WidgetOptions.Default;
		yield return WidgetOptions.Default with { TitleSize = 300, ArtistSize = 300, TitleLines = 3, ArtistLines = 3 };
		yield return WidgetOptions.Default with
		{
			TitleSize = 300, ArtistSize = 300, AlbumSize = 300, AppNameSize = 300, TimeSize = 300, ControlsSize = 300,
			TitleLines = 3, ArtistLines = 3, ShowAlbum = true
		};
		yield return WidgetOptions.Default with { TitleSize = 170, ArtistSize = 140, TitleLines = 2, ShowAlbum = true };
		yield return WidgetOptions.Default with { ShowControls = false, ShowTimeline = false, TitleSize = 250 };
		yield return WidgetOptions.Default with { TitleSize = 40, ArtistSize = 40, ControlsSize = 40 };
	}

	[TestCaseSource(nameof(Extremes))]
	public void Every_layout_fits_its_text_and_buttons(WidgetOptions options)
	{
		foreach (var room in _rooms)
		{
			AssertFits(options, PlayerFit.TextOnly(options, room), room, true);
			AssertFits(options, PlayerFit.Overlay(options, room), room, true);
			AssertFits(options, PlayerFit.ButtonsBelow(options, room), room, false);
			AssertFits(options, PlayerFit.CoverTop(options, room), room, true);
			AssertFits(options, PlayerFit.CoverLeft(options, room, PlayerLayouts.WideAspect, 1.0), room, true);
			AssertFits(options, PlayerFit.CoverLeft(options, room, PlayerLayouts.MediumAspect, 0.52), room, true);
		}
	}

	[Test]
	public void Default_sizes_are_drawn_as_configured_on_tiles_of_two_cells_or_more()
	{
		var options = WidgetOptions.Default;
		var unchanged = PlayerFit.Plan.Unchanged(options);

		Assert.That(PlayerFit.TextOnly(options, PlayerFit.Large), Is.EqualTo(unchanged));
		Assert.That(PlayerFit.Overlay(options, PlayerFit.Large), Is.EqualTo(unchanged));
		Assert.That(PlayerFit.CoverLeft(options, PlayerFit.Large, PlayerLayouts.WideAspect, 1.0), Is.EqualTo(unchanged));
		Assert.That(PlayerFit.CoverLeft(options, PlayerFit.Large, PlayerLayouts.MediumAspect, 0.52), Is.EqualTo(unchanged));
		Assert.That(PlayerFit.ButtonsBelow(options, PlayerFit.Large), Is.EqualTo(unchanged));
		Assert.That(PlayerFit.CoverTop(options, PlayerFit.Large), Is.EqualTo(unchanged));
	}

	[Test]
	public void On_one_cell_the_title_and_artist_keep_their_default_size()
	{
		foreach (var plan in new[]
		{
			PlayerFit.TextOnly(WidgetOptions.Default, PlayerFit.Small),
			PlayerFit.Overlay(WidgetOptions.Default, PlayerFit.Small),
			PlayerFit.CoverLeft(WidgetOptions.Default, PlayerFit.Small, PlayerLayouts.WideAspect, 1.0)
		})
		{
			Assert.That(plan.Primary, Is.EqualTo(1));
			Assert.That(plan.Secondary, Is.GreaterThan(0.9));
		}
	}

	[Test]
	public void A_big_title_on_a_large_wide_tile_keeps_its_size_and_gives_up_lines_first()
	{
		var options = WidgetOptions.Default with { TitleSize = 150, ArtistSize = 130, TitleLines = 2 };

		var plan = PlayerFit.CoverLeft(options, PlayerFit.Large, PlayerLayouts.WideAspect, 1.0);

		Assert.That(plan.Primary, Is.EqualTo(1), "the title and artist keep the size the user picked");
		Assert.That(plan.TitleLines, Is.EqualTo(1));
	}

	[Test]
	public void When_space_runs_out_the_secondary_elements_shrink_before_the_title()
	{
		var options = WidgetOptions.Default with { TitleSize = 200, ArtistSize = 160, ShowAlbum = true };

		var plan = PlayerFit.ButtonsBelow(options, PlayerFit.Small);

		Assert.That(plan.Secondary, Is.EqualTo(0.6), "the app name, album and buttons shrink as far as they may");
		Assert.That(plan.Primary, Is.LessThan(1));
		Assert.That(0.15 * options.TitleSize * plan.Primary, Is.GreaterThan(0.082 * options.AppNameSize * plan.Secondary),
			"the title stays bigger than the app name");
	}

	private static void AssertFits(WidgetOptions options, PlayerFit.Plan plan, PlayerFit.Room room, bool controlsInColumn)
	{
		Assert.That(plan.Primary, Is.InRange(0.05, 1));
		Assert.That(plan.Secondary, Is.InRange(0.05, 1));
		Assert.That(plan.Controls, Is.InRange(0.05, 1));
		Assert.That(plan.TitleLines, Is.InRange(1, options.TitleLines));
		Assert.That(plan.ArtistLines, Is.InRange(1, options.ArtistLines));
		var height = PlayerFit.Height(options, plan, controlsInColumn);
		Assert.That(height, Is.LessThanOrEqualTo(room.Content + 1e-9), "never taller than the tile's content box");
	}
}
