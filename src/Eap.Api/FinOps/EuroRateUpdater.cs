using Eap.Core.FinOps;

namespace Eap.Api.FinOps;

/// <summary>
/// Met à jour le taux euro à partir du flux de la BCE : au démarrage, puis toutes les 6 heures (la BCE publie vers 16 h,
/// heure de Francfort, les jours ouvrés). En cas d'échec, le dernier taux connu reste en vigueur.
/// </summary>
public sealed class EuroRateUpdater(
    HttpClient http, EuroRateProvider rates, Uri source, TimeProvider time, ILogger<EuroRateUpdater> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RefreshAsync(stoppingToken);
    }

    /// <summary>Une lecture du flux. Ne lève pas d'exception, sauf annulation.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            var rate = EcbReferenceRates.ParseUsdToEur(await http.GetStringAsync(source, ct));
            if (rates.TryUpdate(rate))
                logger.LogInformation("Taux euro mis à jour : 1 USD = {Rate} EUR (BCE, {Date}).", rate.UsdToEur, rate.RateDate);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var kept = rates.Current;
            logger.LogWarning(ex, "Taux euro non mis à jour ; taux conservé : {Rate} ({Date}).", kept.UsdToEur, kept.RateDate);
        }
    }
}
