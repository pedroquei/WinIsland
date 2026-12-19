using System.Net.NetworkInformation;
using Microsoft.UI.Dispatching;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.System.Power;
using WinIsland.Interop;
using WinIsland.Models;

namespace WinIsland.Services;

/// <summary>
/// Event-driven listener for Windows system events: power/charger, energy saver,
/// low battery, internet connectivity, default audio output, and Bluetooth status/devices.
/// </summary>
internal sealed class SystemEventsService : IDisposable
{
    private const string BtIsConnectedProperty = "System.Devices.Aep.IsConnected";
    private const string AudioRenderSelector =
        "System.Devices.InterfaceClassGuid:=\"{E6327CAD-DCEC-4949-AE8A-991E976A79D2}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _networkDebounceTimer;
    private readonly DispatcherQueueTimer _audioPollTimer;
    private readonly SettingsService _settings;

    private PowerSupplyStatus _lastPowerSupply;
    private EnergySaverStatus _lastEnergySaver;
    private bool _hasBattery;
    private bool _lowBatteryNotified;

    private bool _lastInternetOnline;
    private string _lastAudioDeviceId = string.Empty;
    private bool _audioCheckInFlight;
    private DeviceWatcher? _audioWatcher;

    private DeviceWatcher? _btClassicWatcher;
    private DeviceWatcher? _btBleWatcher;
    private bool _btClassicEnumerated;
    private bool _btBleEnumerated;
    private readonly Dictionary<string, bool> _btConnectedStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _btDeviceNames = new(StringComparer.OrdinalIgnoreCase);

    private Radio? _btRadio;
    private RadioState _lastBtRadioState = RadioState.Unknown;

    private int _demoIndex;
    private bool _initialized;
    private bool _disposed;

    public event Action<SystemEventAlert>? EventTriggered;

    public SystemEventsService(DispatcherQueue dispatcherQueue, SettingsService settings)
    {
        _dispatcherQueue = dispatcherQueue;
        _settings = settings;

        _networkDebounceTimer = dispatcherQueue.CreateTimer();
        _networkDebounceTimer.Interval = TimeSpan.FromMilliseconds(500);
        _networkDebounceTimer.IsRepeating = false;
        _networkDebounceTimer.Tick += (_, _) => EvaluateNetworkTransition();

        _audioPollTimer = dispatcherQueue.CreateTimer();
        _audioPollTimer.Interval = TimeSpan.FromSeconds(2);
        _audioPollTimer.IsRepeating = true;
        _audioPollTimer.Tick += (_, _) => _ = EvaluateAudioDeviceChangeAsync();
    }

    public void Initialize()
    {
        if (_initialized || _disposed)
        {
            return;
        }
        _initialized = true;

        try
        {
            _hasBattery = PowerManager.BatteryStatus != BatteryStatus.NotPresent;
            _lastPowerSupply = PowerManager.PowerSupplyStatus;
            _lastEnergySaver = PowerManager.EnergySaverStatus;
            _lowBatteryNotified = _hasBattery && PowerManager.RemainingChargePercent <= 20;

            PowerManager.PowerSupplyStatusChanged += OnPowerSupplyStatusChanged;
            PowerManager.EnergySaverStatusChanged += OnEnergySaverStatusChanged;
            PowerManager.RemainingChargePercentChanged += OnRemainingChargePercentChanged;
        }
        catch
        {
        }

        try
        {
            _lastInternetOnline = IsInternetOnline(out _, out _);
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        }
        catch
        {
        }

        InitializeAudioMonitoring();
        InitializeBluetoothMonitoring();
    }

