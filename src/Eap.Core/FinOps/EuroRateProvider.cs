namespace Eap.Core.FinOps;

/// <summary>
/// Taux de conversion en vigueur, partagé par toutes les requêtes. Part du taux configuré ; un service de mise à jour
/// (taux de référence de la BCE) le remplace chaque jour ouvré. Un taux plus ancien que le taux en place est ignoré.
/// </summary>
public sealed class EuroRateProvider(EuroConversion initial)
{
    private EuroConversion current = initial;

    public EuroConversion Current => Volatile.Read(ref current);

    /// <returns>Vrai si le taux a été remplacé : taux daté, pas plus ancien que le taux en place, et différent de lui.</returns>
    public bool TryUpdate(EuroConversion rate)
    {
        var now = Current;
        if (rate.RateDate is not { } date || date < now.RateDate || rate == now)
            return false;
        Volatile.Write(ref current, rate);
        return true;
    }
}
