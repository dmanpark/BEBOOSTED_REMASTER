using System.Globalization;
using BeBoosted.Infrastructure.Persistence;

namespace BeBoosted.Tests.Support;

/// <summary>
/// Every row of every table in a profile, as text to compare. The tables are listed from
/// <c>sqlite_master</c>, so a table added by a later migration is dumped too and none is
/// left out. Each value is written with its storage class, so a NULL never reads as an
/// empty string and an integer never reads as text; rows are sorted, so the dump does not
/// depend on the order SQLite returns them in.
/// </summary>
public static class DatabaseDump
{
    public static string Of(SqliteConnectionFactory factory)
        => string.Join("\n", Tables(factory).Select(table => $"[{table}]\n{string.Join("\n", Rows(factory, table))}"));

    /// <summary>The rows of one table only, sorted, as <see cref="Of"/> writes them.</summary>
    public static IReadOnlyList<string> Rows(SqliteConnectionFactory factory, string table)
    {
        using var connection = factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            var values = new List<string>();
            for (var column = 0; column < reader.FieldCount; column++)
            {
                values.Add($"{reader.GetName(column)}={Value(reader.GetValue(column))}");
            }

            rows.Add(string.Join(" | ", values));
        }

        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    /// <summary>Every table in <c>sqlite_master</c>, by name.</summary>
    public static IReadOnlyList<string> Tables(SqliteConnectionFactory factory)
    {
        using var connection = factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        using var reader = command.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read())
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private static string Value(object value) => value switch
    {
        DBNull => "NULL",
        string text => $"'{text}'",
        long number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        byte[] bytes => $"x'{Convert.ToHexString(bytes)}'",
        _ => $"?{value}",
    };
}
