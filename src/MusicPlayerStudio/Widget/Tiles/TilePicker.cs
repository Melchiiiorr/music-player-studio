using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>One choice of a tile's picker: what a tap answers, and what it shows.</summary>
public sealed record PickItem(string Id, TileText Name, string Icon, bool Current = false)
{
	/// <summary>The user's own picture for this row, shown instead of <see cref="Icon" />.</summary>
	public MacroDeck.Ui.Model.Resources.UiResource? Picture { get; init; }
}

/// <summary>The list a tile shows in place of its face while the user picks.</summary>
public sealed record PickerState
{
	public static readonly PickerState Closed = new();

	public bool Open { get; init; }

	public TileText Title { get; init; } = TileText.None;

	public IReadOnlyList<PickItem> Items { get; init; } = [];

	/// <summary>Shown above the list instead of it: loading, nothing to pick, or why the list failed.</summary>
	public TileText Message { get; init; } = TileText.None;

	/// <summary>The first row shown: a drag on the list scrolls by moving it.</summary>
	public int Start { get; init; }

	public IReadOnlyList<PickItem> Visible => Start <= 0 ? Items : [.. Items.Skip(Start)];

	public bool Equals(PickerState? other)
	{
		return other is not null && Open == other.Open && Title == other.Title && Message == other.Message
			&& Start == other.Start && Items.SequenceEqual(other.Items);
	}

	public override int GetHashCode()
	{
		return HashCode.Combine(Open, Title, Message, Start, Items.Count);
	}
}

/// <summary>What a tile's picker reports back: a choice, or that it was closed.</summary>
public sealed record PickerBinding(
	UiState<PickerState> State,
	Action<string> Pick,
	Action Close,
	Action<double, bool>? Scroll = null,
	Action<int>? Step = null,
	UiState<double>? Reveal = null,
	Action<bool>? Touch = null)
{
	public static PickerBinding For(PickerControl control, Action<string> pick, Action close)
	{
		ArgumentNullException.ThrowIfNull(control);
		return new PickerBinding(control.State, pick, close, control.Scroll, control.Step, control.Reveal, control.Touch);
	}

	/// <summary>The handlers that tell the list a finger is down on it (it stays open) and lifted (the countdown
	/// starts again).</summary>
	internal IReadOnlyList<UiEventHandler> TouchEvents()
	{
		return Touch is not { } touch
			? []
			:
			[
				UiEventHandler.On(UiComponentEvents.PressStart, () => touch(true)),
				UiEventHandler.On(UiComponentEvents.PressEnd, () => touch(false))
			];
	}

	/// <summary>How far the list is shown, 0 to 1, read inside a reactive value: the animation's, or simply
	/// whether it is open.</summary>
	public double RevealOf()
	{
		return Reveal is { } reveal ? reveal.Value : State.Value.Open ? 1 : 0;
	}
}

