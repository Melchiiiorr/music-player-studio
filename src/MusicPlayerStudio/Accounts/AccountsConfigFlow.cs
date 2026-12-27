using System.Globalization;
using System.Reflection;
using MacroDeck.Sdk.Actions;
using MacroDeck.Localization;
using MacroDeck.Sdk.ConfigFlow;
using Serilog;

namespace MusicPlayerStudio.Accounts;

/// <summary>
/// Connects one account or app per run: Spotify (in-app volume and playlists), a Google account (YouTube Music
/// playlists), a YouTube Music desktop app (in-app volume and the exact track), or a Jellyfin server (all three). Each run stores one config
/// entry; run it again for the next service. Modelled on Macro Deck's own Spotify and YouTube flows: the user
/// brings their own developer app, so no secret of this plugin's has to ship.
/// </summary>
public sealed class AccountsConfigFlow : IConfigFlow
{
	internal const string ServiceStep = "service";
	internal const string SpotifyClientStep = "spotify-client";
	internal const string SpotifyAuthorizeStep = "spotify-authorize";
	internal const string GoogleClientStep = "google-client";
	internal const string GoogleLinkStep = "google-link";
	internal const string PearStep = "pear";
	internal const string YtmConnectStep = "ytmdesktop";
	internal const string YtmApproveStep = "ytmdesktop-approve";
	internal const string SpicetifyStep = "spicetify";
	internal const string JellyfinStep = "jellyfin";
	internal const string JellyfinCodeStep = "jellyfin-code";

	private static readonly TimeSpan _pollWindow = TimeSpan.FromSeconds(60);

	private readonly MusicServices _services;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private readonly Func<TimeSpan, CancellationToken, Task> _delay;
	private readonly Func<CancellationToken, Task<Spicetify.SpicetifyInstallOutcome>> _installSpicetify;

	private string _clientId = string.Empty;
	private string _clientSecret = string.Empty;
	private string _verifier = string.Empty;
	private GoogleDeviceCode? _deviceCode;
	private TimeSpan _interval = TimeSpan.FromSeconds(5);
	private string _host = "127.0.0.1";
	private int _port;
	private string _ytmCode = string.Empty;
	private string _jellyfinServer = string.Empty;
	private JellyfinQuickConnect? _jellyfin;

	/// <summary>What the Jellyfin server knows this sign-in by; another one signing in must not replace it.</summary>
	private readonly string _jellyfinDevice = "music-player-studio-" + Guid.NewGuid().ToString("N");

	public AccountsConfigFlow(MusicServices services, TimeProvider time, ILogger logger)
		: this(services, time, logger, Task.Delay)
	{
	}

	internal AccountsConfigFlow(
		MusicServices services,
		TimeProvider time,
		ILogger logger,
		Func<TimeSpan, CancellationToken, Task> delay,
		Func<CancellationToken, Task<Spicetify.SpicetifyInstallOutcome>>? installSpicetify = null)
	{
		_services = services;
		_time = time;
		_logger = logger.ForContext<AccountsConfigFlow>();
		_delay = delay;
		_installSpicetify = installSpicetify ?? new Spicetify.SpicetifyInstaller(logger).InstallAsync;
	}

	public Task<ConfigFlowResult> StartAsync(IConfigFlowContext context, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(context);

		_services.UseHost(context.Http);
		return Task.FromResult(ConfigFlowResult.Step(ChooseServiceStep()));
	}

	public async Task<ConfigFlowResult> SubmitAsync(
		string stepId,
		IReadOnlyDictionary<string, object?> input,
		IConfigFlowContext context,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(context);

		_services.UseHost(context.Http);
		return stepId switch
		{
			ServiceStep => SubmitService(input, context),
			SpotifyClientStep => SubmitSpotifyClient(input, context),
			SpotifyAuthorizeStep => await SubmitSpotifyAuthorizeAsync(context, cancellationToken).ConfigureAwait(false),
			GoogleClientStep => await SubmitGoogleClientAsync(input, cancellationToken).ConfigureAwait(false),
			GoogleLinkStep when _deviceCode is not null => await PollGoogleAsync(cancellationToken).ConfigureAwait(false),
			PearStep => await SubmitPearAsync(input, cancellationToken).ConfigureAwait(false),
			YtmConnectStep => await SubmitYtmConnectAsync(input, cancellationToken).ConfigureAwait(false),
			YtmApproveStep => await SubmitYtmApproveAsync(cancellationToken).ConfigureAwait(false),
			SpicetifyStep => await SubmitSpicetifyAsync(input, cancellationToken).ConfigureAwait(false),
			JellyfinStep => await SubmitJellyfinAsync(input, cancellationToken).ConfigureAwait(false),
			JellyfinCodeStep when _jellyfin is not null => await PollJellyfinAsync(_jellyfin, cancellationToken).ConfigureAwait(false),
			_ => ConfigFlowResult.Error(ChooseServiceStep(), Strings.Accounts.UnknownStep())
		};
	}

