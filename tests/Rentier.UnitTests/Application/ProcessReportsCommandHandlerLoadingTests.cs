using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

// Processing loads one attachment at a time instead of all of them up front (#191).
public partial class ProcessReportsCommandHandlerTests
{
    [Fact]
    public async Task HandleAsync_ReportDeletedAfterListing_SkipsItAndProcessesTheRest()
    {
        var importer = MakeImporter();
        var gone = MakeReportWithContent(importer.Id);
        var remaining = MakeReportWithContent(importer.Id);
        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.StubPendingReports(gone, remaining);
        reportRepo.GetPendingAsync(gone.Id, Arg.Any<CancellationToken>()).Returns((Report?)null);
        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);
        var handler = MakeHandler(reportRepo: reportRepo, importerRepo: importerRepo);

        var result = await handler.HandleAsync(new ProcessReportsCommand(), TestContext.Current.CancellationToken);

        result.Value.ReportsProcessed.Should().Be(1);
    }

    [Fact]
    public async Task HandleAsync_ReportDeletedAfterListing_RecordsNoFailedAttemptForIt()
    {
        var importer = MakeImporter();
        var gone = MakeReportWithContent(importer.Id);
        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.StubPendingReports(gone);
        reportRepo.GetPendingAsync(gone.Id, Arg.Any<CancellationToken>()).Returns((Report?)null);
        var handler = MakeHandler(reportRepo: reportRepo);

        await handler.HandleAsync(new ProcessReportsCommand(), TestContext.Current.CancellationToken);

        // Skipped, not failed: a failed attempt would be written through UpdateProcessingStateAsync.
        await reportRepo.DidNotReceive().UpdateProcessingStateAsync(Arg.Any<Report>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_MultiplePendingReports_LoadsEachAttachmentJustBeforeProcessingIt()
    {
        var importer = MakeImporter();
        var first = MakeReportWithContent(importer.Id);
        var second = MakeReportWithContent(importer.Id);
        var reportRepo = Substitute.For<IReportRepository>();
        reportRepo.StubPendingReports(first, second);
        var importerRepo = Substitute.For<IImporterRepository>();
        importerRepo.GetByIdAsync(importer.Id, Arg.Any<CancellationToken>()).Returns(importer);
        var parser = Substitute.For<IStatementParser>();
        parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(Result<StatementParseResult, Error>.Success(MakeEmptyParseResult()));
        var handler = MakeHandler(reportRepo: reportRepo, importerRepo: importerRepo, parser: parser);

        await handler.HandleAsync(new ProcessReportsCommand(), TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            reportRepo.GetPendingAsync(first.Id, Arg.Any<CancellationToken>());
            parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
            reportRepo.GetPendingAsync(second.Id, Arg.Any<CancellationToken>());
            parser.ParseAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
        });
    }
}
