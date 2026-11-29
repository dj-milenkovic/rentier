using System.ComponentModel;
using FluentAssertions;
using Rentier.Application.Common;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests.Desktop.ViewModels;

public class BusyViewModelBaseTests
{
    /// <summary>Exposes the protected busy helpers of <see cref="BusyViewModelBase"/> to the tests.</summary>
    private sealed class TestViewModel : BusyViewModelBase
    {
        public int BusyStartingCalls { get; private set; }
        public int IsLoadingChangedCalls { get; private set; }
        public int ErrorMessageChangedCalls { get; private set; }

        public void SetError(string? message) => ErrorMessage = message;

        public Task Run(Func<Task> body) => RunBusyAsync(body);

        public Task Run<T>(Func<Task<Result<T, Error>>> send, Action<T> onSuccess) =>
            RunBusyAsync(send, onSuccess);

        public Task RunWithAsyncSuccess<T>(Func<Task<Result<T, Error>>> send, Func<T, Task> onSuccessAsync) =>
            RunBusyAsync(send, onSuccessAsync);

        protected override void OnBusyStarting() => BusyStartingCalls++;

        protected override void OnIsLoadingChanged() => IsLoadingChangedCalls++;

        protected override void OnErrorMessageChanged() => ErrorMessageChangedCalls++;
    }

    private static List<bool> RecordIsLoading(TestViewModel vm)
    {
        var changes = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BusyViewModelBase.IsLoading))
                changes.Add(vm.IsLoading);
        };
        return changes;
    }

    private static Task<Result<int, Error>> Succeed(int value) =>
        Task.FromResult(Result<int, Error>.Success(value));

    private static Task<Result<int, Error>> Fail(string message) =>
        Task.FromResult(Result<int, Error>.Failure(new Error("TEST_ERROR", message)));

    [Fact]
    public void Constructor_Default_IsNotLoadingAndHasNoError()
    {
        var vm = new TestViewModel();

        vm.IsLoading.Should().BeFalse();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task RunBusyAsync_WhileBodyRuns_IsLoadingIsTrue()
    {
        var vm = new TestViewModel();
        var gate = new TaskCompletionSource();

        var run = vm.Run(() => gate.Task);

        vm.IsLoading.Should().BeTrue();
        gate.SetResult();
        await run;
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WhenBodyThrows_ResetsIsLoadingAndRethrows()
    {
        var vm = new TestViewModel();

        var act = () => vm.Run(() => throw new InvalidOperationException("boom"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WithStaleError_ClearsErrorToNullBeforeBodyRuns()
    {
        var vm = new TestViewModel();
        vm.SetError("stale");
        string? errorSeenByBody = "not observed";

        await vm.Run(() => { errorSeenByBody = vm.ErrorMessage; return Task.CompletedTask; });

        errorSeenByBody.Should().BeNull();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task RunBusyAsync_OnStart_InvokesOnBusyStartingOnce()
    {
        var vm = new TestViewModel();

        await vm.Run(() => Task.CompletedTask);

        vm.BusyStartingCalls.Should().Be(1);
    }

    [Fact]
    public async Task RunBusyAsync_WithFailedResult_SetsErrorMessageAndSkipsOnSuccess()
    {
        var vm = new TestViewModel();
        var onSuccessCalled = false;

        await vm.Run(() => Fail("Load failed"), _ => onSuccessCalled = true);

        vm.ErrorMessage.Should().Be("Load failed");
        onSuccessCalled.Should().BeFalse();
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WithSuccessfulResult_InvokesOnSuccessWithValueWhileLoading()
    {
        var vm = new TestViewModel();
        int? received = null;
        var loadingDuringSuccess = false;

        await vm.Run(() => Succeed(42), v => { received = v; loadingDuringSuccess = vm.IsLoading; });

        received.Should().Be(42);
        loadingDuringSuccess.Should().BeTrue();
        vm.ErrorMessage.Should().BeNull();
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WithAsyncOnSuccess_KeepsLoadingUntilContinuationCompletes()
    {
        var vm = new TestViewModel();
        var gate = new TaskCompletionSource();

        var run = vm.RunWithAsyncSuccess(() => Succeed(1), _ => gate.Task);

        vm.IsLoading.Should().BeTrue();
        gate.SetResult();
        await run;
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WithAsyncOnSuccessAndFailedResult_SetsErrorAndSkipsContinuation()
    {
        var vm = new TestViewModel();
        var continuationCalled = false;

        await vm.RunWithAsyncSuccess(
            () => Fail("Save failed"),
            _ => { continuationCalled = true; return Task.CompletedTask; });

        vm.ErrorMessage.Should().Be("Save failed");
        continuationCalled.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WhenNested_KeepsLoadingUntilOutermostCompletes()
    {
        var vm = new TestViewModel();
        var changes = RecordIsLoading(vm);
        var loadingAfterInner = false;

        await vm.Run(async () =>
        {
            await vm.Run(() => Task.CompletedTask);
            loadingAfterInner = vm.IsLoading;
        });

        loadingAfterInner.Should().BeTrue();
        changes.Should().Equal(true, false);
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WhenNestedInnerThrows_ResetsLoadingOnceOuterCompletes()
    {
        var vm = new TestViewModel();

        var act = () => vm.Run(() => vm.Run(() => throw new InvalidOperationException("inner")));

        await act.Should().ThrowAsync<InvalidOperationException>();
        vm.IsLoading.Should().BeFalse();

        // The depth counter must be balanced: a later run still toggles the flag.
        var gate = new TaskCompletionSource();
        var next = vm.Run(() => gate.Task);
        vm.IsLoading.Should().BeTrue();
        gate.SetResult();
        await next;
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task RunBusyAsync_WhenLoadingToggles_InvokesOnIsLoadingChangedPerChange()
    {
        var vm = new TestViewModel();

        await vm.Run(() => vm.Run(() => Task.CompletedTask));

        vm.IsLoadingChangedCalls.Should().Be(2);
    }

    [Fact]
    public async Task RunBusyAsync_WhenErrorIsSetThenCleared_InvokesOnErrorMessageChangedPerChange()
    {
        var vm = new TestViewModel();
        await vm.Run(() => Fail("first"), _ => { });

        await vm.Run(() => Succeed(1), _ => { });

        vm.ErrorMessageChangedCalls.Should().Be(2);
    }
}
