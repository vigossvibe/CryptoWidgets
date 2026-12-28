using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CryptoWidgets.Models;

namespace CryptoWidgets;

public partial class MainWindow : Window
{
    private readonly App _app;

    public MainWindow(App app)
    {
        InitializeComponent();
        _app = app;

        AssetsList.ItemsSource = _app.Assets;
        Topmost = _app.Settings.AlwaysOnTop;
        Opacity = _app.Settings.Opacity;

        RestorePosition();
        SyncHeaderVisuals();

        _app.PricesUpdated += OnPricesUpdated;
        _app.SettingsApplied += OnSettingsApplied;
        LocationChanged += (_, _) => SavePosition();
    }

    private void RestorePosition()
    {
        var workArea = SystemParameters.WorkArea;
        if (_app.Settings.WindowLeft >= 0 && _app.Settings.WindowTop >= 0 &&
            _app.Settings.WindowLeft < workArea.Right - 40 &&
            _app.Settings.WindowTop < workArea.Bottom - 40)
        {
            Left = _app.Settings.WindowLeft;
            Top = _app.Settings.WindowTop;
        }
        else
        {
            // Default: top-right corner of desktop
            Left = workArea.Right - Width - 16;
            Top = workArea.Top + 16;
        }
    }

    private void SavePosition()
    {
        if (Left < -10000 || Top < -10000) return;
        _app.Settings.WindowLeft = Left;
        _app.Settings.WindowTop = Top;
        _app.Settings.Save();
    }

    private void SyncHeaderVisuals()
    {
        ThemeBtn.Content = _app.Settings.IsDarkTheme ? "\u2600" : "\u263E";
        ThemeBtn.ToolTip = _app.Settings.IsDarkTheme ? "Светлая тема" : "Тёмная тема";

        PinBtn.ToolTip = _app.Settings.AlwaysOnTop
            ? "Закреплено поверх окон (нажмите, чтобы открепить)"
            : "Не закреплено (нажмите, чтобы закрепить поверх окон)";

        PinBtn.Background = _app.Settings.AlwaysOnTop
            ? (Brush)FindResource("PinActiveBgBrush")
            : Brushes.Transparent;
        PinBtn.Foreground = _app.Settings.AlwaysOnTop
            ? (Brush)FindResource("PinActiveBrush")
            : (Brush)FindResource("SecondaryTextBrush");

        IntervalText.Text = FormatInterval(_app.Settings.RefreshIntervalSeconds);
        EmptyState.Visibility = _app.Assets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FormatInterval(int seconds)
    {
        if (seconds >= 60 && seconds % 60 == 0) return $"{seconds / 60} мин";
        return $"{seconds} сек";
    }

    private void OnSettingsApplied()
    {
        SyncHeaderVisuals();
    }

    private void OnPricesUpdated(string? source, string? error, DateTime? timestamp)
    {
        if (!string.IsNullOrEmpty(error))
        {
            StatusDot.Fill = (Brush)FindResource("WarningBrush");
            StatusText.Text = error;
        }
        else if (timestamp is not null)
        {
            StatusDot.Fill = (Brush)FindResource("PositiveBrush");
            var src = string.IsNullOrEmpty(source) ? "" : $"{source} · ";
            StatusText.Text = $"{src}{timestamp.Value:HH:mm:ss}";
        }
        else
        {
            StatusDot.Fill = (Brush)FindResource("MutedTextBrush");
            StatusText.Text = "Нет активов";
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            // Don't start drag when clicking inside buttons.
            while (dep is not null)
            {
                if (dep is System.Windows.Controls.Primitives.ButtonBase) return;
                dep = VisualTreeHelper.GetParent(dep);
            }
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Обновление...";
        await _app.RefreshPricesAsync();
    }

    private void ThemeBtn_Click(object sender, RoutedEventArgs e) => _app.ToggleTheme();

    private void PinBtn_Click(object sender, RoutedEventArgs e) => _app.ToggleAlwaysOnTop();

    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => _app.OpenSettings();

    private void HideBtn_Click(object sender, RoutedEventArgs e) => _app.HideMainWidgetToTray();

    private void PopOutBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CryptoAsset asset })
        {
            _app.OpenMiniWidget(asset);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _app.PricesUpdated -= OnPricesUpdated;
        _app.SettingsApplied -= OnSettingsApplied;
        base.OnClosed(e);
    }
}
