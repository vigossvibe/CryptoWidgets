using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CryptoWidgets.Models;
using CryptoWidgets.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CryptoWidgets;

public partial class App : System.Windows.Application
{
    public AppSettings Settings { get; private set; } = null!;
    public ObservableCollection<CryptoAsset> Assets { get; } = [];
    public PriceService PriceService { get; private set; } = null!;

    private DispatcherTimer _refreshTimer = null!;
    private bool _isFetching;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private readonly List<MiniWidgetWindow> _miniWindows = [];
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _pinMenuItem;
    private Forms.ToolStripMenuItem? _themeMenuItem;
    private Mutex? _singleInstanceMutex;

    public event Action<string?, string?, DateTime?>? PricesUpdated;
    public event Action? SettingsApplied;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(true, "CryptoWidgets_Win11_SingleInstance", out var isNew);
        if (!isNew)
        {
            System.Windows.MessageBox.Show(
                "CryptoWidgets уже запущен. Проверьте область уведомлений (трей).",
                "CryptoWidgets",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);

        Settings = AppSettings.Load();
        ThemeManager.ApplyTheme(Settings.IsDarkTheme);
        PriceService = new PriceService();

        RebuildAssetsCollection();
        InitializeTrayIcon();

        _mainWindow = new MainWindow(this);
        _mainWindow.Show();

        // Restore detached mini-widgets
        foreach (var state in Settings.MiniWidgets.ToList())
        {
            var asset = Assets.FirstOrDefault(a => a.Key.Equals(state.Key, StringComparison.OrdinalIgnoreCase))
                        ?? Assets.FirstOrDefault(a => a.Symbol.Equals(state.Symbol, StringComparison.OrdinalIgnoreCase));
            if (asset is not null)
            {
                CreateMiniWidget(asset, state.Left, state.Top, save: false);
            }
        }

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Settings.RefreshIntervalSeconds)
        };
        _refreshTimer.Tick += async (_, _) => await RefreshPricesAsync();
        _refreshTimer.Start();

        _ = RefreshPricesAsync();
    }

    private void RebuildAssetsCollection()
    {
        var existingByKey = Assets.ToDictionary(a => a.Key, StringComparer.OrdinalIgnoreCase);
        Assets.Clear();
        foreach (var entry in Settings.AssetEntries)
        {
            Assets.Add(existingByKey.TryGetValue(entry.Key, out var existing)
                ? existing
                : new CryptoAsset(entry.Symbol, entry.Exchange));
        }
    }

    private void InitializeTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();

        var showItem = new Forms.ToolStripMenuItem("Показать виджеты");
        showItem.Click += (_, _) => ShowAllWidgets();
        menu.Items.Add(showItem);

        var refreshItem = new Forms.ToolStripMenuItem("Обновить цены");
        refreshItem.Click += async (_, _) => await RefreshPricesAsync();
        menu.Items.Add(refreshItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        _pinMenuItem = new Forms.ToolStripMenuItem("Закрепить поверх окон")
        {
            CheckOnClick = false,
            Checked = Settings.AlwaysOnTop
        };
        _pinMenuItem.Click += (_, _) => ToggleAlwaysOnTop();
        menu.Items.Add(_pinMenuItem);

        _themeMenuItem = new Forms.ToolStripMenuItem(Settings.IsDarkTheme ? "Светлая тема" : "Тёмная тема");
        _themeMenuItem.Click += (_, _) => ToggleTheme();
        menu.Items.Add(_themeMenuItem);

        var settingsItem = new Forms.ToolStripMenuItem("Настройки...");
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        var exitItem = new Forms.ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => ExitApp();
        menu.Items.Add(exitItem);

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "CryptoWidgets — мониторинг криптоактивов",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => ShowAllWidgets();
    }

    private static Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var streamInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo?.Stream is not null)
            {
                using var stream = streamInfo.Stream;
                return new Drawing.Icon(stream);
            }
        }
        catch
        {
            // Fall back to system icon if resource fails to load.
        }
        return Drawing.SystemIcons.Application;
    }

    public async Task RefreshPricesAsync()
    {
        if (_isFetching) return;
        _isFetching = true;
        try
        {
            var entries = Assets.Select(a => new AssetEntry(a.Symbol, a.Exchange)).ToList();
            if (entries.Count == 0)
            {
                PricesUpdated?.Invoke(null, null, null);
                return;
            }

            var (quotes, source, error) = await PriceService.FetchPricesAsync(entries);
            var now = DateTime.Now;

            foreach (var asset in Assets)
            {
                if (quotes.TryGetValue(asset.Key, out var q))
                {
                    asset.IsNotFound = false;
                    asset.Price = q.Price;
                    asset.Change24hPercent = q.Change24hPercent;
                    asset.HasData = true;
                    asset.LastUpdated = now;
                }
                else if (error is null)
                {
                    asset.IsNotFound = true;
                }
            }

            PricesUpdated?.Invoke(source, error, error is null ? now : null);
        }
        finally
        {
            _isFetching = false;
        }
    }

    public void ApplySettings(bool refetch = false)
    {
        Settings.Normalize();
        Settings.Save();

        ThemeManager.ApplyTheme(Settings.IsDarkTheme);
        RebuildAssetsCollection();

        _refreshTimer.Interval = TimeSpan.FromSeconds(Settings.RefreshIntervalSeconds);

        if (_mainWindow is not null)
        {
            _mainWindow.Topmost = Settings.AlwaysOnTop;
            _mainWindow.Opacity = Settings.Opacity;
        }

        // Sync mini-widgets: remove deleted assets, update pin/opacity
        var activeKeys = new HashSet<string>(Settings.AssetEntries.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
        foreach (var mini in _miniWindows.ToList())
        {
            if (!activeKeys.Contains(mini.Key))
            {
                mini.Close();
            }
            else
            {
                mini.Topmost = Settings.AlwaysOnTop;
                mini.Opacity = Settings.Opacity;
            }
        }

        if (_pinMenuItem is not null) _pinMenuItem.Checked = Settings.AlwaysOnTop;
        if (_themeMenuItem is not null) _themeMenuItem.Text = Settings.IsDarkTheme ? "Светлая тема" : "Тёмная тема";

        SettingsApplied?.Invoke();

        if (refetch)
        {
            _ = RefreshPricesAsync();
        }
    }

    public void ToggleAlwaysOnTop()
    {
        Settings.AlwaysOnTop = !Settings.AlwaysOnTop;
        ApplySettings(refetch: false);
    }

    public void ToggleTheme()
    {
        Settings.IsDarkTheme = !Settings.IsDarkTheme;
        ApplySettings(refetch: false);
    }

    public void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            if (!_settingsWindow.IsVisible) _settingsWindow.Show();
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void OpenMiniWidget(CryptoAsset asset)
    {
        var existing = _miniWindows.FirstOrDefault(w => w.Key.Equals(asset.Key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Show();
            existing.Activate();
            return;
        }

        double left = (_mainWindow?.Left ?? 100) - 215;
        if (left < 10) left = (_mainWindow?.Left ?? 100) + (_mainWindow?.ActualWidth ?? 300) + 12;
        double top = (_mainWindow?.Top ?? 100) + (_miniWindows.Count * 96);

        CreateMiniWidget(asset, left, top, save: true);
    }

    private void CreateMiniWidget(CryptoAsset asset, double left, double top, bool save)
    {
        var mini = new MiniWidgetWindow(this, asset, left, top);
        mini.Closed += (_, _) =>
        {
            _miniWindows.Remove(mini);
            SaveMiniWidgetStates();
        };
        _miniWindows.Add(mini);
        mini.Show();
        if (save)
        {
            SaveMiniWidgetStates();
        }
    }

    public void SaveMiniWidgetStates()
    {
        Settings.MiniWidgets = _miniWindows
            .Select(w => new MiniWidgetState
            {
                Symbol = w.Symbol,
                Exchange = w.Exchange,
                Left = w.Left,
                Top = w.Top
            })
            .ToList();
        Settings.Save();
    }

    public void ShowAllWidgets()
    {
        if (_mainWindow is not null)
        {
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        }
        foreach (var mini in _miniWindows)
        {
            mini.Show();
        }
    }

    public void HideMainWidgetToTray()
    {
        _mainWindow?.Hide();
    }

    public void ExitApp()
    {
        _refreshTimer?.Stop();
        SaveMiniWidgetStates();
        Settings.Save();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        PriceService?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
