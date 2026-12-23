using System.Net;
using System.Text;
using System.Text.Json;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

/// <summary>Answers HTTP requests from a table of routes and keeps every request it saw.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
	private readonly List<(HttpMethod Method, string Prefix, Func<HttpRequestMessage, string, HttpResponseMessage> Answer)> _routes = [];
	private readonly Lock _gate = new();

	public List<(HttpMethod Method, string Url, string Body)> Requests { get; } = [];

	public FakeHttp On(HttpMethod method, string urlPrefix, HttpStatusCode status, string? json = null)
	{
		return On(method, urlPrefix, (_, _) => Json(status, json));
	}

	public FakeHttp On(HttpMethod method, string urlPrefix, Func<HttpRequestMessage, string, HttpResponseMessage> answer)
	{
		lock (_gate)
		{
			// Newest first, so a test can override a route set up earlier.
			_routes.Insert(0, (method, urlPrefix, answer));
		}

		return this;
	}

	public static HttpResponseMessage Json(HttpStatusCode status, string? json)
	{
		return new HttpResponseMessage(status)
		{
			Content = json is null ? new ByteArrayContent([]) : new StringContent(json, Encoding.UTF8, "application/json")
		};
	}

	public IReadOnlyList<(HttpMethod Method, string Url, string Body)> Seen(HttpMethod method, string urlPart)
	{
		lock (_gate)
		{
			return Requests.Where(request => request.Method == method && request.Url.Contains(urlPart, StringComparison.Ordinal)).ToList();
		}
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
		var url = request.RequestUri!.ToString();
		Func<HttpRequestMessage, string, HttpResponseMessage>? answer;
		lock (_gate)
		{
			Requests.Add((request.Method, url, body));
			answer = _routes.FirstOrDefault(route => route.Method == request.Method && url.StartsWith(route.Prefix, StringComparison.Ordinal)).Answer;
		}

		return answer is null
			? throw new HttpRequestException("Connection refused (no route for " + request.Method + " " + url + ")")
			: answer(request, body);
	}
}

/// <summary>Outputs and routes kept in memory; every move is recorded.</summary>
internal sealed class FakeAudioRouting : IAudioRouting
{
	private readonly Lock _gate = new();

	public AudioRoutingStatus Status { get; set; } = AudioRoutingStatus.Ready;

	public List<AudioOutput> Outputs { get; } =
	[
		new("speakers", "Haut-parleurs (Realtek)", true),
		new("headset", "Casque (Arctis 7)", false),
		new("tv", "LG TV (NVIDIA High Definition Audio)", false)
	];

	public Dictionary<string, string?> Routes { get; } = new(StringComparer.Ordinal);

	public bool HasProcess { get; set; } = true;

	public bool SetResult { get; set; } = true;

	public List<(string AppId, string? OutputId)> Moves { get; } = [];

	public IReadOnlyList<AudioOutput> GetOutputs()
	{
		lock (_gate)
		{
			return Outputs.ToList();
		}
	}

	public AppRoute GetRoute(string appId, string appName)
	{
		lock (_gate)
		{
			return new AppRoute(Routes.GetValueOrDefault(appId), HasProcess);
		}
	}

	public bool SetRoute(string appId, string appName, string? outputId)
	{
		lock (_gate)
		{
			Moves.Add((appId, outputId));
			if (SetResult)
			{
				Routes[appId] = outputId;
			}

			return SetResult;
		}
	}
}