    public void EmitDemoEvent()
    {
        int current = _demoIndex;
        _demoIndex = (_demoIndex + 1) % 7;

        int batteryPct = 85;
        try
        {
            if (PowerManager.BatteryStatus != BatteryStatus.NotPresent)
            {
                batteryPct = Math.Clamp(PowerManager.RemainingChargePercent, 1, 100);
            }
        }
        catch
        {
        }

        SystemEventAlert demo = current switch
        {
            0 => new SystemEventAlert(
                SystemEventKind.ChargerConnected,
                "Carregador conectado",
                $"{batteryPct}% · Carregando bateria",
                "\uE2DE",
                "#34D399",
                BatteryPercent: batteryPct,
                BadgeText: $"{batteryPct}%",
                ReplaceCurrent: true),

            1 => new SystemEventAlert(
                SystemEventKind.ChargerDisconnected,
                "Carregador desconectado",
                $"{batteryPct}% · Na bateria",
                "\uE2DE",
                "#F59E0B",
                BatteryPercent: batteryPct,
                BadgeText: $"{batteryPct}%",
                ReplaceCurrent: true),

            2 => new SystemEventAlert(
                SystemEventKind.InternetConnected,
                "Internet conectada",
                "Rede Wi-Fi ativa · Online",
                "\uE4EA",
                "#38BDF8",
                BadgeText: "Online",
                ReplaceCurrent: true),

            3 => new SystemEventAlert(
                SystemEventKind.EnergySaverOn,
                "Economia de energia",
                "Modo econômico ativado",
                "\uE2DA",
                "#F59E0B",
                BatteryPercent: batteryPct,
                BadgeText: "Ativo",
                ReplaceCurrent: true),

            4 => new SystemEventAlert(
                SystemEventKind.LowBattery,
                "Bateria baixa",
                "Restam apenas 18% de carga",
                "\uE0C8",
                "#EF4444",
                BatteryPercent: 18,
                BadgeText: "18%",
                ReplaceCurrent: true),

            5 => new SystemEventAlert(
                SystemEventKind.BluetoothConnected,
                "Bluetooth conectado",
                "Fones TWS · Conectado",
                "\uE0DC",
                "#60A5FA",
                BadgeText: "BT",
                ReplaceCurrent: true),

            _ => new SystemEventAlert(
                SystemEventKind.AudioDeviceChanged,
                "Saída de áudio alterada",
                "Fones de ouvido conectados",
                "\uE2A6",
                "#A78BFA",
                BadgeText: "Áudio",
                ReplaceCurrent: true)
        };

        EventTriggered?.Invoke(demo);
    }

