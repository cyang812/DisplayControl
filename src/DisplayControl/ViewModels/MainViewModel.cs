using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.ViewModels;

public sealed class ExternalSliderViewModel : ObservableObject
{
    private readonly Action<string, int> _onUserChanged;
    private readonly Action<string> _onSetPrimary;
    private string _gdiDeviceName;
    private string _name;
    private int _brightness;
    private bool _canSwitchPrimary;
    private bool _isPrimary;
    private bool _suppressCallback;

    public string Id { get; }

    public string GdiDeviceName => _gdiDeviceName;

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public bool IsPrimary => _isPrimary;
    public bool ShowPrimaryBadge => _canSwitchPrimary && _isPrimary;
    public bool ShowSetPrimaryButton => _canSwitchPrimary && !_isPrimary;
    public ICommand SetPrimaryCommand { get; }

    public int Brightness
    {
        get => _brightness;
        set
        {
            var clamped = BrightnessNormalizer.ClampPercent(value);
            if (SetProperty(ref _brightness, clamped))
            {
                OnPropertyChanged(nameof(BrightnessText));
                if (!_suppressCallback)
                {
                    _onUserChanged(Id, clamped);
                }
            }
        }
    }

    public string BrightnessText => $"{_brightness}%";

    public ExternalSliderViewModel(
        string id,
        string gdiDeviceName,
        string name,
        int initialBrightness,
        Action<string, int> onUserChanged,
        Action<string> onSetPrimary)
    {
        Id = id;
        _gdiDeviceName = gdiDeviceName;
        _name = name;
        _brightness = BrightnessNormalizer.ClampPercent(initialBrightness);
        _onUserChanged = onUserChanged;
        _onSetPrimary = onSetPrimary;
        SetPrimaryCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrWhiteSpace(_gdiDeviceName))
            {
                _onSetPrimary(_gdiDeviceName);
            }
        });
    }

    internal void SetFromHardware(string gdiDeviceName, string name, int brightness)
    {
        _suppressCallback = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(gdiDeviceName))
            {
                _gdiDeviceName = gdiDeviceName;
            }

            Name = name;
            Brightness = brightness;
        }
        finally
        {
            _suppressCallback = false;
        }
    }

    internal void UpdatePrimaryState(string gdiDeviceName, bool canSwitchPrimary, bool isPrimary)
    {
        if (!string.IsNullOrWhiteSpace(gdiDeviceName))
        {
            _gdiDeviceName = gdiDeviceName;
        }

        bool changed = false;
        if (_canSwitchPrimary != canSwitchPrimary)
        {
            _canSwitchPrimary = canSwitchPrimary;
            changed = true;
        }

        if (_isPrimary != isPrimary)
        {
            _isPrimary = isPrimary;
            OnPropertyChanged(nameof(IsPrimary));
            changed = true;
        }

        if (changed)
        {
            OnPropertyChanged(nameof(ShowPrimaryBadge));
            OnPropertyChanged(nameof(ShowSetPrimaryButton));
        }
    }

    internal void ApplyTargetBrightness(int brightness)
    {
        var clamped = BrightnessNormalizer.ClampPercent(brightness);
        if (_brightness == clamped)
        {
            _onUserChanged(Id, clamped);
        }
        else
        {
            Brightness = clamped;
        }
    }
}

public sealed class PresetItemViewModel : ObservableObject
{
    private readonly Action<int, string> _onNameChanged;
    private string _name;
    private int _externalBrightness;
    private int _internalBrightness;