	private ConfigFlowResult SubmitService(IReadOnlyDictionary<string, object?> input, IConfigFlowContext context)
	{
		return ReadText(input, AccountKeys.Service) switch
		{
			AccountServices.Spicetify => ConfigFlowResult.Step(SpicetifyStepDefinition()),
			AccountServices.Spotify => ConfigFlowResult.Step(SpotifyClientStepDefinition(context.OAuth.RedirectUri)),
			AccountServices.Google => ConfigFlowResult.Step(GoogleClientStepDefinition()),
			AccountServices.Pear => ConfigFlowResult.Step(PearStepDefinition()),
			AccountServices.YtmDesktop => ConfigFlowResult.Step(YtmConnectStepDefinition()),
			AccountServices.Jellyfin => ConfigFlowResult.Step(JellyfinStepDefinition()),
			_ => ConfigFlowResult.Error(ChooseServiceStep(), fieldErrors: new Dictionary<string, LocalizedText>
			{
				[AccountKeys.Service] = Strings.Accounts.ChooseService()
			})
		};
	}

	// ---- Spicetify --------------------------------------------------------------------------------------------

	/// <summary>
	/// Installs the extension when asked, then waits a while for it to connect from Spotify, which restarts after
	/// <c>spicetify apply</c>. Without a connection yet, the step comes back with what is left to do; submitting
	/// it again checks once more.
	/// </summary>
	private async Task<ConfigFlowResult> SubmitSpicetifyAsync(IReadOnlyDictionary<string, object?> input, CancellationToken cancellationToken)
	{
		if (ReadBool(input, SpicetifyInstallKey))
		{
			var outcome = await _installSpicetify(cancellationToken).ConfigureAwait(false);
			_logger.Information("Spicetify extension install: {Outcome}", outcome);
			switch (outcome)
			{
				case Spicetify.SpicetifyInstallOutcome.SpicetifyMissing:
					return ConfigFlowResult.Error(SpicetifyStepDefinition(), Strings.Accounts.Spicetify.Missing());
				case Spicetify.SpicetifyInstallOutcome.Failed:
					return ConfigFlowResult.Error(SpicetifyStepDefinition(), Strings.Accounts.Spicetify.Failed());
				case Spicetify.SpicetifyInstallOutcome.CopiedOnly:
					return ConfigFlowResult.Error(SpicetifyStepDefinition(install: false), Strings.Accounts.Spicetify.RunCommands());
			}
		}

		// Spotify restarts after apply: give the extension time to load and connect.
		var deadline = _time.GetUtcNow() + TimeSpan.FromSeconds(45);
		while (!_services.HasSpicetify && _time.GetUtcNow() < deadline)
		{
			await _delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
		}

		if (!_services.HasSpicetify)
		{
			return ConfigFlowResult.Error(SpicetifyStepDefinition(install: false), Strings.Accounts.Spicetify.NotConnected());
		}

		return ConfigFlowResult.Complete("Spotify (Spicetify)", new Dictionary<string, ConfigFlowValue>
		{
			[AccountKeys.Service] = ConfigFlowValue.Plain(AccountServices.Spicetify)
		});
	}

	internal const string SpicetifyInstallKey = "install";