internal static class Tiles
{
	public static UiSurface Widget(string qualifiedType, object? data = null, bool sample = false)
	{
		var attributes = new Dictionary<string, JsonElement>
		{
			[UiWidgetSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(qualifiedType),
			[UiWidgetSurfaceAttributes.Data] = Surfaces.Data(data)
		};
		if (sample)
		{
			attributes[UiWidgetSurfaceAttributes.Sample] = JsonSerializer.SerializeToElement(true);
		}

		return new UiSurface
		{
			Kind = sample ? UiSurfaceKinds.Preview : UiSurfaceKinds.Widget,
			SessionMode = UiSessionModes.Shared,
			Attributes = attributes
		};
	}

	public static UiSurface Configuration(string qualifiedType, object? data = null)
	{
		return new UiSurface
		{
			Kind = UiSurfaceKinds.Config,
			SessionMode = UiSessionModes.Exclusive,
			Attributes = new Dictionary<string, JsonElement>
			{
				[UiConfigSurfaceAttributes.EntryPoint] = JsonSerializer.SerializeToElement(UiConfigEntryPoints.WidgetConfig),
				[UiConfigSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(qualifiedType),
				[UiConfigSurfaceAttributes.WidgetData] = Surfaces.Data(data)
			}
		};
	}

	public static UiSurface Dialog(string viewId, params (string Key, string Value)[] data)
	{
		return new UiSurface
		{
			Kind = UiSurfaceKinds.Dialog,
			SessionMode = UiSessionModes.Exclusive,
			Attributes = new Dictionary<string, JsonElement>
			{
				[UiDialogSurfaceAttributes.ViewId] = JsonSerializer.SerializeToElement(viewId),
				[UiDialogSurfaceAttributes.Data] = JsonSerializer.SerializeToElement(
					data.ToDictionary(entry => entry.Key, entry => entry.Value))
			}
		};
	}

	/// <summary>Presses a node through the session, the way Macro Deck does, with the client it came from.</summary>
	public static void Press(MacroDeck.Sdk.Ui.IUiSession session, UiTestHost host, string nodeId, FakeUiEventOrigin origin)
	{
		var node = nodeId == "face" ? Nodes.Pressable(host, ".square") : host.ById(nodeId);
		session.Dispatch(new UiEvent { NodeId = node.Id, Name = "press", Revision = host.Revision }, origin);
	}

	/// <summary>Waits for the tile's picker to list <paramref name="id" />, then taps that row.</summary>
	public static void Pick(MacroDeck.Sdk.Ui.IUiSession session, UiTestHost host, FakeUiEventOrigin origin,
		Func<MusicPlayerStudio.Widget.Tiles.PickerState> picker, string id)
	{
		var key = "." + MusicPlayerStudio.Widget.Tiles.TilePicker.KeyOf(id);
		Until(() => picker().Items.Any(item => item.Id == id)
			&& Nodes.All(host.Root).Any(node => Nodes.DeclaresPress(node) && node.Id.EndsWith(key, StringComparison.Ordinal)),
			"the row " + id).GetAwaiter().GetResult();
		Nodes.Press(session, host, Nodes.Pressable(host, key), origin);
	}

	public static async Task Until(Func<bool> condition, string what, int timeoutMs = 5000)
	{
		var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				Assert.Fail("Timed out waiting for " + what);
			}

			await Task.Delay(10);
		}
	}

	/// <summary>A music-services instance on fake HTTP, with the given accounts stored.</summary>
	public static async Task<MusicServices> ServicesAsync(FakeHttp http, TimeProvider time, Action<FakeIntegrationConfig>? accounts = null)
	{
		var services = new MusicServices(Log.Logger, time, new HttpClient(http));
		var config = new FakeIntegrationConfig();
		accounts?.Invoke(config);
		await services.LoadAsync(config, CancellationToken.None);
		return services;
	}