    public int Index { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                _onNameChanged(Index, value);
            }
        }
    }

    public int ExternalBrightness
    {
        get => _externalBrightness;
        internal set
        {
            if (SetProperty(ref _externalBrightness, value))
            {
                OnPropertyChanged(nameof(SummaryText));
            }
        }
    }

    public int InternalBrightness
    {
        get => _internalBrightness;
        internal set
        {
            if (SetProperty(ref _internalBrightness, value))
            {
                OnPropertyChanged(nameof(SummaryText));
            }
        }
    }

    public string SummaryText => $"外接 {_externalBrightness}% · 内置 {_internalBrightness}%";

    public ICommand ApplyCommand { get; }
    public ICommand SaveCurrentToPresetCommand { get; }

    public PresetItemViewModel(
        int index,
        BrightnessPreset preset,
        Action<int> onApply,
        Action<int> onSaveCurrent,
        Action<int, string> onNameChanged)
    {
        Index = index;
        _name = preset.Name;
        _externalBrightness = preset.ExternalBrightness;
        _internalBrightness = preset.InternalBrightness;
        _onNameChanged = onNameChanged;
        ApplyCommand = new RelayCommand(() => onApply(Index));
        SaveCurrentToPresetCommand = new RelayCommand(() => onSaveCurrent(Index));
    }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly DisplayTopologyService _topologyService;
    private readonly BrightnessCoordinator _brightnessCoordinator;
    private readonly ConfigService _configService;
    private readonly StartupService _startupService;
    private readonly IHotkeyService _hotkeyService;
    private readonly Action<Action> _uiMarshaller;

    private AppConfig _config;
    private DisplayTopologyMode _currentMode = DisplayTopologyMode.Extend;
    private IReadOnlyList<ActiveScreenTarget> _activeScreens = [];
    private string? _lastKnownExternalName;
    private bool _isMoreModesExpanded;
    private bool _isSettingsOpen;
    private bool _isProbingExternal;
    private int _internalBrightness = 80;
    private bool _isInternalAvailable = true;
    private bool _runAtStartup;
    private bool _suppressHardwareWrite;
    private bool _suppressStartupWrite;

    public event Action? StateSummaryChanged;
    public event Action? PrimaryDisplaySwitched;

    public ObservableCollection<ExternalSliderViewModel> ExternalMonitors { get; } = [];
    public ObservableCollection<PresetItemViewModel> Presets { get; } = [];
    public IReadOnlyList<ActiveScreenTarget> ActiveScreens => _activeScreens;

    public DisplayTopologyMode CurrentMode
    {
        get => _currentMode;
        private set
        {
            if (SetProperty(ref _currentMode, value))
            {
                OnPropertyChanged(nameof(IsExtendSwitchOn));
                OnPropertyChanged(nameof(HeroSubtitle));
                OnPropertyChanged(nameof(IsModeInternal));
                OnPropertyChanged(nameof(IsModeExtend));
                OnPropertyChanged(nameof(IsModeExternal));
                OnPropertyChanged(nameof(IsModeClone));
                NotifyPrimaryPropertiesChanged();
                StateSummaryChanged?.Invoke();
            }
        }
    }

    public bool IsExtendSwitchOn => _topologyService.IsExtendSwitchOn(_currentMode);
    public string HeroTitle => !string.IsNullOrWhiteSpace(_lastKnownExternalName)
        ? $"扩展到 {_lastKnownExternalName}"
        : "扩展到外接显示器";
    public string HeroSubtitle => _topologyService.GetHeroSubtitle(_currentMode);

    public bool IsModeInternal => _currentMode == DisplayTopologyMode.Internal;
    public bool IsModeExtend => _currentMode == DisplayTopologyMode.Extend;
    public bool IsModeExternal => _currentMode == DisplayTopologyMode.External;
    public bool IsModeClone => _currentMode == DisplayTopologyMode.Clone;

    public bool IsMoreModesExpanded
    {
        get => _isMoreModesExpanded;
        set => SetProperty(ref _isMoreModesExpanded, value);
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetProperty(ref _isSettingsOpen, value);
    }

    public bool HasActiveExternalMonitor => ExternalMonitors.Count > 0;
    public bool ShowExternalPlaceholder => ExternalMonitors.Count == 0;

    private ActiveScreenTarget? PrimaryInternalTarget => _activeScreens.FirstOrDefault(s => s.IsInternal);
    private ActiveScreenTarget? FallbackExternalTarget => _activeScreens.FirstOrDefault(s => !s.IsInternal);

    public bool ShowPrimaryControls => _currentMode == DisplayTopologyMode.Extend && _activeScreens.Count >= 2;

    public bool IsInternalPrimary => PrimaryInternalTarget?.IsPrimary ?? false;
    public bool ShowInternalPrimaryBadge => ShowPrimaryControls && PrimaryInternalTarget is { IsPrimary: true };
    public bool ShowSetInternalPrimaryButton => ShowPrimaryControls && PrimaryInternalTarget is { IsPrimary: false };

    public string ExternalPlaceholderTitle =>
        _currentMode == DisplayTopologyMode.Extend && FallbackExternalTarget is { } ext
            ? ext.FriendlyName
            : "外接显示器";

    public string ExternalStatusHint =>
        _isProbingExternal
            ? "正在连接外接显示器..."
            : (_currentMode == DisplayTopologyMode.Extend && FallbackExternalTarget is not null
                ? "不支持软件调光"
                : "当前未启用外接屏");

    public bool ShowPlaceholderPrimaryBadge => ShowPrimaryControls && ShowExternalPlaceholder && FallbackExternalTarget is { IsPrimary: true };
    public bool ShowPlaceholderSetPrimaryButton => ShowPrimaryControls && ShowExternalPlaceholder && FallbackExternalTarget is { IsPrimary: false };

    public int InternalBrightness
    {
        get => _internalBrightness;
        set
        {
            var clamped = BrightnessNormalizer.ClampPercent(value);
            if (SetProperty(ref _internalBrightness, clamped))
            {
                OnPropertyChanged(nameof(InternalStatusText));
                if (!_suppressHardwareWrite && _isInternalAvailable)
                {
                    _brightnessCoordinator.SetInternalBrightness(clamped);
                    StateSummaryChanged?.Invoke();
                }
            }
        }
    }

    public bool IsInternalAvailable
    {
        get => _isInternalAvailable;
        private set
        {
            if (SetProperty(ref _isInternalAvailable, value))
            {
                OnPropertyChanged(nameof(InternalStatusText));
            }
        }
    }

    public string InternalStatusText => _isInternalAvailable ? $"{_internalBrightness}%" : "当前未启用";

    public int StepPercent
    {
        get => _config.StepPercent;
        set
        {
            int sanitized = value is 2 or 5 or 10 ? value : 5;
            if (_config.StepPercent != sanitized)
            {
                _config.StepPercent = sanitized;
                _configService.Save(_config);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStep2));
                OnPropertyChanged(nameof(IsStep5));
                OnPropertyChanged(nameof(IsStep10));
            }
        }
    }

    public bool IsStep2 => StepPercent == 2;
    public bool IsStep5 => StepPercent == 5;
    public bool IsStep10 => StepPercent == 10;

    public bool RunAtStartup
    {
        get => _runAtStartup;
        set
        {
            if (SetProperty(ref _runAtStartup, value) && !_suppressStartupWrite)
            {
                _startupService.SetEnabled(value);
                StateSummaryChanged?.Invoke();
            }
        }
    }

    public HotkeyBinding ToggleExtendHotkey => _config.ToggleExtendHotkey;
    public HotkeyBinding TogglePrimaryHotkey => _config.TogglePrimaryHotkey;
    public HotkeyBinding ExternalUpHotkey => _config.ExternalUpHotkey;
    public HotkeyBinding ExternalDownHotkey => _config.ExternalDownHotkey;
    public HotkeyBinding InternalUpHotkey => _config.InternalUpHotkey;
    public HotkeyBinding InternalDownHotkey => _config.InternalDownHotkey;

    public bool HasToggleExtendConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.ToggleExtend);
    public bool HasTogglePrimaryConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.TogglePrimaryDisplay);
    public bool HasExternalUpConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.ExternalBrightnessUp);
    public bool HasExternalDownConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.ExternalBrightnessDown);
    public bool HasInternalUpConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.InternalBrightnessUp);
    public bool HasInternalDownConflict => _hotkeyService.ConflictedActions.Contains(HotkeyAction.InternalBrightnessDown);

    public ICommand ToggleExtendCommand { get; }
    public ICommand ToggleMoreModesCommand { get; }
    public ICommand SelectInternalModeCommand { get; }
    public ICommand SelectExtendModeCommand { get; }
    public ICommand SelectExternalModeCommand { get; }
    public ICommand SelectCloneModeCommand { get; }
    public ICommand SetInternalPrimaryCommand { get; }
    public ICommand SetPlaceholderPrimaryCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand CloseSettingsCommand { get; }
    public ICommand SetStep2Command { get; }
    public ICommand SetStep5Command { get; }
    public ICommand SetStep10Command { get; }
    public ICommand ExitApplicationCommand { get; }

    public MainViewModel(
        DisplayTopologyService topologyService,
        BrightnessCoordinator brightnessCoordinator,
        ConfigService configService,
        StartupService startupService,
        IHotkeyService hotkeyService,
        Action<Action>? uiMarshaller = null,
        Action? exitAction = null)
    {
        _topologyService = topologyService;
        _brightnessCoordinator = brightnessCoordinator;
        _configService = configService;
        _startupService = startupService;
        _hotkeyService = hotkeyService;
        _uiMarshaller = uiMarshaller ?? DefaultMarshalToUi;

        _config = _configService.Load();
        _hotkeyService.ApplyBindings(_config);
        SyncStartupStateFromRegistry();

        for (int i = 0; i < _config.Presets.Count; i++)
        {
            Presets.Add(new PresetItemViewModel(i, _config.Presets[i], ApplyPreset, SaveCurrentToPreset, RenamePreset));
        }

        _brightnessCoordinator.StateChanged += snapshot => _uiMarshaller(() => ApplyBrightnessSnapshot(snapshot));

        ToggleExtendCommand = new RelayCommand(ExecuteToggleExtend);
        ToggleMoreModesCommand = new RelayCommand(() => IsMoreModesExpanded = !IsMoreModesExpanded);
        SelectInternalModeCommand = new RelayCommand(() => ApplyMode(DisplayTopologyMode.Internal));
        SelectExtendModeCommand = new RelayCommand(() => ApplyMode(DisplayTopologyMode.Extend));
        SelectExternalModeCommand = new RelayCommand(() => ApplyMode(DisplayTopologyMode.External));
        SelectCloneModeCommand = new RelayCommand(() => ApplyMode(DisplayTopologyMode.Clone));
        SetInternalPrimaryCommand = new RelayCommand(() =>
        {
            if (PrimaryInternalTarget is { } internalTarget)
            {
                ExecuteSetPrimary(internalTarget.GdiDeviceName);
            }
        });
        SetPlaceholderPrimaryCommand = new RelayCommand(() =>
        {
            if (FallbackExternalTarget is { } extTarget)
            {
                ExecuteSetPrimary(extTarget.GdiDeviceName);
            }
        });
        OpenSettingsCommand = new RelayCommand(() =>
        {
            SyncStartupStateFromRegistry();
            IsSettingsOpen = true;
        });
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        SetStep2Command = new RelayCommand(() => StepPercent = 2);
        SetStep5Command = new RelayCommand(() => StepPercent = 5);
        SetStep10Command = new RelayCommand(() => StepPercent = 10);
        ExitApplicationCommand = new RelayCommand(() => exitAction?.Invoke());
    }

    public async Task RefreshFromSystemAsync()
    {
        SyncStartupStateFromRegistry();
        var mode = _topologyService.GetCurrentMode();
        var screens = _topologyService.GetActiveScreenTargets();
        _uiMarshaller(() =>
        {
            _activeScreens = screens;
            CurrentMode = mode;
            UpdateKnownExternalNameFromScreens(screens);
            NotifyPrimaryPropertiesChanged();
        });
        await _brightnessCoordinator.RefreshAsync(mode);
    }

    public void ExecuteToggleExtend()
    {
        var next = _topologyService.ToggleExtendInternal();
        _activeScreens = _topologyService.GetActiveScreenTargets();
        CurrentMode = next;
        UpdateKnownExternalNameFromScreens(_activeScreens);
        NotifyPrimaryPropertiesChanged();
        _ = _brightnessCoordinator.RefreshAsync(next);
    }

    public void ApplyMode(DisplayTopologyMode mode)
    {
        _topologyService.SetMode(mode);
        var actual = _topologyService.GetCurrentMode();
        _activeScreens = _topologyService.GetActiveScreenTargets();
        CurrentMode = actual;
        UpdateKnownExternalNameFromScreens(_activeScreens);
        NotifyPrimaryPropertiesChanged();
        _ = _brightnessCoordinator.RefreshAsync(actual);
    }

    public void ExecuteSetPrimary(string gdiDeviceName)
    {
        bool switched = _topologyService.SetPrimaryScreen(gdiDeviceName);
        var mode = _topologyService.GetCurrentMode();
        var screens = _topologyService.GetActiveScreenTargets();
        _uiMarshaller(() =>
        {
            _activeScreens = screens;
            CurrentMode = mode;
            NotifyPrimaryPropertiesChanged();
            if (switched)
            {
                PrimaryDisplaySwitched?.Invoke();
                StateSummaryChanged?.Invoke();
            }
        });
    }

    public void ExecuteCyclePrimary()
    {
        bool switched = _topologyService.CyclePrimaryScreen();
        var mode = _topologyService.GetCurrentMode();
        var screens = _topologyService.GetActiveScreenTargets();
        _uiMarshaller(() =>
        {
            _activeScreens = screens;
            CurrentMode = mode;
            NotifyPrimaryPropertiesChanged();
            if (switched)
            {
                PrimaryDisplaySwitched?.Invoke();
                StateSummaryChanged?.Invoke();
            }
        });
    }

    public void SetHotkeyRecordingActive(bool active)
    {
        if (active)
        {
            _hotkeyService.Suspend();
        }
        else
        {
            _hotkeyService.Resume();
        }
    }

    public void AdjustExternalBySteps(int steps)
    {
        if (steps == 0 || ExternalMonitors.Count == 0)
        {
            return;
        }

        int delta = steps * StepPercent;
        foreach (var ext in ExternalMonitors)
        {
            ext.Brightness = BrightnessNormalizer.ClampPercent(ext.Brightness + delta);
        }
    }

    public void AdjustInternalBySteps(int steps)
    {
        if (steps == 0 || !_isInternalAvailable)
        {
            return;
        }

        InternalBrightness = BrightnessNormalizer.ClampPercent(_internalBrightness + steps * StepPercent);
    }

    public void UpdateHotkey(HotkeyAction action, HotkeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        switch (action)
        {
            case HotkeyAction.ToggleExtend:
                _config.ToggleExtendHotkey = binding;
                break;
            case HotkeyAction.TogglePrimaryDisplay:
                _config.TogglePrimaryHotkey = binding;
                break;
            case HotkeyAction.ExternalBrightnessUp:
                _config.ExternalUpHotkey = binding;
                break;
            case HotkeyAction.ExternalBrightnessDown:
                _config.ExternalDownHotkey = binding;
                break;
            case HotkeyAction.InternalBrightnessUp:
                _config.InternalUpHotkey = binding;
                break;
            case HotkeyAction.InternalBrightnessDown:
                _config.InternalDownHotkey = binding;
                break;
        }

        _configService.Save(_config);
        _hotkeyService.ApplyBindings(_config);

        OnPropertyChanged(nameof(ToggleExtendHotkey));
        OnPropertyChanged(nameof(TogglePrimaryHotkey));
        OnPropertyChanged(nameof(ExternalUpHotkey));
        OnPropertyChanged(nameof(ExternalDownHotkey));
        OnPropertyChanged(nameof(InternalUpHotkey));
        OnPropertyChanged(nameof(InternalDownHotkey));
        OnPropertyChanged(nameof(HasToggleExtendConflict));
        OnPropertyChanged(nameof(HasTogglePrimaryConflict));
        OnPropertyChanged(nameof(HasExternalUpConflict));
        OnPropertyChanged(nameof(HasExternalDownConflict));
        OnPropertyChanged(nameof(HasInternalUpConflict));
        OnPropertyChanged(nameof(HasInternalDownConflict));
    }

    public string BuildTrayTooltip()
    {
        var modeName = DisplayTopologyService.GetModeDisplayName(_currentMode);
        if (ExternalMonitors.Count > 0)
        {
            var ext = ExternalMonitors[0];
            return _isInternalAvailable
                ? $"DisplayControl · {modeName} ({ext.Name} {ext.Brightness}% | 内置 {_internalBrightness}%)"
                : $"DisplayControl · {modeName} ({ext.Name} {ext.Brightness}%)";
        }

        return _isInternalAvailable
            ? $"DisplayControl · {modeName} (内置 {_internalBrightness}%)"
            : $"DisplayControl · {modeName}";
    }

    private void ApplyPreset(int index)
    {
        if (index < 0 || index >= _config.Presets.Count)
        {
            return;
        }

        var preset = _config.Presets[index];
        foreach (var ext in ExternalMonitors)
        {
            ext.ApplyTargetBrightness(preset.ExternalBrightness);
        }

        if (_isInternalAvailable)
        {
            var clampedInt = BrightnessNormalizer.ClampPercent(preset.InternalBrightness);
            if (_internalBrightness == clampedInt)
            {
                _brightnessCoordinator.SetInternalBrightness(clampedInt);
                StateSummaryChanged?.Invoke();
            }
            else
            {
                InternalBrightness = clampedInt;
            }
        }
    }

    private void SaveCurrentToPreset(int index)
    {
        if (index < 0 || index >= _config.Presets.Count)
        {
            return;
        }

        var preset = _config.Presets[index];
        if (ExternalMonitors.Count > 0)
        {
            preset.ExternalBrightness = ExternalMonitors[0].Brightness;
        }

        if (_isInternalAvailable)
        {
            preset.InternalBrightness = _internalBrightness;
        }

        _configService.Save(_config);
        Presets[index].ExternalBrightness = preset.ExternalBrightness;
        Presets[index].InternalBrightness = preset.InternalBrightness;
    }

    private void RenamePreset(int index, string newName)
    {
        if (index < 0 || index >= _config.Presets.Count || string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        _config.Presets[index].Name = newName.Trim();
        _configService.Save(_config);
    }

    private void ApplyBrightnessSnapshot(BrightnessSnapshot snapshot)
    {
        _suppressHardwareWrite = true;
        try
        {
            _isProbingExternal = snapshot.IsProbingExternal;

            if (snapshot.InternalPercent is { } internalPct)
            {
                IsInternalAvailable = true;
                InternalBrightness = internalPct;
            }
            else
            {
                IsInternalAvailable = false;
            }

            if (snapshot.ExternalMonitors.Count > 0)
            {
                var firstFriendly = snapshot.ExternalMonitors[0].FriendlyName;
                if (!string.IsNullOrWhiteSpace(firstFriendly) && firstFriendly != "外接显示器")
                {
                    _lastKnownExternalName = firstFriendly;
                    OnPropertyChanged(nameof(HeroTitle));
                }
            }

            bool structureMatches = ExternalMonitors.Count == snapshot.ExternalMonitors.Count
                && ExternalMonitors.Zip(snapshot.ExternalMonitors).All(pair => pair.First.Id == pair.Second.Id);

            if (structureMatches)
            {
                for (int i = 0; i < snapshot.ExternalMonitors.Count; i++)
                {
                    var src = snapshot.ExternalMonitors[i];
                    ExternalMonitors[i].SetFromHardware(src.GdiDeviceName, src.FriendlyName, src.CurrentPercent);
                }
            }
            else
            {
                ExternalMonitors.Clear();
                foreach (var src in snapshot.ExternalMonitors)
                {
                    ExternalMonitors.Add(new ExternalSliderViewModel(
                        src.Id,
                        src.GdiDeviceName,
                        src.FriendlyName,
                        src.CurrentPercent,
                        (id, pct) =>
                        {
                            _brightnessCoordinator.SetExternalBrightness(id, pct);
                            StateSummaryChanged?.Invoke();
                        },
                        ExecuteSetPrimary));
                }
            }

            OnPropertyChanged(nameof(HasActiveExternalMonitor));
            OnPropertyChanged(nameof(ShowExternalPlaceholder));
            NotifyPrimaryPropertiesChanged();
            StateSummaryChanged?.Invoke();
        }
        finally
        {
            _suppressHardwareWrite = false;
        }
    }

    private void UpdateKnownExternalNameFromScreens(IReadOnlyList<ActiveScreenTarget> screens)
    {
        var ext = screens.FirstOrDefault(s => !s.IsInternal && !string.IsNullOrWhiteSpace(s.FriendlyName) && s.FriendlyName != "外接显示器");
        if (ext is not null && _lastKnownExternalName != ext.FriendlyName)
        {
            _lastKnownExternalName = ext.FriendlyName;
            OnPropertyChanged(nameof(HeroTitle));
        }
    }

    private void NotifyPrimaryPropertiesChanged()
    {
        bool canSwitch = ShowPrimaryControls;
        var externalScreens = _activeScreens.Where(s => !s.IsInternal).ToList();

        for (int i = 0; i < ExternalMonitors.Count; i++)
        {
            var item = ExternalMonitors[i];
            var matched = !string.IsNullOrWhiteSpace(item.GdiDeviceName)
                ? externalScreens.FirstOrDefault(s => string.Equals(s.GdiDeviceName, item.GdiDeviceName, StringComparison.OrdinalIgnoreCase))
                : (i < externalScreens.Count ? externalScreens[i] : null);

            item.UpdatePrimaryState(
                matched?.GdiDeviceName ?? item.GdiDeviceName,
                canSwitch && matched is not null,
                matched?.IsPrimary ?? false);
        }

        OnPropertyChanged(nameof(ActiveScreens));
        OnPropertyChanged(nameof(ShowPrimaryControls));
        OnPropertyChanged(nameof(IsInternalPrimary));
        OnPropertyChanged(nameof(ShowInternalPrimaryBadge));
        OnPropertyChanged(nameof(ShowSetInternalPrimaryButton));
        OnPropertyChanged(nameof(ExternalPlaceholderTitle));
        OnPropertyChanged(nameof(ExternalStatusHint));
        OnPropertyChanged(nameof(ShowPlaceholderPrimaryBadge));
        OnPropertyChanged(nameof(ShowPlaceholderSetPrimaryButton));
    }

    private void SyncStartupStateFromRegistry()
    {
        _suppressStartupWrite = true;
        try
        {
            RunAtStartup = _startupService.IsEnabled();
        }
        finally
        {
            _suppressStartupWrite = false;
        }
    }

    private static void DefaultMarshalToUi(Action action)
    {
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }
}
