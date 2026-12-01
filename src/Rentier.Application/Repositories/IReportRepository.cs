using Rentier.Application.DTOs;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;

namespace Rentier.Application.Repositories;

public interface IReportRepository
{
    Task<Report?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Report>> GetAllAsync(bool sortDescending = true, CancellationToken ct = default);
    Task<IReadOnlyList<Report>> GetByImporterAsync(Guid importerId, CancellationToken ct = default);
    Task<IReadOnlyList<Report>> GetByStatusAsync(ReportStatus status, CancellationToken ct = default);

    /// <summary>
    /// Ids of the reports still waiting to be processed (<see cref="ReportStatus.Init"/>). No ORDER BY,
    /// on purpose: the storage order is the same as <see cref="GetByStatusAsync"/>, and processing
    /// order decides which statement a repeated income event is attributed to.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetPendingIdsAsync(CancellationToken ct = default);

    /// <summary>
    /// A fresh, untracked report including its attachment, only if it still exists and is still
    /// <see cref="ReportStatus.Init"/>; otherwise null. Lets processing hold one attachment in memory
    /// at a time instead of all of them (#191).
    /// </summary>
    Task<Report?> GetPendingAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Only the report's name and attachment bytes, for an on-demand download (#191); null when the
    /// report does not exist.
    /// </summary>
    Task<ReportAttachment?> GetAttachmentAsync(Guid id, CancellationToken ct = default);

    Task<bool> ExistsByImporterAndNameAsync(Guid importerId, string reportName, CancellationToken ct = default);
    Task AddAsync(Report report, CancellationToken ct = default);
    Task UpdateAsync(Report report, CancellationToken ct = default);

    /// <summary>
    /// Persists only the processing state of an existing report — <see cref="Report.Status"/>,
    /// <see cref="Report.ProcessingAttempts"/> and <see cref="Report.LastProcessingError"/>. The
    /// other columns (notably the attachment BLOB) are not rewritten. Changes must already have
    /// been applied through the Report's domain methods, which enforce the rules.
    /// </summary>
    Task UpdateProcessingStateAsync(Report report, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Deletes all Report records whose IDs are in the provided list.
    /// An empty list is a no-op; unknown ids are ignored. The attachments are not loaded (#191).
    /// </summary>
    Task DeleteManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Returns a paged, filtered list of reports and the total count matching the filter. Items are
    /// <see cref="ReportListItem"/>s: the attachment is never read (#191).
    /// </summary>
    Task<(IReadOnlyList<ReportListItem> Items, int TotalCount)> GetPagedAsync(
        ReportColumnFilter? filter,
        int skip,
        int take,
        bool sortDescending,
        CancellationToken ct = default);
}
