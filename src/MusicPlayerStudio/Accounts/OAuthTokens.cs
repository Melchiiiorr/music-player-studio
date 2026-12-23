using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MusicPlayerStudio.Accounts;

public sealed record OAuthTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)
{
	public string ExpiresAtText => ExpiresAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

	public static DateTimeOffset ParseExpiry(string? text)
	{
		return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
			? at
			: DateTimeOffset.MinValue;
	}
}

/// <summary>PKCE (RFC 7636): Spotify then needs no client secret, so the user only copies a Client ID.</summary>
public static class Pkce
{
	public static string CreateVerifier()
	{
		return Base64Url(RandomNumberGenerator.GetBytes(64));
	}

	public static string Challenge(string verifier)
	{
		return Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
	}

	private static string Base64Url(byte[] bytes)
	{
		return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	}
}

/// <summary>
/// Keeps an account's access token fresh: refreshes it shortly before it expires or after a 401, one refresh at a
/// time, and hands every new pair to <c>persist</c> so a restart does not need a new login.
/// </summary>
public sealed class TokenKeeper : IDisposable
{
	private static readonly TimeSpan _margin = TimeSpan.FromSeconds(90);

	private readonly SemaphoreSlim _refreshing = new(1, 1);
	private readonly Func<string, CancellationToken, Task<OAuthTokens>> _refresh;
	private readonly Func<OAuthTokens, Task> _persist;
	private readonly TimeProvider _time;
	private OAuthTokens _tokens;

	public TokenKeeper(
		OAuthTokens tokens,
		Func<string, CancellationToken, Task<OAuthTokens>> refresh,
		Func<OAuthTokens, Task> persist,
		TimeProvider time)
	{
		_tokens = tokens;
		_refresh = refresh;
		_persist = persist;
		_time = time;
	}

	public void Dispose()
	{
		_refreshing.Dispose();
	}

	public async Task<string> GetAsync(CancellationToken cancellationToken)
	{
		var tokens = Volatile.Read(ref _tokens);
		if (tokens.ExpiresAt - _margin > _time.GetUtcNow() && tokens.AccessToken.Length > 0)
		{
			return tokens.AccessToken;
		}

		return await RefreshAsync(tokens.AccessToken, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Refreshes unless another caller already replaced <paramref name="rejected" />.</summary>
	public async Task<string> RefreshAsync(string rejected, CancellationToken cancellationToken)
	{
		await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			var current = Volatile.Read(ref _tokens);
			if (current.AccessToken != rejected && current.ExpiresAt - _margin > _time.GetUtcNow())
			{
				return current.AccessToken;
			}

			if (current.RefreshToken.Length == 0)
			{
				throw new ServiceException(ServiceFailure.Unauthorized, "The account has no refresh token.");
			}

			var fresh = await _refresh(current.RefreshToken, cancellationToken).ConfigureAwait(false);
			if (fresh.RefreshToken.Length == 0)
			{
				fresh = fresh with { RefreshToken = current.RefreshToken };
			}

			Volatile.Write(ref _tokens, fresh);
			try
			{
				await _persist(fresh).ConfigureAwait(false);
			}
			catch (Exception)
			{
				// Kept in memory; the next refresh tries to store it again.
			}

			return fresh.AccessToken;
		}
		finally
		{
			_refreshing.Release();
		}
	}
}
