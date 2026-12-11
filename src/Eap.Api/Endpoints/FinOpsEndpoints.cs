using Eap.Api.Contracts;
using Eap.Api.Identity;
using Eap.Core.FinOps;

namespace Eap.Api.Endpoints;

/// <summary>Tableau de bord des coûts : consommation agrégée d'une journée, réservée aux administrateurs.</summary>
public static class FinOpsEndpoints
{
    public static IEndpointRouteBuilder MapFinOpsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/finops/usage", UsageAsync);
        return app;
    }

    private static async Task<IResult> UsageAsync(HttpContext http, IUsageLedger ledger, TimeProvider time, DateOnly? day,
        CancellationToken ct)
    {
        // Consommation de tous les utilisateurs et coûts : réservé aux administrateurs.
        if (!http.Caller().IsAdmin)
            return Results.Json(new ErrorResponse("Réservé aux administrateurs."), statusCode: StatusCodes.Status403Forbidden);

        var d = day ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        return Results.Ok(UsageReport.From(d, await ledger.SummarizeAsync(d, ct)));
    }
}
