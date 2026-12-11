using Eap.Api.Observability;
using Eap.Core.Agents;
using Eap.Core.Models;
using Google.Apis.Auth.OAuth2;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Eap.Api.Hosting;

/// <summary>
/// Traçabilité OpenTelemetry. Destinations possibles : Cloud Trace (Google Cloud), et toute destination OTLP
/// (Jaeger, Langfuse…) si OTEL_EXPORTER_OTLP_ENDPOINT est défini. Sans destination, les traces ne sortent pas.
/// Le contenu des prompts et des réponses n'est jamais tracé (EnableSensitiveData = false, voir ChatClientFactory).
/// </summary>
public static class ObservabilityServices
{
    public static IServiceCollection AddTracing(this IServiceCollection services, IConfiguration config)
    {
        var cloudTrace = config.GetValue<bool>("Observability:CloudTrace");
        var gcpProject = config["Gcp:ProjectId"];
        if (cloudTrace && string.IsNullOrWhiteSpace(gcpProject))
            throw new InvalidOperationException("Gcp:ProjectId est obligatoire avec Observability:CloudTrace.");

        // Les échecs internes d'OpenTelemetry (export refusé…) sont recopiés dans les journaux : sans cela, ils sont muets.
        // Gardé par le conteneur de services : un écouteur collecté par le GC cesserait d'écouter.
        services.AddSingleton(new OpenTelemetryErrorListener());

        services.AddOpenTelemetry()
            .ConfigureResource(r =>
            {
                r.AddService("enterprise-agent-platform");
                if (cloudTrace) r.AddAttributes([new("gcp.project_id", gcpProject!)]); // projet de destination des traces
            })
            .WithTracing(t =>
            {
                t.AddSource(AgentRunner.Activity.Name, ChatClientFactory.TelemetrySource)
                 .AddAspNetCoreInstrumentation()
                 .AddHttpClientInstrumentation();
                // Cloud Trace : authentifié par le compte de service de Cloud Run (aucune clé).
                if (cloudTrace)
                    t.AddCloudTraceExporter(GoogleCredential.GetApplicationDefault().CreateScoped(GoogleAuthHandler.Scope));
                if (!string.IsNullOrEmpty(config["OTEL_EXPORTER_OTLP_ENDPOINT"]))
                    t.AddOtlpExporter();
            });
        return services;
    }
}
