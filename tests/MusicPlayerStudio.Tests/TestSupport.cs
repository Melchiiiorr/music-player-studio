using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Model.Surfaces;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget;

namespace MusicPlayerStudio.Tests;

/// <summary>A media source the tests drive by hand: set the sessions, raise a change, see the commands sent.</summary>
internal sealed class FakeMediaSessionSource : IMediaSessionSource
{
	private readonly Lock _gate = new();
	private IReadOnlyList<MediaSessionSnapshot> _sessions = [];
	private MediaSourceStatus _status = MediaSourceStatus.Ready;

	public List<(string Command, string SessionKey)> Commands { get; } = [];

	public bool CommandResult { get; set; } = true;

	public int Subscribers => Changed?.GetInvocationList().Length ?? 0;

	public MediaSourceStatus Status
	{
		get
		{
			lock (_gate)
			{
				return _status;
			}
		}
	}

	public IReadOnlyList<MediaSessionSnapshot> Sessions
	{
		get
		{
			lock (_gate)
			{
				return _sessions;
			}
		}
	}

	public event EventHandler? Changed;

	public void Set(MediaSourceStatus status, params MediaSessionSnapshot[] sessions)
	{
		lock (_gate)
		{
			_status = status;
			_sessions = sessions;
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Set(params MediaSessionSnapshot[] sessions)
	{
		Set(MediaSourceStatus.Ready, sessions);
	}

	public void EnsureStarted()
	{
	}

	public Task<bool> TogglePlayPauseAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Record("toggle", sessionKey);
	}

	public Task<bool> SkipNextAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Record("next", sessionKey);
	}

	public Task<bool> SkipPreviousAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Record("previous", sessionKey);
	}

	private Task<bool> Record(string command, string sessionKey)
	{
		lock (_gate)
		{
			Commands.Add((command, sessionKey));
		}

		return Task.FromResult(CommandResult);
	}
}

internal static class Sessions
{
	public static readonly DateTimeOffset Now = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

	public static MediaSessionSnapshot Spotify(
		string title = "Spooky",
		string artist = "Chanceko, Sadandsolo et thaHomey",
		MediaPlaybackStatus status = MediaPlaybackStatus.Playing,
		bool current = true)
	{
		return new MediaSessionSnapshot
		{
			Key = "Spotify.exe",
			AppId = "Spotify.exe",
			AppName = "Spotify",
			IsCurrent = current,
			Title = title,
			Artist = artist,
			Album = "Demo",
			Status = status,
			Position = TimeSpan.FromSeconds(31),
			Duration = TimeSpan.FromSeconds(221),
			PositionUpdatedAt = Now,
			CanTogglePlayPause = true,
			CanSkipNext = true,
			CanSkipPrevious = true
		};
	}

	public static MediaSessionSnapshot Browser(
		string title = "Lo-fi beats",
		MediaPlaybackStatus status = MediaPlaybackStatus.Paused,
		string key = "MSEdge",
		bool current = false)
	{
		return new MediaSessionSnapshot
		{
			Key = key,
			AppId = "MSEdge",
			AppName = "Microsoft Edge",
			IsCurrent = current,
			Title = title,
			Artist = "Some channel",
			Status = status,
			Position = TimeSpan.FromSeconds(10),
			Duration = TimeSpan.FromSeconds(3600),
			PositionUpdatedAt = Now,
			CanTogglePlayPause = true,
			CanSkipNext = false,
			CanSkipPrevious = false
		};
	}

	public static ArtworkData Cover(string hash = "0123456789abcdef0123456789abcdef", string color = "#a33b2c")
	{
		return new ArtworkData(hash, SampleCover.ReadBundled()!, "image/jpeg", color);
	}
}

internal static class Surfaces
{
	public static JsonElement Data(object? data = null)
	{
		var node = data is null ? new JsonObject() : JsonSerializer.SerializeToNode(data)!.AsObject();
		return JsonSerializer.SerializeToElement(node);
	}

	public static UiSurface Widget(object? data = null, bool sample = false)
	{
		var attributes = new Dictionary<string, JsonElement>
		{
			[UiWidgetSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(PlayerWidgetType.QualifiedId),
			[UiWidgetSurfaceAttributes.Data] = Data(data)
		};
		if (sample)
		{
			attributes[UiWidgetSurfaceAttributes.Sample] = JsonSerializer.SerializeToElement(true);
		}

		return new UiSurface
		{
			// The widget picker asks for its sample on a preview surface.
			Kind = sample ? UiSurfaceKinds.Preview : UiSurfaceKinds.Widget,
			SessionMode = UiSessionModes.Shared,
			Attributes = attributes
		};
	}

	public static UiSurface Configuration(object? data = null)
	{
		return new UiSurface
		{
			Kind = UiSurfaceKinds.Config,
			SessionMode = UiSessionModes.Exclusive,
			Attributes = new Dictionary<string, JsonElement>
			{
				[UiConfigSurfaceAttributes.EntryPoint] = JsonSerializer.SerializeToElement(UiConfigEntryPoints.WidgetConfig),
				[UiConfigSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(PlayerWidgetType.QualifiedId),
				[UiConfigSurfaceAttributes.WidgetData] = Data(data)
			}
		};
	}
}