    private void OnPowerSupplyStatusChanged(object? sender, object e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _hasBattery = PowerManager.BatteryStatus != BatteryStatus.NotPresent;
                var next = PowerManager.PowerSupplyStatus;
                if (next == _lastPowerSupply)
                {
                    return;
                }

                _lastPowerSupply = next;
                if (!_hasBattery)
                {
                    return;
                }

                int pct = Math.Clamp(PowerManager.RemainingChargePercent, 0, 100);
                if (next == PowerSupplyStatus.NotPresent)
                {
                    if (_settings.Current.EventPowerCharger)
                    {
                        Emit(new SystemEventAlert(
                            SystemEventKind.ChargerDisconnected,
                            "Carregador desconectado",
                            $"{pct}% · Na bateria",
                            "\uE2DE",
                            "#F59E0B",
                            BatteryPercent: pct,
                            BadgeText: $"{pct}%"));
                    }

                    TryEmitLowBatteryAlert(pct, charging: false);
                }
                else
                {
                    _lowBatteryNotified = false;
                    if (_settings.Current.EventPowerCharger)
                    {
                        Emit(new SystemEventAlert(
                            SystemEventKind.ChargerConnected,
                            "Carregador conectado",
                            pct >= 99 ? "100% · Bateria carregada" : $"{pct}% · Carregando",
                            "\uE2DE",
                            "#34D399",
                            BatteryPercent: pct,
                            BadgeText: $"{pct}%"));
                    }
                }
            }
            catch
            {
            }
        });
    }

    private void OnEnergySaverStatusChanged(object? sender, object e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var prev = _lastEnergySaver;
                var next = PowerManager.EnergySaverStatus;
                if (next == prev)
                {
                    return;
                }

                _lastEnergySaver = next;
                if (!_settings.Current.EventEnergySaver)
                {
                    return;
                }

                int? pct = _hasBattery ? Math.Clamp(PowerManager.RemainingChargePercent, 0, 100) : null;
                if (next == EnergySaverStatus.On)
                {
                    Emit(new SystemEventAlert(
                        SystemEventKind.EnergySaverOn,
                        "Economia de energia",
                        "Modo econômico ativado",
                        "\uE2DA",
                        "#F59E0B",
                        BatteryPercent: pct,
                        BadgeText: "Ativo"));
                }
                else if (prev == EnergySaverStatus.On && next == EnergySaverStatus.Off)
                {
                    Emit(new SystemEventAlert(
                        SystemEventKind.EnergySaverOff,
                        "Economia de energia",
                        "Modo econômico desativado",
                        "\uE2DA",
                        "#38BDF8",
                        BatteryPercent: pct,
                        BadgeText: "Normal"));
                }
            }
            catch
            {
            }
        });
    }

    private void OnRemainingChargePercentChanged(object? sender, object e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed || !_hasBattery)
            {
                return;
            }

            try
            {
                int pct = Math.Clamp(PowerManager.RemainingChargePercent, 0, 100);
                bool charging = PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent;
                TryEmitLowBatteryAlert(pct, charging);
            }
            catch
            {
            }
        });
    }

    private void TryEmitLowBatteryAlert(int pct, bool charging)
    {
        if (pct > 25 || charging)
        {
            _lowBatteryNotified = false;
            return;
        }

        if (pct <= 20 && !_lowBatteryNotified)
        {
            _lowBatteryNotified = true;
            if (_settings.Current.EventLowBattery)
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.LowBattery,
                    "Bateria baixa",
                    $"Restam apenas {pct}% de carga",
                    "\uE0C8",
                    "#EF4444",
                    BatteryPercent: pct,
                    BadgeText: $"{pct}%"));
            }
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        ScheduleNetworkEvaluation();
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        ScheduleNetworkEvaluation();
    }

    private void ScheduleNetworkEvaluation()
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            _networkDebounceTimer.Stop();
            _networkDebounceTimer.Start();
        });
    }

    private void EvaluateNetworkTransition()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            bool isOnline = IsInternetOnline(out string profileName, out bool isWifi);
            if (isOnline == _lastInternetOnline)
            {
                return;
            }

            _lastInternetOnline = isOnline;
            if (!_settings.Current.EventInternetStatus)
            {
                return;
            }

            if (isOnline)
            {
                string subtitle = string.IsNullOrWhiteSpace(profileName)
                    ? "Conexão restabelecida"
                    : $"{profileName} · Online";
                Emit(new SystemEventAlert(
                    SystemEventKind.InternetConnected,
                    "Internet conectada",
                    subtitle,
                    isWifi ? "\uE4EA" : "\uE288",
                    "#34D399",
                    BadgeText: "Online"));
            }
            else
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.InternetDisconnected,
                    "Sem conexão",
                    "Você está sem acesso à internet",
                    "\uE4F2",
                    "#EF4444",
                    BadgeText: "Offline"));
            }
        }
        catch
        {
        }
    }

    private static bool IsInternetOnline(out string profileName, out bool isWifi)
    {
        profileName = string.Empty;
        isWifi = true;

        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            return false;
        }

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var props = ni.GetIPProperties();
                if (props.GatewayAddresses.Count == 0)
                {
                    continue;
                }

                profileName = ni.Name?.Trim() ?? string.Empty;
                isWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                return true;
            }
            catch
            {
            }
        }

        return false;
    }

    private void InitializeAudioMonitoring()
    {
        try
        {
            _lastAudioDeviceId = AudioDeviceHelper.GetDefaultRenderDeviceId();
            _audioWatcher = DeviceInformation.CreateWatcher(AudioRenderSelector);
            _audioWatcher.Added += (_, _) => _dispatcherQueue.TryEnqueue(() => _ = EvaluateAudioDeviceChangeAsync());
            _audioWatcher.Removed += (_, _) => _dispatcherQueue.TryEnqueue(() => _ = EvaluateAudioDeviceChangeAsync());
            _audioWatcher.Updated += (_, _) => _dispatcherQueue.TryEnqueue(() => _ = EvaluateAudioDeviceChangeAsync());
            _audioWatcher.Start();
            _audioPollTimer.Start();
        }
        catch
        {
        }
    }

    private async Task EvaluateAudioDeviceChangeAsync()
    {
        if (_disposed || _audioCheckInFlight)
        {
            return;
        }

        _audioCheckInFlight = true;
        try
        {
            string currentId = AudioDeviceHelper.GetDefaultRenderDeviceId();
            if (string.IsNullOrWhiteSpace(currentId) ||
                string.Equals(currentId, _lastAudioDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _lastAudioDeviceId = currentId;
            if (!_settings.Current.EventAudioDevice)
            {
                return;
            }

            string deviceName = "Dispositivo de áudio";
            try
            {
                var devices = await DeviceInformation.FindAllAsync(AudioRenderSelector);
                foreach (var info in devices)
                {
                    if (!string.IsNullOrWhiteSpace(info.Id) &&
                        info.Id.Contains(currentId, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(info.Name))
                    {
                        deviceName = info.Name.Trim();
                        break;
                    }
                }
            }
            catch
            {
            }

            bool isHeadphoneLike =
                deviceName.Contains("head", StringComparison.OrdinalIgnoreCase) ||
                deviceName.Contains("fone", StringComparison.OrdinalIgnoreCase) ||
                deviceName.Contains("buds", StringComparison.OrdinalIgnoreCase) ||
                deviceName.Contains("pod", StringComparison.OrdinalIgnoreCase) ||
                deviceName.Contains("bluetooth", StringComparison.OrdinalIgnoreCase);

            Emit(new SystemEventAlert(
                SystemEventKind.AudioDeviceChanged,
                "Saída de áudio",
                deviceName,
                isHeadphoneLike ? "\uE2A6" : "\uE44A",
                "#38BDF8",
                BadgeText: "Áudio"));
        }
        catch
        {
        }
        finally
        {
            _audioCheckInFlight = false;
        }
    }

    private void InitializeBluetoothMonitoring()
    {
        try
        {
            string[] requestedProps = [BtIsConnectedProperty];
            _btClassicWatcher = DeviceInformation.CreateWatcher(
                BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                requestedProps);
            _btClassicWatcher.Added += OnBtClassicAdded;
            _btClassicWatcher.Updated += OnBtDeviceUpdated;
            _btClassicWatcher.Removed += OnBtDeviceRemoved;
            _btClassicWatcher.EnumerationCompleted += (_, _) => _dispatcherQueue.TryEnqueue(() => _btClassicEnumerated = true);
            _btClassicWatcher.Start();

            _btBleWatcher = DeviceInformation.CreateWatcher(
                BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
                requestedProps);
            _btBleWatcher.Added += OnBtBleAdded;
            _btBleWatcher.Updated += OnBtDeviceUpdated;
            _btBleWatcher.Removed += OnBtDeviceRemoved;
            _btBleWatcher.EnumerationCompleted += (_, _) => _dispatcherQueue.TryEnqueue(() => _btBleEnumerated = true);
            _btBleWatcher.Start();
        }
        catch
        {
        }

        _ = InitializeBluetoothRadioAsync();
    }

    private async Task InitializeBluetoothRadioAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            Radio? btRadio = null;
            foreach (var r in radios)
            {
                if (r.Kind == RadioKind.Bluetooth)
                {
                    btRadio = r;
                    break;
                }
            }

            if (btRadio is null || _disposed)
            {
                return;
            }

            _dispatcherQueue.TryEnqueue(() =>
            {
                if (_disposed)
                {
                    return;
                }

                _btRadio = btRadio;
                _lastBtRadioState = btRadio.State;
                btRadio.StateChanged += OnBtRadioStateChanged;
            });
        }
        catch
        {
        }
    }

    private void OnBtRadioStateChanged(Radio sender, object args)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            var next = sender.State;
            if (next == _lastBtRadioState || next == RadioState.Unknown)
            {
                return;
            }

            _lastBtRadioState = next;
            if (!_settings.Current.EventBluetooth)
            {
                return;
            }

            if (next == RadioState.On)
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.BluetoothRadioOn,
                    "Bluetooth ativado",
                    "Pronto para parear e conectar",
                    "\uE0DA",
                    "#60A5FA",
                    BadgeText: "BT On"));
            }
            else if (next == RadioState.Off || next == RadioState.Disabled)
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.BluetoothRadioOff,
                    "Bluetooth desativado",
                    "Rádio Bluetooth desligado",
                    "\uE0DE",
                    "#94A3B8",
                    BadgeText: "BT Off"));
            }
        });
    }

    private void OnBtClassicAdded(DeviceWatcher sender, DeviceInformation info)
        => HandleBtDeviceAdded(info, isBle: false);

    private void OnBtBleAdded(DeviceWatcher sender, DeviceInformation info)
        => HandleBtDeviceAdded(info, isBle: true);

    private void HandleBtDeviceAdded(DeviceInformation info, bool isBle)
    {
        bool connected = TryGetBoolProperty(info.Properties, BtIsConnectedProperty) ?? false;
        string name = string.IsNullOrWhiteSpace(info.Name) ? "Dispositivo Bluetooth" : info.Name.Trim();
        string id = info.Id;

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            _btDeviceNames[id] = name;
            bool wasTracked = _btConnectedStates.TryGetValue(id, out bool prev);
            _btConnectedStates[id] = connected;

            bool enumerated = isBle ? _btBleEnumerated : _btClassicEnumerated;
            if (!enumerated || !_settings.Current.EventBluetooth)
            {
                return;
            }

            if (connected && (!wasTracked || !prev))
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.BluetoothConnected,
                    "Bluetooth conectado",
                    name,
                    "\uE0DC",
                    "#60A5FA",
                    BadgeText: "BT"));
            }
        });
    }

    private void OnBtDeviceUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        bool? nextOpt = TryGetBoolProperty(update.Properties, BtIsConnectedProperty);
        if (!nextOpt.HasValue)
        {
            return;
        }

        bool isConnected = nextOpt.Value;
        string id = update.Id;

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            bool wasTracked = _btConnectedStates.TryGetValue(id, out bool prev);
            _btConnectedStates[id] = isConnected;

            if (!wasTracked || prev == isConnected || !_settings.Current.EventBluetooth)
            {
                return;
            }

            string name = _btDeviceNames.TryGetValue(id, out string? knownName) && !string.IsNullOrWhiteSpace(knownName)
                ? knownName
                : "Dispositivo Bluetooth";

            if (isConnected)
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.BluetoothConnected,
                    "Bluetooth conectado",
                    name,
                    "\uE0DC",
                    "#60A5FA",
                    BadgeText: "BT"));
            }
            else
            {
                Emit(new SystemEventAlert(
                    SystemEventKind.BluetoothDisconnected,
                    "Bluetooth desconectado",
                    name,
                    "\uE0DE",
                    "#94A3B8",
                    BadgeText: "BT"));
            }
        });
    }

    private void OnBtDeviceRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        string id = update.Id;
        _dispatcherQueue.TryEnqueue(() =>
        {
            _btConnectedStates.Remove(id);
            _btDeviceNames.Remove(id);
        });
    }

    private static bool? TryGetBoolProperty(IReadOnlyDictionary<string, object> properties, string key)
    {
        if (properties.TryGetValue(key, out object? raw) && raw is bool flag)
        {
            return flag;
        }
        return null;
    }

    private void Emit(SystemEventAlert alert)
    {
        EventTriggered?.Invoke(alert);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _networkDebounceTimer.Stop();
        _audioPollTimer.Stop();

        try
        {
            PowerManager.PowerSupplyStatusChanged -= OnPowerSupplyStatusChanged;
            PowerManager.EnergySaverStatusChanged -= OnEnergySaverStatusChanged;
            PowerManager.RemainingChargePercentChanged -= OnRemainingChargePercentChanged;
        }
        catch
        {
        }

        try
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        }
        catch
        {
        }

        try
        {
            if (_audioWatcher is not null)
            {
                if (_audioWatcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    _audioWatcher.Stop();
                }
                _audioWatcher = null;
            }
        }
        catch
        {
        }

        try
        {
            if (_btClassicWatcher is not null)
            {
                if (_btClassicWatcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    _btClassicWatcher.Stop();
                }
                _btClassicWatcher = null;
            }

            if (_btBleWatcher is not null)
            {
                if (_btBleWatcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    _btBleWatcher.Stop();
                }
                _btBleWatcher = null;
            }

            if (_btRadio is not null)
            {
                _btRadio.StateChanged -= OnBtRadioStateChanged;
                _btRadio = null;
            }
        }
        catch
        {
        }
    }
}
