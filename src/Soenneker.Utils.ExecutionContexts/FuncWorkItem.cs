using System;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace Soenneker.Utils.ExecutionContexts;

internal sealed class FuncWorkItem<TState, TResult> : IThreadPoolWorkItem, IValueTaskSource<TResult>
{
    // Keep at most one consumed item per closed type. Never retain caller state in the cache.
    private static FuncWorkItem<TState, TResult>? _cached;

    private Func<TState, TResult> _func = null!;
    private TState _state = default!;
    private CancellationToken _cancellationToken;
    private ManualResetValueTaskSourceCore<TResult> _source;

    private FuncWorkItem() => _source.RunContinuationsAsynchronously = true;

    internal static FuncWorkItem<TState, TResult> Rent(Func<TState, TResult> func, TState state, CancellationToken cancellationToken)
    {
        var item = Interlocked.Exchange(ref _cached, null) ?? new FuncWorkItem<TState, TResult>();
        item._func = func;
        item._state = state;
        item._cancellationToken = cancellationToken;
        return item;
    }

    internal ValueTask<TResult> Task => new(this, _source.Version);

    void IThreadPoolWorkItem.Execute()
    {
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _source.SetResult(_func(_state));
        }
        catch (Exception exception)
        {
            _source.SetException(exception);
        }
    }

    ValueTaskSourceStatus IValueTaskSource<TResult>.GetStatus(short token) => _source.GetStatus(token);

    TResult IValueTaskSource<TResult>.GetResult(short token)
    {
        TResult result = _source.GetResult(token);
        _func = null!;
        _state = default!;
        _cancellationToken = default;
        _source.Reset();
        Interlocked.CompareExchange(ref _cached, this, null);
        return result;
    }

    void IValueTaskSource<TResult>.OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
        _source.OnCompleted(continuation, state, token, flags);
}
