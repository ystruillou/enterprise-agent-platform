namespace Eap.Core.FinOps;

/// <summary>
/// Conversion des coûts en euros pour l'affichage. Les fournisseurs facturent en dollars : le registre garde les montants
/// en USD, la conversion se fait à la lecture, au taux configuré (taux de référence de la BCE, daté).
/// </summary>
/// <param name="UsdToEur">Valeur d'un dollar en euros.</param>
/// <param name="RateDate">Date du taux, affichée avec les montants.</param>
public sealed record EuroConversion(decimal UsdToEur, DateOnly? RateDate)
{
    public decimal ToEur(decimal usd) => Math.Round(usd * UsdToEur, 6, MidpointRounding.AwayFromZero);

    public static EuroConversion Create(decimal usdToEur, DateOnly? rateDate) => usdToEur > 0
        ? new(usdToEur, rateDate)
        : throw new ArgumentOutOfRangeException(nameof(usdToEur), "FinOps:UsdToEur doit être strictement positif.");
}
