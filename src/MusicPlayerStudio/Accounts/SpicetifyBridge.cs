using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;

namespace MusicPlayerStudio.Accounts;

/// <summary>A Spotify playlist as the desktop app lists it: its <c>spotify:playlist:</c> URI is its id.</summary>
public interface ISpicetifyBridge
{
	/// <summary>The extension inside the Spotify desktop app is connected.</summary>
	bool IsConnected { get; }

	/// <summary>Raised when the extension connects or goes away.</summary>
	event EventHandler? Changed;

	Task<int?> GetVolumeAsync(CancellationToken cancellationToken);

	Task SetVolumeAsync(int percent, CancellationToken cancellationToken);

	Task<TrackRef?> GetTrackAsync(CancellationToken cancellationToken);

	Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken);

	/// <summary>Whether a playlist holds a track; an extension older than version 3 cannot tell and refuses.</summary>
	Task<bool> ContainsAsync(string playlistUri, string trackUri, CancellationToken cancellationToken);

	Task AddAsync(string playlistUri, string trackUri, CancellationToken cancellationToken);
}

/// <summary>
/// Talks to the plugin's Spicetify extension running inside the Spotify desktop app. The plugin listens on
/// <c>ws://127.0.0.1:26560</c>, loopback only; the extension connects and reconnects by itself, answers requests
/// (volume, current track, playlists, add) through Spotify's own client APIs, so a free account works, and pushes
/// its volume and track when they change. Only one extension is kept: a newer connection replaces an older one.
/// </summary>
public sealed class SpicetifyBridge : ISpicetifyBridge, IAsyncDisposable
{
	public const int Port = 26560;

	internal static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(12);

	private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
	private const int MaxMessage = 4 * 1024 * 1024;

	private readonly ILogger _logger;
	private readonly int _port;
	private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
	private readonly SemaphoreSlim _sendGate = new(1, 1);
	private readonly CancellationTokenSource _stopping = new();
	private readonly Lock _gate = new();

	private TcpListener? _listener;
	private int _disposed;
	private WebSocket? _socket;
	private long _nextId;
	private int? _volume;
	private TrackRef? _track;

	public SpicetifyBridge(ILogger logger, int port = Port)
	{
		_logger = logger.ForContext<SpicetifyBridge>();
		_port = port;
	}

	public event EventHandler? Changed;

	public bool IsConnected
	{
		get
		{
			lock (_gate)
			{
				return _socket is { State: WebSocketState.Open };
			}
		}
	}

	/// <summary>Whether the plugin could listen; false when the port is taken.</summary>
	public bool IsListening { get; private set; }

	/// <summary>Starts listening once; later calls do nothing.</summary>
	public void Start()
	{
		lock (_gate)
		{
			if (_listener is not null || Volatile.Read(ref _disposed) != 0)
			{
				return;
			}

			try
			{
				_listener = new TcpListener(IPAddress.Loopback, _port);
				_listener.Start();
				IsListening = true;
			}
			catch (SocketException exception)
			{
				_logger.Warning(exception, "The Spicetify bridge could not listen on port {Port}", _port);
				_listener = null;
				return;
			}
		}

		_ = Task.Run(AcceptLoopAsync);
		_logger.Information("Waiting for the Spicetify extension on ws://127.0.0.1:{Port}", _port);
	}

	public async Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		var result = await CallAsync("getVolume", null, cancellationToken).ConfigureAwait(false);
		return ToPercent(result);
	}

	public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		var level = Math.Clamp(percent, 0, 100) / 100.0;
		await CallAsync("setVolume", new JsonObject { ["value"] = level }, cancellationToken).ConfigureAwait(false);
		lock (_gate)
		{
			_volume = Math.Clamp(percent, 0, 100);
		}
	}

	public async Task<TrackRef?> GetTrackAsync(CancellationToken cancellationToken)
	{
		var result = await CallAsync("getTrack", null, cancellationToken).ConfigureAwait(false);
		return ToTrack(result);
	}

	public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken)
	{
		var result = await CallAsync("getPlaylists", null, cancellationToken).ConfigureAwait(false);
		var playlists = new List<PlaylistInfo>();
		if (result.ValueKind != JsonValueKind.Array)
		{
			return playlists;
		}

		foreach (var item in result.EnumerateArray())
		{
			if (HttpJson.Text(item, "uri") is { Length: > 0 } uri && HttpJson.Text(item, "name") is { } name)
			{
				var count = HttpJson.Number(item, "count") is { } total ? (int?)Math.Max(0, total) : null;
				playlists.Add(new PlaylistInfo(uri, name, count));
			}
		}

		return playlists;
	}

	public async Task<bool> ContainsAsync(string playlistUri, string trackUri, CancellationToken cancellationToken)
	{
		var result = await CallAsync("playlistContains", new JsonObject { ["playlist"] = playlistUri, ["track"] = trackUri }, cancellationToken)
			.ConfigureAwait(false);
		return result.ValueKind == JsonValueKind.True;
	}

	public async Task AddAsync(string playlistUri, string trackUri, CancellationToken cancellationToken)
	{
		await CallAsync("addToPlaylist", new JsonObject { ["playlist"] = playlistUri, ["track"] = trackUri }, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>The volume last pushed by the extension, so polling widgets do not ask every time.</summary>
	public int? LastVolume
	{
		get
		{
			lock (_gate)
			{
				return _volume;
			}
		}
	}

	/// <summary>The track last pushed by the extension.</summary>
	public TrackRef? LastTrack
	{
		get
		{
			lock (_gate)
			{
				return _track;
			}
		}
	}

	public async ValueTask DisposeAsync()
	{
		// Registered under two service types, so the container may dispose it twice.
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		await _stopping.CancelAsync().ConfigureAwait(false);
		lock (_gate)
		{
			_listener?.Stop();
			_listener = null;
		}

		WebSocket? socket;
		lock (_gate)
		{
			socket = _socket;
			_socket = null;
		}

		socket?.Abort();
		socket?.Dispose();
		FailPending("The bridge stopped.");
	}

	/// <summary>The handshake answer for a key, as RFC 6455 defines it.</summary>
	internal static string AcceptFor(string key)
	{
		// SHA-1 is what the WebSocket handshake specifies; it proves nothing secret, only that the server speaks
		// the protocol.
#pragma warning disable CA5350
		return Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + WebSocketGuid)));
