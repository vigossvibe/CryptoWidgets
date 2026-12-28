using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CryptoWidgets.Models;

namespace CryptoWidgets;

public partial class MiniWidgetWindow : Window
{
    private readonly App _app;
    private readonly CryptoAsset _asset;

    public string Symbol => _asset.Symbol;
    public string Exchange => _asset.Exchange;
    public string Key => _asset.Key;

    public MiniWidgetWindow(App app, CryptoAsset asset, double left, double top)
    {
        InitializeComponent();
        _app = app;
        _asset = asset;
        DataContext = _asset;

        Left = left;
        Top = top;
        Topmost = _app.Settings.AlwaysOnTop;
        Opacity = _app.Settings.Opacity;

        UpdateChangeColors();
        _asset.PropertyChanged += Asset_PropertyChanged;
        _app.SettingsApplied += UpdateChangeColors;
        LocationChanged += (_, _) => _app.SaveMiniWidgetStates();
    }

    private void Asset_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CryptoAsset.Change24hPercent) or nameof(CryptoAsset.HasData))
        {
            UpdateChangeColors();
        }
    }

    private void UpdateChangeColors()
    {
        if (_asset.IsPositive)
        {
            ChangePill.Background = (Brush)FindResource("PositiveBgBrush");
            ChangeText.Foreground = (Brush)FindResource("PositiveBrush");
        }
        else if (_asset.IsNegative)
        {
            ChangePill.Background = (Brush)FindResource("NegativeBgBrush");
            ChangeText.Foreground = (Brush)FindResource("NegativeBrush");
        }
        else
        {
            ChangePill.Background = (Brush)FindResource("DividerBrush");
            ChangeText.Foreground = (Brush)FindResource("SecondaryTextBrush");
        }
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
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

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _asset.PropertyChanged -= Asset_PropertyChanged;
        _app.SettingsApplied -= UpdateChangeColors;
        base.OnClosed(e);
    }
}
