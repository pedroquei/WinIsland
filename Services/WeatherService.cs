using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using WinIsland.Models;

namespace WinIsland.Services;

/// <summary>
/// Fetches live temperature and weather condition icons via Open-Meteo (no API key required)
/// using Native AOT-safe JsonDocument parsing and user-configured city/location.
/// </summary>
internal sealed class WeatherService : IDisposable
{
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly SettingsService _settings;
    private readonly HttpClient _httpClient;
    private readonly DispatcherQueueTimer _refreshTimer;

    private string? _cachedQuery;
    private double? _cachedLat;
    private double? _cachedLon;
    private string _cachedLocationName = string.Empty;
    private bool _disposed;

    public WeatherInfo CurrentWeather { get; private set; } = WeatherInfo.Empty;
    public string LastStatusMessage { get; private set; } = "Informe sua cidade nas configurações";

    public event Action<WeatherInfo, string>? WeatherUpdated;

    public WeatherService(DispatcherQueue dispatcherQueue, SettingsService settings)
    {
        _dispatcherQueue = dispatcherQueue;
        _settings = settings;

        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WinIsland/1.0");

        _refreshTimer = dispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMinutes(20);
        _refreshTimer.IsRepeating = true;
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync(forceGeocode: false);
    }

    public void Initialize()
    {
        if (_disposed)
        {
            return;
        }

        _refreshTimer.Start();
        if (!string.IsNullOrWhiteSpace(_settings.Current.WeatherLocation))
        {
            _ = RefreshAsync(forceGeocode: true);
        }
    }

    public Task RefreshForNewLocationAsync() => RefreshAsync(forceGeocode: true);

    public async Task SelectLocationAsync(LocationSuggestion suggestion)
    {
        if (_disposed)
        {
            return;
        }

        string displayLoc = suggestion.DisplayName;
        _cachedQuery = displayLoc;
        _cachedLat = suggestion.Latitude;
        _cachedLon = suggestion.Longitude;
        _cachedLocationName = displayLoc;

        _settings.Update(s =>
        {
            s.WeatherLocation = displayLoc;
            s.WeatherResolvedName = displayLoc;
        });

        await RefreshAsync(forceGeocode: false);
    }

    public async Task<IReadOnlyList<LocationSuggestion>> SearchLocationsAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        if (_disposed || trimmed.Length < 2)
        {
            return [];
        }

        try
        {
            string url =
                $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(trimmed)}&count=6&language=pt&format=json";
            using var resp = await _httpClient.GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (!doc.RootElement.TryGetProperty("results", out var resultsEl) ||
                resultsEl.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var list = new List<LocationSuggestion>(6);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in resultsEl.EnumerateArray())
            {
                if (!item.TryGetProperty("latitude", out var latEl) ||
                    !item.TryGetProperty("longitude", out var lonEl) ||
                    !item.TryGetProperty("name", out var nameEl))
                {
                    continue;
                }

                string name = nameEl.GetString()?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                string admin1 = item.TryGetProperty("admin1", out var admEl) ? admEl.GetString()?.Trim() ?? string.Empty : string.Empty;
                string country = item.TryGetProperty("country_code", out var ccEl) ? ccEl.GetString()?.Trim() ?? string.Empty : string.Empty;

                var suggestion = new LocationSuggestion(
                    Name: name,
                    Admin1: admin1,
                    CountryCode: country,
                    Latitude: latEl.GetDouble(),
                    Longitude: lonEl.GetDouble());

                if (seen.Add($"{suggestion.DisplayName}|{country}"))
                {
                    list.Add(suggestion);
                    if (list.Count >= 5)
                    {
                        break;
                    }
                }
            }

