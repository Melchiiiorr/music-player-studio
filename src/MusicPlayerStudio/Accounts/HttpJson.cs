using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace MusicPlayerStudio.Accounts;

/// <summary>
/// The one HttpClient every service shares, and the small helpers they all need: a JSON body, a bounded retry
/// on 429, a failure mapped to <see cref="ServiceFailure" />. The User-Agent is Macro Deck's, read per request.
/// </summary>
public sealed class HttpJson
{
	private static readonly TimeSpan _maxRetryAfter = TimeSpan.FromSeconds(4);

	/// <summary>How long a request may take unless the caller says otherwise.</summary>
	public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

	/// <summary>For a request the user answers in the app before it returns, such as an Allow dialog.</summary>
	public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromMinutes(2);

	private readonly HttpClient _client;
	private readonly Func<string> _userAgent;

	public HttpJson(HttpClient client, Func<string> userAgent)
	{
		_client = client;
		_userAgent = userAgent;
	}

	public static HttpClient CreateClient()
	{
		return new HttpClient(new SocketsHttpHandler
		{
			PooledConnectionLifetime = TimeSpan.FromMinutes(5),
			ConnectTimeout = TimeSpan.FromSeconds(5),
			AutomaticDecompression = DecompressionMethods.All
		})
		{
			// Each request carries its own deadline, see SendAsync.
			Timeout = Timeout.InfiniteTimeSpan
		};
	}

	/// <summary>Sends the request built by <paramref name="build" />, once more after a short 429 wait.</summary>
	public async Task<HttpResponseMessage> SendAsync(
		Func<HttpRequestMessage> build,
		CancellationToken cancellationToken,
		TimeSpan? timeout = null)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		deadline.CancelAfter(timeout ?? DefaultTimeout);
		var token = deadline.Token;

		for (var attempt = 0; ; attempt++)
		{
			using var request = build();
			var agent = _userAgent();
			if (!string.IsNullOrWhiteSpace(agent))
			{
				request.Headers.UserAgent.Clear();
				request.Headers.TryAddWithoutValidation("User-Agent", agent);
			}

			HttpResponseMessage response;
			try
			{
				response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, token)
					.ConfigureAwait(false);
			}
			catch (HttpRequestException exception)
			{
				throw new ServiceException(ServiceFailure.Unreachable, exception.Message, exception);
			}
			catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
			{
				throw new ServiceException(ServiceFailure.Unreachable, "The request timed out.", exception);
			}

			if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt > 0)
			{
				return response;
			}

			var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
			response.Dispose();
			if (wait > _maxRetryAfter)
			{
				throw new ServiceException(ServiceFailure.QuotaExceeded, "The service asks to wait before retrying.");
			}

			await Task.Delay(wait, token).ConfigureAwait(false);
		}
	}

	public static StringContent Json(object body)
	{
		var content = new StringContent(JsonSerializer.Serialize(body));
		content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		return content;
	}

	public static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
		return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
	}

	public static string? Text(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object
			&& element.TryGetProperty(name, out var value)
			&& value.ValueKind == JsonValueKind.String
				? value.GetString()
				: null;
	}

	public static int? Number(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object
			&& element.TryGetProperty(name, out var value)
			&& value.ValueKind == JsonValueKind.Number
			&& value.TryGetDouble(out var number)
				? (int)Math.Round(number)
				: null;
	}

	public static JsonElement Child(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
			? value
			: default;
	}
}
