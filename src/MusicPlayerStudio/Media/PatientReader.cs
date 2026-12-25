namespace MusicPlayerStudio.Media;

/// <summary>
/// Asks something of each app without letting a slow one hold up the others: an answer that takes longer than
/// <paramref name="patience" /> is left to arrive in the background, and the last one known stands in meanwhile.
/// Used by one loop at a time.
/// </summary>
/// <param name="answered">Called on a background thread when a late answer arrived.</param>
internal sealed class PatientReader<T>(TimeProvider time, TimeSpan patience, TimeSpan giveUp, Action answered)
	where T : class
{
	private readonly Dictionary<string, Pending> _pending = new(StringComparer.Ordinal);
	private readonly Dictionary<string, T> _last = new(StringComparer.Ordinal);

	/// <summary>The app's answer, else its last one, else <c>null</c>.</summary>
	public async Task<T?> ReadAsync(string key, Func<Task<T?>> ask, CancellationToken cancellationToken)
	{
		if (!_pending.TryGetValue(key, out var pending)
			|| (!pending.Answer.IsCompleted && time.GetUtcNow() - pending.Since > giveUp))
		{
			pending = new Pending(ask(), time.GetUtcNow());
			_pending[key] = pending;
		}

		try
		{
			var answer = await pending.Answer.WaitAsync(patience, time, cancellationToken).ConfigureAwait(false);
			_pending.Remove(key);
			if (answer is not null)
			{
				_last[key] = answer;
			}
		}
		catch (TimeoutException) when (!pending.Answer.IsCompleted)
		{
			if (!pending.Watched)
			{
				pending.Watched = true;
				_ = pending.Answer.ContinueWith(task =>
				{
					_ = task.Exception;
					answered();
				}, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
			}
		}
		catch
		{
			_pending.Remove(key);
			throw;
		}

		return Last(key);
	}

	public T? Last(string key)
	{
		return _last.GetValueOrDefault(key);
	}

	public void Keep(IReadOnlySet<string> keys)
	{
		foreach (var key in _pending.Keys.Concat(_last.Keys).Where(key => !keys.Contains(key)).ToHashSet())
		{
			_pending.Remove(key);
			_last.Remove(key);
		}
	}

	private sealed class Pending(Task<T?> answer, DateTimeOffset since)
	{
		public Task<T?> Answer { get; } = answer;

		public DateTimeOffset Since { get; } = since;

		public bool Watched { get; set; }
	}
}
