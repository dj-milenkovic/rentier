using NSubstitute;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;

namespace Rentier.Tests.Common.Fakes;

/// <summary>Stubs for the report repository calls that report processing makes.</summary>
public static class ReportRepositoryStubs
{
    /// <summary>
    /// Makes <paramref name="repo"/> list <paramref name="reports"/> as pending (in the given order,
    /// which is the processing order) and serve each one by id, the way processing now loads them.
    /// </summary>
    public static void StubPendingReports(this IReportRepository repo, params Report[] reports)
    {
        IReadOnlyList<Guid> ids = reports.Select(r => r.Id).ToList();
        repo.GetPendingIdsAsync(Arg.Any<CancellationToken>()).Returns(ids);
        foreach (var report in reports)
            repo.GetPendingAsync(report.Id, Arg.Any<CancellationToken>()).Returns(report);
    }
}
