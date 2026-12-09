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

        var sql = script.ReadSqlContent();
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

                script.IsDefinitionOnly = DetermineIsDefinitionOnly(sql);
                return script;
            }
        }

        script.ErrorMessage = "The SQL statement must be a valid 'CREATE' statement.";
        return script;
    }

    /// <summary>
    /// Determines whether the <paramref name="sql"/> contains only the object definition; i.e. a single batch containing a single statement.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <returns><c>true</c> where definition-only; otherwise, <c>false</c>.</returns>
    private static bool DetermineIsDefinitionOnly(string sql)
    {
        var batches = SqlScriptParser.SplitIntoBatches(sql);
        if (batches.Count != 1)
            return false;

        var tokens = PostgresSqlLexer.Default.Lex(batches[0]);
        return tokens is not null && PostgresSqlLexer.Default.IsSingleStatement(tokens);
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