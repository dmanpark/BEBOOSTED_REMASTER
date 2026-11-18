using System.Globalization;
using BeBoosted.Application.Prioritization;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Prioritization;

public sealed class SqliteProjectPrioritizationRepository(SqliteConnectionFactory connectionFactory)
    : IProjectPrioritizationRepository
{
    public void SaveSessionResult(
        string periodKey,
        IReadOnlyList<ProjectComparisonDecision> decisions,
        IReadOnlyList<ProjectRank> ranks)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        InsertDecisions(connection, transaction, decisions);
        ReplaceRanksCore(connection, transaction, periodKey, ranks);
        transaction.Commit();
    }

    public void ReplaceSessionResult(
        string periodKey,
        IReadOnlyList<ProjectComparisonDecision> decisions,
        IReadOnlyList<ProjectRank> ranks)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        DeleteDecisionsCore(connection, transaction, periodKey);
        InsertDecisions(connection, transaction, decisions);
        ReplaceRanksCore(connection, transaction, periodKey, ranks);
        transaction.Commit();
    }

    public void AppendDecisions(IReadOnlyList<ProjectComparisonDecision> decisions)
    {
        if (decisions.Count == 0)
        {
            return;
        }

        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        InsertDecisions(connection, transaction, decisions);
        transaction.Commit();
    }

    public IReadOnlyList<ProjectComparisonDecision> GetDecisions(string periodKey)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        // The table has no id; rowid is insertion order, which is the order answered.
        command.CommandText =
            """
            SELECT period_key, left_project_id, right_project_id, result, decided_at
            FROM project_comparisons WHERE period_key = $periodKey ORDER BY decided_at, rowid;
            """;
        command.Parameters.AddWithValue("$periodKey", periodKey);
        using var reader = command.ExecuteReader();
        var decisions = new List<ProjectComparisonDecision>();
        while (reader.Read())
        {
            decisions.Add(new ProjectComparisonDecision(
                ParsePeriod(reader.GetString(0)),
                ProjectId.Parse(reader.GetString(1)),
                ProjectId.Parse(reader.GetString(2)),
                (ComparisonResult)reader.GetInt64(3),
                DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture)));
        }

        return decisions;
    }

    public void ReplaceRanks(string periodKey, IReadOnlyList<ProjectRank> ranks)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        ReplaceRanksCore(connection, transaction, periodKey, ranks);
        transaction.Commit();
    }

    public IReadOnlyList<ProjectRank> GetRanks(string periodKey)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT project_id, rank, tier FROM project_ranks
            WHERE period_key = $periodKey ORDER BY rank, project_id;
            """;
        command.Parameters.AddWithValue("$periodKey", periodKey);
        using var reader = command.ExecuteReader();
        var ranks = new List<ProjectRank>();
        while (reader.Read())
        {
            ranks.Add(new ProjectRank(
                ProjectId.Parse(reader.GetString(0)),
                (int)reader.GetInt64(1),
                (PlanningTier)reader.GetInt64(2)));
        }

        return ranks;
    }

    private static void InsertDecisions(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<ProjectComparisonDecision> decisions)
    {
        foreach (var decision in decisions)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO project_comparisons
                    (period_key, left_project_id, right_project_id, result, decided_at)
                VALUES ($periodKey, $left, $right, $result, $decidedAt);
                """;
            command.Parameters.AddWithValue("$periodKey", decision.Period.Key);
            command.Parameters.AddWithValue("$left", decision.LeftProjectId.ToString());
            command.Parameters.AddWithValue("$right", decision.RightProjectId.ToString());
            command.Parameters.AddWithValue("$result", (long)decision.Result);
            command.Parameters.AddWithValue(
                "$decidedAt", decision.DecidedAt.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }
    }

    private static void DeleteDecisionsCore(
        SqliteConnection connection, SqliteTransaction transaction, string periodKey)
    {
        using var delete = connection.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = "DELETE FROM project_comparisons WHERE period_key = $periodKey;";
        delete.Parameters.AddWithValue("$periodKey", periodKey);
        delete.ExecuteNonQuery();
    }

    private static void ReplaceRanksCore(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string periodKey,
        IReadOnlyList<ProjectRank> ranks)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM project_ranks WHERE period_key = $periodKey;";
            delete.Parameters.AddWithValue("$periodKey", periodKey);
            delete.ExecuteNonQuery();
        }

        foreach (var rank in ranks)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO project_ranks (period_key, project_id, rank, tier)
                VALUES ($periodKey, $projectId, $rank, $tier);
                """;
            insert.Parameters.AddWithValue("$periodKey", periodKey);
            insert.Parameters.AddWithValue("$projectId", rank.ProjectId.ToString());
            insert.Parameters.AddWithValue("$rank", (long)rank.Rank);
            insert.Parameters.AddWithValue("$tier", (long)rank.Tier);
            insert.ExecuteNonQuery();
        }
    }

    private static PlanningPeriod ParsePeriod(string key)
    {
        var parts = key.Split(':');
        var anchor = DateOnly.Parse(parts[1], CultureInfo.InvariantCulture);
        return new PlanningPeriod(
            parts[0] == "today" ? PlanningPeriodKind.Today : PlanningPeriodKind.Week,
            anchor);
    }
}