#pragma warning restore CA5350
	}

	/// <summary>
	/// Only the Spotify app, or a local program that sends no Origin, may connect: a web page open in a browser
	/// always sends its own origin, so it cannot drive Spotify through the plugin.
	/// </summary>
	internal static bool OriginAllowed(string? origin)
	{
		if (string.IsNullOrEmpty(origin) || origin == "null")
		{
			return true;
		}

		return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
			&& (uri.Host.Equals("spotify.com", StringComparison.OrdinalIgnoreCase)
				|| uri.Host.EndsWith(".spotify.com", StringComparison.OrdinalIgnoreCase));
	}

	internal static int? ToPercent(JsonElement value)
	{
		return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var level) && !double.IsNaN(level)
			? (int)Math.Round(Math.Clamp(level, 0, 1) * 100)
			: null;
	}

	internal static TrackRef? ToTrack(JsonElement value)
	{
		return value.ValueKind == JsonValueKind.Object
			&& HttpJson.Text(value, "uri") is { } uri
			&& uri.StartsWith("spotify:", StringComparison.Ordinal)
				? new TrackRef(MusicPlatform.Spotify, uri, HttpJson.Text(value, "title") ?? string.Empty)
				: null;
	}

	private async Task<JsonElement> CallAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
	{
		WebSocket? socket;
		lock (_gate)
		{
			socket = _socket;
		}

		if (socket is not { State: WebSocketState.Open })
		{
			throw new ServiceException(ServiceFailure.NotConnected, "The Spicetify extension is not connected.");
		}

		var id = Interlocked.Increment(ref _nextId);
		var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
		_pending[id] = answer;
		try
		{
			var message = new JsonObject { ["id"] = id, ["method"] = method };
			if (parameters is not null)
			{
				message["params"] = parameters;
			}

			await SendAsync(socket, message.ToJsonString(), cancellationToken).ConfigureAwait(false);
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(CallTimeout);
			try
			{
				return await answer.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				throw new ServiceException(ServiceFailure.Unreachable, "The Spicetify extension did not answer " + method + ".");
			}
		}
		finally
		{
			_pending.TryRemove(id, out _);
		}
	}

	private async Task SendAsync(WebSocket socket, string text, CancellationToken cancellationToken)
	{
		await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is WebSocketException or IOException or ObjectDisposedException)
		{
			throw new ServiceException(ServiceFailure.NotConnected, "The Spicetify extension went away.", exception);
		}
		finally
		{
			_sendGate.Release();
		}
	}

	private async Task AcceptLoopAsync()
	{
		var token = _stopping.Token;
		while (!token.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				var listener = _listener;
				if (listener is null)
				{
					return;
				}

				client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
			}
			catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
			{
				return;
			}
			catch (SocketException exception)
			{
				_logger.Debug(exception, "Accepting a Spicetify connection failed");
				continue;
			}

			_ = Task.Run(() => ServeAsync(client, token), CancellationToken.None);
		}
	}

	private async Task ServeAsync(TcpClient client, CancellationToken token)
	{
		using (client)
		{
			WebSocket socket;
			try
			{
				var stream = client.GetStream();
				using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
				handshake.CancelAfter(TimeSpan.FromSeconds(10));
				var request = await ReadHeadersAsync(stream, handshake.Token).ConfigureAwait(false);
				if (request is null || !request.TryGetValue("sec-websocket-key", out var key)
					|| !request.GetValueOrDefault("upgrade", string.Empty).Contains("websocket", StringComparison.OrdinalIgnoreCase))
				{
					await WriteAsync(stream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", token)
						.ConfigureAwait(false);
					return;
				}

				if (!OriginAllowed(request.GetValueOrDefault("origin")))
				{
					_logger.Warning("Refused a bridge connection from origin {Origin}", request.GetValueOrDefault("origin"));
					await WriteAsync(stream, "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", token)
						.ConfigureAwait(false);
					return;
				}

				await WriteAsync(stream,
					"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
					+ "Sec-WebSocket-Accept: " + AcceptFor(key) + "\r\n\r\n", token).ConfigureAwait(false);
				socket = WebSocket.CreateFromStream(stream,
					new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(20) });
			}
			catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException)
			{
				return;
			}

			WebSocket? replaced;
			lock (_gate)
			{
				replaced = _socket;
				_socket = socket;
			}

			replaced?.Abort();
			_logger.Information("The Spicetify extension connected");
			Changed?.Invoke(this, EventArgs.Empty);

			try
			{
				await ReceiveLoopAsync(socket, token).ConfigureAwait(false);
			}
			finally
			{
				var current = false;
				lock (_gate)
				{
					if (ReferenceEquals(_socket, socket))
					{
						_socket = null;
						_volume = null;
						_track = null;
						current = true;
					}
				}

				socket.Dispose();
				if (current)
				{
					FailPending("The Spicetify extension went away.");
					_logger.Information("The Spicetify extension disconnected");
					Changed?.Invoke(this, EventArgs.Empty);
				}
			}
		}
	}

	private async Task ReceiveLoopAsync(WebSocket socket, CancellationToken token)
	{
		var buffer = new byte[16 * 1024];
		using var message = new MemoryStream();
		while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
		{
			WebSocketReceiveResult result;
			try
			{
				result = await socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
			}
			catch (Exception exception) when (exception is WebSocketException or IOException or OperationCanceledException
				or ObjectDisposedException)
			{
				return;
			}

			if (result.MessageType == WebSocketMessageType.Close)
			{
				try
				{
					await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None)
						.ConfigureAwait(false);
				}
				catch (Exception exception) when (exception is WebSocketException or IOException)
				{
				}

				return;
			}

			message.Write(buffer, 0, result.Count);
			if (message.Length > MaxMessage)
			{
				socket.Abort();
				return;
			}

			if (!result.EndOfMessage)
			{
				continue;
			}

			if (result.MessageType == WebSocketMessageType.Text)
			{
				Handle(message.GetBuffer().AsSpan(0, (int)message.Length));
			}

			message.SetLength(0);
		}
	}

	internal void Handle(ReadOnlySpan<byte> utf8)
	{
		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(utf8.ToArray());
		}
		catch (JsonException)
		{
			return;
		}

		using (document)
		{
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return;
			}

			if (root.TryGetProperty("id", out var idElement) && idElement.TryGetInt64(out var id))
			{
				if (!_pending.TryGetValue(id, out var answer))
				{
					return;
				}

				if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
				{
					answer.TrySetResult(root.TryGetProperty("result", out var value) ? value.Clone() : default);
				}
				else
				{
					var error = HttpJson.Text(root, "error") ?? "The Spotify app refused the request.";
					_logger.Information("The Spicetify extension refused a request: {Error}", error);
					answer.TrySetException(new ServiceException(ServiceFailure.Rejected, error));
				}

				return;
			}

			if (HttpJson.Text(root, "type") is "state" or "hello")
			{
				lock (_gate)
				{
					if (root.TryGetProperty("volume", out var volume) && ToPercent(volume) is { } percent)
					{
						_volume = percent;
					}

					if (root.TryGetProperty("track", out var track))
					{
						_track = ToTrack(track);
					}
				}

				if (HttpJson.Text(root, "type") == "hello")
				{
					_logger.Information("Spicetify extension {Version} says hello",
						HttpJson.Number(root, "version")?.ToString(CultureInfo.InvariantCulture) ?? "?");
				}
			}
		}
	}

	private void FailPending(string reason)
	{
		foreach (var (id, answer) in _pending)
		{
			if (_pending.TryRemove(id, out _))
			{
				answer.TrySetException(new ServiceException(ServiceFailure.NotConnected, reason));
			}
		}
	}

	private static async Task<Dictionary<string, string>?> ReadHeadersAsync(NetworkStream stream, CancellationToken token)
	{
		var bytes = new List<byte>(1024);
		var one = new byte[1];
		while (bytes.Count < 16 * 1024)
		{
			var read = await stream.ReadAsync(one, token).ConfigureAwait(false);
			if (read == 0)
			{
				return null;
			}

			bytes.Add(one[0]);
			var count = bytes.Count;
			if (count >= 4 && bytes[count - 4] == '\r' && bytes[count - 3] == '\n' && bytes[count - 2] == '\r' && bytes[count - 1] == '\n')
			{
				break;
			}
		}

		var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
		if (lines.Length == 0 || !lines[0].StartsWith("GET ", StringComparison.Ordinal))
		{
			return null;
		}

		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var line in lines.Skip(1))
		{
			var colon = line.IndexOf(':', StringComparison.Ordinal);
			if (colon > 0)
			{
				headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
			}
		}

		return headers;
	}

	private static async Task WriteAsync(NetworkStream stream, string text, CancellationToken token)
	{
		await stream.WriteAsync(Encoding.ASCII.GetBytes(text), token).ConfigureAwait(false);
		await stream.FlushAsync(token).ConfigureAwait(false);
	}
}
