using MacroDeck.Plugin.Testing;
using MusicPlayerStudio.Media;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

/// <summary>A new track shows at once: neither its cover nor another app may hold its title back.</summary>
[TestFixture]
public sealed class TrackChangeTests
{
	private static readonly ArtworkData _first = Sessions.Cover("11111111111111111111111111111111");
	private static readonly ArtworkData _second = Sessions.Cover("22222222222222222222222222222222");

	private ManualTimeProvider _time = null!;
	private ArtworkLoader _loader = null!;
	private int _loaded;

	[SetUp]
	public void SetUp()
	{
		_time = new ManualTimeProvider(Sessions.Now);
		_loaded = 0;
		_loader = new ArtworkLoader(_time, () => Interlocked.Increment(ref _loaded), Log.Logger, CancellationToken.None);
	}

	private async Task<ArtworkData?> Load(string track, ArtworkData? cover)
	{
		var before = Volatile.Read(ref _loaded);
		_loader.Get("app", track, _ => Task.FromResult(cover));
		await Tiles.Until(() => Volatile.Read(ref _loaded) > before, "the cover of " + track);
		return _loader.Current("app");
	}

	[Test]
	public async Task A_slow_cover_never_holds_the_track_back()
	{
		Assert.That(await Load("one", _first), Is.EqualTo(_first));
		var download = new TaskCompletionSource<ArtworkData?>();

		Assert.That(_loader.Get("app", "two", _ => download.Task), Is.EqualTo(_first), "answers at once, with the cover shown before");
		download.SetResult(_second);

		await Tiles.Until(() => _loader.Current("app")!.Equals(_second), "the new cover");
	}

	[Test]
	public async Task The_previous_cover_leaves_when_the_new_track_has_none()
	{
		await Load("one", _first);
		_loader.Get("app", "two", null);
		_time.Advance(ArtworkLoader.KeepPrevious);

		Assert.That(_loader.Get("app", "two", null), Is.Null);
	}

	[Test]
	public async Task A_cover_still_of_the_previous_track_is_read_again()
	{
		await Load("one", _first);
		Assert.That(await Load("two", _first), Is.EqualTo(_first), "the app changed its title before its cover");

		_time.Advance(TimeSpan.FromMilliseconds(300));

		Assert.That(await Load("two", _second), Is.EqualTo(_second));
	}

	[Test]
	public async Task A_known_cover_is_read_again_only_when_the_app_announces_a_change()
	{
		await Load("one", _first);
		_time.Advance(TimeSpan.FromMinutes(1));
		var reads = 0;
		Task<ArtworkData?> Read(CancellationToken token)
		{
			reads++;
			return Task.FromResult<ArtworkData?>(_second);
		}

		_loader.Get("app", "one", Read);
		await Task.Delay(30);
		Assert.That(reads, Is.Zero);

		_loader.Notice("app");
		_loader.Get("app", "one", Read);
		await Tiles.Until(() => _loader.Current("app")!.Equals(_second), "the announced cover");
	}

	[Test]
	public async Task The_cover_survives_an_app_replacing_its_session()
	{
		await Load("one", _first);
		var none = new HashSet<string>();
		_loader.Keep(none);
		Assert.That(_loader.Get("app", "two", null), Is.EqualTo(_first));

		_time.Advance(ArtworkLoader.ForgetAfter);
		_loader.Keep(none);
		Assert.That(_loader.Current("app"), Is.Null, "closed for good");
	}

	[Test]
	public async Task An_app_slow_to_answer_keeps_its_last_track_and_says_when_it_answers()
	{
		var answered = 0;
		var reader = new PatientReader<string>(_time, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(3),
			() => Interlocked.Increment(ref answered));
		Assert.That(await reader.ReadAsync("app", () => Task.FromResult<string?>("one"), CancellationToken.None), Is.EqualTo("one"));

		var slow = new TaskCompletionSource<string?>();
		var reading = reader.ReadAsync("app", () => slow.Task, CancellationToken.None);
		_time.Advance(TimeSpan.FromMilliseconds(150));
		Assert.That(await reading.WaitAsync(TimeSpan.FromSeconds(5)), Is.EqualTo("one"));

		slow.SetResult("two");
		await Tiles.Until(() => Volatile.Read(ref answered) == 1, "the late answer");
		Assert.That(await reader.ReadAsync("app", () => throw new InvalidOperationException("asked twice"), CancellationToken.None),
			Is.EqualTo("two"));
	}
}
