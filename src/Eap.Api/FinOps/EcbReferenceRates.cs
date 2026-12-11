using System.Globalization;
using System.Xml.Linq;
using Eap.Core.FinOps;

namespace Eap.Api.FinOps;

/// <summary>
/// Lecture du flux quotidien des taux de référence de la BCE (eurofxref-daily.xml). Le flux donne la valeur d'un euro
/// en dollars ; on en déduit celle d'un dollar en euros.
/// </summary>
public static class EcbReferenceRates
{
    public const string DailyFeed = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";

    /// <exception cref="FormatException">Flux illisible, sans cours du dollar ou avec un cours hors de toute vraisemblance.</exception>
    public static EuroConversion ParseUsdToEur(string xml)
    {
        var cubes = XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Cube").ToList();
        var day = cubes.FirstOrDefault(c => c.Attribute("time") is not null)?.Attribute("time")?.Value
            ?? throw new FormatException("Flux BCE sans date.");
        var usd = cubes.FirstOrDefault(c => c.Attribute("currency")?.Value == "USD")?.Attribute("rate")?.Value
            ?? throw new FormatException("Flux BCE sans cours du dollar.");

        var eurToUsd = decimal.Parse(usd, NumberStyles.Number, CultureInfo.InvariantCulture);
        if (eurToUsd is < 0.3m or > 3m)
            throw new FormatException($"Cours du dollar invraisemblable : {usd}.");
        return EuroConversion.Create(Math.Round(1m / eurToUsd, 6), DateOnly.Parse(day, CultureInfo.InvariantCulture));
    }
}
