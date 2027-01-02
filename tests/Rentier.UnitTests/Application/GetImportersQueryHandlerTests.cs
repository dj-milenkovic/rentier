using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests.Application;

public sealed class GetImportersQueryHandlerTests
{
    private readonly IImporterRepository _repo = Substitute.For<IImporterRepository>();
    private readonly GetImportersQueryHandler _sut;

    public GetImportersQueryHandlerTests()
    {
        _sut = new GetImportersQueryHandler(_repo, NullLogger<GetImportersQueryHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_NoImporters_ReturnsEmptyList()
    {
        _repo.GetAllAsync(TestContext.Current.CancellationToken).ReturnsForAnyArgs(new List<Importer>());

        var result = await _sut.HandleAsync(new GetImportersQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_WithImporters_ReturnsMappedDtos()
    {
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();

        var a = Importer.Create("Alpha", ReportType.IbkrCsv);
        a.UpdateDetails(new ImporterDetails("Alpha", ReportType.IbkrCsv, profileId, null, "f1", "s1", "r1", "p1"));

        var b = Importer.Create("Beta", ReportType.IbkrCsv);
        b.UpdateDetails(new ImporterDetails("Beta", ReportType.IbkrCsv, null, mailboxId, "example.com", "", @".*\.csv", ""));

        _repo.GetAllAsync(TestContext.Current.CancellationToken).ReturnsForAnyArgs(new List<Importer> { a, b });

        var result = await _sut.HandleAsync(new GetImportersQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().HaveCount(2);

        var dtoA = result.Value.First(d => d.DisplayName == "Alpha");
        dtoA.ReportType.Should().Be(ReportType.IbkrCsv);
        dtoA.TaxpayerProfileId.Should().Be(profileId);
        dtoA.MailboxId.Should().BeNull();
        dtoA.FromFilter.Should().Be("f1");

        var dtoB = result.Value.First(d => d.DisplayName == "Beta");
        dtoB.TaxpayerProfileId.Should().BeNull();
        dtoB.MailboxId.Should().Be(mailboxId);
    }

    [Fact]
    public async Task HandleAsync_ImporterWithExpectedAccounts_DtoCarriesThem()
    {
        var importer = Importer.Create("Pinned");
        importer.SetExpectedAccounts("U0000001,U0000002");
        _repo.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Importer> { importer });

        var result = await _sut.HandleAsync(new GetImportersQuery(), TestContext.Current.CancellationToken);

        result.Value.Should().ContainSingle().Which.ExpectedAccountIds.Should().Be("U0000001,U0000002");
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsInfrastructureFailure()
    {
        _repo.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));

        var result = await _sut.HandleAsync(new GetImportersQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.INFRASTRUCTURE_ERROR);
        result.Error.Message.Should().Be("Database is locked");
    }
}
