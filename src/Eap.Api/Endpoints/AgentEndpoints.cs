using Eap.Api.Contracts;
using Eap.Api.Identity;
using Eap.Core.Agents;
using Eap.Core.FinOps;
using Eap.Core.Models;

namespace Eap.Api.Endpoints;

/// <summary>Routes des agents : registre et conversation. La logique est dans <see cref="AgentRunner"/>.</summary>
public static class AgentEndpoints
{
    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/agents", ListAgents);
        app.MapPost("/agents/{id}/chat", ChatAsync);
        return app;
    }

    /// <summary>Registre public des agents (vue « fiche agent », sans le prompt).</summary>
    private static IEnumerable<AgentSummary> ListAgents(AgentRegistry registry) =>
        registry.All.OrderBy(a => a.Id).Select(AgentSummary.From);

    private static async Task<IResult> ChatAsync(string id, ChatRequest request, HttpContext http,
        AgentRegistry registry, AgentRunner runner, EuroRateProvider rates, ILogger<AgentRunner> logger, CancellationToken ct)
    {
        if (registry.Find(id) is not { } agent)
            return Results.NotFound(new ErrorResponse($"Agent inconnu : {id}"));
        if (!request.IsValid)
            return Results.BadRequest(new ErrorResponse($"Le message doit contenir entre 1 et {ChatRequest.MaxLength} caractères."));

        try
        {
            // Identité établie par CallerIdentityMiddleware : sert aux quotas par utilisateur (requêtes, tokens).
            var caller = http.Caller();
            var reply = await runner.AskAsync(agent, caller.UserId, request.Message, caller.DailyTokenLimit, ct);
            return Results.Ok(ChatResponse.From(reply, rates.Current));
        }
        catch (QuotaExceededException ex)
        {
            return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status429TooManyRequests);
        }
        catch (ModelProviderException ex)
        {
            // Pas de pile d'exception ni de contenu externe dans les journaux : seulement des champs maîtrisés.
            logger.LogError("Échec du fournisseur {Provider} / {Model} pour l'agent {AgentId} : HTTP {HttpStatus} {ProviderErrorCode} ({ExceptionType})",
                ex.Provider, ex.Model, id, ex.HttpStatus, ex.ProviderErrorCode, ex.InnerException?.GetType().Name);
            return Results.Json(new ErrorResponse("Le service de modèle est momentanément indisponible. Réessayez plus tard."),
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Registre de consommation ou autre dépendance indisponible : refus propre, sans détail au client.
            logger.LogError("Dépendance indisponible pour l'agent {AgentId} ({ExceptionType})", id, ex.GetType().Name);
            return Results.Json(new ErrorResponse("Service momentanément indisponible. Réessayez plus tard."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
