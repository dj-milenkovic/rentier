using Rentier.Domain.Enums;

namespace Rentier.Application.DTOs;

public sealed record ReportRowDto(
    Guid Id,
    string ReportName,
    DateOnly ImportDate,
    DateOnly? EmailDate,
    string ImporterName,
    ReportStatus Status,
    int FilingCount,
    string DisplayName,
    DateOnly? EarliestIncomeDate);
