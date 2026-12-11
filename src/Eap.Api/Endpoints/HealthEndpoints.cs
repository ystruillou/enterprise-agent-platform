using Eap.Core.Agents;

namespace Eap.Api.Endpoints;

/// <summary>Sonde de disponibilité : ouverte, n'expose que le nombre d'agents chargés.</summary>
public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", (AgentRegistry registry) => Results.Ok(new { status = "ok", agents = registry.All.Count }));
        return app;
    }
}
