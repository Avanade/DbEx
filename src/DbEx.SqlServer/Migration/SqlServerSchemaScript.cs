namespace DbEx.SqlServer.Migration;

/// <summary>
/// Provides the SQL Server database schema script functionality.
/// </summary>
public class SqlServerSchemaScript : DatabaseSchemaScriptBase
{
    private static readonly string[] _moduleTypes = ["PROCEDURE", "PROC", "FUNCTION", "VIEW", "TRIGGER"];
    private static readonly HashSet<string> _statementKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALTER", "BACKUP", "BEGIN", "BULK", "CREATE", "DBCC", "DECLARE", "DELETE", "DENY", "DISABLE", "DROP", "ENABLE", "EXEC", "EXECUTE", "GOTO", "GRANT", "IF", "INSERT",
        "MERGE", "PRINT", "RAISERROR", "RESTORE", "RETURN", "REVOKE", "SELECT", "SET", "THROW", "TRUNCATE", "UPDATE", "USE", "WAITFOR", "WHILE"
    };

    /// <summary>
    /// Creates the <see cref="SqlServerSchemaScript"/> from the <see cref="DatabaseMigrationScript"/>.
    /// </summary>
    /// <param name="migrationScript">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <returns>The <see cref="SqlServerSchemaScript"/>.</returns>
    public static SqlServerSchemaScript Create(DatabaseMigrationScript migrationScript)
    {
        var script = new SqlServerSchemaScript(migrationScript);

        var sql = script.ReadSqlContent();
        var tokens = SqlScriptParser.Tokenize(sql);

        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Compare(tokens[i], "create", StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            if (i + 4 < tokens.Length)
            {
                if (string.Compare(tokens[i + 1], "or", StringComparison.OrdinalIgnoreCase) == 0 && string.Compare(tokens[i + 2], "alter", StringComparison.OrdinalIgnoreCase) == 0)
                {
                    i +=2;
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

                script.IsDefinitionOnly = DetermineIsDefinitionOnly(sql, script.Type);
                return script;
            }
        }

        script.ErrorMessage = "The SQL statement must be a valid 'CREATE' statement.";
        return script;
    }

    /// <summary>
    /// Determines whether the <paramref name="sql"/> contains only the object definition.
    /// </summary>
    /// <param name="sql">The SQL content.</param>
    /// <param name="type">The object type.</param>
    /// <returns><c>true</c> where definition-only; otherwise, <c>false</c>.</returns>
    /// <remarks>Batches (<c>GO</c> separated) containing only <c>SET option ON|OFF</c> statements are ignored as they have no persistent side-effect. For modules (procedure, function, view, trigger) SQL Server requires the
    /// <c>CREATE</c> to be the only statement in the batch, with all remaining batch content being the module body. Other types (e.g. <c>TYPE</c>) can not contain any further statement keywords.</remarks>
    private static bool DetermineIsDefinitionOnly(string sql, string type)
    {
        var batches = SqlScriptParser.SplitIntoBatches(sql)
            .Select(x => SqlScriptParser.Tokenize(x).Select(TrimToken).Where(t => t.Length > 0).ToArray())
            .Where(x => x.Length > 0 && !IsSetOptionsOnly(x))
            .ToArray();

        if (batches.Length != 1)
            return false;

        if (_moduleTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
            return true;

        var tokens = batches[0];
        return string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase) && !tokens.Skip(1).Any(_statementKeywords.Contains);
    }

    /// <summary>
    /// Determines whether the batch <paramref name="tokens"/> contain only <c>SET option[, option] ON|OFF</c> statements.
    /// </summary>
    /// <param name="tokens">The batch tokens.</param>
    /// <returns><c>true</c> where only set options; otherwise, <c>false</c>.</returns>
    private static bool IsSetOptionsOnly(string[] tokens)
    {
        int i = 0;
        while (i < tokens.Length)
        {
            if (!string.Equals(tokens[i++], "SET", StringComparison.OrdinalIgnoreCase))
                return false;

            var options = 0;
            while (i < tokens.Length && !string.Equals(tokens[i], "ON", StringComparison.OrdinalIgnoreCase) && !string.Equals(tokens[i], "OFF", StringComparison.OrdinalIgnoreCase))
            {
                if (_statementKeywords.Contains(tokens[i]) || !tokens[i].All(c => char.IsLetterOrDigit(c) || c == '_'))
                    return false;

                options++;
                i++;
            }

            if (options == 0 || i++ >= tokens.Length)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Trims the leading/trailing delimiter characters that the tokenizer attaches to a token.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <returns>The trimmed token.</returns>
    private static string TrimToken(string token) => token.Trim('(', ')', ';', ',', '=');

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlServerSchemaScript"/> class.
    /// </summary>
    /// <param name="migrationScript">The parent <see cref="DatabaseMigrationScript"/>.</param>
    private SqlServerSchemaScript(DatabaseMigrationScript migrationScript) : base(migrationScript, "[", "]") { }

    /// <inheritdoc/>
    public override string SqlDropStatement => $"DROP {Type.ToUpperInvariant()} IF EXISTS [{Schema}].[{Name}]";

    /// <inheritdoc/>
    public override string SqlCreateStatement => $"CREATE {(SupportsReplace ? "OR ALTER " : "")}{Type.ToUpperInvariant()} [{Schema}].[{Name}]";
}
