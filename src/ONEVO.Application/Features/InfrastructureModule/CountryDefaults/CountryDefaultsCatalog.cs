using ONEVO.Application.Features.InfrastructureModule.CountryDefaults.Queries.GetCountryDefaults;

namespace ONEVO.Application.Features.InfrastructureModule.CountryDefaults;

/// <summary>The supported country list with each country's timezones and currencies. Shared by the
/// country-defaults reference endpoint (keyed by ISO 3166-1 alpha-2, as the admin wizard calls it) and
/// the legal entity defaults seeder (legal entities store alpha-3, so both codes are accepted).</summary>
public static class CountryDefaultsCatalog
{
    private static readonly Dictionary<string, CountryDefaultsDto> ByAlpha2 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LK"] = new("LK", "Sri Lanka", "Asia/Colombo",
            ["Asia/Colombo"], "LKR",
            [new("LKR", "Sri Lankan Rupee", "Rs")]),
        ["US"] = new("US", "United States", "America/New_York",
            ["America/New_York","America/Chicago","America/Denver","America/Los_Angeles","America/Phoenix","America/Anchorage","Pacific/Honolulu"], "USD",
            [new("USD", "US Dollar", "$")]),
        ["GB"] = new("GB", "United Kingdom", "Europe/London",
            ["Europe/London"], "GBP",
            [new("GBP", "British Pound", "£")]),
        ["IN"] = new("IN", "India", "Asia/Kolkata",
            ["Asia/Kolkata"], "INR",
            [new("INR", "Indian Rupee", "₹")]),
        ["AU"] = new("AU", "Australia", "Australia/Sydney",
            ["Australia/Sydney","Australia/Melbourne","Australia/Brisbane","Australia/Perth","Australia/Adelaide","Australia/Darwin"], "AUD",
            [new("AUD", "Australian Dollar", "A$")]),
        ["SG"] = new("SG", "Singapore", "Asia/Singapore",
            ["Asia/Singapore"], "SGD",
            [new("SGD", "Singapore Dollar", "S$")]),
        ["AE"] = new("AE", "United Arab Emirates", "Asia/Dubai",
            ["Asia/Dubai"], "AED",
            [new("AED", "UAE Dirham", "د.إ")]),
        ["DE"] = new("DE", "Germany", "Europe/Berlin",
            ["Europe/Berlin"], "EUR",
            [new("EUR", "Euro", "€")]),
        ["FR"] = new("FR", "France", "Europe/Paris",
            ["Europe/Paris"], "EUR",
            [new("EUR", "Euro", "€")]),
        ["CA"] = new("CA", "Canada", "America/Toronto",
            ["America/Toronto","America/Vancouver","America/Winnipeg","America/Halifax"], "CAD",
            [new("CAD", "Canadian Dollar", "C$")]),
    };

    private static readonly Dictionary<string, string> Alpha3ToAlpha2 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LKA"] = "LK",
        ["USA"] = "US",
        ["GBR"] = "GB",
        ["IND"] = "IN",
        ["AUS"] = "AU",
        ["SGP"] = "SG",
        ["ARE"] = "AE",
        ["DEU"] = "DE",
        ["FRA"] = "FR",
        ["CAN"] = "CA",
    };

    /// <summary>Looks up a country by its alpha-2 or alpha-3 code.</summary>
    public static CountryDefaultsDto? Find(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode))
            return null;

        var code = countryCode.Trim();
        if (code.Length == 3 && Alpha3ToAlpha2.TryGetValue(code, out var alpha2))
            code = alpha2;

        return ByAlpha2.TryGetValue(code, out var defaults) ? defaults : null;
    }

    /// <summary>The country's timezone when it has exactly one; null when the country is unknown or
    /// spans several zones (the admin then picks one in the setup checklist).</summary>
    public static string? SingleTimezoneFor(string? countryCode) =>
        Find(countryCode) is { Timezones.Count: 1 } defaults ? defaults.Timezones[0] : null;
}