            return list;
        }
        catch
        {
            return [];
        }
    }

    public async Task RefreshAsync(bool forceGeocode)
    {
        if (_disposed)
        {
            return;
        }

        string query = _settings.Current.WeatherLocation?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            _cachedQuery = null;
            _cachedLat = null;
            _cachedLon = null;
            _cachedLocationName = string.Empty;
            if (!string.IsNullOrEmpty(_settings.Current.WeatherResolvedName))
            {
                _settings.Update(s => s.WeatherResolvedName = string.Empty);
            }

            CurrentWeather = WeatherInfo.Empty;
            LastStatusMessage = "Defina sua cidade para ver o clima";
            EmitUpdate();
            return;
        }

        try
        {
            bool needsGeocode = forceGeocode ||
                                _cachedLat is null ||
                                _cachedLon is null ||
                                !string.Equals(_cachedQuery, query, StringComparison.OrdinalIgnoreCase);

            if (needsGeocode)
            {
                string geoUrl =
                    $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query)}&count=1&language=pt&format=json";
                using var geoResp = await _httpClient.GetAsync(geoUrl);
                if (!geoResp.IsSuccessStatusCode)
                {
                    LastStatusMessage = "Erro ao buscar localização";
                    EmitUpdate();
                    return;
                }

                await using var geoStream = await geoResp.Content.ReadAsStreamAsync();
                using var geoDoc = await JsonDocument.ParseAsync(geoStream);

                if (!geoDoc.RootElement.TryGetProperty("results", out var resultsEl) ||
                    resultsEl.ValueKind != JsonValueKind.Array ||
                    resultsEl.GetArrayLength() == 0)
                {
                    LastStatusMessage = $"Local \"{query}\" não encontrado";
                    CurrentWeather = WeatherInfo.Empty;
                    EmitUpdate();
                    return;
                }

                var first = resultsEl[0];
                double lat = first.GetProperty("latitude").GetDouble();
                double lon = first.GetProperty("longitude").GetDouble();
                string name = first.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? query : query;
                string country = first.TryGetProperty("country_code", out var ccEl) ? ccEl.GetString() ?? string.Empty : string.Empty;
                string admin1 = first.TryGetProperty("admin1", out var admEl) ? admEl.GetString() ?? string.Empty : string.Empty;

                string displayLoc = !string.IsNullOrWhiteSpace(admin1) && !string.Equals(admin1, name, StringComparison.OrdinalIgnoreCase)
                    ? $"{name}, {admin1}"
                    : (!string.IsNullOrWhiteSpace(country) ? $"{name}, {country}" : name);

                _cachedQuery = query;
                _cachedLat = lat;
                _cachedLon = lon;
                _cachedLocationName = displayLoc;

                _settings.Update(s => s.WeatherResolvedName = displayLoc);
            }

            if (_cachedLat is not double targetLat || _cachedLon is not double targetLon)
            {
                return;
            }

            string latStr = targetLat.ToString("0.####", CultureInfo.InvariantCulture);
            string lonStr = targetLon.ToString("0.####", CultureInfo.InvariantCulture);
            string forecastUrl =
                $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}&current=temperature_2m,relative_humidity_2m,apparent_temperature,precipitation_probability,weather_code,wind_speed_10m,is_day&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&forecast_days=1&timezone=auto";

            using var wxResp = await _httpClient.GetAsync(forecastUrl);
            if (!wxResp.IsSuccessStatusCode)
            {
                LastStatusMessage = "Não foi possível atualizar o clima";
                EmitUpdate();
                return;
            }

            await using var wxStream = await wxResp.Content.ReadAsStreamAsync();
            using var wxDoc = await JsonDocument.ParseAsync(wxStream);

            if (!wxDoc.RootElement.TryGetProperty("current", out var currentEl))
            {
                return;
            }

            double temp = currentEl.GetProperty("temperature_2m").GetDouble();
            int wmoCode = currentEl.GetProperty("weather_code").GetInt32();
            bool isDay = currentEl.TryGetProperty("is_day", out var dayEl) && dayEl.GetInt32() == 1;

            int humidity = currentEl.TryGetProperty("relative_humidity_2m", out var humEl)
                ? (int)Math.Round(humEl.GetDouble(), MidpointRounding.AwayFromZero)
                : 0;
            double apparentTemp = currentEl.TryGetProperty("apparent_temperature", out var appEl)
                ? appEl.GetDouble()
                : temp;
            double windSpeed = currentEl.TryGetProperty("wind_speed_10m", out var windEl)
                ? windEl.GetDouble()
                : 0;

            int rainChance = currentEl.TryGetProperty("precipitation_probability", out var rainEl)
                ? Math.Clamp((int)Math.Round(rainEl.GetDouble(), MidpointRounding.AwayFromZero), 0, 100)
                : -1;

            int roundedTemp = (int)Math.Round(temp, MidpointRounding.AwayFromZero);
            int minTemp = roundedTemp;
            int maxTemp = roundedTemp;

            if (wxDoc.RootElement.TryGetProperty("daily", out var dailyEl))
            {
                if (dailyEl.TryGetProperty("temperature_2m_min", out var minArr) &&
                    minArr.ValueKind == JsonValueKind.Array &&
                    minArr.GetArrayLength() > 0)
                {
                    minTemp = (int)Math.Round(minArr[0].GetDouble(), MidpointRounding.AwayFromZero);
                }

                if (dailyEl.TryGetProperty("temperature_2m_max", out var maxArr) &&
                    maxArr.ValueKind == JsonValueKind.Array &&
                    maxArr.GetArrayLength() > 0)
                {
                    maxTemp = (int)Math.Round(maxArr[0].GetDouble(), MidpointRounding.AwayFromZero);
                }

                if (rainChance < 0 &&
                    dailyEl.TryGetProperty("precipitation_probability_max", out var dailyRainArr) &&
                    dailyRainArr.ValueKind == JsonValueKind.Array &&
                    dailyRainArr.GetArrayLength() > 0)
                {
                    rainChance = Math.Clamp((int)Math.Round(dailyRainArr[0].GetDouble(), MidpointRounding.AwayFromZero), 0, 100);
                }
            }

            if (rainChance < 0)
            {
                rainChance = 0;
            }

            var (glyph, conditionText, accentHex) = MapWmoCondition(wmoCode, isDay);
            int roundedApparent = (int)Math.Round(apparentTemp, MidpointRounding.AwayFromZero);
            int roundedWind = (int)Math.Round(windSpeed, MidpointRounding.AwayFromZero);

            CurrentWeather = new WeatherInfo(
                HasData: true,
                TemperatureText: $"{roundedTemp}°",
                ConditionText: conditionText,
                LocationName: _cachedLocationName,
                Glyph: glyph,
                AccentHex: accentHex,
                PrecipitationProbabilityPercent: rainChance,
                ApparentTempText: $"{roundedApparent}°",
                MinMaxTempText: $"{minTemp}° / {maxTemp}°",
                HumidityText: $"{humidity}%",
                WindSpeedText: $"{roundedWind} km/h");

            LastStatusMessage = $"{_cachedLocationName} · {roundedTemp}°C · {conditionText}";
            EmitUpdate();
        }
        catch
        {
            if (!_disposed)
            {
                LastStatusMessage = "Sem conexão para atualizar o clima";
                EmitUpdate();
            }
        }
    }

    private void EmitUpdate()
    {
        if (_disposed)
        {
            return;
        }

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed)
            {
                WeatherUpdated?.Invoke(CurrentWeather, LastStatusMessage);
            }
        });
    }

    private static (string Glyph, string ConditionText, string AccentHex) MapWmoCondition(int code, bool isDay) => code switch
    {
        0 => isDay
            ? ("\uE472", "Céu limpo", "#FBBF24")      // Phosphor sun
            : ("\uE330", "Noite limpa", "#93C5FD"),   // Phosphor moon

        1 or 2 => isDay
            ? ("\uE540", "Parcialmente nublado", "#FCD34D") // Phosphor cloud-sun
            : ("\uE53E", "Parcialmente nublado", "#93C5FD"), // Phosphor cloud-moon

        3 => ("\uE1AA", "Nublado", "#CBD5E1"),        // Phosphor cloud

        45 or 48 => ("\uE53C", "Neblina", "#94A3B8"), // Phosphor cloud-fog

        51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 =>
            ("\uE1B4", "Chuva", "#38BDF8"),           // Phosphor cloud-rain

        71 or 73 or 75 or 77 or 85 or 86 =>
            ("\uE1B8", "Neve", "#E0F2FE"),            // Phosphor cloud-snow

        95 or 96 or 99 =>
            ("\uE1B2", "Trovoada", "#F59E0B"),        // Phosphor cloud-lightning

        _ => isDay
            ? ("\uE540", "Variável", "#E4E4E7")
            : ("\uE53E", "Variável", "#CBD5E1")
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _refreshTimer.Stop();
        _httpClient.Dispose();
    }
}
