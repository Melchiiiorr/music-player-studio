using System.Globalization;
using MacroDeck.Sdk.Variables;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using Serilog;

namespace MusicPlayerStudio.Variables;

/// <summary>
/// <c>music_player_studio_volume</c>: the volume of the music app playing, 0 to 100, writable, so Macro Deck's own
/// slider widget, a button or a script can move it. Inside Spotify or YouTube Music when that app is connected,
/// otherwise the app's slider in Windows' volume mixer. It follows the session playing, preferring Spotify and
/// YouTube Music, then the one Windows calls current.
/// </summary>
public sealed class VolumeVariable
{
	public const string Name = "music_player_studio_volume";
	public const string Id = "volume";

	private readonly IMediaSessionSource _source;
	private readonly AppVolumes _volumes;
	private readonly ILogger _logger;

	public VolumeVariable(IMediaSessionSource source, AppVolumes volumes, ILogger logger)
	{
		_source = source;
		_volumes = volumes;
		_logger = logger.ForContext<VolumeVariable>();
	}

	public static VariableDefinition Definition { get; } =
		VariableDefinition.Eager(Name, VariableType.Numeric, 0, TimeSpan.FromSeconds(2)) with
		{
			Id = Id,
			DisplayName = Strings.Variable.Volume.Name(),
			Description = Strings.Variable.Volume.Description(),
			Icon = MacroDeck.Ui.Components.UiIcons.DeviceSpeaker,
			Unit = "%",
			SemanticKind = VariableSemanticKinds.Percentage,
			Write = new VariableWriteCapability()
		};

	/// <summary>The session whose volume the variable stands for now, or <c>null</c>.</summary>
	internal static MediaSessionSnapshot? Target(IReadOnlyList<MediaSessionSnapshot> sessions)
	{
		return sessions
			.OrderByDescending(session => session.IsPlaying)
			.ThenByDescending(session => MusicPlatforms.Of(session.AppId, session.AppName) != MusicPlatform.None)
			.ThenByDescending(session => session.IsCurrent)
			.FirstOrDefault();
	}

	public async ValueTask<VariableReading> ReadAsync(CancellationToken cancellationToken)
	{
		if (Resolve() is not { } target)
		{
			return VariableReading.Unavailable;
		}

		try
		{
			var volume = await _volumes.GetAsync(target.Source, target.Platform, target.Session.AppId, target.Session.AppName,
				cancellationToken).ConfigureAwait(false);
			return volume is { } percent ? VariableReading.Of(percent, 0, 100, 1) : VariableReading.Unavailable;
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			_logger.Debug(exception, "Reading the volume of {App} for the variable failed", target.Session.AppName);
			return VariableReading.Unavailable;
		}
	}

	public async ValueTask<VariableWriteResult> WriteAsync(object? value, CancellationToken cancellationToken)
	{
		if (!TryPercent(value, out var percent))
		{
			return VariableWriteResult.InvalidValue(Strings.Variable.Volume.Invalid());
		}

		if (Resolve() is not { } target)
		{
			return VariableWriteResult.Unavailable(Strings.Variable.Volume.NoApp());
		}

		try
		{
			return await _volumes.SetAsync(target.Source, target.Platform, target.Session.AppId, target.Session.AppName, percent,
				cancellationToken).ConfigureAwait(false)
				? VariableWriteResult.Applied()
				: VariableWriteResult.Unavailable(Strings.Volume.Silent(target.Session.AppName));
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			_logger.Information(exception, "Setting the volume of {App} from the variable failed", target.Session.AppName);
			return VariableWriteResult.Failed(
				ServiceMessages.For(ServiceMessages.FailureOf(exception), target.Platform, ServicePurpose.Volume));
		}
	}

	private (MediaSessionSnapshot Session, MusicPlatform Platform, VolumeSource Source)? Resolve()
	{
		if (Target(_source.Sessions) is not { } session)
		{
			return null;
		}

		var platform = MusicPlatforms.Of(session.AppId, session.AppName);
		var source = _volumes.SourceFor(platform, VolumeModes.Auto);
		return source == VolumeSource.None ? null : (session, platform, source);
	}

	internal static bool TryPercent(object? value, out int percent)
	{
		double number;
		switch (value)
		{
			case double d:
				number = d;
				break;
			case float f:
				number = f;
				break;
			case int i:
				number = i;
				break;
			case long l:
				number = l;
				break;
			case decimal m:
				number = (double)m;
				break;
			case string text when double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
				number = parsed;
				break;
			case System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Number } element:
				number = element.GetDouble();
				break;
			default:
				percent = 0;
				return false;
		}

		if (double.IsNaN(number) || double.IsInfinity(number))
		{
			percent = 0;
			return false;
		}

		percent = (int)Math.Round(Math.Clamp(number, 0, 100), MidpointRounding.AwayFromZero);
		return true;
	}
}