	internal static ConfigFlowStep SpicetifyStepDefinition(bool install = true)
	{
		return new ConfigFlowStep
		{
			StepId = SpicetifyStep,
			Title = Strings.Accounts.Spicetify.Title(),
			Description = Strings.Accounts.Spicetify.Description(),
			Instructions =
			[
				new ConfigFlowInstruction { Text = Strings.Accounts.Spicetify.Auto() },
				new ConfigFlowInstruction
				{
					Text = Strings.Accounts.Spicetify.Manual(),
					Values =
					[
						new ConfigFlowCopyValue { Label = Strings.Accounts.Spicetify.Folder(), Value = @"%appdata%\spicetify\Extensions" },
						new ConfigFlowCopyValue
						{
							Label = Strings.Accounts.Spicetify.Commands(),
							Value = "spicetify config extensions " + Spicetify.SpicetifyInstaller.FileName + " ; spicetify apply"
						}
					]
				}
			],
			Links =
			[
				new ConfigFlowLink { Label = Strings.Accounts.Spicetify.Site(), Url = "https://spicetify.app" }
			],
			Fields =
			[
				ActionParameter.Toggle(SpicetifyInstallKey, Strings.Accounts.Spicetify.Install(), defaultValue: install)
			]
		};
	}

	private static bool ReadBool(IReadOnlyDictionary<string, object?> input, string key)
	{
		return input.TryGetValue(key, out var value) && value switch
		{
			bool flag => flag,
			string text => bool.TryParse(text, out var parsed) && parsed,
			System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.True } => true,
			_ => false
		};
	}

	// ---- Spotify ----------------------------------------------------------------------------------------------

	private ConfigFlowResult SubmitSpotifyClient(IReadOnlyDictionary<string, object?> input, IConfigFlowContext context)
	{
		_clientId = ReadText(input, AccountKeys.ClientId);
		if (_clientId.Length == 0)
		{
			return ConfigFlowResult.Error(SpotifyClientStepDefinition(context.OAuth.RedirectUri),
				fieldErrors: new Dictionary<string, LocalizedText>
				{
					[AccountKeys.ClientId] = Strings.Accounts.EnterClientId()
				});
		}

		_verifier = Pkce.CreateVerifier();
		var url = SpotifyApi.AuthorizeUrl(_clientId, context.OAuth.RedirectUri, context.OAuth.State, Pkce.Challenge(_verifier));
		return ConfigFlowResult.External(url, SpotifyAuthorizeStep);
	}

	private async Task<ConfigFlowResult> SubmitSpotifyAuthorizeAsync(IConfigFlowContext context, CancellationToken cancellationToken)
	{
		var code = context.OAuth.AuthorizationCode;
		if (string.IsNullOrEmpty(code) || _verifier.Length == 0)
		{
			return ConfigFlowResult.Error(WaitingStep(SpotifyAuthorizeStep), Strings.Accounts.Spotify.NotAuthorized());
		}

		OAuthTokens tokens;
		var api = new SpotifyApi(_services.Http, null, _time);
		try
		{
			tokens = await api.ExchangeCodeAsync(_clientId, code, context.OAuth.RedirectUri, _verifier, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "The Spotify sign-in could not be completed");
			return ConfigFlowResult.Error(SpotifyClientStepDefinition(context.OAuth.RedirectUri),
				exception.Failure == ServiceFailure.Unreachable
					? Strings.Accounts.Unreachable("Spotify")
					: Strings.Accounts.Spotify.ExchangeFailed());
		}

		var (userId, name) = ("", "");
		try
		{
			using var keeper = new TokenKeeper(tokens, (_, _) => Task.FromResult(tokens), _ => Task.CompletedTask, _time);
			(userId, name) = await new SpotifyApi(_services.Http, keeper, _time).GetMeAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "The Spotify profile could not be read; is the account added to the app's users?");
			return ConfigFlowResult.Error(SpotifyClientStepDefinition(context.OAuth.RedirectUri),
				Strings.Accounts.Spotify.ProfileFailed());
		}

		return ConfigFlowResult.Complete(name.Length > 0 ? $"Spotify ({name})" : "Spotify",
			new Dictionary<string, ConfigFlowValue>
			{
				[AccountKeys.Service] = ConfigFlowValue.Plain(AccountServices.Spotify),
				[AccountKeys.ClientId] = ConfigFlowValue.Plain(_clientId),
				[AccountKeys.AccessToken] = ConfigFlowValue.Secret(tokens.AccessToken),
				[AccountKeys.RefreshToken] = ConfigFlowValue.Secret(tokens.RefreshToken),
				[AccountKeys.ExpiresAt] = ConfigFlowValue.Plain(tokens.ExpiresAtText),
				[AccountKeys.UserId] = ConfigFlowValue.Plain(userId),
				[AccountKeys.DisplayName] = ConfigFlowValue.Plain(name)
			});
	}

	// ---- Google -----------------------------------------------------------------------------------------------

	private async Task<ConfigFlowResult> SubmitGoogleClientAsync(
		IReadOnlyDictionary<string, object?> input,
		CancellationToken cancellationToken)
	{
		_clientId = ReadText(input, AccountKeys.ClientId);
		_clientSecret = ReadText(input, AccountKeys.ClientSecret);
		var errors = new Dictionary<string, LocalizedText>();
		if (_clientId.Length == 0)
		{
			errors[AccountKeys.ClientId] = Strings.Accounts.EnterClientId();
		}

		if (_clientSecret.Length == 0)
		{
			errors[AccountKeys.ClientSecret] = Strings.Accounts.EnterClientSecret();
		}

		if (errors.Count > 0)
		{
			return ConfigFlowResult.Error(GoogleClientStepDefinition(), fieldErrors: errors);
		}

		return await RequestDeviceCodeAsync(cancellationToken).ConfigureAwait(false);
	}

	private async Task<ConfigFlowResult> RequestDeviceCodeAsync(CancellationToken cancellationToken)
	{
		try
		{
			_deviceCode = await new GoogleApi(_services.Http, null, _time).RequestDeviceCodeAsync(_clientId, cancellationToken)
				.ConfigureAwait(false);
			_interval = _deviceCode.Interval;
			return ConfigFlowResult.Step(GoogleLinkStepDefinition(_deviceCode));
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "Google refused the device sign-in");
			_deviceCode = null;
			return ConfigFlowResult.Error(GoogleClientStepDefinition(),
				exception.Failure == ServiceFailure.Unreachable
					? Strings.Accounts.Unreachable("Google")
					: Strings.Accounts.Google.ClientRejected());
		}
	}

	private async Task<ConfigFlowResult> PollGoogleAsync(CancellationToken cancellationToken)
	{
		var deviceCode = _deviceCode!;
		var api = new GoogleApi(_services.Http, null, _time);
		var waited = TimeSpan.Zero;
		while (true)
		{
			(GooglePollStatus Status, OAuthTokens? Tokens) poll;
			try
			{
				poll = await api.PollAsync(_clientId, _clientSecret, deviceCode.DeviceCode, cancellationToken).ConfigureAwait(false);
			}
			catch (ServiceException exception)
			{
				_logger.Warning(exception, "Polling the Google sign-in failed");
				return ConfigFlowResult.Error(GoogleLinkStepDefinition(deviceCode), Strings.Accounts.Unreachable("Google"));
			}

			switch (poll.Status)
			{
				case GooglePollStatus.Success when poll.Tokens is { } tokens:
					return await CompleteGoogleAsync(tokens, cancellationToken).ConfigureAwait(false);
				case GooglePollStatus.Denied:
					return ConfigFlowResult.Error(GoogleClientStepDefinition(), Strings.Accounts.Google.Denied());
				case GooglePollStatus.Expired:
					return await RequestDeviceCodeAsync(cancellationToken).ConfigureAwait(false);
				case GooglePollStatus.Rejected:
					return ConfigFlowResult.Error(GoogleClientStepDefinition(), Strings.Accounts.Google.ClientRejected());
				case GooglePollStatus.SlowDown:
					_interval += TimeSpan.FromSeconds(5);
					break;
			}

			if (waited + _interval > _pollWindow)
			{
				return ConfigFlowResult.Error(GoogleLinkStepDefinition(deviceCode), Strings.Accounts.Google.StillWaiting());
			}

			await _delay(_interval, cancellationToken).ConfigureAwait(false);
			waited += _interval;
		}
	}

	private async Task<ConfigFlowResult> CompleteGoogleAsync(OAuthTokens tokens, CancellationToken cancellationToken)
	{
		string? channel = null;
		try
		{
			using var keeper = new TokenKeeper(tokens, (_, _) => Task.FromResult(tokens), _ => Task.CompletedTask, _time);
			channel = await new GoogleApi(_services.Http, keeper, _time).GetChannelTitleAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (ServiceException exception)
		{
			// The YouTube Data API may not be enabled yet: say so now rather than at the first press.
			_logger.Warning(exception, "The YouTube channel could not be read");
			return ConfigFlowResult.Error(GoogleClientStepDefinition(), Strings.Accounts.Google.ApiDisabled());
		}

		return ConfigFlowResult.Complete(channel is { Length: > 0 } ? $"YouTube Music ({channel})" : "YouTube Music",
			new Dictionary<string, ConfigFlowValue>
			{
				[AccountKeys.Service] = ConfigFlowValue.Plain(AccountServices.Google),
				[AccountKeys.ClientId] = ConfigFlowValue.Plain(_clientId),
				[AccountKeys.ClientSecret] = ConfigFlowValue.Secret(_clientSecret),
				[AccountKeys.AccessToken] = ConfigFlowValue.Secret(tokens.AccessToken),
				[AccountKeys.RefreshToken] = ConfigFlowValue.Secret(tokens.RefreshToken),
				[AccountKeys.ExpiresAt] = ConfigFlowValue.Plain(tokens.ExpiresAtText),
				[AccountKeys.DisplayName] = ConfigFlowValue.Plain(channel ?? string.Empty)
			});
	}

	// ---- YouTube Music desktop apps ---------------------------------------------------------------------------

	private async Task<ConfigFlowResult> SubmitPearAsync(IReadOnlyDictionary<string, object?> input, CancellationToken cancellationToken)
	{
		ReadEndpoint(input, PearApi.DefaultPort);
		try
		{
			var token = await PearApi.RequestTokenAsync(_services.Http, _host, _port, cancellationToken).ConfigureAwait(false);
			return CompleteApp(AccountServices.Pear, "Pear Desktop", token);
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "Pear Desktop could not be connected");
			return ConfigFlowResult.Error(PearStepDefinition(),
				exception.Failure == ServiceFailure.Rejected
					? Strings.Accounts.Pear.Refused()
					: Strings.Accounts.Pear.Unreachable(Endpoint()));
		}
	}

	private async Task<ConfigFlowResult> SubmitYtmConnectAsync(
		IReadOnlyDictionary<string, object?> input,
		CancellationToken cancellationToken)
	{
		ReadEndpoint(input, YtmDesktopApi.DefaultPort);
		try
		{
			_ytmCode = await YtmDesktopApi.RequestCodeAsync(_services.Http, _host, _port, PluginVersion(), cancellationToken)
				.ConfigureAwait(false);
			return ConfigFlowResult.Step(YtmApproveStepDefinition());
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "YouTube Music Desktop could not be reached");
			return ConfigFlowResult.Error(YtmConnectStepDefinition(),
				exception.Failure == ServiceFailure.Rejected
					? Strings.Accounts.Ytm.AuthorizationDisabled()
					: Strings.Accounts.Ytm.Unreachable(Endpoint()));
		}
	}

	private async Task<ConfigFlowResult> SubmitYtmApproveAsync(CancellationToken cancellationToken)
	{
		if (_ytmCode.Length == 0)
		{
			return ConfigFlowResult.Step(YtmConnectStepDefinition());
		}

		try
		{
			var token = await YtmDesktopApi.RequestTokenAsync(_services.Http, _host, _port, _ytmCode, cancellationToken)
				.ConfigureAwait(false);
			return CompleteApp(AccountServices.YtmDesktop, "YouTube Music Desktop / Limusic", token);
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "YouTube Music Desktop did not approve the connection");
			return ConfigFlowResult.Error(YtmConnectStepDefinition(), Strings.Accounts.Ytm.NotApproved());
		}
	}

	private ConfigFlowResult CompleteApp(string service, string title, string token)
	{
		return ConfigFlowResult.Complete(title, new Dictionary<string, ConfigFlowValue>
		{
			[AccountKeys.Service] = ConfigFlowValue.Plain(service),
			[AccountKeys.Host] = ConfigFlowValue.Plain(_host),
			[AccountKeys.Port] = ConfigFlowValue.Plain(_port.ToString(CultureInfo.InvariantCulture)),
			[AccountKeys.Token] = ConfigFlowValue.Secret(token)
		});
	}

	private void ReadEndpoint(IReadOnlyDictionary<string, object?> input, int defaultPort)
	{
		var host = ReadText(input, AccountKeys.Host);
		_host = host.Length > 0 ? host : "127.0.0.1";
		_port = double.TryParse(ReadText(input, AccountKeys.Port), NumberStyles.Float, CultureInfo.InvariantCulture, out var port)
			&& port is >= 1 and <= 65535
				? (int)port
				: defaultPort;
	}

	private string Endpoint()
	{
		return string.Create(CultureInfo.InvariantCulture, $"{_host}:{_port}");
	}

	// ---- Jellyfin ---------------------------------------------------------------------------------------------

	private async Task<ConfigFlowResult> SubmitJellyfinAsync(IReadOnlyDictionary<string, object?> input, CancellationToken cancellationToken)
	{
		_jellyfinServer = ReadText(input, AccountKeys.Server);
		if (JellyfinApi.NormalizeServer(_jellyfinServer) is not { } server)
		{
			return ConfigFlowResult.Error(JellyfinStepDefinition(), fieldErrors: new Dictionary<string, LocalizedText>
			{
				[AccountKeys.Server] = Strings.Accounts.Jellyfin.EnterServer()
			});
		}

		try
		{
			_jellyfin = await JellyfinApi.StartQuickConnectAsync(_services.Http, server, _jellyfinDevice, cancellationToken)
				.ConfigureAwait(false);
			return ConfigFlowResult.Step(JellyfinCodeStepDefinition(_jellyfin));
		}
		catch (ServiceException exception)
		{
			_logger.Warning(exception, "The Jellyfin server could not be connected");
			return ConfigFlowResult.Error(JellyfinStepDefinition(), exception.Failure == ServiceFailure.Unauthorized
				? Strings.Accounts.Jellyfin.QuickConnectOff()
				: Strings.Accounts.Jellyfin.Unreachable(server));
		}
	}

	private async Task<ConfigFlowResult> PollJellyfinAsync(JellyfinQuickConnect pending, CancellationToken cancellationToken)
	{
		var interval = TimeSpan.FromSeconds(2);
		for (var waited = TimeSpan.Zero; ; waited += interval)
		{
			JellyfinLogin? login;
			try
			{
				login = await JellyfinApi.FinishQuickConnectAsync(_services.Http, pending, _jellyfinDevice, cancellationToken)
					.ConfigureAwait(false);
			}
			catch (ServiceException exception)
			{
				_logger.Warning(exception, "The Jellyfin sign-in failed");
				return exception.Failure == ServiceFailure.Unreachable
					? ConfigFlowResult.Error(JellyfinCodeStepDefinition(pending), Strings.Accounts.Jellyfin.Unreachable(pending.Server))
					: ConfigFlowResult.Error(JellyfinStepDefinition(), Strings.Accounts.Jellyfin.Expired());
			}

			if (login is not null)
			{
				return ConfigFlowResult.Complete(login.UserName.Length > 0 ? $"Jellyfin ({login.UserName})" : "Jellyfin",
					new Dictionary<string, ConfigFlowValue>
					{
						[AccountKeys.Service] = ConfigFlowValue.Plain(AccountServices.Jellyfin),
						[AccountKeys.Server] = ConfigFlowValue.Plain(pending.Server),
						[AccountKeys.UserId] = ConfigFlowValue.Plain(login.UserId),
						[AccountKeys.DisplayName] = ConfigFlowValue.Plain(login.UserName),
						[AccountKeys.DeviceId] = ConfigFlowValue.Plain(_jellyfinDevice),
						[AccountKeys.Token] = ConfigFlowValue.Secret(login.Token)
					});
			}

			if (waited + interval > _pollWindow)
			{
				return ConfigFlowResult.Error(JellyfinCodeStepDefinition(pending), Strings.Accounts.Jellyfin.StillWaiting());
			}

			await _delay(interval, cancellationToken).ConfigureAwait(false);
		}
	}

	private ConfigFlowStep JellyfinStepDefinition()
	{
		return new ConfigFlowStep
		{
			StepId = JellyfinStep,
			Title = Strings.Accounts.Jellyfin.Title(),
			Description = Strings.Accounts.Jellyfin.Description(),
			Instructions = [new ConfigFlowInstruction { Text = Strings.Accounts.Jellyfin.FindServer() }],
			Fields =
			[
				ActionParameter.Text(AccountKeys.Server, Strings.Accounts.Jellyfin.Server(),
					defaultValue: _jellyfinServer.Length > 0 ? _jellyfinServer : "http://127.0.0.1:8096", required: true)
			]
		};
	}

	private static ConfigFlowStep JellyfinCodeStepDefinition(JellyfinQuickConnect pending)
	{
		return new ConfigFlowStep
		{
			StepId = JellyfinCodeStep,
			Title = Strings.Accounts.Jellyfin.CodeTitle(),
			Description = Strings.Accounts.Jellyfin.CodeDescription(),
			Instructions =
			[
				new ConfigFlowInstruction
				{
					Text = Strings.Accounts.Jellyfin.EnterCode(),
					Values = [new ConfigFlowCopyValue { Label = Strings.Accounts.Google.Code(), Value = pending.Code }]
				}
			],
			Fields = []
		};
	}

	// ---- Steps ------------------------------------------------------------------------------------------------

	internal static ConfigFlowStep ChooseServiceStep()
	{
		return new ConfigFlowStep
		{
			StepId = ServiceStep,
			Title = Strings.Accounts.ServiceTitle(),
			Description = Strings.Accounts.ServiceDescription(),
			Fields =
			[
				ActionParameter.Choice(AccountKeys.Service,
				[
					new ActionParameterOption { Value = AccountServices.Spicetify, Label = Strings.Accounts.Services.Spicetify() },
					new ActionParameterOption { Value = AccountServices.Spotify, Label = Strings.Accounts.Services.Spotify() },
					new ActionParameterOption { Value = AccountServices.Google, Label = Strings.Accounts.Services.Google() },
					new ActionParameterOption { Value = AccountServices.Pear, Label = Strings.Accounts.Services.Pear() },
					new ActionParameterOption { Value = AccountServices.YtmDesktop, Label = Strings.Accounts.Services.Ytm() },
					new ActionParameterOption { Value = AccountServices.Jellyfin, Label = Strings.Accounts.Services.Jellyfin() }
				], Strings.Accounts.ServiceLabel(), defaultValue: AccountServices.Spicetify, required: true)
			]
		};
	}

	internal ConfigFlowStep SpotifyClientStepDefinition(string redirectUri)
	{
		return new ConfigFlowStep
		{
			StepId = SpotifyClientStep,
			Title = Strings.Accounts.Spotify.Title(),
			Description = Strings.Accounts.Spotify.Description(),
			Instructions =
			[
				new ConfigFlowInstruction { Text = Strings.Accounts.Spotify.CreateApp() },
				new ConfigFlowInstruction
				{
					Text = Strings.Accounts.Spotify.AddRedirect(),
					Values = [new ConfigFlowCopyValue { Label = Strings.Accounts.RedirectUri(), Value = redirectUri }]
				},
				new ConfigFlowInstruction { Text = Strings.Accounts.Spotify.CopyClientId() }
			],
			Links =
			[
				new ConfigFlowLink { Label = Strings.Accounts.Spotify.Dashboard(), Url = "https://developer.spotify.com/dashboard" }
			],
			Fields =
			[
				ActionParameter.Text(AccountKeys.ClientId, Strings.Accounts.ClientId(), defaultValue: _clientId, required: true)
			]
		};
	}

	internal ConfigFlowStep GoogleClientStepDefinition()
	{
		return new ConfigFlowStep
		{
			StepId = GoogleClientStep,
			Title = Strings.Accounts.Google.Title(),
			Description = Strings.Accounts.Google.Description(),
			Instructions =
			[
				new ConfigFlowInstruction { Text = Strings.Accounts.Google.EnableApi() },
				new ConfigFlowInstruction { Text = Strings.Accounts.Google.ConsentScreen() },
				new ConfigFlowInstruction { Text = Strings.Accounts.Google.CreateClient() }
			],
			Links =
			[
				new ConfigFlowLink
				{
					Label = Strings.Accounts.Google.ApiLink(),
					Url = "https://console.cloud.google.com/apis/library/youtube.googleapis.com"
				},
				new ConfigFlowLink
				{
					Label = Strings.Accounts.Google.CredentialsLink(), Url = "https://console.cloud.google.com/apis/credentials"
				}
			],
			Fields =
			[
				ActionParameter.Text(AccountKeys.ClientId, Strings.Accounts.ClientId(), defaultValue: _clientId, required: true),
				ActionParameter.Secret(AccountKeys.ClientSecret, Strings.Accounts.ClientSecret(), required: true)
			]
		};
	}

	private static ConfigFlowStep GoogleLinkStepDefinition(GoogleDeviceCode code)
	{
		return new ConfigFlowStep
		{
			StepId = GoogleLinkStep,
			Title = Strings.Accounts.Google.LinkTitle(),
			Description = Strings.Accounts.Google.LinkDescription(),
			Instructions =
			[
				new ConfigFlowInstruction
				{
					Text = Strings.Accounts.Google.EnterCode(),
					Values = [new ConfigFlowCopyValue { Label = Strings.Accounts.Google.Code(), Value = code.UserCode }]
				},
				new ConfigFlowInstruction { Text = Strings.Accounts.Google.Unverified() },
				new ConfigFlowInstruction { Text = Strings.Accounts.Google.ThenContinue() }
			],
			Links = [new ConfigFlowLink { Label = Strings.Accounts.Google.OpenGoogle(), Url = code.VerificationUrl }],
			Fields = []
		};
	}

	private ConfigFlowStep PearStepDefinition()
	{
		return new ConfigFlowStep
		{
			StepId = PearStep,
			Title = Strings.Accounts.Pear.Title(),
			Description = Strings.Accounts.Pear.Description(),
			Instructions =
			[
				new ConfigFlowInstruction { Text = Strings.Accounts.Pear.EnablePlugin() },
				new ConfigFlowInstruction { Text = Strings.Accounts.Pear.Allow() }
			],
			Fields = EndpointFields(PearApi.DefaultPort)
		};
	}

	private ConfigFlowStep YtmConnectStepDefinition()
	{
		return new ConfigFlowStep
		{
			StepId = YtmConnectStep,
			Title = Strings.Accounts.Ytm.Title(),
			Description = Strings.Accounts.Ytm.Description(),
			Instructions = [new ConfigFlowInstruction { Text = Strings.Accounts.Ytm.EnableCompanion() }],
			Fields = EndpointFields(YtmDesktopApi.DefaultPort)
		};
	}

	private ConfigFlowStep YtmApproveStepDefinition()
	{
		return new ConfigFlowStep
		{
			StepId = YtmApproveStep,
			Title = Strings.Accounts.Ytm.ApproveTitle(),
			Description = Strings.Accounts.Ytm.ApproveDescription(),
			Instructions =
			[
				new ConfigFlowInstruction
				{
					Text = Strings.Accounts.Ytm.CompareCode(),
					Values = [new ConfigFlowCopyValue { Label = Strings.Accounts.Google.Code(), Value = _ytmCode }]
				}
			],
			Fields = []
		};
	}

	private IReadOnlyList<ActionParameter> EndpointFields(int defaultPort)
	{
		return
		[
			ActionParameter.Text(AccountKeys.Host, Strings.Accounts.Host(), defaultValue: _host),
			ActionParameter.Number(AccountKeys.Port, Strings.Accounts.Port(), min: 1, max: 65535, step: 1,
				defaultValue: _port is >= 1 and <= 65535 ? _port : defaultPort)
		];
	}

	private static ConfigFlowStep WaitingStep(string stepId)
	{
		return new ConfigFlowStep
		{
			StepId = stepId,
			Title = Strings.Accounts.WaitingTitle(),
			Description = Strings.Accounts.WaitingDescription(),
			Fields = []
		};
	}

	private static string ReadText(IReadOnlyDictionary<string, object?> input, string key)
	{
		return input.GetValueOrDefault(key) switch
		{
			null => string.Empty,
			IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
			var other => (other.ToString() ?? string.Empty).Trim()
		};
	}

	internal static string PluginVersion()
	{
		return typeof(AccountsConfigFlow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
			?.InformationalVersion.Split('+')[0] ?? "1.0.0";
	}
}
