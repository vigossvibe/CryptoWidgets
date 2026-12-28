using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace CryptoWidgets.Models;

public enum PriceTrend
{
    Neutral,
    Up,
    Down
}

public class CryptoAsset : INotifyPropertyChanged
{
    private decimal _price;
    private decimal _change24hPercent;
    private bool _hasData;
    private bool _isNotFound;
    private PriceTrend _lastTickTrend = PriceTrend.Neutral;
    private DateTime? _lastUpdated;

    public string Symbol { get; }
    public string Exchange { get; }
    public string Key => $"{Exchange}:{Symbol}".ToUpperInvariant();

    public string DisplayName => KnownNames.TryGetValue(Symbol, out var name) ? name : Symbol;

    public string SubtitleText => $"{DisplayName} · {Exchange}";

    public string BadgeColorHex => BadgeColors.TryGetValue(Symbol, out var color) ? color : "#4F8CFF";

    public string ShortLetter => Symbol.Length > 0 ? Symbol[..1] : "?";

    public decimal Price
    {
        get => _price;
        set
        {
            if (_price != value)
            {
                if (_hasData && _price > 0)
                {
                    LastTickTrend = value > _price ? PriceTrend.Up : value < _price ? PriceTrend.Down : PriceTrend.Neutral;
                }
                _price = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PriceFormatted));
            }
        }
    }

    public decimal Change24hPercent
    {
        get => _change24hPercent;
        set
        {
            if (_change24hPercent != value)
            {
                _change24hPercent = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ChangeFormatted));
                OnPropertyChanged(nameof(IsPositive));
                OnPropertyChanged(nameof(IsNegative));
            }
        }
    }

    public bool HasData
    {
        get => _hasData;
        set
        {
            if (_hasData != value)
            {
                _hasData = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PriceFormatted));
                OnPropertyChanged(nameof(ChangeFormatted));
            }
        }
    }

    public bool IsNotFound
    {
        get => _isNotFound;
        set
        {
            if (_isNotFound != value)
            {
                _isNotFound = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PriceFormatted));
                OnPropertyChanged(nameof(ChangeFormatted));
            }
        }
    }

    public PriceTrend LastTickTrend
    {
        get => _lastTickTrend;
        set
        {
            if (_lastTickTrend != value)
            {
                _lastTickTrend = value;
                OnPropertyChanged();
            }
        }
    }

    public DateTime? LastUpdated
    {
        get => _lastUpdated;
        set
        {
            if (_lastUpdated != value)
            {
                _lastUpdated = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsPositive => HasData && Change24hPercent >= 0;
    public bool IsNegative => HasData && Change24hPercent < 0;

    public string PriceFormatted
    {
        get
        {
            if (IsNotFound) return "Не найден";
            if (!HasData) return "—";

            var p = Price;
            if (p >= 1000m) return "$" + p.ToString("N2", CultureInfo.InvariantCulture);
            if (p >= 1m) return "$" + p.ToString("N2", CultureInfo.InvariantCulture);
            if (p >= 0.01m) return "$" + p.ToString("N4", CultureInfo.InvariantCulture);
            if (p >= 0.0001m) return "$" + p.ToString("N6", CultureInfo.InvariantCulture);
            return "$" + p.ToString("0.########", CultureInfo.InvariantCulture);
        }
    }

    public string ChangeFormatted
    {
        get
        {
            if (IsNotFound || !HasData) return "—";
            var sign = Change24hPercent >= 0 ? "+" : "";
            return $"{sign}{Change24hPercent.ToString("0.00", CultureInfo.InvariantCulture)}%";
        }
    }

    public CryptoAsset(string symbol, string exchange = "Binance")
    {
        Symbol = AppSettings.NormalizeSymbol(symbol);
        Exchange = AppSettings.NormalizeExchange(exchange);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BTC"] = "Bitcoin",
        ["ETH"] = "Ethereum",
        ["SOL"] = "Solana",
        ["TON"] = "Toncoin",
        ["BNB"] = "BNB",
        ["XRP"] = "Ripple",
        ["ADA"] = "Cardano",
        ["DOGE"] = "Dogecoin",
        ["AVAX"] = "Avalanche",
        ["DOT"] = "Polkadot",
        ["LINK"] = "Chainlink",
        ["TRX"] = "TRON",
        ["MATIC"] = "Polygon",
        ["POL"] = "Polygon",
        ["LTC"] = "Litecoin",
        ["SUI"] = "Sui",
        ["PEPE"] = "Pepe",
        ["SHIB"] = "Shiba Inu",
        ["UNI"] = "Uniswap",
        ["NEAR"] = "NEAR Protocol",
        ["APT"] = "Aptos",
        ["ARB"] = "Arbitrum",
        ["OP"] = "Optimism",
        ["ATOM"] = "Cosmos",
        ["NOT"] = "Notcoin",
        ["AERO"] = "Aerodrome",
        ["USDT"] = "Tether",
        ["USDC"] = "USD Coin"
    };

    private static readonly Dictionary<string, string> BadgeColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BTC"] = "#F7931A",
        ["ETH"] = "#627EEA",
        ["SOL"] = "#9945FF",
        ["TON"] = "#0098EA",
        ["BNB"] = "#F3BA2F",
        ["XRP"] = "#3B82F6",
        ["ADA"] = "#2B6CB0",
        ["DOGE"] = "#C2A633",
        ["AVAX"] = "#E84142",
        ["DOT"] = "#E6007A",
        ["LINK"] = "#375BD2",
        ["TRX"] = "#EF0027",
        ["POL"] = "#8247E5",
        ["MATIC"] = "#8247E5",
        ["LTC"] = "#6B7280",
        ["SUI"] = "#4DA2FF",
        ["PEPE"] = "#4C9A2A",
        ["SHIB"] = "#FFA409",
        ["UNI"] = "#FF007A",
        ["NEAR"] = "#10B981",
        ["APT"] = "#14B8A6",
        ["ARB"] = "#28A0F0",
        ["OP"] = "#FF0420",
        ["ATOM"] = "#5E5CE6",
        ["NOT"] = "#1F2937",
        ["AERO"] = "#0052FF"
    };
}
