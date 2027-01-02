using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Handlers;
using Rentier.Application.Repositories;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests.Application;

public sealed class AddImporterCommandHandlerTests
{
    private readonly IImporterRepository _repo = Substitute.For<IImporterRepository>();
    private readonly AddImporterCommandHandler _sut;

    public AddImporterCommandHandlerTests()
    {
        _sut = new AddImporterCommandHandler(_repo, NullLogger<AddImporterCommandHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_ValidCommand_AddsImporterAndReturnsGuid()
    {
        var cmd = new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeEmpty();
        await _repo.Received(1).AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InvalidRegex_ReturnsFailure()
    {
        var cmd = new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, null, "", "", "[invalid", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("IMPORTER_VALIDATION_INVALID_REGEX");
        await _repo.DidNotReceive().AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NoMailboxAndEmptyRegex_Succeeds()
    {
        var cmd = new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_MailboxLinkedAndEmptyRegex_ReturnsDomainError()
    {
        var cmd = new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, Guid.NewGuid(), "example.com", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DOMAIN_ERROR");
        await _repo.DidNotReceive().AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InvalidDisplayName_ReturnsDomainError()
    {
        var cmd = new AddImporterCommand("", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DOMAIN_ERROR");
        await _repo.DidNotReceive().AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NullForeignKeys_Succeeds()
    {
        var cmd = new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    private Task<Rentier.Application.Common.Result<Guid, Rentier.Application.Common.Error>> AddWithAccountsAsync(string accounts)
        => _sut.HandleAsync(
            new AddImporterCommand("My Importer", ReportType.IbkrCsv, null, null, "", "", "", "", accounts),
            TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(" u0000001 ", "U0000001")]
    [InlineData("U0000001; U0000002", "U0000001,U0000002")]
    [InlineData("", "")]
    public async Task HandleAsync_ValidExpectedAccounts_PersistsCanonicalIds(string accounts, string stored)
    {
        await AddWithAccountsAsync(accounts);

        await _repo.Received(1).AddAsync(
            Arg.Is<Rentier.Domain.Entities.Importer>(i => i!.ExpectedAccountIds == stored), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("X123")]
    [InlineData("U12345")]
    [InlineData("U1234567890")]
    public async Task HandleAsync_InvalidExpectedAccount_ReturnsInvalidAccountId(string accounts)
    {
        var result = await AddWithAccountsAsync(accounts);

        result.Error.Should().Be(new Rentier.Application.Common.Error(
            "IMPORTER_VALIDATION_INVALID_ACCOUNT_ID",
            "Each expected IBKR account must be U, F, DU, DF or D followed by 6 to 9 digits, or by asterisks and the last 4 to 8 digits (e.g. U1234567 or U***4567)"));
    }

    [Fact]
    public async Task HandleAsync_InvalidExpectedAccount_DoesNotSave()
    {
        await AddWithAccountsAsync("X123");

        await _repo.DidNotReceive().AddAsync(Arg.Any<Rentier.Domain.Entities.Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ElevenExpectedAccounts_ReturnsTooManyAccounts()
    {
        var result = await AddWithAccountsAsync(string.Join(",", Enumerable.Range(1, 11).Select(n => $"U000000{n:D2}")));

        result.Error.Code.Should().Be("IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS");
    }
}
