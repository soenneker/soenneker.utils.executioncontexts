using System;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace Soenneker.Utils.ExecutionContexts;

internal sealed class ActionWorkItem<TState> : IThreadPoolWorkItem, IValueTaskSource
{
    // Keep at most one consumed item per closed type. Never retain caller state in the cache.
    private static ActionWorkItem<TState>? _cached;

    private Action<TState> _action = null!;
    private TState _state = default!;
    private CancellationToken _cancellationToken;
    private ManualResetValueTaskSourceCore<bool> _source;

    private ActionWorkItem() => _source.RunContinuationsAsynchronously = true;

    internal static ActionWorkItem<TState> Rent(Action<TState> action, TState state, CancellationToken cancellationToken)
    {
        var item = Interlocked.Exchange(ref _cached, null) ?? new ActionWorkItem<TState>();
        item._action = action;
        item._state = state;
        item._cancellationToken = cancellationToken;
        return item;
    }

    internal ValueTask Task => new(this, _source.Version);

    void IThreadPoolWorkItem.Execute()
    {
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _action(_state);
            _source.SetResult(true);
        }
        catch (Exception exception)
        {
            _source.SetException(exception);
        }
    }

    ValueTaskSourceStatus IValueTaskSource.GetStatus(short token) => _source.GetStatus(token);

    void IValueTaskSource.GetResult(short token)
    {
        _source.GetResult(token);
        _action = null!;
        _state = default!;
        _cancellationToken = default;
        _source.Reset();
        Interlocked.CompareExchange(ref _cached, this, null);
    }

    void IValueTaskSource.OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
        _source.OnCompleted(continuation, state, token, flags);
}
