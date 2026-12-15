using ReactiveUI;
using Rentier.Application.DTOs;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// View model row for a single report in the reports list.
/// All display formatting is done here; the view binds to these computed properties.
/// </summary>
public sealed class ReportRowViewModel : ReactiveObject, ISelectableRow
{
    public Guid Id { get; }
    public string ReportName { get; }
    public DateOnly ImportDate { get; }
    public DateOnly? EmailDate { get; }
    public string ImporterName { get; }
    public ReportStatus Status { get; }
    public int FilingCount { get; }
    /// <summary>Friendly display name: "&lt;ImporterName&gt; – &lt;EarliestIncomeDate&gt;" or import date fallback.</summary>
    public string DisplayName { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    /// <summary>Import date in the user's region format.</summary>
    public string ImportDateDisplay => DateDisplay.Format(ImportDate);

    /// <summary>Email date in the user's region format, or empty string when absent.</summary>
    public string EmailDateDisplay => EmailDate is { } emailDate ? DateDisplay.Format(emailDate) : string.Empty;

    private ReportRowViewModel(ReportRowDto dto)
    {
        Id = dto.Id;
        ReportName = dto.ReportName;
        ImportDate = dto.ImportDate;
        EmailDate = dto.EmailDate;
        ImporterName = dto.ImporterName;
        Status = dto.Status;
        FilingCount = dto.FilingCount;
        DisplayName = dto.DisplayName;
    }

    /// <summary>Creates a ReportRowViewModel from a ReportRowDto.</summary>
    public static ReportRowViewModel From(ReportRowDto dto) => new(dto);
}
