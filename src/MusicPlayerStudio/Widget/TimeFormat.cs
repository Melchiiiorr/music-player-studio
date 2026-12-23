using System.Globalization;
using MacroDeck.Ui.Model.References;

namespace MusicPlayerStudio.Widget;

/// <summary>Elapsed and total time as a player shows them: <c>3:07</c>, or <c>1:02:45</c> past an hour.</summary>
public static class TimeFormat
{
	public static string Elapsed(UiProgressReference? progress, DateTimeOffset now)
	{
		return progress is null ? string.Empty : Format(PlayerStateResolver.Predict(progress, now));
	}

	public static string Duration(UiProgressReference? progress)
	{
		return progress?.DurationMs is { } duration ? Format(duration) : string.Empty;
	}

	public static string Format(double milliseconds)
	{
		var time = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, milliseconds) / 1000));
		return time.TotalHours >= 1
			? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
			: time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
	}
}
