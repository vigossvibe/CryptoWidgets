using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using CryptoWidgets.Models;

namespace CryptoWidgets.Services;

public record PriceQuote(string Key, string Symbol, string Exchange, decimal Price, decimal Change24hPercent);
public record TickerSuggestion(string Symbol, string Exchange, string PairLabel);

public class PriceService : IDisposable
{
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, HashSet<string>> _symbolCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _cacheLocks = new(StringComparer.OrdinalIgnoreCase);

    public PriceService()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CryptoWidgets/1.1");
    }

    public async Task<(Dictionary<string, PriceQuote> Quotes, string? SummarySource, string? Error)> FetchPricesAsync(
        IReadOnlyCollection<AssetEntry> entries,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, PriceQuote>(StringComparer.OrdinalIgnoreCase);
        if (entries.Count == 0)
        {
            return (result, null, null);
        }

        var groups = entries
            .GroupBy(e => AppSettings.NormalizeExchange(e.Exchange), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var tasks = groups.Select(g => FetchExchangeGroupAsync(g.Key, g.ToList(), ct));
        var groupResults = await Task.WhenAll(tasks);

        var activeSources = new List<string>();
        string? lastError = null;

        foreach (var (exchange, quotes, error) in groupResults)
        {
            if (quotes.Count > 0)
            {
                activeSources.Add(exchange);
                foreach (var q in quotes)
                {
                    result[q.Key] = q;
                }
            }
            if (!string.IsNullOrEmpty(error))
            {
                lastError ??= error;
            }
        }

        var summary = activeSources.Count switch
        {
            0 => null,
            1 => activeSources[0],
            _ => $"{activeSources.Count} бирж"
        };

        return (result, summary, result.Count > 0 ? null : (lastError ?? "Нет связи с биржами"));
    }

    private async Task<(string Exchange, List<PriceQuote> Quotes, string? Error)> FetchExchangeGroupAsync(
        string exchange,
        List<AssetEntry> entries,
        CancellationToken ct)
    {
        var quotes = new List<PriceQuote>();
        try
        {
            switch (exchange)
            {
                case "Binance":
                    await FetchBinanceAsync(entries, quotes, ct);
                    break;
                case "Bybit":
                    await FetchBybitAsync(entries, quotes, ct);
                    break;
                case "OKX":
                    await FetchOkxAsync(entries, quotes, ct);
                    break;
                case "Coinbase":
                    await FetchCoinbaseAsync(entries, quotes, ct);
                    break;
                case "MEXC":
                    await FetchMexcAsync(entries, quotes, ct);
                    break;
                case "Gate.io":
                    await FetchGateAsync(entries, quotes, ct);
                    break;
                case "KuCoin":
                    await FetchKucoinAsync(entries, quotes, ct);
                    break;
                case "Bitget":
                    await FetchBitgetAsync(entries, quotes, ct);
                    break;
                default:
                    await FetchBinanceAsync(entries, quotes, ct);
                    break;
            }

            return (exchange, quotes, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (exchange, quotes, $"{exchange} недоступен");
        }
    }

    private async Task FetchBinanceAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        var pairs = entries.Select(e => $"\"{e.Symbol}USDT\"").Distinct();
        var symbolsJson = "[" + string.Join(",", pairs) + "]";
        var url = "https://api.binance.com/api/v3/ticker/24hr?symbols=" + Uri.EscapeDataString(symbolsJson);

        using var resp = await _http.GetAsync(url, ct);
        if (resp.IsSuccessStatusCode)
        {
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (!el.TryGetProperty("symbol", out var sp)) continue;
                    var pair = sp.GetString();
                    if (string.IsNullOrEmpty(pair) || !pair.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)) continue;
                    var sym = pair[..^4].ToUpperInvariant();
                    if (TryReadDecimal(el, "lastPrice", out var price) &&
                        TryReadDecimal(el, "priceChangePercent", out var pct))
                    {
                        quotes.Add(new PriceQuote($"BINANCE:{sym}", sym, "Binance", price, pct));
                    }
                }
                return;
            }
        }

        // Individual fallback if batch contained an unknown symbol
        foreach (var e in entries)
        {
            try
            {
                var singleUrl = $"https://api.binance.com/api/v3/ticker/24hr?symbol={Uri.EscapeDataString(e.Symbol + "USDT")}";
                using var sResp = await _http.GetAsync(singleUrl, ct);
                if (!sResp.IsSuccessStatusCode) continue;
                await using var stream = await sResp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (TryReadDecimal(doc.RootElement, "lastPrice", out var price) &&
                    TryReadDecimal(doc.RootElement, "priceChangePercent", out var pct))
                {
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "Binance", price, pct));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchBybitAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        var url = "https://api.bybit.com/v5/market/tickers?category=spot";
        using var resp = await _http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) return;

        var wanted = new HashSet<string>(entries.Select(e => e.Symbol + "USDT"), StringComparer.OrdinalIgnoreCase);
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("result", out var res) ||
            !res.TryGetProperty("list", out var list) ||
            list.ValueKind != JsonValueKind.Array) return;

        foreach (var el in list.EnumerateArray())
        {
            if (!el.TryGetProperty("symbol", out var sp)) continue;
            var pair = sp.GetString();
            if (string.IsNullOrEmpty(pair) || !wanted.Contains(pair)) continue;
            var sym = pair[..^4].ToUpperInvariant();
            if (TryReadDecimal(el, "lastPrice", out var price) &&
                TryReadDecimal(el, "price24hPcnt", out var pctFraction))
            {
                quotes.Add(new PriceQuote($"BYBIT:{sym}", sym, "Bybit", price, pctFraction * 100m));
            }
        }
    }

    private async Task FetchOkxAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://www.okx.com/api/v5/market/ticker?instId={Uri.EscapeDataString(e.Symbol + "-USDT")}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0) continue;
                var el = data[0];
                if (TryReadDecimal(el, "last", out var price) &&
                    TryReadDecimal(el, "open24h", out var open) && open > 0)
                {
                    var pct = (price - open) / open * 100m;
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "OKX", price, pct));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchCoinbaseAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://api.exchange.coinbase.com/products/{Uri.EscapeDataString(e.Symbol + "-USD")}/stats";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (TryReadDecimal(doc.RootElement, "last", out var price))
                {
                    decimal pct = 0m;
                    if (TryReadDecimal(doc.RootElement, "open", out var open) && open > 0)
                    {
                        pct = (price - open) / open * 100m;
                    }
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "Coinbase", price, pct));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchMexcAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://api.mexc.com/api/v3/ticker/24hr?symbol={Uri.EscapeDataString(e.Symbol + "USDT")}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (TryReadDecimal(doc.RootElement, "lastPrice", out var price) &&
                    TryReadDecimal(doc.RootElement, "priceChangePercent", out var pct))
                {
                    // MEXC returns priceChangePercent as decimal fraction (e.g. 0.023 = 2.3%) or percent depending on endpoint version.
                    // In /api/v3/ticker/24hr it is usually a fraction (e.g. "-0.0123").
                    if (Math.Abs(pct) < 1m && doc.RootElement.TryGetProperty("openPrice", out _) &&
                        TryReadDecimal(doc.RootElement, "openPrice", out var open) && open > 0)
                    {
                        pct = (price - open) / open * 100m;
                    }
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "MEXC", price, pct));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchGateAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://api.gateio.ws/api/v4/spot/tickers?currency_pair={Uri.EscapeDataString(e.Symbol + "_USDT")}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) continue;
                var el = doc.RootElement[0];
                if (TryReadDecimal(el, "last", out var price) &&
                    TryReadDecimal(el, "change_percentage", out var pct))
                {
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "Gate.io", price, pct));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchKucoinAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://api.kucoin.com/api/v1/market/stats?symbol={Uri.EscapeDataString(e.Symbol + "-USDT")}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("data", out var el) || el.ValueKind != JsonValueKind.Object) continue;
                if (TryReadDecimal(el, "last", out var price) &&
                    TryReadDecimal(el, "changeRate", out var rate))
                {
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "KuCoin", price, rate * 100m));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    private async Task FetchBitgetAsync(List<AssetEntry> entries, List<PriceQuote> quotes, CancellationToken ct)
    {
        foreach (var e in entries)
        {
            try
            {
                var url = $"https://api.bitget.com/api/v2/spot/market/tickers?symbol={Uri.EscapeDataString(e.Symbol + "USDT")}";
                using var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) continue;
                var el = data[0];
                if (TryReadDecimal(el, "lastPr", out var price) &&
                    TryReadDecimal(el, "change24h", out var rate))
                {
                    quotes.Add(new PriceQuote(e.Key, e.Symbol, "Bitget", price, rate * 100m));
                }
            }
            catch { /* Skip invalid symbol */ }
        }
    }

    // --- Live ticker search / autocomplete across exchanges ---

    public async Task<List<TickerSuggestion>> SearchTickersAsync(
        string query,
        string? exchangeFilter,
        CancellationToken ct = default)
    {
        var q = AppSettings.NormalizeSymbol(query);
        if (string.IsNullOrWhiteSpace(q)) return [];

        IEnumerable<string> exchanges = string.IsNullOrWhiteSpace(exchangeFilter) ||
                                        exchangeFilter.Equals("Все биржи", StringComparison.OrdinalIgnoreCase)
            ? AppSettings.SupportedExchanges
            : [AppSettings.NormalizeExchange(exchangeFilter)];

        var tasks = exchanges.Select(async ex =>
        {
            var symbols = await GetExchangeSymbolsAsync(ex, ct);
            var pairSuffix = ex == "Coinbase" ? "USD" : "USDT";
            return symbols
                .Where(s => s.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
                            (q.Length >= 2 && s.Contains(q, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(s => s.Equals(q, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => s.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => s.Length)
                .ThenBy(s => s)
                .Take(8)
                .Select(s => new TickerSuggestion(s, ex, $"{s}/{pairSuffix}"))
                .ToList();
        });

        var all = await Task.WhenAll(tasks);

        return all
            .SelectMany(list => list)
            .OrderByDescending(s => s.Symbol.Equals(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(s => s.Symbol.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.Symbol.Length)
            .ThenBy(s => s.Symbol)
            .ThenBy(s => Array.IndexOf(AppSettings.SupportedExchanges, s.Exchange))
            .Take(24)
            .ToList();
    }

    private async Task<HashSet<string>> GetExchangeSymbolsAsync(string exchange, CancellationToken ct)
    {
        if (_symbolCache.TryGetValue(exchange, out var cached))
        {
            return cached;
        }

        var sem = _cacheLocks.GetOrAdd(exchange, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        try
        {
            if (_symbolCache.TryGetValue(exchange, out cached))
            {
                return cached;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                switch (exchange)
                {
                    case "Binance":
                        await LoadSymbolsFromJsonArrayAsync(
                            "https://api.binance.com/api/v3/ticker/price",
                            null, "symbol", "USDT", set, ct);
                        break;
                    case "Bybit":
                        await LoadBybitSymbolsAsync(set, ct);
                        break;
                    case "OKX":
                        await LoadOkxSymbolsAsync(set, ct);
                        break;
                    case "Coinbase":
                        await LoadCoinbaseSymbolsAsync(set, ct);
                        break;
                    case "MEXC":
                        await LoadSymbolsFromJsonArrayAsync(
                            "https://api.mexc.com/api/v3/ticker/price",
                            null, "symbol", "USDT", set, ct);
                        break;
                    case "Gate.io":
                        await LoadSymbolsFromJsonArrayAsync(
                            "https://api.gateio.ws/api/v4/spot/tickers",
                            null, "currency_pair", "_USDT", set, ct);
                        break;
                    case "KuCoin":
                        await LoadKucoinSymbolsAsync(set, ct);
                        break;
                    case "Bitget":
                        await LoadBitgetSymbolsAsync(set, ct);
                        break;
                }
            }
            catch
            {
                // Keep empty set if exchange temporarily unreachable.
            }

            if (set.Count > 0)
            {
                _symbolCache[exchange] = set;
            }
            return set;
        }
        finally
        {
            sem.Release();
        }
    }

    private async Task LoadSymbolsFromJsonArrayAsync(
        string url, string? arrayProp, string symProp, string suffix, HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var arr = arrayProp is null ? doc.RootElement : doc.RootElement.GetProperty(arrayProp);
        if (arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
        {
            if (!el.TryGetProperty(symProp, out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^suffix.Length].ToUpperInvariant());
            }
        }
    }

    private async Task LoadBybitSymbolsAsync(HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("https://api.bybit.com/v5/market/tickers?category=spot", ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("result", out var res) ||
            !res.TryGetProperty("list", out var list)) return;
        foreach (var el in list.EnumerateArray())
        {
            if (!el.TryGetProperty("symbol", out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^4].ToUpperInvariant());
            }
        }
    }

    private async Task LoadOkxSymbolsAsync(HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("https://www.okx.com/api/v5/market/tickers?instType=SPOT", ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return;
        foreach (var el in data.EnumerateArray())
        {
            if (!el.TryGetProperty("instId", out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith("-USDT", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^5].ToUpperInvariant());
            }
        }
    }

    private async Task LoadCoinbaseSymbolsAsync(HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("https://api.exchange.coinbase.com/products", ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (!el.TryGetProperty("id", out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith("-USD", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^4].ToUpperInvariant());
            }
        }
    }

    private async Task LoadKucoinSymbolsAsync(HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("https://api.kucoin.com/api/v1/market/allTickers", ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("ticker", out var list)) return;
        foreach (var el in list.EnumerateArray())
        {
            if (!el.TryGetProperty("symbol", out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith("-USDT", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^5].ToUpperInvariant());
            }
        }
    }

    private async Task LoadBitgetSymbolsAsync(HashSet<string> target, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("https://api.bitget.com/api/v2/spot/market/tickers", ct);
        if (!resp.IsSuccessStatusCode) return;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return;
        foreach (var el in data.EnumerateArray())
        {
            if (!el.TryGetProperty("symbol", out var p)) continue;
            var s = p.GetString();
            if (!string.IsNullOrEmpty(s) && s.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
            {
                target.Add(s[..^4].ToUpperInvariant());
            }
        }
    }

    private static bool TryReadDecimal(JsonElement element, string propertyName, out decimal value)
    {
        value = 0m;
        if (!element.TryGetProperty(propertyName, out var prop)) return false;

        if (prop.ValueKind == JsonValueKind.String)
        {
            return decimal.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out value);
        }
        if (prop.ValueKind == JsonValueKind.Number)
        {
            return prop.TryGetDecimal(out value);
        }
        return false;
    }

    public void Dispose() => _http.Dispose();
}