/// <summary>
/// A small list drawn inside the tile itself, in the tile's own colours: a header with a close cross, then one
/// rounded row per choice that scrolls when there are many. It replaces the dialog the widgets used to open:
/// nothing pops up over the deck.
/// </summary>
internal static class TilePicker
{
	public static UiElement Build(PickerBinding binding, Func<string> accent, Func<double, string> ink,
		Func<TileText, UiText> localize, UiSize safeArea, double k = 1, TileOptions? look = null)
	{
		var state = binding.State;
		look ??= TileOptions.Default;
		var header = new List<UiElement>();
		if (look.PickerTitle)
		{
			header.Add(new UiTextRun
			{
				Key = "title",
				Fill = true,
				Text = UiText.Optional(() => localize(state.Value.Title)),
				Size = UiLength.OfBasis(0.075 * k),
				MaxLines = 1,
				Weight = UiComponentTextWeights.SemiBold,
				Color = UiValue.From(() => ink(0.62))
			});
		}
		else
		{
			header.Add(new UiStack { Key = "spacer", Fill = true });
		}

		if (look.PickerArrows)
		{
			header.AddRange(Arrows(binding, ink, k));
		}

		if (look.PickerClose)
		{
			header.Add(new UiModifier
			{
				Key = "close",
				Padding = UiSize.FromBasis(0.015 * k),
				Events = [UiEventHandler.On(UiComponentEvents.Press, binding.Close)],
				Child = new UiIcon
				{
					Key = "closeIcon",
					Icon = UiIcons.X,
					Size = UiLength.OfBasis(0.085 * k),
					Color = UiValue.From(() => ink(0.62))
				}
			});
		}

		var showHeader = look.PickerTitle || look.PickerArrows || look.PickerClose;
		IReadOnlyList<UiEventHandler> drag = binding.Scroll is { } scroll
			?
			[
				UiEventHandler.On(UiComponentEvents.Drag, (UiEventData data) => scroll(DragY(data), false)),
				UiEventHandler.On(UiComponentEvents.DragEnd, (UiEventData data) => scroll(DragY(data), true))
			]
			: [];
		return new UiStack
		{
			Key = "picker",
			// Rows take presses, which keeps the browser from scrolling under a finger; a drag anywhere on the
			// picker scrolls instead (and cancels the row's press), moving the list by whole rows.
			Events = drag,
			Direction = UiComponentDirections.Vertical,
			Padding = safeArea,
			Gap = UiLength.OfBasis(0.035 * k),
			Children =
			[
				.. (showHeader
					?
					new UiElement[]
					{
						new UiStack
						{
							Key = "header",
							Direction = UiComponentDirections.Horizontal,
							Align = UiComponentAlignments.Center,
							Gap = UiLength.OfBasis(0.03 * k),
							Children = header
						}
					}
					: []),
				new UiWhen
				{
					Key = "messageWhen",
					Condition = () => !state.Value.Message.IsEmpty,
					Content = () => new UiTextRun
					{
						Key = "message",
						Text = UiText.Optional(() => localize(state.Value.Message)),
						Size = UiLength.OfBasis(0.075 * k),
						MaxLines = 3,
						Wrap = true,
						Color = UiValue.From(() => ink(0.7))
					}
				},
				new UiList
				{
					Key = "items",
					Fill = true,
					Gap = UiSize.FromBasis(0.025),
					Children =
					[
						new UiRepeat<PickItem>
						{
							Key = "rows",
							Items = UiValue.From(() => state.Value.Visible),
							KeySelector = item => KeyOf(item.Id),
							Template = (item, _) => Row(item, binding, accent, ink, localize, k)
						}
					]
				}
			]
		};
	}

	/// <summary>
	/// Up and down buttons beside the close cross. A drag scrolls too, but some clients give a drag to the deck
	/// page instead; a press always reaches the widget, so the buttons always scroll.
	/// </summary>
	private static UiElement[] Arrows(PickerBinding binding, Func<double, string> ink, double k)
	{
		if (binding.Step is not { } step)
		{
			return [];
		}

		var state = binding.State;
		return
		[
			Arrow("up", UiIcons.ArrowUp, () => step(-ArrowRows), () => state.Value.Start > 0, ink, k),
			Arrow("down", UiIcons.ArrowDown, () => step(ArrowRows), () => state.Value.Start < state.Value.Items.Count - 1, ink, k)
		];
	}

	internal const int ArrowRows = 2;

	private static UiModifier Arrow(string key, string icon, Action press, Func<bool> enabled, Func<double, string> ink, double k)
	{
		return new UiModifier
		{
			Key = key,
			Padding = UiSize.FromBasis(0.015),
			Events = [UiEventHandler.On(UiComponentEvents.Press, press)],
			Child = new UiIcon
			{
				Key = key + "Icon",
				Icon = icon,
				Size = UiLength.OfBasis(0.085 * k),
				Color = UiValue.From(() => ink(enabled() ? 0.85 : 0.22))
			}
		};
	}

	/// <summary>How far down the finger went since the drag started, in basis units.</summary>
	internal static double DragY(UiEventData data)
	{
		return data.Raw is { ValueKind: System.Text.Json.JsonValueKind.Object } raw
			&& raw.TryGetProperty("y", out var y) && y.TryGetDouble(out var value) && double.IsFinite(value)
				? value
				: 0;
	}

	/// <summary>A node key for a choice: ids such as <c>spotify:playlist:…</c> or device paths carry characters a key
	/// cannot, so anything but letters, digits, '-' and '_' becomes '_'.</summary>
	internal static string KeyOf(string id)
	{
		var key = new System.Text.StringBuilder(id.Length + 1).Append('i');
		foreach (var c in id)
		{
			key.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
		}

		return key.ToString();
	}

