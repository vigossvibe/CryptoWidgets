using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CryptoWidgets.Models;
using CryptoWidgets.Services;

namespace CryptoWidgets;

public partial class SettingsWindow : Window
{
    private readonly App _app;
    private bool _isInitializing = true;
    private readonly DispatcherTimer _searchDebounce;
    private CancellationTokenSource? _searchCts;
    private readonly ObservableCollection<TickerSuggestion> _suggestions = [];

    private const string AllExchangesLabel = "Все биржи";

    public SettingsWindow(App app)
    {
        InitializeComponent();
        _app = app;

        AssetsEditorList.ItemsSource = _app.Assets;
        SuggestionsList.ItemsSource = _suggestions;

        ExchangeComboBox.Items.Add(AllExchangesLabel);
        foreach (var ex in AppSettings.SupportedExchanges)
        {
            ExchangeComboBox.Items.Add(ex);
        }
        ExchangeComboBox.SelectedItem = AllExchangesLabel;

        _searchDebounce = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(220)
        };
        _searchDebounce.Tick += async (_, _) =>
        {
            _searchDebounce.Stop();
            await RunTickerSearchAsync();
        };

        SyncControlsFromSettings();

        _app.SettingsApplied += SyncControlsFromSettings;
        _isInitializing = false;
    }

    private void SyncControlsFromSettings()
    {
        _isInitializing = true;

        AlwaysOnTopCheck.IsChecked = _app.Settings.AlwaysOnTop;
        AutoStartCheck.IsChecked = AutoStartService.IsEnabled();
        IntervalBox.Text = _app.Settings.RefreshIntervalSeconds.ToString();
        OpacitySlider.Value = Math.Round(_app.Settings.Opacity * 100);
        OpacityValueText.Text = $"{(int)OpacitySlider.Value}%";

        // Highlight active theme button
        if (_app.Settings.IsDarkTheme)
        {
            DarkThemeBtn.Background = (Brush)FindResource("AccentBrush");
            DarkThemeBtn.Foreground = Brushes.White;
            LightThemeBtn.Background = (Brush)FindResource("CardBackgroundBrush");
            LightThemeBtn.Foreground = (Brush)FindResource("PrimaryTextBrush");
        }
        else
        {
            LightThemeBtn.Background = (Brush)FindResource("AccentBrush");
            LightThemeBtn.Foreground = Brushes.White;
            DarkThemeBtn.Background = (Brush)FindResource("CardBackgroundBrush");
            DarkThemeBtn.Foreground = (Brush)FindResource("PrimaryTextBrush");
        }

        _isInitializing = false;
    }

    private string GetSelectedExchangeForDirectAdd()
    {
        var selected = ExchangeComboBox.SelectedItem as string;
        if (!string.IsNullOrWhiteSpace(selected) && !selected.Equals(AllExchangesLabel, StringComparison.OrdinalIgnoreCase))
        {
            return AppSettings.NormalizeExchange(selected);
        }

        // If "Все биржи" is selected, prefer the top matching suggestion's exchange
        if (_suggestions.Count > 0)
        {
            return _suggestions[0].Exchange;
        }

        return _app.Settings.LastSelectedExchange;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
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

    private void DarkThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.Settings.IsDarkTheme = true;
        _app.ApplySettings(refetch: false);
    }

    private void LightThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.Settings.IsDarkTheme = false;
        _app.ApplySettings(refetch: false);
    }

    private void AlwaysOnTopCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _app.Settings.AlwaysOnTop = AlwaysOnTopCheck.IsChecked == true;
        _app.ApplySettings(refetch: false);
    }

    private void AutoStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var desired = AutoStartCheck.IsChecked == true;
        if (!AutoStartService.SetEnabled(desired))
        {
            _isInitializing = true;
            AutoStartCheck.IsChecked = !desired;
            _isInitializing = false;
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || OpacityValueText is null) return;
        var pct = (int)Math.Round(e.NewValue);
        OpacityValueText.Text = $"{pct}%";
        _app.Settings.Opacity = pct / 100.0;
        _app.ApplySettings(refetch: false);
    }

    private void IntervalPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var sec))
        {
            IntervalBox.Text = sec.ToString();
            IntervalErrorText.Visibility = Visibility.Collapsed;
            _app.Settings.RefreshIntervalSeconds = sec;
            _app.ApplySettings(refetch: true);
        }
    }

    private void ApplyInterval_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(IntervalBox.Text.Trim(), out var sec) && sec >= 2 && sec <= 3600)
        {
            IntervalErrorText.Visibility = Visibility.Collapsed;
            _app.Settings.RefreshIntervalSeconds = sec;
            _app.ApplySettings(refetch: true);
        }
        else
        {
            IntervalErrorText.Text = "Введите целое число от 2 до 3600 секунд.";
            IntervalErrorText.Visibility = Visibility.Visible;
        }
    }

    private void ExchangeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        var selected = ExchangeComboBox.SelectedItem as string;
        if (!string.IsNullOrWhiteSpace(selected) && !selected.Equals(AllExchangesLabel, StringComparison.OrdinalIgnoreCase))
        {
            _app.Settings.LastSelectedExchange = selected;
            _app.Settings.Save();
        }
        TriggerTickerSearch();
    }

    private void NewAssetBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NewAssetPlaceholder.Visibility = string.IsNullOrEmpty(NewAssetBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        TriggerTickerSearch();
    }

    private void TriggerTickerSearch()
    {
        _searchDebounce.Stop();
        var text = NewAssetBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            _searchCts?.Cancel();
            _suggestions.Clear();
            SuggestionsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        _searchDebounce.Start();
    }

    private async Task RunTickerSearchAsync()
    {
        var query = NewAssetBox.Text.Trim();
        if (string.IsNullOrEmpty(query))
        {
            _suggestions.Clear();
            SuggestionsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        var filter = ExchangeComboBox.SelectedItem as string;
        SuggestionsPanel.Visibility = Visibility.Visible;
        SuggestionsStatusText.Text = "Поиск тикеров по биржам...";
        SuggestionsStatusText.Visibility = Visibility.Visible;

        try
        {
            var results = await _app.PriceService.SearchTickersAsync(query, filter, cts.Token);
            if (cts.IsCancellationRequested) return;

            _suggestions.Clear();
            foreach (var item in results)
            {
                _suggestions.Add(item);
            }

            if (_suggestions.Count == 0)
            {
                SuggestionsStatusText.Text = "Совпадений не найдено. Можно добавить тикер вручную.";
                SuggestionsStatusText.Visibility = Visibility.Visible;
            }
            else
            {
                SuggestionsStatusText.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search query.
        }
        catch
        {
            SuggestionsStatusText.Text = "Ошибка загрузки списка тикеров.";
            SuggestionsStatusText.Visibility = Visibility.Visible;
        }
    }

    private void SuggestionItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TickerSuggestion suggestion })
        {
            TryAddAsset(suggestion.Symbol, suggestion.Exchange);
        }
    }

    private void AddAsset_Click(object sender, RoutedEventArgs e)
        => TryAddAsset(NewAssetBox.Text, GetSelectedExchangeForDirectAdd());

    private void NewAssetBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryAddAsset(NewAssetBox.Text, GetSelectedExchangeForDirectAdd());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SuggestionsPanel.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
    }

    private void QuickAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string sym })
        {
            var selected = ExchangeComboBox.SelectedItem as string;
            var exchange = !string.IsNullOrWhiteSpace(selected) && !selected.Equals(AllExchangesLabel, StringComparison.OrdinalIgnoreCase)
                ? selected
                : _app.Settings.LastSelectedExchange;
            TryAddAsset(sym, exchange);
        }
    }

    private void TryAddAsset(string rawSymbol, string exchange)
    {
        var sym = AppSettings.NormalizeSymbol(rawSymbol);
        if (string.IsNullOrWhiteSpace(sym)) return;

        var entry = new AssetEntry(sym, exchange);
        if (!_app.Settings.AssetEntries.Any(e => e.Key.Equals(entry.Key, StringComparison.OrdinalIgnoreCase)))
        {
            _app.Settings.AssetEntries.Add(entry);
            _app.Settings.LastSelectedExchange = entry.Exchange;
            _app.ApplySettings(refetch: true);
        }

        _searchCts?.Cancel();
        _suggestions.Clear();
        SuggestionsPanel.Visibility = Visibility.Collapsed;
        NewAssetBox.Clear();
    }

    private void RemoveAsset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            _app.Settings.AssetEntries.RemoveAll(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            _app.ApplySettings(refetch: false);
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            var idx = _app.Settings.AssetEntries.FindIndex(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (idx > 0)
            {
                (_app.Settings.AssetEntries[idx - 1], _app.Settings.AssetEntries[idx]) =
                    (_app.Settings.AssetEntries[idx], _app.Settings.AssetEntries[idx - 1]);
                _app.ApplySettings(refetch: false);
            }
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            var idx = _app.Settings.AssetEntries.FindIndex(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && idx < _app.Settings.AssetEntries.Count - 1)
            {
                (_app.Settings.AssetEntries[idx + 1], _app.Settings.AssetEntries[idx]) =
                    (_app.Settings.AssetEntries[idx], _app.Settings.AssetEntries[idx + 1]);
                _app.ApplySettings(refetch: false);
            }
        }
    }

    private void PopOutAsset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CryptoAsset asset })
        {
            _app.OpenMiniWidget(asset);
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void ExitApp_Click(object sender, RoutedEventArgs e) => _app.ExitApp();

    protected override void OnClosed(EventArgs e)
    {
        _searchDebounce.Stop();
        _searchCts?.Cancel();
        _app.SettingsApplied -= SyncControlsFromSettings;
        base.OnClosed(e);
    }
}
