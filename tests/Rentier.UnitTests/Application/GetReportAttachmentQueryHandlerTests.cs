using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.UnitTests.Application;

public class GetReportAttachmentQueryHandlerTests
{
    private static readonly DateOnly ImportDate = new(2026, 11, 20);
    private static readonly DateOnly EmailDate = new(2026, 11, 19);

    private readonly IReportRepository _reports = Substitute.For<IReportRepository>();
    private readonly IImporterRepository _importers = Substitute.For<IImporterRepository>();
    private readonly GetReportAttachmentQueryHandler _sut;
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _importerId = Guid.NewGuid();

    public GetReportAttachmentQueryHandlerTests()
    {
        _sut = new GetReportAttachmentQueryHandler(
            _reports, _importers, NullLogger<GetReportAttachmentQueryHandler>.Instance);
        UseImporter("IBKR");
    }

    private void StoreAttachment(byte[]? content, DateOnly? emailDate = null) =>
        _reports.GetAttachmentAsync(_id, Arg.Any<CancellationToken>())
            .Returns(new ReportAttachment(_importerId, ImportDate, emailDate, content));

    private void UseImporter(string displayName) =>
        _importers.GetByIdAsync(_importerId, Arg.Any<CancellationToken>()).Returns(Importer.Create(displayName));

    [Fact]
    public async Task HandleAsync_UnknownReport_ReturnsNotFound()
    {
        _reports.GetAttachmentAsync(_id, Arg.Any<CancellationToken>()).Returns((ReportAttachment?)null);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_NOT_FOUND);
    }

    [Fact]
    public async Task HandleAsync_NullContent_ReturnsAttachmentMissing()
    {
        StoreAttachment(null);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_MISSING);
    }

    [Fact]
    public async Task HandleAsync_EmptyContent_ReturnsAttachmentMissing()
    {
        StoreAttachment([]);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_MISSING);
    }

    [Fact]
    public async Task HandleAsync_AttachmentFound_ReturnsContent()
    {
        StoreAttachment([1, 2, 3]);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.Content.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task HandleAsync_SyncedReport_NamesFileAfterImporterAndEmailDate()
    {
        StoreAttachment([1], EmailDate);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be("IBKR_2026-11-19.csv");
    }

    [Fact]
    public async Task HandleAsync_ManualImportWithoutEmailDate_UsesImportDate()
    {
        StoreAttachment([1]);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be("IBKR_2026-11-20.csv");
    }

    [Theory]
    [InlineData("th-TH")] // Buddhist calendar: year 2569
    [InlineData("ar-SA")] // Umm al-Qura calendar: year, month and day differ
    public async Task HandleAsync_NonGregorianOsCulture_FileNameUsesGregorianIsoDate(string culture)
    {
        using var _ = new CultureScope(culture);
        StoreAttachment([1], EmailDate);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be("IBKR_2026-11-19.csv");
    }

    [Theory]
    [InlineData("IBKR Dividends", "IBKR_Dividends_2026-11-19.csv")]
    [InlineData("IBKR  -  Dividends", "IBKR_-_Dividends_2026-11-19.csv")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j_2026-11-19.csv")]
    [InlineData("tab\there\nline", "tab_here_line_2026-11-19.csv")]
    [InlineData("  padded name.  ", "padded_name_2026-11-19.csv")]
    [InlineData("???", "report_2026-11-19.csv")]
    public async Task HandleAsync_ImporterName_BecomesSafeFileNameWithoutWhitespace(string importerName, string expected)
    {
        UseImporter(importerName);
        StoreAttachment([1], EmailDate);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be(expected);
    }

    [Fact]
    public async Task HandleAsync_LongImporterName_IsShortened()
    {
        UseImporter(new string('x', 200));
        StoreAttachment([1], EmailDate);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be(new string('x', 60) + "_2026-11-19.csv");
    }

    [Fact]
    public async Task HandleAsync_ImporterNotFound_FallsBackToReport()
    {
        _importers.GetByIdAsync(_importerId, Arg.Any<CancellationToken>()).Returns((Importer?)null);
        StoreAttachment([1], EmailDate);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be("report_2026-11-19.csv");
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsQueryFailed()
    {
        _reports.GetAttachmentAsync(_id, Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("db down"));

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_QUERY_FAILED);
    }
}
