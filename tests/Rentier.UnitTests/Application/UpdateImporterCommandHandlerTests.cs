using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Handlers;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests.Application;

public sealed class UpdateImporterCommandHandlerTests
{
    private readonly IImporterRepository _repo = Substitute.For<IImporterRepository>();
    private readonly UpdateImporterCommandHandler _sut;

    public UpdateImporterCommandHandlerTests()
    {
        _sut = new UpdateImporterCommandHandler(_repo, NullLogger<UpdateImporterCommandHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_ValidUpdate_UpdatesAndReturnsSuccess()
    {
        var existing = Importer.Create("Original", ReportType.IbkrCsv);
        _repo.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var cmd = new UpdateImporterCommand(existing.Id, "Updated", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).UpdateAsync(existing, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NotFound_ReturnsFailure()
    {
        var id = Guid.NewGuid();
        _repo.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns((Importer?)null);

        var cmd = new UpdateImporterCommand(id, "Updated", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("IMPORTER_NOT_FOUND");
        await _repo.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InvalidRegex_ReturnsFailure()
    {
        var existing = Importer.Create("Test", ReportType.IbkrCsv);
        _repo.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var cmd = new UpdateImporterCommand(existing.Id, "Test", ReportType.IbkrCsv, null, null, "", "", "[invalid", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("IMPORTER_VALIDATION_INVALID_REGEX");
        await _repo.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_MailboxLinkedAndEmptyRegex_ReturnsDomainError()
    {
        var existing = Importer.Create("Test");
        _repo.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);
        var cmd = new UpdateImporterCommand(existing.Id, "Test", ReportType.IbkrCsv, null, Guid.NewGuid(), "example.com", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DOMAIN_ERROR");
        await _repo.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InvalidDisplayName_ReturnsDomainError()
    {
        var existing = Importer.Create("Test", ReportType.IbkrCsv);
        _repo.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var cmd = new UpdateImporterCommand(existing.Id, "", ReportType.IbkrCsv, null, null, "", "", "", "", "");

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("DOMAIN_ERROR");
        await _repo.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
    }

    private async Task<(Importer Importer, Rentier.Application.Common.Result<Rentier.Application.Common.VoidResult, Rentier.Application.Common.Error> Result)>
        UpdatePinnedImporterAsync(string accounts)
    {
        var existing = Importer.Create("Pinned", ReportType.IbkrCsv);
        existing.SetExpectedAccounts("U0000009");
        _repo.GetByIdAsync(existing.Id, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await _sut.HandleAsync(
            new UpdateImporterCommand(existing.Id, "Pinned", ReportType.IbkrCsv, null, null, "", "", "", "", accounts),
            TestContext.Current.CancellationToken);
        return (existing, result);
    }

    [Theory]
    [InlineData("U0000001", "U0000001")]
    [InlineData("", "")]
    public async Task HandleAsync_ValidExpectedAccounts_ReplacesStoredIds(string accounts, string stored)
    {
        await UpdatePinnedImporterAsync(accounts);

        await _repo.Received(1).UpdateAsync(
            Arg.Is<Importer>(i => i!.ExpectedAccountIds == stored), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InvalidExpectedAccount_ReturnsInvalidAccountId()
    {
        var (_, result) = await UpdatePinnedImporterAsync("X123");

        result.Error.Code.Should().Be("IMPORTER_VALIDATION_INVALID_ACCOUNT_ID");
    }

    [Fact]
    public async Task HandleAsync_InvalidExpectedAccount_DoesNotSave()
    {
        await UpdatePinnedImporterAsync("X123");

        await _repo.DidNotReceive().UpdateAsync(Arg.Any<Importer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ElevenExpectedAccounts_ReturnsTooManyAccounts()
    {
        var (_, result) = await UpdatePinnedImporterAsync(
            string.Join(",", Enumerable.Range(1, 11).Select(n => $"U000000{n:D2}")));

        result.Error.Code.Should().Be("IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS");
    }
}
