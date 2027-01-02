using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests.Application;

public class DeleteMailboxCommandHandlerTests
{
    private readonly IMailboxRepository _repo = Substitute.For<IMailboxRepository>();
    private readonly FakeCredentialStore _fakeCredentials = new();
    private readonly DeleteMailboxCommandHandler _handler;

    public DeleteMailboxCommandHandlerTests()
    {
        _handler = new DeleteMailboxCommandHandler(_repo, _fakeCredentials, NullLogger<DeleteMailboxCommandHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_ExistingMailbox_DeletesCredentialAndRepo()
    {
        var id = Guid.NewGuid();
        _fakeCredentials.StoredKeys.Should().BeEmpty();

        var cmd = new DeleteMailboxCommand(id);

        var result = await _handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).DeleteAsync(id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_DeletesCredentialWithCorrectKey()
    {
        var id = Guid.NewGuid();
        await _fakeCredentials.SaveCredentialAsync(CredentialKeys.MailboxPassword(id), "secret", TestContext.Current.CancellationToken);

        var cmd = new DeleteMailboxCommand(id);
        await _handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        _fakeCredentials.StoredKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_CredentialAlreadyAbsent_SucceedsIdempotently()
    {
        var id = Guid.NewGuid();
        var cmd = new DeleteMailboxCommand(id);

        var result = await _handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).DeleteAsync(id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_FullLifecycle_AddThenDeleteRemovesCredential()
    {
        var id = Guid.NewGuid();
        var key = CredentialKeys.MailboxPassword(id);

        await _fakeCredentials.SaveCredentialAsync(key, "my-password", TestContext.Current.CancellationToken);
        _fakeCredentials.StoredKeys.Should().Contain(key);

        var handler = new DeleteMailboxCommandHandler(_repo, _fakeCredentials, NullLogger<DeleteMailboxCommandHandler>.Instance);
        await handler.HandleAsync(new DeleteMailboxCommand(id), TestContext.Current.CancellationToken);

        _fakeCredentials.StoredKeys.Should().NotContain(key);
    }

    [Fact]
    public async Task HandleAsync_CredentialDeleteFailsWithUnexpectedError_StillDeletesFromDbAndReturnsSuccess()
    {
        var id = Guid.NewGuid();
        var failingCredentials = Substitute.For<ICredentialStore>();
        failingCredentials.DeleteCredentialAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(Error.CredentialDeleteFailed("OS store locked")));

        var handler = new DeleteMailboxCommandHandler(_repo, failingCredentials, NullLogger<DeleteMailboxCommandHandler>.Instance);
        var cmd = new DeleteMailboxCommand(id);

        var result = await handler.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).DeleteAsync(id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsInfrastructureFailure()
    {
        _repo.DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));

        var result = await _handler.HandleAsync(new DeleteMailboxCommand(Guid.NewGuid()), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.INFRASTRUCTURE_ERROR);
        result.Error.Message.Should().Be("Database is locked");
    }
}
