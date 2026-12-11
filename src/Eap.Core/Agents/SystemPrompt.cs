using System.Text;
using Eap.Core.Knowledge;

namespace Eap.Core.Agents;

/// <summary>
/// Message système envoyé au modèle : les règles de l'agent (son prompt), puis les extraits de documentation retrouvés.
/// Un SEUL message système : la couche compatible OpenAI de Gemini ne conserve que le dernier, ce qui faisait
/// disparaître les règles de l'agent (constaté le 2026-11-08).
/// </summary>
public static class SystemPrompt
{
    public static string Build(AgentManifest agent, IReadOnlyList<KnowledgeChunk> chunks) =>
        agent.SystemPrompt.TrimEnd() + "\n\n" + Context(chunks);

    private static string Context(IReadOnlyList<KnowledgeChunk> chunks)
    {
        if (chunks.Count == 0)
            return "CONTEXTE : aucun document pertinent trouvé. Si la question nécessite une information factuelle, dis-le et propose l'escalade vers un conseiller.";

        var sb = new StringBuilder("CONTEXTE (n'utilise que ces informations pour les faits) :\n\n");
        foreach (var c in chunks)
            sb.Append("[source: ").Append(c.Source).Append(" › ").Append(c.Title).Append("]\n")
              .Append(c.Content).Append("\n\n");
        return sb.ToString();
    }
}
