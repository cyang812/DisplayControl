using System.Windows.Interop;
using DisplayControl.Interop;
using DisplayControl.Models;

namespace DisplayControl.Services;

public enum HotkeyAction
{
    ToggleExtend = 1,
    ExternalBrightnessUp = 2,
    ExternalBrightnessDown = 3,
    InternalBrightnessUp = 4,
    InternalBrightnessDown = 5,
    TogglePrimaryDisplay = 6
}

public interface IHotkeyService : IDisposable
{
    event Action<HotkeyAction>? HotkeyPressed;
    IReadOnlySet<HotkeyAction> ConflictedActions { get; }
    void ApplyBindings(AppConfig config);
    void Suspend();
    void Resume();
}

public sealed class HotkeyService : IHotkeyService
{
    private readonly HwndSource _hwndSource;
    private readonly HashSet<HotkeyAction> _registered = [];
    private readonly HashSet<HotkeyAction> _conflicted = [];
    private AppConfig? _lastConfig;
    private bool _suspended;
    private bool _disposed;

    public event Action<HotkeyAction>? HotkeyPressed;

    public IReadOnlySet<HotkeyAction> ConflictedActions => _conflicted;

    public HotkeyService(HwndSource hwndSource)
    {
        ArgumentNullException.ThrowIfNull(hwndSource);
        _hwndSource = hwndSource;
        _hwndSource.AddHook(WndProc);
    }

    public void ApplyBindings(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _lastConfig = config;
        if (_disposed)
        {
            return;
        }

        UnregisterAll();
        _conflicted.Clear();

        if (_suspended)
        {
            return;
        }

        TryBind(HotkeyAction.ToggleExtend, config.ToggleExtendHotkey);
        TryBind(HotkeyAction.TogglePrimaryDisplay, config.TogglePrimaryHotkey);
        TryBind(HotkeyAction.ExternalBrightnessUp, config.ExternalUpHotkey);
        TryBind(HotkeyAction.ExternalBrightnessDown, config.ExternalDownHotkey);
        TryBind(HotkeyAction.InternalBrightnessUp, config.InternalUpHotkey);
        TryBind(HotkeyAction.InternalBrightnessDown, config.InternalDownHotkey);
    }

    public void Suspend()
    {
        if (_disposed || _suspended)
        {
            return;
        }

        _suspended = true;
        UnregisterAll();
    }

    public void Resume()
    {
        if (_disposed || !_suspended)
        {
            return;
        }

        _suspended = false;
        if (_lastConfig is not null)
        {
            ApplyBindings(_lastConfig);
        }
    }

    private void TryBind(HotkeyAction action, HotkeyBinding? binding)
    {
        if (binding is null || binding.IsEmpty)
        {
            return;
        }

        bool ok = TrayAndHotkeyNative.RegisterHotKey(
            _hwndSource.Handle,
            (int)action,
            binding.Modifiers | TrayAndHotkeyNative.ModNoRepeat,
            binding.VirtualKey);

        if (ok)
        {
            _registered.Add(action);
        }
        else
        {
            _conflicted.Add(action);
        }
    }

    private void UnregisterAll()
    {
        foreach (var action in _registered)
        {
            TrayAndHotkeyNative.UnregisterHotKey(_hwndSource.Handle, (int)action);
        }

        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TrayAndHotkeyNative.WmHotkey)
        {
            int id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                handled = true;
                HotkeyPressed?.Invoke((HotkeyAction)id);
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hwndSource.RemoveHook(WndProc);
        UnregisterAll();
    }
}
