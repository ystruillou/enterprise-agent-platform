using Google.Apis.Auth.OAuth2;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;

namespace Eap.Api.Observability;

/// <summary>Export des traces vers Google Cloud Trace (point d'entrée OTLP de Google).</summary>
public static class CloudTraceExporter
{
    public static readonly Uri Endpoint = new("https://telemetry.googleapis.com/v1/traces");
    public const string OptionsName = "cloudtrace";

    /// <summary>
    /// Export OTLP vers Cloud Trace, authentifié par une fabrique de client propre à CET exportateur. Pas de client nommé
    /// partagé (« OtlpTraceExporter ») : tous les exportateurs OTLP l'utiliseraient, et le jeton Google partirait vers une
    /// autre destination configurée (Langfuse…). Testé avec et sans IHttpClientFactory (CloudTraceExporterTests).
    /// </summary>
    /// <param name="primaryHandler">Pour les tests : remplace l'appel réseau.</param>
    public static TracerProviderBuilder AddCloudTraceExporter(this TracerProviderBuilder tracing,
        ICredential credential, HttpMessageHandler? primaryHandler = null) =>
        // Options NOMMÉES : la configuration Google (destination, fabrique authentifiée) ne s'applique qu'à cet exportateur,
        // et les en-têtes prévus pour une autre destination (OTEL_EXPORTER_OTLP_HEADERS) ne partent pas chez Google.
        tracing.AddOtlpExporter(OptionsName, o =>
        {
            o.Headers = null;
            o.Endpoint = Endpoint;
            o.Protocol = OtlpExportProtocol.HttpProtobuf;
            o.HttpClientFactory = () => new HttpClient(new GoogleAuthHandler(credential, primaryHandler ?? new HttpClientHandler()));
        });
}
