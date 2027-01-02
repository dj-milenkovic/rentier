using FluentAssertions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public sealed class ReportImportDialogServiceTests
{
    [Fact]
    public async Task PickReportAsync_ImporterQueryFails_ReturnsError()
    {
        var getImporters = Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Failure(Error.Infrastructure("Database is locked")));
        var service = new ReportImportDialogService(getImporters);

        var result = await service.PickReportAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Message.Should().Be("Database is locked");
    }
}