	public static Guid AddSpotify(FakeIntegrationConfig config, DateTimeOffset now, string access = "access-1")
	{
		var id = config.AddEntry("Spotify (Mel)");
		config.SeedString(id, AccountKeys.Service, AccountServices.Spotify);
		config.SeedString(id, AccountKeys.ClientId, "client-id");
		config.SeedSecret(id, AccountKeys.AccessToken, access);
		config.SeedSecret(id, AccountKeys.RefreshToken, "refresh-1");
		config.SeedString(id, AccountKeys.ExpiresAt, now.AddHours(1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
		config.SeedString(id, AccountKeys.UserId, "mel");
		return id;
	}

	public static Guid AddGoogle(FakeIntegrationConfig config, DateTimeOffset now)
	{
		var id = config.AddEntry("YouTube Music (Mel)");
		config.SeedString(id, AccountKeys.Service, AccountServices.Google);
		config.SeedString(id, AccountKeys.ClientId, "google-client");
		config.SeedSecret(id, AccountKeys.ClientSecret, "google-secret");
		config.SeedSecret(id, AccountKeys.AccessToken, "g-access");
		config.SeedSecret(id, AccountKeys.RefreshToken, "g-refresh");
		config.SeedString(id, AccountKeys.ExpiresAt, now.AddHours(1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
		return id;
	}

	public static Guid AddPear(FakeIntegrationConfig config)
	{
		var id = config.AddEntry("Pear Desktop");
		config.SeedString(id, AccountKeys.Service, AccountServices.Pear);
		config.SeedString(id, AccountKeys.Host, "127.0.0.1");
		config.SeedString(id, AccountKeys.Port, "26538");
		config.SeedSecret(id, AccountKeys.Token, "pear-token");
		return id;
	}

	public static MediaSessionSnapshot YouTubeMusic(string title = "Midnight City", string artist = "M83")
	{
		return new MediaSessionSnapshot
		{
			Key = "com.github.th-ch.youtube-music",
			AppId = "com.github.th-ch.youtube-music",
			AppName = "YouTube Music",
			IsCurrent = true,
			Title = title,
			Artist = artist,
			Status = MediaPlaybackStatus.Playing
		};
	}
}

/// <summary>Reads the tree's texts as an English reader sees them, localized references resolved.</summary>
internal static class Rendered
{
	private static readonly MacroDeck.Localization.LocalizationResolver _resolver = CreateResolver();

	public static List<string> Texts(UiTestHost host)
	{
		var texts = new List<string>();
		Walk(host.Root, texts);
		return texts;
	}

	public static bool Shows(UiTestHost host, string text)
	{
		return Texts(host).Any(candidate => candidate.Contains(text, StringComparison.Ordinal));
	}

	public static string Resolve(MacroDeck.Localization.LocalizedText text)
	{
		return _resolver.Resolve(text, "en") ?? string.Empty;
	}

	public static string Resolve(MacroDeck.Ui.Dsl.UiText text)
	{
		return text.TryEvaluate(out var value) ? Resolve(value) : string.Empty;
	}

	private static void Walk(UiTestNode node, List<string> texts)
	{
		foreach (var key in new[] { "text", "label", "title", "description" })
		{
			if (node.Property(key) is { } element && element.ValueKind is JsonValueKind.String or JsonValueKind.Object)
			{
				var text = element.Deserialize<MacroDeck.Localization.LocalizedText>();
				if (_resolver.Resolve(text, "en") is { Length: > 0 } resolved)
				{
					texts.Add(resolved);
				}
			}
		}

		foreach (var child in node.Children)
		{
			Walk(child, texts);
		}
	}

	private static MacroDeck.Localization.LocalizationResolver CreateResolver()
	{
		var registry = new MacroDeck.Localization.LocalizationCatalogRegistry();
		registry.Register(Strings.LocalizationCatalog);
		return new MacroDeck.Localization.LocalizationResolver(registry);
	}
}

/// <summary>Mixer levels kept in memory, keyed by app id; an app without an entry has no sound session.</summary>
internal sealed class FakeMixerVolume : IMixerVolume
{
	private readonly Lock _gate = new();

	public bool IsSupported { get; set; } = true;

	public Dictionary<string, int> Levels { get; } = new(StringComparer.Ordinal);

	public List<(string AppId, int Percent)> Sets { get; } = [];

	public int? GetVolume(string appId, string appName)
	{
		lock (_gate)
		{
			return Levels.TryGetValue(appId, out var level) ? level : null;
		}
	}

	public bool SetVolume(string appId, string appName, int percent)
	{
		lock (_gate)
		{
			if (!Levels.ContainsKey(appId))
			{
				return false;
			}

			Levels[appId] = percent;
			Sets.Add((appId, percent));
			return true;
		}
	}
}

internal static class Nodes
{
	public static IEnumerable<UiTestNode> All(UiTestNode node)
	{
		yield return node;
		foreach (var child in node.Children)
		{
			foreach (var nested in All(child))
			{
				yield return nested;
			}
		}
	}

	public static bool DeclaresPress(UiTestNode node)
	{
		return node.Property("events") is { ValueKind: JsonValueKind.Array } events
			&& events.EnumerateArray().Any(name => name.GetString() == "press");
	}

	/// <summary>The pressable node whose id ends with <paramref name="suffix" />.</summary>
	public static UiTestNode Pressable(UiTestHost host, string suffix)
	{
		return All(host.Root).First(node => DeclaresPress(node) && node.Id.EndsWith(suffix, StringComparison.Ordinal));
	}

	public static void Press(MacroDeck.Sdk.Ui.IUiSession session, UiTestHost host, UiTestNode node, FakeUiEventOrigin origin)
	{
		session.Dispatch(new UiEvent { NodeId = node.Id, Name = "press", Revision = host.Revision }, origin);
	}
}
