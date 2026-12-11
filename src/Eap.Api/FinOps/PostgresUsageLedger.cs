using System.Security.Cryptography;
using System.Text;
using Eap.Core.FinOps;
using Npgsql;

namespace Eap.Api.FinOps;

/// <summary>
/// Registre de consommation persistant sur PostgreSQL, pour un hébergement hors Google Cloud (serveur Debian, IONOS…).
/// Une ligne par appel de modèle : les plafonds survivent aux redémarrages et le détail reste consultable en SQL.
/// </summary>
/// <remarks>
/// Comme pour Firestore, le contrôle d'un plafond n'est pas atomique avec l'enregistrement : deux requêtes simultanées
/// peuvent dépasser le quota d'une unité. C'est un plafond de protection des coûts, pas une facturation.
/// L'identifiant de l'utilisateur est haché avant stockage : la table ne contient aucun identifiant lisible.
/// </remarks>
public sealed class PostgresUsageLedger(NpgsqlDataSource db) : IUsageLedger
{
    /// <summary>Crée la table et ses index s'ils n'existent pas (appelé au démarrage ; sans effet ensuite).</summary>
    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS usage_records (
                id            bigserial     PRIMARY KEY,
                recorded_at   timestamptz   NOT NULL,
                day           date          NOT NULL,
                trace_id      text          NOT NULL,
                agent_id      text          NOT NULL,
                agent_version text          NOT NULL,
                user_hash     text          NOT NULL,
                provider      text          NOT NULL,
                model         text          NOT NULL,
                served_model  text          NOT NULL,
                input_tokens  bigint        NOT NULL,
                output_tokens bigint        NOT NULL,
                cost_usd      numeric(20,9) NOT NULL,
                cost_estimated boolean      NOT NULL,
                latency_ms    double precision NOT NULL
            );
            CREATE INDEX IF NOT EXISTS usage_records_day_agent ON usage_records (day, agent_id);
            CREATE INDEX IF NOT EXISTS usage_records_day_agent_user ON usage_records (day, agent_id, user_hash);
            """);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecordAsync(UsageRecord r, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO usage_records (recorded_at, day, trace_id, agent_id, agent_version, user_hash, provider, model,
                served_model, input_tokens, output_tokens, cost_usd, cost_estimated, latency_ms)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)
            """);
        cmd.Parameters.Add(new() { Value = r.Timestamp.UtcDateTime });
        cmd.Parameters.Add(new() { Value = DayOf(r.Timestamp) });
        cmd.Parameters.Add(new() { Value = r.TraceId });
        cmd.Parameters.Add(new() { Value = r.AgentId });
        cmd.Parameters.Add(new() { Value = r.AgentVersion });
        cmd.Parameters.Add(new() { Value = HashUser(r.UserId) });
        cmd.Parameters.Add(new() { Value = r.Provider });
        cmd.Parameters.Add(new() { Value = r.Model });
        cmd.Parameters.Add(new() { Value = r.ServedModel });
        cmd.Parameters.Add(new() { Value = r.InputTokens });
        cmd.Parameters.Add(new() { Value = r.OutputTokens });
        cmd.Parameters.Add(new() { Value = r.CostUsd });
        cmd.Parameters.Add(new() { Value = r.CostEstimated });
        cmd.Parameters.Add(new() { Value = r.LatencyMs });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<decimal> CostTodayAsync(string agentId, DateOnly day, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "SELECT COALESCE(SUM(cost_usd), 0) FROM usage_records WHERE day = $1 AND agent_id = $2");
        cmd.Parameters.Add(new() { Value = day });
        cmd.Parameters.Add(new() { Value = agentId });
        return (decimal)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<int> RequestsTodayAsync(string agentId, string userId, DateOnly day, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(
            "SELECT COUNT(*) FROM usage_records WHERE day = $1 AND agent_id = $2 AND user_hash = $3");
        cmd.Parameters.Add(new() { Value = day });
        cmd.Parameters.Add(new() { Value = agentId });
        cmd.Parameters.Add(new() { Value = HashUser(userId) });
        return (int)(long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public Task<IReadOnlyList<UsageSummary>> SummarizeAsync(DateOnly day, CancellationToken ct = default) =>
        SummarizeAsync(day, null, ct);

    public Task<IReadOnlyList<UsageSummary>> SummarizeForUserAsync(DateOnly day, string userId, CancellationToken ct = default) =>
        SummarizeAsync(day, HashUser(userId), ct);

    private async Task<IReadOnlyList<UsageSummary>> SummarizeAsync(DateOnly day, string? userHash, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT agent_id, provider, model, COUNT(*), SUM(input_tokens), SUM(output_tokens), SUM(cost_usd)
            FROM usage_records WHERE day = $1 AND ($2::text IS NULL OR user_hash = $2)
            GROUP BY agent_id, provider, model
            ORDER BY SUM(cost_usd) DESC
            """);
        cmd.Parameters.Add(new() { Value = day });
        cmd.Parameters.Add(new() { Value = (object?)userHash ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
        var lines = new List<UsageSummary>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            lines.Add(new UsageSummary(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                (int)reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetDecimal(6)));
        return lines;
    }

    private static DateOnly DayOf(DateTimeOffset timestamp) => DateOnly.FromDateTime(timestamp.UtcDateTime);

    private static string HashUser(string userId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(userId)))[..32];
}
