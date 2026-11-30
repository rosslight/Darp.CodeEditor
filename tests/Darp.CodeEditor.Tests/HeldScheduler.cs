using System.Collections.Concurrent;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// Runs the work given to it on the thread pool, or, while it holds, keeps it until the test releases it: for ordering
/// the editor's work off the UI thread, such as ranking completion's items, searching or loading grammars, against what
/// the test does.
/// </summary>
/// <remarks>
/// A piece of work counts as run once its thread is done with it: with what its end ran on that thread, such as the
/// continuation that hands its result to the UI thread's dispatcher. Waiting for its task would not cover that: the
/// task completes first, and a continuation of the test's own can then run before the editor's.
/// </remarks>
internal sealed class HeldScheduler : TaskScheduler
{
    private readonly ConcurrentQueue<Given> _held = new();
    private readonly ConcurrentQueue<Given> _given = new();
    private volatile bool _holding;

    /// <summary>How many pieces of work wait for <see cref="Release"/>.</summary>
    public int Held => _held.Count;

    /// <summary>Keeps the work given from now on.</summary>
    public void Hold() => _holding = true;

    /// <summary>Runs the work given from now on, and keeps the work it holds until <see cref="Release"/>.</summary>
    public void StopHolding() => _holding = false;

    /// <summary>Runs the work kept, and what comes next, on the thread pool.</summary>
    public void Release()
    {
        _holding = false;
        while (_held.TryDequeue(out Given? given))
            Run(given);
    }

    /// <summary>Runs the work kept, as <see cref="Release"/> does, and completes once it ran.</summary>
    public Task ReleaseAndWaitAsync()
    {
        Given[] kept = [.. _held];
        Release();
        return Task.WhenAll(kept.Select(given => given.Ran.Task));
    }

    /// <summary>
    /// Completes once the work given so far has run, such as the filters of what a test typed, and has handed its
    /// results on; not while held.
    /// </summary>
    public Task RanAsync() => Task.WhenAll(_given.Select(given => given.Ran.Task));

    protected override void QueueTask(Task task)
    {
        var given = new Given(task);
        _given.Enqueue(given);
        if (_holding)
            _held.Enqueue(given);
        else
            Run(given);
    }

    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    protected override IEnumerable<Task> GetScheduledTasks() => _held.Select(given => given.Task);

    /// <summary>
    /// Runs the work on the thread pool. Its task's continuations that run synchronously, as the editor's handoffs to
    /// the dispatcher do, run before <see cref="TaskScheduler.TryExecuteTask"/> returns, also when it failed or was
    /// cancelled.
    /// </summary>
    private void Run(Given given) =>
        ThreadPool.UnsafeQueueUserWorkItem(
            _ =>
            {
                try
                {
                    TryExecuteTask(given.Task);
                }
                finally
                {
                    given.Ran.TrySetResult();
                }
            },
            null
        );

    /// <summary>A piece of work, and whether its thread is done with it.</summary>
    private sealed record Given(Task Task)
    {
        public TaskCompletionSource Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
