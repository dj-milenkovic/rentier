using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Extensions;
using ReactiveUI;
using Rentier.Application.DTOs;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;
using Rentier.Domain.Services;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// View model row for a single filing in the filings list.
/// All display formatting is done here; the view binds to these computed properties.
/// </summary>
public sealed class FilingRowViewModel : ReactiveObject, ISelectableRow
{
    public Guid Id { get; }
    public FilingStatus Status { get; }
    public IncomeType IncomeType { get; }
    public string PayingEntity { get; }
    public DateOnly FilingDeadline { get; }
    public decimal TaxPayable { get; }
    public string? PaymentReference { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    /// <summary>Filing deadline formatted as yyyy-MM-dd.</summary>
    public string DeadlineDisplay => FilingDeadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Tax payable formatted using InvariantCulture to avoid locale-dependent separators.
    /// Serbian locale uses period as thousands separator which conflicts with the N2 format.
    /// </summary>
    public string TaxPayableDisplay =>
        TaxPayable.ToString("N2", CultureInfo.InvariantCulture) + " RSD";

    /// <summary>Localised display label for the current status (used by the read-only badge).</summary>
    public string StatusDisplayText => StatusText(Status);

    private readonly ILocalizationService _loc;

    private string StatusText(FilingStatus status) => _loc["FilingStatus_" + status];

    /// <summary>
    /// Payment reference is editable once the filing is Filed, and stays editable in Paid so a
    /// reference forgotten during Filed can still be recorded (issue #65). The rule lives in
    /// <see cref="FilingLifecycle"/> and is enforced by the Filing entity; this only mirrors it.
    /// </summary>
    public bool IsPaymentReferenceEditable => FilingLifecycle.AcceptsPaymentReference(Status);

    /// <summary>Valid status options a user can advance to from the current status.</summary>
    public IReadOnlyList<FilingStatus> AvailableNextStatuses =>
        FilingLifecycle.NextStatus(Status) is { } next ? [next] : [];

    /// <summary>True when there is at least one valid next status to advance to.</summary>
    public bool HasNextStatus => AvailableNextStatuses.Count > 0;

    /// <summary>Tooltip text for the advance-status button.</summary>
    public string AdvanceStatusTooltip => HasNextStatus
        ? string.Format(_loc[nameof(Strings.Filings_Tooltip_AdvanceStatus)], StatusText(AvailableNextStatuses[0]))
        : _loc[nameof(Strings.Filings_Tooltip_AdvanceStatus_None)];

    /// <summary>Per-row command to advance this filing to its next status.</summary>
    public ReactiveCommand<RxVoid, RxVoid> AdvanceStatusCommand { get; }

    /// <summary>Per-row command to export this filing as PP-OPO XML.</summary>
    public ReactiveCommand<RxVoid, RxVoid> ExportCommand { get; }

    /// <summary>Per-row command to delete this filing.</summary>
    public ReactiveCommand<RxVoid, RxVoid> DeleteCommand { get; }

    private FilingRowViewModel(
        FilingRowDto dto,
        Action<(Guid Id, FilingStatus NewStatus)> advanceStatus,
        Action<Guid> export,
        Action<Guid> delete,
        ILocalizationService localization)
    {
        _loc = localization;
        Id = dto.Id;
        Status = dto.Status;
        IncomeType = dto.IncomeType;
        PayingEntity = dto.PayingEntity;
        FilingDeadline = dto.FilingDeadline;
        TaxPayable = dto.TaxPayable;
        PaymentReference = dto.PaymentReference;

        AdvanceStatusCommand = ReactiveCommand.Create(
            () => advanceStatus((Id, AvailableNextStatuses[0])),
            Observables.Return(HasNextStatus));
        ExportCommand = ReactiveCommand.Create(() => export(Id));
        DeleteCommand = ReactiveCommand.Create(() => delete(Id));
    }

    /// <summary>Creates a FilingRowViewModel from a FilingRowDto with action delegates for row-level commands.</summary>
    public static FilingRowViewModel From(
        FilingRowDto dto,
        Action<(Guid Id, FilingStatus NewStatus)> advanceStatus,
        Action<Guid> export,
        Action<Guid> delete,
        ILocalizationService? localization = null) =>
        new(dto, advanceStatus, export, delete, localization ?? LocalizationService.CreateEnglish());
}
