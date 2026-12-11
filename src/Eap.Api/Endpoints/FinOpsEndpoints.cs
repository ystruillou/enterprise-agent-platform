using Eap.Api.Contracts;
using Eap.Api.Identity;
using Eap.Core.FinOps;

namespace Eap.Api.Endpoints;

/// <summary>
/// Tableau des coûts d'une journée. Chaque utilisateur voit sa propre consommation ; un administrateur voit en plus
/// celle de tous les utilisateurs (<c>scope=all</c>, par défaut pour lui).
/// </summary>
public static class FinOpsEndpoints
{
    public static IEndpointRouteBuilder MapFinOpsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/finops/usage", UsageAsync);
        return app;
    }

    private static async Task<IResult> UsageAsync(HttpContext http, IUsageLedger ledger, EuroRateProvider rates, TimeProvider time,
        DateOnly? day, string? scope, CancellationToken ct)
    {
        var caller = http.Caller();
        var all = scope switch
        {
            null or "" => caller.IsAdmin,
            "all" => true,
            "me" => false,
            _ => (bool?)null,
        };
        if (all is null)
            return Results.BadRequest(new ErrorResponse("scope : « me » ou « all »."));
        // La consommation des autres utilisateurs est réservée aux administrateurs.
        if (all.Value && !caller.IsAdmin)
            return Results.Json(new ErrorResponse("Réservé aux administrateurs."), statusCode: StatusCodes.Status403Forbidden);

        var d = day ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var lines = all.Value
            ? await ledger.SummarizeAsync(d, ct)
            : await ledger.SummarizeForUserAsync(d, caller.UserId, ct);
        return Results.Ok(UsageReport.From(d, all.Value ? UsageReport.AllUsers : UsageReport.CurrentUser, lines, rates.Current));
    }
}
