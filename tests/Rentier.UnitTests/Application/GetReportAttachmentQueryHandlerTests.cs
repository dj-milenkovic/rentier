using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Xunit;

namespace Rentier.UnitTests.Application;

public class GetReportAttachmentQueryHandlerTests
{
    private readonly IReportRepository _reports = Substitute.For<IReportRepository>();
    private readonly GetReportAttachmentQueryHandler _sut;
    private readonly Guid _id = Guid.NewGuid();

    public GetReportAttachmentQueryHandlerTests()
    {
        _sut = new GetReportAttachmentQueryHandler(_reports, NullLogger<GetReportAttachmentQueryHandler>.Instance);
    }

    private void StoreAttachment(string name, byte[]? content) =>
        _reports.GetAttachmentAsync(_id, Arg.Any<CancellationToken>()).Returns(new ReportAttachment(name, content));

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
        StoreAttachment("a.csv", null);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_MISSING);
    }

    [Fact]
    public async Task HandleAsync_EmptyContent_ReturnsAttachmentMissing()
    {
        StoreAttachment("a.csv", []);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_MISSING);
    }

    [Fact]
    public async Task HandleAsync_AttachmentFound_ReturnsContent()
    {
        StoreAttachment("a.csv", [1, 2, 3]);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.Content.Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData("statement.csv", "statement.csv")]
    [InlineData("statement.CSV", "statement.CSV")]
    [InlineData("statement", "statement.csv")]
    [InlineData("statement.txt", "statement.txt.csv")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j.csv", "a_b_c_d_e_f_g_h_i_j.csv")]
    [InlineData("tab\there\nline", "tab_here_line.csv")]
    public async Task HandleAsync_ReportName_BecomesSafeCsvFileName(string reportName, string expected)
    {
        StoreAttachment(reportName, [1]);

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Value.SuggestedFileName.Should().Be(expected);
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsQueryFailed()
    {
        _reports.GetAttachmentAsync(_id, Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("db down"));

        var result = await _sut.HandleAsync(new GetReportAttachmentQuery(_id), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.REPORT_ATTACHMENT_QUERY_FAILED);
    }
}
