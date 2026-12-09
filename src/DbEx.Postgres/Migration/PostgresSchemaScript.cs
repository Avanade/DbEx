namespace DbEx.Postgres.Migration;

/// <summary>
/// Provides the PostgreSQL database schema script functionality.
/// </summary>
public class PostgresSchemaScript : DatabaseSchemaScriptBase
{
    /// <summary>
    /// Creates the <see cref="PostgresSchemaScript"/> from the <see cref="DatabaseMigrationScript"/>.
    /// </summary>
    /// <param name="migrationScript">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <returns>The <see cref="PostgresSchemaScript"/>.</returns>
    public static PostgresSchemaScript Create(DatabaseMigrationScript migrationScript)
    {
        var script = new PostgresSchemaScript(migrationScript);

        var sql = script.ReadSqlContent(out var expandedBatches);
        var tokens = SqlScriptParser.Tokenize(sql);

        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Compare(tokens[i], "create", StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            if (i + 4 < tokens.Length)
            {
                if (string.Compare(tokens[i + 1], "or", StringComparison.OrdinalIgnoreCase) == 0 && string.Compare(tokens[i + 2], "replace", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    i += 2;
                    script.SupportsReplace = true;
                }

                script.Type = tokens[i + 1];
                script.FullyQualifiedName = tokens[i + 2];

                var index = script.FullyQualifiedName.IndexOf('.');
                if (index < 0)
                {
                    script.Schema = migrationScript.DatabaseMigration.SchemaConfig.DefaultSchema;
                    script.Name = script.FullyQualifiedName;
                }
                else
                {
                    script.Schema = script.FullyQualifiedName[..index];
                    script.Name = script.FullyQualifiedName[(index + 1)..];
                }

                script.IsDefinitionOnly = DetermineIsDefinitionOnly(expandedBatches);
                return script;
            }
        }

        script.ErrorMessage = "The SQL statement must be a valid 'CREATE' statement.";
        return script;
    }

    /// <summary>
    /// Checks that the expanded SQL contains one CREATE statement in one batch.
    /// </summary>
    private static bool DetermineIsDefinitionOnly(IReadOnlyList<string> batches)
    {
        if (batches.Count != 1)
            return false;

        if (batches[0].Contains('\\') || batches[0].Contains('\0'))
            return false;

        // Npgsql's client-side statement splitter only treats U+0080-U+00FF as identifier characters; a '$' following a higher character may therefore start a dollar-quote for Npgsql but not for the lexer (or server).
        for (var i = 1; i < batches[0].Length; i++)
        {
            if (batches[0][i] == '$' && batches[0][i - 1] > '\u00FF')
                return false;
        }

        var tokens = PostgresSqlLexer.Default.Lex(batches[0]);
        return tokens is { Count: > 0 } && string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase) && PostgresSqlLexer.Default.IsSingleStatement(tokens);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PostgresSchemaScript"/> class.
    /// </summary>
    /// <param name="migrationScript">The parent <see cref="DatabaseMigrationScript"/>.</param>
    private PostgresSchemaScript(DatabaseMigrationScript migrationScript) : base(migrationScript, "\"", "\"") { }

    /// <inheritdoc/>
    public override string SqlDropStatement => $"DROP {Type.ToUpperInvariant()} IF EXISTS \"{Schema}\".\"{Name}\"";

    /// <inheritdoc/>
    public override string SqlCreateStatement => $"CREATE {(SupportsReplace ? "OR REPLACE " : "")}{Type.ToUpperInvariant()} \"{Schema}\".\"{Name}\"";
}