using System.Collections.Concurrent;
using System.Diagnostics;

namespace OneScript.Core;

public sealed class DispatchTimeoutException : TimeoutException
{
    public DispatchTimeoutException(int timeoutMs, bool started)
        : base(started
            ? $"El hilo principal no termino en {timeoutMs} ms; el comando sigue ejecutandose y puede aplicarse"
            : $"El hilo principal no atendio el comando en {timeoutMs} ms; se cancelo sin ejecutarse")
    {
        TimeoutMs = timeoutMs;
        Started = started;
    }

    public int TimeoutMs { get; }
    public bool Started { get; }
}

public sealed class MainThreadDispatcher
{
    abstract class WorkItem
    {
        int _state;
        public bool TryStart() => Interlocked.CompareExchange(ref _state, 1, 0) == 0;
        public bool TryCancel() => Interlocked.CompareExchange(ref _state, 2, 0) == 0;
        public abstract void Run();
        public abstract void Fail(Exception ex);
    }

    sealed class ActionItem : WorkItem
    {
        readonly Action _action;
        public ActionItem(Action action) => _action = action;
        public override void Run() => _action();
        public override void Fail(Exception ex) { }
    }

    sealed class FuncItem<T> : WorkItem
    {
        readonly Func<T> _func;
        public readonly TaskCompletionSource<T> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public FuncItem(Func<T> func) => _func = func;

        public override void Run()
        {
            try { Completion.TrySetResult(_func()); }
            catch (Exception ex) { Completion.TrySetException(ex); }
        }

        public override void Fail(Exception ex) => Completion.TrySetException(ex);
    }

    readonly ConcurrentQueue<WorkItem> _queue = new();
    int _mainThreadId;

    public MainThreadDispatcher() => _mainThreadId = System.Environment.CurrentManagedThreadId;

    public int DefaultTimeoutMs = 5000;
    public double BudgetMs = 4;
    public int Pending => _queue.Count;
    public long Executed { get; private set; }
    public bool IsMainThread => System.Environment.CurrentManagedThreadId == _mainThreadId;

    public void BindToCurrentThread() => _mainThreadId = System.Environment.CurrentManagedThreadId;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _queue.Enqueue(new ActionItem(action));
    }

    public Task InvokeAsync(Action action, int timeoutMs = -1) => InvokeAsync(() => { action(); return true; }, timeoutMs);

    public async Task<T> InvokeAsync<T>(Func<T> func, int timeoutMs = -1)
    {
        ArgumentNullException.ThrowIfNull(func);
        int timeout = timeoutMs > 0 ? timeoutMs : DefaultTimeoutMs;
        if (IsMainThread) return func();
        var item = new FuncItem<T>(func);
        _queue.Enqueue(item);
        try
        {
            return await item.Completion.Task.WaitAsync(TimeSpan.FromMilliseconds(timeout));
        }
        catch (TimeoutException) when (!item.Completion.Task.IsCompleted)
        {
            throw new DispatchTimeoutException(timeout, !item.TryCancel());
        }
    }

    public int Pump()
    {
        if (_queue.IsEmpty) return 0;
        long start = Stopwatch.GetTimestamp();
        long budget = (long)(BudgetMs * Stopwatch.Frequency / 1000.0);
        int count = 0;
        while (_queue.TryDequeue(out var item))
        {
            if (!item.TryStart()) continue;
            try { item.Run(); }
            catch (Exception ex) { Log.Exception("MainThreadDispatcher", ex); }
            count++;
            Executed++;
            if (Stopwatch.GetTimestamp() - start > budget) break;
        }
        return count;
    }

    public void CancelAll(Exception reason)
    {
        while (_queue.TryDequeue(out var item))
            if (item.TryCancel()) item.Fail(reason);
    }
}
