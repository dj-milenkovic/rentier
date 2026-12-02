using System.Collections.Concurrent;
using FluentAssertions;
using NSubstitute;
using ReactiveUI;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Common;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Page queries run on the thread pool (#190) but share one handler and one DbContext, so
/// <see cref="PagedSelectionViewModelBase{TRow}.LoadPageAsync"/> must run them one at a time and drop
/// the ones a newer load superseded.
/// </summary>
public class PagedSelectionViewModelBaseLoadTests
{
    private sealed class TestRow(string name) : ReactiveObject, ISelectableRow
    {
        public string Name { get; } = name;
        public bool IsSelected { get; set; }
    }

    /// <summary>A query whose every call blocks until the test completes it.</summary>
    private sealed class ControlledQuery
    {
        private readonly ConcurrentQueue<TaskCompletionSource<Result<PageOf<TestRow>, Error>>> _pending = new();
        private readonly ConcurrentQueue<TaskCompletionSource> _startedSignals = new();
        private readonly List<TaskCompletionSource<Result<PageOf<TestRow>, Error>>> _results = [];
        private readonly List<TaskCompletionSource> _started = [];
        private int _inFlight;
        private int _maxInFlight;
        private int _calls;

        public ControlledQuery(int capacity)
        {
            for (var i = 0; i < capacity; i++)
            {
                var result = new TaskCompletionSource<Result<PageOf<TestRow>, Error>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _results.Add(result);
                _started.Add(started);
                _pending.Enqueue(result);
                _startedSignals.Enqueue(started);
            }
        }

        public int Calls => Volatile.Read(ref _calls);
        public int MaxInFlight => Volatile.Read(ref _maxInFlight);

        public Task Started(int index) =>
            _started[index].Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        public void Complete(int index, params string[] rowNames) =>
            _results[index].SetResult(Result<PageOf<TestRow>, Error>.Success(
                new PageOf<TestRow>(rowNames.Select(n => new TestRow(n)).ToList(), rowNames.Length, 1)));

        public void Fail(int index, string message) =>
            _results[index].SetResult(Result<PageOf<TestRow>, Error>.Failure(new Error("QUERY_FAILED", message)));

        public async Task<Result<PageOf<TestRow>, Error>> RunAsync()
        {
            Interlocked.Increment(ref _calls);
            var now = Interlocked.Increment(ref _inFlight);
            InterlockedMax(ref _maxInFlight, now);
            _pending.TryDequeue(out var result);
            _startedSignals.TryDequeue(out var started);
            started!.SetResult();
            try
            {
                return await result!.Task;
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while (value > (current = Volatile.Read(ref target)))
            {
                if (Interlocked.CompareExchange(ref target, value, current) == current)
                    return;
            }
        }
    }

    private sealed class TestPagedViewModel : PagedSelectionViewModelBase<TestRow>
    {
        private readonly Func<Task<Result<PageOf<TestRow>, Error>>> _query;

        public TestPagedViewModel(Func<Task<Result<PageOf<TestRow>, Error>>> query)
            : base(Substitute.For<IConfirmationService>(), ImmediateSequencer.Instance)
        {
            _query = query;
        }

        protected override string PageIndicatorFormat => "{0}/{1}";
        protected override string DeleteConfirmButtonText => "Delete";
        protected override string DeleteCancelButtonText => "Cancel";

        protected override Task<Result<PageOf<TestRow>, Error>> QueryPageAsync(
            int page, int pageSize, CancellationToken ct) => _query();

        public Task LoadAsync() => LoadPageAsync(CancellationToken.None);
    }

    [Fact]
    public async Task LoadPageAsync_OverlappingLoads_NeverRunsTwoQueriesAtOnce()
    {
        var query = new ControlledQuery(3);
        var vm = new TestPagedViewModel(query.RunAsync);

        var load1 = vm.LoadAsync();
        await query.Started(0);
        var load2 = vm.LoadAsync();
        var load3 = vm.LoadAsync();
        query.Complete(0, "a");
        await query.Started(1);
        query.Complete(1, "b");
        await Task.WhenAll(load1, load2, load3).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        query.MaxInFlight.Should().Be(1);
    }

    [Fact]
    public async Task LoadPageAsync_SupersededWhileRunning_DoesNotApplyStalePage()
    {
        var query = new ControlledQuery(2);
        var vm = new TestPagedViewModel(query.RunAsync);
        var everShown = new ConcurrentBag<string>();
        vm.Rows.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.Cast<TestRow>() ?? [])
                everShown.Add(row.Name);
        };

        var load1 = vm.LoadAsync();
        await query.Started(0);
        var load2 = vm.LoadAsync();
        query.Complete(0, "A");
        await load1.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await query.Started(1);
        query.Complete(1, "B");
        await load2.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        everShown.Should().BeEquivalentTo(["B"]);
        vm.Rows.Select(r => r.Name).Should().Equal("B");
    }

    [Fact]
    public async Task LoadPageAsync_SupersededWhileWaiting_SkipsQuery()
    {
        var query = new ControlledQuery(3);
        var vm = new TestPagedViewModel(query.RunAsync);

        var load1 = vm.LoadAsync();
        await query.Started(0);
        var load2 = vm.LoadAsync();
        var load3 = vm.LoadAsync();
        query.Complete(0, "a");
        await query.Started(1);
        query.Complete(1, "c");
        await Task.WhenAll(load1, load2, load3).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        query.Calls.Should().Be(2);
    }

    [Fact]
    public async Task LoadPageAsync_QueryFails_SetsErrorMessage()
    {
        var query = new ControlledQuery(1);
        var vm = new TestPagedViewModel(query.RunAsync);

        var load = vm.LoadAsync();
        await query.Started(0);
        query.Fail(0, "boom");
        await load.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("boom");
    }

    [Fact]
    public async Task LoadPageAsync_QuerySucceeds_AppliesRowsAndClearsLoading()
    {
        var query = new ControlledQuery(1);
        var vm = new TestPagedViewModel(query.RunAsync);

        var load = vm.LoadAsync();
        await query.Started(0);
        query.Complete(0, "x", "y");
        await load.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        vm.Rows.Select(r => r.Name).Should().Equal("x", "y");
        vm.IsLoading.Should().BeFalse();
    }
}
