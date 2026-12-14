using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Application.Tax;

/// <summary>
/// Breakdown of calculated taxes conforming to standard tax splits.
/// </summary>
public sealed record TaxBreakdown(
    decimal Rate,
    decimal TaxableAmount,
    decimal TotalTax,
    decimal Cgst,
    decimal Sgst,
    decimal Igst);

/// <summary>
/// Centralized authoritative tax calculation service for SharannOS.
/// Eliminates hardcoded tax percentages throughout controllers and services.
/// All calculations use configurable TaxOptions, decimal precision, and explicit MidpointRounding.AwayFromZero.
/// </summary>
public class TaxService
{
    private readonly TaxOptions _options;

    public TaxService(IOptions<TaxOptions>? options = null)
    {
        _options = options?.Value ?? new TaxOptions();
    }

    public TaxService(TaxOptions options)
    {
        _options = options ?? new TaxOptions();
    }

    public TaxOptions Options => _options;

    /// <summary>
    /// Computes the applicable room tax based on the booked nightly room tariff using configured rates.
    /// Supports property-specific overrides when provided.
    /// </summary>
    public TaxBreakdown CalculateRoomTax(
        decimal nightlyRate,
        decimal taxableAmount,
        bool isInterState = false,
        decimal? customStandardRate = null,
        decimal? customLuxuryRate = null,
        decimal? customThreshold = null)
    {
        var threshold = customThreshold ?? _options.LuxuryThreshold;
        var standardRate = customStandardRate ?? _options.RoomStandardRate;
        var luxuryRate = customLuxuryRate ?? _options.RoomLuxuryRate;

        var rate = nightlyRate >= threshold ? luxuryRate : standardRate;
        return ComputeBreakdown(taxableAmount, rate, isInterState);
    }

    /// <summary>
    /// Computes food and beverage tax based on configured food rate.
    /// </summary>
    public TaxBreakdown CalculateFoodTax(decimal taxableAmount, bool isInterState = false, decimal? customFoodRate = null)
    {
        return ComputeBreakdown(taxableAmount, customFoodRate ?? _options.FoodRate, isInterState);
    }

    /// <summary>
    /// Computes ancillary service tax (laundry, spa, minibar).
    /// </summary>
    public TaxBreakdown CalculateServiceTax(decimal taxableAmount, bool isInterState = false, decimal? customServiceRate = null)
    {
        return ComputeBreakdown(taxableAmount, customServiceRate ?? _options.ServiceRate, isInterState);
    }

    /// <summary>
    /// Deterministic tax calculation using explicit MidpointRounding.AwayFromZero and configured precision.
    /// </summary>
    public TaxBreakdown ComputeBreakdown(decimal taxableAmount, decimal rate, bool isInterState = false)
    {
        if (taxableAmount <= 0 || rate <= 0)
        {
            return new TaxBreakdown(0m, Math.Max(0m, taxableAmount), 0m, 0m, 0m, 0m);
        }

        var totalTax = decimal.Round(taxableAmount * rate, _options.CurrencyPrecision, MidpointRounding.AwayFromZero);

        if (isInterState)
        {
            return new TaxBreakdown(rate, taxableAmount, totalTax, 0m, 0m, totalTax);
        }

        // Split equally between CGST and SGST (or local/state halves)
        var halfTax = decimal.Round(totalTax / 2m, _options.CurrencyPrecision, MidpointRounding.AwayFromZero);
        var secondHalfTax = totalTax - halfTax; // Guarantees half1 + half2 == totalTax exactly without rounding drift

        return new TaxBreakdown(rate, taxableAmount, totalTax, halfTax, secondHalfTax, 0m);
    }
}
