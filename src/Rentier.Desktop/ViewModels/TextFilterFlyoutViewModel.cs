using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using ReactiveUI;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// Working-copy flyout ViewModel for text-based column filters (paying entity, payment ref, deadline).
/// <para>
/// Pattern: on open → copy committed text into <see cref="WorkingText"/>; Apply → commit;
/// dismiss without Apply → working text is discarded on next open.
/// </para>
/// </summary>
public sealed class TextFilterFlyoutViewModel : ReactiveObject, IColumnFilter
{
    private readonly Signal<RxVoid> _applied = new();
    private readonly Func<string, string> _toCommitted;
    private readonly Func<string, string> _toWorking;
    private bool _isOpen;
    private bool _isActive;
    private string? _committed;
    private string? _workingText;

    /// <summary>Fires each time the user clicks Apply.</summary>
    public IObservable<RxVoid> Applied => _applied.AsObservable();

    /// <summary>Whether the flyout popup is currently open.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            // Sync working text from committed state when the flyout is opened.
            if (value && !_isOpen)
                WorkingText = _committed is null ? null : _toWorking(_committed);
            this.RaiseAndSetIfChanged(ref _isOpen, value);
        }
    }

    /// <summary>True when a non-empty text filter is committed.</summary>
    public bool IsActive
    {
        get => _isActive;
        private set => this.RaiseAndSetIfChanged(ref _isActive, value);
    }

    /// <summary>The text currently visible in the flyout text box (working copy).</summary>
    public string? WorkingText
    {
        get => _workingText;
        set => this.RaiseAndSetIfChanged(ref _workingText, value);
    }

    public ReactiveCommand<RxVoid, RxVoid> ToggleOpenCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ApplyCommand { get; }

    public TextFilterFlyoutViewModel()
        : this(static text => text, static text => text)
    {
    }

    private TextFilterFlyoutViewModel(Func<string, string> toCommitted, Func<string, string> toWorking)
    {
        _toCommitted = toCommitted;
        _toWorking = toWorking;

        ToggleOpenCommand = ReactiveCommand.Create(() => { IsOpen = !IsOpen; });

        ApplyCommand = ReactiveCommand.Create(() =>
        {
            _committed = string.IsNullOrEmpty(_workingText) ? null : _toCommitted(_workingText);
            IsActive = _committed is not null;
            IsOpen = false;
            _applied.OnNext(RxVoid.Default);
        });
    }

    /// <summary>
    /// A filter on dates stored as ISO text (#269). A whole date typed in the Region format is
    /// committed as ISO (2026-03-15) when the user clicks Apply, so changing the Region format later
    /// does not read it again in another format; other text (2026, 2026-03) is kept as typed. Reopened,
    /// the flyout shows the date in the format then in use.
    /// </summary>
    public static TextFilterFlyoutViewModel ForIsoDates() => new(
        text => DateInput.ToIsoSearchTerm(text, CultureInfo.CurrentCulture) ?? text,
        text => DateInput.ParseIso(text) is { } date ? DateDisplay.FormatForEditing(date, CultureInfo.CurrentCulture) : text);

    /// <summary>Returns the committed filter text, or <c>null</c> if no filter is active.</summary>
    public string? GetCommittedValue() => _committed;

    /// <summary>
    /// Clears the committed filter and working text.
    /// Does NOT fire <see cref="Applied"/>; the caller is responsible for triggering a reload.
    /// </summary>
    public void Clear()
    {
        _committed = null;
        WorkingText = null;
        IsActive = false;
    }
}
