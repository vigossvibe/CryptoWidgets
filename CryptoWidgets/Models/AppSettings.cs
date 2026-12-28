using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryptoWidgets.Models;

public class AssetEntry
{
    public string Symbol { get; set; } = string.Empty;
    public string Exchange { get; set; } = "Binance";

    [JsonIgnore]
    public string Key => $"{Exchange}:{Symbol}".ToUpperInvariant();

    public AssetEntry() { }

    public AssetEntry(string symbol, string exchange = "Binance")
    {
        Symbol = AppSettings.NormalizeSymbol(symbol);
        Exchange = AppSettings.NormalizeExchange(exchange);
    }
}

public class MiniWidgetState
{
    public string Symbol { get; set; } = string.Empty;
    public string Exchange { get; set; } = "Binance";
    public double Left { get; set; } = 120;
    public double Top { get; set; } = 120;

    [JsonIgnore]
    public string Key => $"{Exchange}:{Symbol}".ToUpperInvariant();
}

public class AppSettings
{
    public static readonly string[] SupportedExchanges =
    [
        "Binance",
        "Bybit",
        "OKX",
        "Coinbase",
        "MEXC",
        "Gate.io",
        "KuCoin",
        "Bitget"
    ];

    // Legacy field kept only for automatic migration from older settings.json
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Assets { get; set; }

    public List<AssetEntry> AssetEntries { get; set; } =
    [
        new("BTC", "Binance"),
        new("ETH", "Binance"),
        new("SOL", "Binance"),
        new("TON", "Bybit")
    ];

    public string LastSelectedExchange { get; set; } = "Binance";
    public int RefreshIntervalSeconds { get; set; } = 5;
    public bool IsDarkTheme { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public double Opacity { get; set; } = 0.96;
    public double WindowLeft { get; set; } = -1;
    public double WindowTop { get; set; } = -1;
    public List<MiniWidgetState> MiniWidgets { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string SettingsFilePath
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CryptoWidgets");
            return Path.Combine(dir, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    loaded.MigrateLegacyAssets();
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupted file.
        }

        var defaults = new AppSettings();
        defaults.Normalize();
        return defaults;
    }

    private void MigrateLegacyAssets()
    {
        if (Assets is not null && Assets.Count > 0)
        {
            var existingKeys = new HashSet<string>(AssetEntries.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
            // If old file only had legacy Assets list, replace default list with migrated entries
            if (AssetEntries.Count == 0 ||
                (AssetEntries.Count == 4 && AssetEntries[0].Symbol == "BTC" && AssetEntries[3].Symbol == "TON"))
            {
                AssetEntries = Assets
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => new AssetEntry(s, "Binance"))
                    .ToList();
            }
            else
            {
                foreach (var s in Assets.Where(x => !string.IsNullOrWhiteSpace(x)))
                {
                    var entry = new AssetEntry(s, "Binance");
                    if (existingKeys.Add(entry.Key))
                    {
                        AssetEntries.Add(entry);
                    }
                }
            }
            Assets = null;
        }
    }

    public void Save()
    {
        try
        {
            Assets = null;
            Normalize();
            var dir = Path.GetDirectoryName(SettingsFilePath)!;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Ignore write errors gracefully.
        }
    }

    public void Normalize()
    {
        AssetEntries = (AssetEntries ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e.Symbol))
            .Select(e => new AssetEntry(e.Symbol, e.Exchange))
            .GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        LastSelectedExchange = NormalizeExchange(LastSelectedExchange);
        RefreshIntervalSeconds = Math.Clamp(RefreshIntervalSeconds, 2, 3600);
        Opacity = Math.Clamp(Opacity, 0.55, 1.0);
        MiniWidgets ??= [];
    }

    public static string NormalizeSymbol(string input)
    {
        var s = input.Trim().ToUpperInvariant();
        if (s.EndsWith("USDT") && s.Length > 4)
        {
            s = s[..^4];
        }
        else if (s.EndsWith("-USD") && s.Length > 4)
        {
            s = s[..^4];
        }
        return s.Replace("/", "").Replace("-", "").Replace("_", "").Replace(" ", "");
    }

    public static string NormalizeExchange(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "Binance";
        var match = SupportedExchanges.FirstOrDefault(e => e.Equals(input.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match;
        if (input.Trim().Equals("Gate", StringComparison.OrdinalIgnoreCase)) return "Gate.io";
        return "Binance";
    }
}
