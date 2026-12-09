namespace DbEx.MySql.Migration;

/// <summary>
/// Provides the MySQL database schema script functionality.
/// </summary>
public class MySqlSchemaScript : DatabaseSchemaScriptBase
{
    /// <summary>
    /// Creates the <see cref="MySqlSchemaScript"/> from the <see cref="DatabaseMigrationScript"/>.
    /// </summary>
    /// <param name="migrationScript">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <returns>The <see cref="MySqlSchemaScript"/>.</returns>
    public static MySqlSchemaScript Create(DatabaseMigrationScript migrationScript)
    {
        var script = new MySqlSchemaScript(migrationScript);

        var sql = script.ReadSqlContent(out var expandedBatches);
        var tokens = SqlScriptParser.Tokenize(sql);

        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Compare(tokens[i], "create", StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            if (i + 2 < tokens.Length)
            {
                script.Type = tokens[i + 1];
                script.FullyQualifiedName = tokens[i + 2];
                script.Name = script.FullyQualifiedName;
                script.IsDefinitionOnly = DetermineIsDefinitionOnly(expandedBatches);
                return script;
            }
        }

        script.ErrorMessage = "The SQL statement must be a valid 'CREATE' statement.";
        return script;
    }

    /// <summary>
    /// Checks that expanded SQL contains one CREATE statement in one batch and has no backslashes that could depend on SQL mode.
    /// </summary>
    private static bool DetermineIsDefinitionOnly(IReadOnlyList<string> batches)
    {
        if (batches.Count != 1)
            return false;

        // A NUL terminates a MySQL comment server-side; reject rather than lex differently.
        if (batches[0].Contains('\\') || batches[0].Contains('\0'))
            return false;

        // Non-SQL stored program languages (e.g. JavaScript) use quoting that is not lexed.
        if (System.Text.RegularExpressions.Regex.IsMatch(batches[0], @"\bLANGUAGE\s+(?!SQL\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            return false;

        var tokens = MySqlSqlLexer.Default.Lex(batches[0]);
        if (tokens is not { Count: > 1 } || !string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase))
            return false;

        var typeStart = string.Equals(tokens[1], "DEFINER", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        var typeEnd = Math.Min(tokens.Count, typeStart + 7);
        for (int i = typeStart; i < typeEnd; i++)
            if (string.Equals(tokens[i], "EVENT", StringComparison.OrdinalIgnoreCase))
                return false;

        return MySqlSqlLexer.Default.IsSingleStatement(tokens);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MySqlSchemaScript"/> class.
    /// </summary>
    /// <param name="migrationScript">The parent <see cref="DatabaseMigrationScript"/>.</param>
    private MySqlSchemaScript(DatabaseMigrationScript migrationScript) : base(migrationScript, "`", "`") { }

    /// <inheritdoc/>
    public override string SqlDropStatement => $"DROP {Type.ToUpperInvariant()} IF EXISTS `{Name}`";

    /// <inheritdoc/>
    public override string SqlCreateStatement => $"CREATE {Type.ToUpperInvariant()} `{Name}`";
}