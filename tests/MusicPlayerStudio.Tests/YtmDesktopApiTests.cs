using System.Net;
using MusicPlayerStudio.Accounts;
using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Testing;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

/// <summary>YouTube Music Desktop App and Limusic answer one state request every 5 s, and refuse the others.</summary>
[TestFixture]
public sealed class YtmDesktopApiTests
{
	private const string State = "http://127.0.0.1:9863/api/v1/state";

	private FakeHttp _http = null!;
	private HttpClient _client = null!;
	private ManualTimeProvider _time = null!;
	private DateTimeOffset _allowedFrom;
	private string _title = "First";
	private int _refused;

	[SetUp]
	public void SetUp()
	{
		_time = new ManualTimeProvider(Sessions.Now);
		_allowedFrom = Sessions.Now;
		_title = "First";
		_refused = 0;
		_http = new FakeHttp();
		_http.On(HttpMethod.Get, State, (_, _) =>
		{
			var now = _time.GetUtcNow();
			if (now < _allowedFrom)
			{
				_refused++;
				var refusal = FakeHttp.Json(HttpStatusCode.TooManyRequests, "{}");
				refusal.Headers.Add("Retry-After", "5");
				return refusal;
			}

			_allowedFrom = now + TimeSpan.FromSeconds(5);
			return FakeHttp.Json(HttpStatusCode.OK,
				$$$"""{"player":{"volume":42},"video":{"id":"id-{{{_title}}}","title":"{{{_title}}}"}}""");
		});
		_http.On(HttpMethod.Post, "http://127.0.0.1:9863/api/v1/command", HttpStatusCode.NoContent);
		_client = new HttpClient(_http);
	}

	[TearDown]
	public void TearDown()
	{
		_client.Dispose();
		_http.Dispose();
	}

	private YtmDesktopApi Api()
	{
		return new YtmDesktopApi(new HttpJson(_client, () => "test"), "127.0.0.1", 9863, "token", _time);
	}

	[Test]
	public async Task The_volume_and_the_track_share_one_reading()
	{
		var api = Api();

		Assert.That(await api.GetVolumeAsync(CancellationToken.None), Is.EqualTo(42));
		_time.Advance(TimeSpan.FromSeconds(2));
		Assert.That(await api.GetVolumeAsync(CancellationToken.None), Is.EqualTo(42));
		Assert.That((await api.GetCurrentAsync("First", CancellationToken.None))?.VideoId, Is.EqualTo("id-First"));

		Assert.That(_http.Seen(HttpMethod.Get, "state"), Has.Count.EqualTo(1));
		Assert.That(_refused, Is.Zero);
	}

	[Test]
	public async Task A_volume_just_set_is_kept_until_the_next_reading()
	{
		var api = Api();
		await api.GetVolumeAsync(CancellationToken.None);

		await api.SetVolumeAsync(70, CancellationToken.None);

		Assert.That(await api.GetVolumeAsync(CancellationToken.None), Is.EqualTo(70));
	}

	[Test]
	public async Task A_track_that_changed_since_the_last_reading_is_read_again()
	{
		var api = Api();
		await api.GetVolumeAsync(CancellationToken.None);
		_title = "Second";

		var current = api.GetCurrentAsync("Second", CancellationToken.None);
		Assert.That(current.IsCompleted, Is.False, "the server would refuse it now");
		_time.Advance(YtmDesktopApi.StateSpacing);

		Assert.That((await current.WaitAsync(TimeSpan.FromSeconds(5)))?.VideoId, Is.EqualTo("id-Second"));
		Assert.That(_refused, Is.Zero);
	}

	[Test]
	public async Task A_refused_first_reading_is_tried_again_once_allowed()
	{
		_allowedFrom = Sessions.Now + TimeSpan.FromSeconds(5);

		var volume = Api().GetVolumeAsync(CancellationToken.None);
		await Tiles.Until(() => _refused == 1, "the refusal");
		for (var i = 0; i < 100 && !volume.IsCompleted; i++)
		{
			_time.Advance(YtmDesktopApi.StateSpacing);
			await Task.Delay(10);
		}

		Assert.That(await volume, Is.EqualTo(42));
	}
}