	private static UiModifier Row(PickItem item, PickerBinding binding, Func<string> accent, Func<double, string> ink,
		Func<TileText, UiText> localize, double k)
	{
		return new UiModifier
		{
			Key = KeyOf(item.Id),
			Background = UiBackgroundValue.From(() => UiBackground.Solid(ColorMath.WithOpacity(accent(), item.Current ? 0.34 : 0.16))),
			Radius = UiLength.OfBasis(0.06 * k),
			Padding = UiSize.FromBasis(0.035),
			Events = [UiEventHandler.On(UiComponentEvents.Press, () => binding.Pick(item.Id)), .. binding.TouchEvents()],
			Child = new UiStack
			{
				Key = "row",
				Direction = UiComponentDirections.Horizontal,
				Align = UiComponentAlignments.Center,
				Gap = UiLength.OfBasis(0.035 * k),
				Children =
				[
					item.Picture is { } picture
						? new UiImage { Key = "picture", Source = UiValue.Of(picture), Size = UiSize.FromBasis(0.085 * k) }
						: new UiIcon { Key = "icon", Icon = item.Icon, Size = UiLength.OfBasis(0.075 * k), Color = UiValue.From(accent) },
					new UiTextRun
					{
						Key = "name",
						Fill = true,
						Text = UiText.Optional(() => localize(item.Name)),
						Size = UiLength.OfBasis(0.08 * k),
						MaxLines = 1,
						Weight = item.Current ? UiComponentTextWeights.SemiBold : UiComponentTextWeights.Medium,
						Color = UiValue.From(() => ink(0.95))
					},
					new UiWhen
					{
						Key = "currentWhen",
						Condition = () => item.Current,
						Content = () => new UiIcon { Key = "check", Icon = UiIcons.Check, Size = UiLength.OfBasis(0.07 * k), Color = UiValue.From(accent) }
					}
				]
			}
		};
	}
}

/// <summary>Opens, fills and closes a tile's picker, and closes it by itself when left alone.</summary>
public sealed class PickerControl : IDisposable
{
	internal static readonly TimeSpan IdleClose = TimeSpan.FromSeconds(5);

	private readonly TimeProvider _time;
	private readonly Action<Action> _update;
	private ITimer? _idle;

	private readonly double _rowStep;

	private readonly TimeSpan _idleClose;

	public PickerControl(TimeProvider time, Action<Action> update, double scale = 1, TimeSpan? idleClose = null)
	{
		_time = time;
		_update = update;
		_rowStep = RowStep * scale;
		_idleClose = idleClose ?? IdleClose;
	}

	public static PickerControl For(TileOptions options, TimeProvider time, Action<Action> update)
	{
		ArgumentNullException.ThrowIfNull(options);
		var control = new PickerControl(time, update, ScaleFor(options), TimeSpan.FromSeconds(options.PickerTimeout));
		return options.PickerAnimation ? control : control.WithoutAnimation();
	}

	/// <summary>One row and its gap at scale 1, in basis units: how far a finger moves to scroll by one row.</summary>
	internal const double RowStep = 0.19;

	/// <summary>The picker's size at the widget's default setting: rows big enough to tap on a tablet.</summary>
	internal const double BaseScale = 1.4;

	/// <summary>The scale the picker is drawn at, from the widget's list-size percentage.</summary>
	internal static double ScaleFor(TileOptions options)
	{
		return BaseScale * options.PickerSize / 100.0;
	}

	private int _dragFrom;

	public UiState<PickerState> State { get; } = new(PickerState.Closed);

	/// <summary>How far the list is drawn, 0 (face) to 1 (list), animated on open and close.</summary>
	public UiState<double> Reveal { get; } = new(0);

	/// <summary>The opening and closing animation's length.</summary>
	internal static readonly TimeSpan AnimationLength = TimeSpan.FromMilliseconds(180);

	private const int AnimationFrames = 6;

	private bool _animate = true;
	private CancellationTokenSource? _animation;

	/// <summary>Turns the animation off: the list then appears and disappears at once.</summary>
	public PickerControl WithoutAnimation()
	{
		_animate = false;
		return this;
	}

