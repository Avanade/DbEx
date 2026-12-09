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

        var sql = script.ReadSqlContent();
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

        var tokens = MySqlSqlLexer.Default.Lex(batches[0]);
        return tokens is not null && MySqlSqlLexer.Default.IsSingleStatement(tokens);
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