using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Repositories;
using Xunit;

namespace Rentier.UnitTests.Application;

public sealed class DeleteImporterCommandHandlerTests
{
    private readonly IImporterRepository _repo = Substitute.For<IImporterRepository>();
    private readonly DeleteImporterCommandHandler _sut;

    public DeleteImporterCommandHandlerTests()
    {
        _sut = new DeleteImporterCommandHandler(_repo, NullLogger<DeleteImporterCommandHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_ExistingImporter_DeletesAndReturnsSuccess()
    {
        var id = Guid.NewGuid();
        var cmd = new DeleteImporterCommand(id);

        var result = await _sut.HandleAsync(cmd, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        await _repo.Received(1).DeleteAsync(id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_NonExistentId_StillReturnsSuccess()
    {
        var id = Guid.NewGuid();
        _repo.DeleteAsync(id, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var result = await _sut.HandleAsync(new DeleteImporterCommand(id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsInfrastructureFailure()
    {
        _repo.DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));

        var result = await _sut.HandleAsync(new DeleteImporterCommand(Guid.NewGuid()), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.INFRASTRUCTURE_ERROR);
        result.Error.Message.Should().Be("Database is locked");
    }
}
