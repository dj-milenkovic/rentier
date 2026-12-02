using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Services;
using Xunit;

namespace Rentier.UnitTests.Application.Handlers;

public class SerializedProcessReportsCommandHandlerTests
{
    private static readonly Result<ProcessReportsResult, Error> Ok =
        Result<ProcessReportsResult, Error>.Success(new ProcessReportsResult(0, 0, 0, [], 0, [], 0, []));

    private sealed class RecordingProgress : IProgress<SyncProgressEntry>
    {
        public List<SyncProgressEntry> Entries { get; } = [];
        public void Report(SyncProgressEntry value) => Entries.Add(value);
    }

    private static ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> Inner() =>
        Substitute.For<ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>>();

    private static SerializedProcessReportsCommandHandler Decorate(
        ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> inner, ReportProcessingGate gate) =>
        new(inner, gate, TimeProvider.System, NullLogger<SerializedProcessReportsCommandHandler>.Instance);

    [Fact]
    public async Task HandleAsync_WhileAnotherRunIsActive_WaitsUntilItFinishes()
    {
        using var gate = new ReportProcessingGate();
        var first = new TaskCompletionSource<Result<ProcessReportsResult, Error>>();
        var inner = Inner();
        inner.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>())
            .Returns(first.Task, Task.FromResult(Ok));
        var sut = Decorate(inner, gate);

        var run1 = sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None);
        var run2 = sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None);

        run2.IsCompleted.Should().BeFalse();
        await inner.Received(1).HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>());

        first.SetResult(Ok);
        await run1;
        await run2.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await inner.Received(2).HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_TwoDecoratorsSharingOneGate_Serialize()
    {
        using var gate = new ReportProcessingGate();
        var first = new TaskCompletionSource<Result<ProcessReportsResult, Error>>();
        var inner1 = Inner();
        inner1.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>()).Returns(first.Task);
        var inner2 = Inner();
        inner2.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>()).Returns(Ok);

        var run1 = Decorate(inner1, gate).HandleAsync(new ProcessReportsCommand(), CancellationToken.None);
        var run2 = Decorate(inner2, gate).HandleAsync(new ProcessReportsCommand(), CancellationToken.None);

        run2.IsCompleted.Should().BeFalse();
        await inner2.DidNotReceive().HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>());

        first.SetResult(Ok);
        await run1;
        await run2.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await inner2.Received(1).HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_InnerThrows_ReleasesGate()
    {
        using var gate = new ReportProcessingGate();
        var inner = Inner();
        inner.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Result<ProcessReportsResult, Error>>>(_ => throw new InvalidOperationException("boom"),
                _ => Task.FromResult(Ok));
        var sut = Decorate(inner, gate);

        var act = () => sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();

        var second = await sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        second.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_CancelledWhileWaiting_ThrowsAndNeverRunsInner()
    {
        using var gate = new ReportProcessingGate();
        var first = new TaskCompletionSource<Result<ProcessReportsResult, Error>>();
        var inner = Inner();
        inner.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>())
            .Returns(first.Task, Task.FromResult(Ok));
        var sut = Decorate(inner, gate);
        var run1 = sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var cancelled = sut.HandleAsync(new ProcessReportsCommand(), cts.Token);

        await cts.CancelAsync();
        var act = () => cancelled;
        await act.Should().ThrowAsync<OperationCanceledException>();
        await inner.Received(1).HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>());

        // The cancelled waiter must not have released the gate it never held.
        var third = sut.HandleAsync(new ProcessReportsCommand(), CancellationToken.None);
        third.IsCompleted.Should().BeFalse();
        first.SetResult(Ok);
        await run1;
        await third.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task HandleAsync_GateBusy_ReportsWaitingProgress()
    {
        using var gate = new ReportProcessingGate();
        gate.TryEnter().Should().BeTrue();
        var inner = Inner();
        inner.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>()).Returns(Ok);
        var progress = new RecordingProgress();

        var run = Decorate(inner, gate).HandleAsync(new ProcessReportsCommand(progress), CancellationToken.None);

        progress.Entries.Should().ContainSingle().Which.Severity.Should().Be(SyncProgressSeverity.Info);
        gate.Exit();
        await run.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task HandleAsync_GateFree_ReportsNoWaitingProgress()
    {
        using var gate = new ReportProcessingGate();
        var inner = Inner();
        inner.HandleAsync(Arg.Any<ProcessReportsCommand>(), Arg.Any<CancellationToken>()).Returns(Ok);
        var progress = new RecordingProgress();

        await Decorate(inner, gate).HandleAsync(new ProcessReportsCommand(progress), CancellationToken.None);

        progress.Entries.Should().BeEmpty();
    }
}
