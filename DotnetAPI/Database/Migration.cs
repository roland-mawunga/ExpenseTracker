using System.Reflection;
using System.Text.RegularExpressions;

namespace DotnetAPI.Database;

/// <summary>One numbered schema migration, e.g. 002_amount_cents.sql -> (2, "amount_cents").</summary>
public sealed record Migration(int Version, string Name, string Sql);

/// <summary>
/// Loads migrations embedded from Database/Migrations/NNN_name.sql (see DotnetAPI.csproj).
/// Embedding keeps them inside the assembly, so no file paths are involved at runtime.
/// </summary>
public static partial class MigrationCatalog
{
    private const string ResourcePrefix = "Migrations/";

    [GeneratedRegex(@"^(?<version>\d+)_(?<name>[A-Za-z0-9_\-]+)\.sql$")]
    private static partial Regex FileNamePattern();

    public static IReadOnlyList<Migration> LoadEmbedded()
    {
        var assembly = typeof(MigrationCatalog).Assembly;

        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => Parse(n[ResourcePrefix.Length..], ReadResource(assembly, n)))
            .OrderBy(m => m.Version)
            .ToList();
    }

    public static Migration Parse(string fileName, string sql)
    {
        var match = FileNamePattern().Match(fileName);
        if (!match.Success)
            throw new InvalidOperationException(
                $"Migration file '{fileName}' must be named NNN_description.sql, e.g. 003_add_budgets.sql.");

        return new Migration(int.Parse(match.Groups["version"].Value), match.Groups["name"].Value, sql);
    }

    private static string ReadResource(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
