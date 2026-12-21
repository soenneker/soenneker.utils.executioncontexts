using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Tests.Unit;

namespace Soenneker.Utils.ExecutionContexts.Tests;

public sealed class ExecutionContextUtilTests : UnitTest
{
    [Test]
    public async ValueTask RunInlineOrOffload_WithoutSynchronizationContext_RunsInline(CancellationToken cancellationToken)
    {
        SynchronizationContext? originalContext = SynchronizationContext.Current;

        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            int callingThread = Environment.CurrentManagedThreadId;

            ValueTask<int> task = ExecutionContextUtil.RunInlineOrOffload(static state => Environment.CurrentManagedThreadId + state, 1, cancellationToken: cancellationToken);

            await Assert.That(task.IsCompletedSuccessfully).IsTrue();
            await Assert.That(await task).IsEqualTo(callingThread + 1);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }
    }

    [Test]
    public async ValueTask RunInlineOrOffload_WithSynchronizationContext_OffloadsAction(CancellationToken cancellationToken)
    {
        SynchronizationContext? originalContext = SynchronizationContext.Current;
        var holder = new StrongBox<SynchronizationContext?>();
        ValueTask task;

        try
        {
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            task = ExecutionContextUtil.RunInlineOrOffload(static state => { state.Value = SynchronizationContext.Current; }, holder, cancellationToken: cancellationToken);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        await task;
        await Assert.That(holder.Value).IsNull();
    }

    [Test]
    public async ValueTask RunInlineOrOffload_WithSynchronizationContext_ReturnsResult(CancellationToken cancellationToken)
    {
        SynchronizationContext? originalContext = SynchronizationContext.Current;
        ValueTask<int> task;

        try
        {
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            task = ExecutionContextUtil.RunInlineOrOffload(static state => state * 2, 21, cancellationToken: cancellationToken);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        await Assert.That(await task).IsEqualTo(42);
    }

    [Test]
    public async ValueTask RunInlineOrOffload_WithSynchronizationContext_PropagatesException(CancellationToken cancellationToken)
    {
        SynchronizationContext? originalContext = SynchronizationContext.Current;
        ValueTask task;

        try
        {
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            task = ExecutionContextUtil.RunInlineOrOffload((Action<int>) (static _ => throw new InvalidOperationException("Expected")), 0, cancellationToken: cancellationToken);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => task.AsTask());
    }

    [Test]
    public async ValueTask RunInlineOrOffload_WithCanceledToken_DoesNotExecute(CancellationToken cancellationToken)
    {
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync();
        var holder = new StrongBox<bool>();

        ValueTask task = ExecutionContextUtil.RunInlineOrOffload(static state => { state.Value = true; }, holder, cancellationSource.Token);

        await Assert.ThrowsAsync<TaskCanceledException>(() => task.AsTask());
        await Assert.That(holder.Value).IsFalse();
    }

    [Test]
    public async ValueTask Concurrent_offloads_keep_results_and_actions_separate(CancellationToken cancellationToken)
    {
        var context = new SynchronizationContext();
        var tasks = new ValueTask<int>[32];
        var actions = new ValueTask[32];
        int[] counts = new int[tasks.Length];

        for (int round = 0; round < 32; round++)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                for (int i = 0; i < tasks.Length; i++)
                {
                    tasks[i] = ExecutionContextUtil.RunInlineOrOffload(static n => n * 2, round + i, cancellationToken);
                    actions[i] = ExecutionContextUtil.RunInlineOrOffload(static state =>
                    {
                        Interlocked.Increment(ref state.Counts[state.Index]);
                    }, (Counts: counts, Index: i), cancellationToken);
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }

            for (int i = tasks.Length - 1; i >= 0; i--)
            {
                await actions[i];
                if (await tasks[i] != (round + i) * 2 || counts[i] != round + 1)
                    throw new InvalidOperationException("An offloaded operation used another call's state.");
            }
        }
    }
}