	/// <summary>Moves <see cref="Reveal" /> to <paramref name="target" /> in a few frames, eased out. Call under the
	/// session's lock; frames run on real time (it is only a look) and through the session's update.</summary>
	private void AnimateTo(double target)
	{
		_animation?.Cancel();
		_animation = null;
		if (!_animate)
		{
			Reveal.Set(target);
			return;
		}

		var from = Reveal.Peek();
		var animation = new CancellationTokenSource();
		_animation = animation;
		_ = Task.Run(async () =>
		{
			try
			{
				for (var frame = 1; frame <= AnimationFrames; frame++)
				{
					await Task.Delay(AnimationLength / AnimationFrames, animation.Token).ConfigureAwait(false);
					var t = (double)frame / AnimationFrames;
					var eased = 1 - Math.Pow(1 - t, 3);
					var value = frame == AnimationFrames ? target : from + (target - from) * eased;
					_update(() =>
					{
						if (!animation.IsCancellationRequested)
						{
							Reveal.Set(value);
						}
					});
				}
			}
			catch (OperationCanceledException)
			{
			}
		});
	}

	/// <summary>Called from an arrow, under the session's lock: moves the first row shown by <paramref name="rows" />.</summary>
	public void Step(int rows)
	{
		var state = State.Peek();
		if (!state.Open)
		{
			return;
		}

		var start = Math.Clamp(state.Start + rows, 0, Math.Max(0, state.Items.Count - 1));
		_dragFrom = start;
		if (start != state.Start)
		{
			State.Set(state with { Start = start });
		}

		Arm();
	}

	/// <summary>Called from a drag on the list, under the session's lock: moves the first row shown with the finger
	/// and settles there when the finger lifts.</summary>
	public void Scroll(double dragY, bool final)
	{
		var state = State.Peek();
		if (!state.Open)
		{
			return;
		}

		var start = Math.Clamp(_dragFrom + (int)Math.Round(-dragY / _rowStep), 0, Math.Max(0, state.Items.Count - 1));
		if (start != state.Start)
		{
			State.Set(state with { Start = start });
		}

		if (final)
		{
			_dragFrom = start;
		}

		Arm();
	}

	public bool IsOpen => State.Peek().Open;

	/// <summary>Call under the session's lock.</summary>
	public void Open(PickerState state)
	{
		_dragFrom = 0;
		State.Set(state with { Open = true, Start = 0 });
		AnimateTo(1);

		// While the rows are still loading nothing can be touched: the countdown starts once they are there.
		_waiting = state.Items.Count == 0;
		if (_waiting)
		{
			Hold();
		}
		else
		{
			Arm();
		}
	}

	private bool _waiting;

	private void Hold()
	{
		_idle?.Dispose();
		_idle = _time.CreateTimer(_ => _update(Close), null, HeldLimit, Timeout.InfiniteTimeSpan);
	}

	/// <summary>Call under the session's lock.</summary>
	public void Show(Func<PickerState, PickerState> change)
	{
		if (IsOpen)
		{
			var next = change(State.Peek());
			var start = Math.Clamp(next.Start, 0, Math.Max(0, next.Items.Count - 1));
			_dragFrom = start;
			State.Set(next with { Open = true, Start = start });
			if (_waiting)
			{
				_waiting = false;
				Arm();
			}
		}
	}

	/// <summary>Call under the session's lock.</summary>
	public void Close()
	{
		_idle?.Dispose();
		_idle = null;
		if (IsOpen)
		{
			// The rows stay as they were while the list fades out; only "open" changes.
			State.Set(State.Peek() with { Open = false });
			AnimateTo(0);
		}
	}

	public void Dispose()
	{
		_idle?.Dispose();
		_idle = null;
		_animation?.Cancel();
		_animation = null;
	}

	/// <summary>How long the list waits for a finger that went down and never said it lifted.</summary>
	internal static readonly TimeSpan HeldLimit = TimeSpan.FromSeconds(60);

	/// <summary>Called when a finger goes down on the list (<c>true</c>) or lifts (<c>false</c>), under the session's
	/// lock: while it is down the list stays open, and the countdown starts again from when it lifts — scrolling
	/// with the finger included.</summary>
	public void Touch(bool down)
	{
		if (!IsOpen)
		{
			return;
		}

		if (down)
		{
			Hold();
		}
		else if (!_waiting)
		{
			Arm();
		}
	}

	private void Arm()
	{
		_idle?.Dispose();
		_idle = _time.CreateTimer(_ => _update(Close), null, _idleClose, Timeout.InfiniteTimeSpan);
	}
}
