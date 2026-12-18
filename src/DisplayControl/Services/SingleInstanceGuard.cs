namespace DisplayControl.Services;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string DefaultMutexName = @"Local\DisplayControl_SingleInstance";
    private const string DefaultEventName = @"Local\DisplayControl_ShowFlyout";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _showEvent;
    private readonly RegisteredWaitHandle? _waitHandle;
    private bool _disposed;

    public bool IsFirstInstance { get; }

    public event Action? SecondInstanceSignaled;

    public SingleInstanceGuard(string mutexName = DefaultMutexName, string eventName = DefaultEventName)
    {
        _mutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
        IsFirstInstance = createdNew;

        if (IsFirstInstance)
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            _waitHandle = ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                (_, timedOut) =>
                {
                    if (!timedOut && !_disposed)
                    {
                        SecondInstanceSignaled?.Invoke();
                    }
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
    }

    public static void SignalExistingInstance(string eventName = DefaultEventName)
    {
        try
        {
            using var evt = EventWaitHandle.OpenExisting(eventName);
            evt.Set();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _waitHandle?.Unregister(null);
        _showEvent?.Dispose();

        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
            }
        }

        _mutex.Dispose();
    }
}
