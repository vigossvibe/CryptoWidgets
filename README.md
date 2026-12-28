# CryptoWidgets для Windows 11

<p align="center">
  <img src="CryptoWidgets/Assets/app.png" alt="CryptoWidgets 3D Icon" width="128" />
</p>

Лёгкие настольные виджеты для Windows 11 (**WPF / .NET 10**), позволяющие отслеживать курсы криптоактивов в реальном времени прямо поверх рабочего стола.

## Скриншоты

<p align="center">
  <img src="docs/screenshots/main-dark.png" alt="Главный виджет — тёмная тема" width="320" />
  &nbsp;&nbsp;&nbsp;
  <img src="docs/screenshots/main-light.png" alt="Главный виджет — светлая тема" width="320" />
</p>

<p align="center">
  <img src="docs/screenshots/settings-v2.png" alt="Окно настроек CryptoWidgets" width="420" />
</p>

## Возможности

- **Мультибиржевые котировки в реальном времени** — публичные REST API без ключей для 8 бирж:
  - **Binance**
  - **Bybit**
  - **OKX**
  - **Coinbase**
  - **MEXC**
  - **Gate.io**
  - **KuCoin**
  - **Bitget**
- **Выбор биржи и живой поиск тикеров** — при вводе тикера (например, `BTC`, `AERO`, `SUI`) подбираются доступные пары по всем или по выбранной бирже. Одну и ту же монету можно отслеживать одновременно на разных биржах.
- **Добавление, удаление и сортировка активов** — управление списком и быстрые кнопки популярных монет в окне настроек (`⚙`).
- **Отдельные мини-виджеты** — кнопка `⧉` выносит выбранный актив в компактный независимый виджет с сохранением позиции.
- **Частота проверки цены** — готовые пресеты (`2`, `5`, `10`, `30`, `60` сек) или произвольный интервал от `2` до `3600` сек.
- **Тёмная и светлая темы** — мгновенное переключение в шапке виджета (`☀`/`☾`), в трее или в настройках.
- **Закрепление поверх окон** — кнопка `📌` и переключатель в настройках (`Topmost`).
- **Прозрачность виджетов** — ползунок от `55%` до `100%`.
- **Автозагрузка с Windows** — переключатель в настройках (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, права администратора не требуются).
- **Иконка в системном трее** — быстрый доступ к показу/скрытию, обновлению, теме, закреплению, настройкам и выходу.
- **Автосохранение** — настройки, список активов и координаты всех окон сохраняются в `%LOCALAPPDATA%\CryptoWidgets\settings.json`.

## Структура проекта

```text
CryptoWidgets/
├── App.xaml(.cs)             # Жизненный цикл, трей, таймер обновления, single-instance
├── MainWindow.xaml(.cs)      # Основной плавающий виджет со списком активов
├── MiniWidgetWindow.xaml(.cs)# Компактный виджет для одного актива
├── SettingsWindow.xaml(.cs)  # Окно настроек, поиск тикеров, выбор биржи
├── Models/
│   ├── AppSettings.cs        # Хранение и миграция настроек (JSON)
│   └── CryptoAsset.cs        # Модель актива с форматированием цены и 24ч %
├── Services/
│   ├── PriceService.cs       # Запросы котировок и поиск тикеров по 8 биржам
│   ├── ThemeManager.cs       # Переключение тёмной и светлой тем
│   └── AutoStartService.cs   # Управление автозагрузкой Windows
└── Themes/
    ├── DarkTheme.xaml
    └── LightTheme.xaml
```

## Сборка и запуск

### Требования
- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (только для сборки из исходников)

### Запуск из исходников
```powershell
dotnet run --project CryptoWidgets
```

### Сборка Release
```powershell
dotnet build CryptoWidgets\CryptoWidgets.csproj -c Release
```

### Сборка одного автономного `.exe` (без установки .NET)
```powershell
dotnet publish CryptoWidgets\CryptoWidgets.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o publish
```
Готовый файл появится в `publish\CryptoWidgets.exe`.

> При первом запуске неподписанного `.exe` Windows SmartScreen может показать предупреждение — нажмите **«Подробнее» → «Выполнить в любом случае»**.

## Лицензия
MIT
