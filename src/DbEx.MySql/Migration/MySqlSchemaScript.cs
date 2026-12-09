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

        var tokens = MySqlSqlLexer.Default.Lex(batches[0]);
        if (tokens is not { Count: > 1 } || !string.Equals(tokens[0], "CREATE", StringComparison.OrdinalIgnoreCase))
            return false;

        var typeStart = string.Equals(tokens[1], "DEFINER", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        var typeEnd = Math.Min(tokens.Count, typeStart + 7);
        for (int i = typeStart; i < typeEnd; i++)
            if (string.Equals(tokens[i], "EVENT", StringComparison.OrdinalIgnoreCase))
                return false;

        if (HasNonSqlRoutineLanguage(tokens))
            return false;

        return MySqlSqlLexer.Default.IsSingleStatement(tokens);
    }

    /// <summary>
    /// Determines whether a routine header declares a language other than SQL.
    /// </summary>
    private static bool HasNonSqlRoutineLanguage(IReadOnlyList<string> tokens)
    {
        var typeIndex = 1;
        if (string.Equals(tokens[typeIndex], "DEFINER", StringComparison.OrdinalIgnoreCase))
        {
            typeIndex = 2;
            while (typeIndex < tokens.Count && typeIndex < 12
                && !IsRoutineType(tokens[typeIndex]))
                typeIndex++;
        }

        if (typeIndex >= tokens.Count || !IsRoutineType(tokens[typeIndex]))
            return false;

        var parenthesisDepth = 0;
        for (int i = typeIndex + 2; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "(")
            {
                parenthesisDepth++;
                continue;
            }

            if (token == ")")
            {
                parenthesisDepth--;
                continue;
            }

            if (parenthesisDepth != 0)
                continue;

            if (IsRoutineBodyStart(token, i > 0 ? tokens[i - 1] : string.Empty))
                return false;

            if (string.Equals(token, "LANGUAGE", StringComparison.OrdinalIgnoreCase))
                return i + 1 >= tokens.Count || !string.Equals(tokens[i + 1], "SQL", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Indicates whether a token identifies a supported MySQL routine type.
    /// </summary>
    private static bool IsRoutineType(string token)
        => string.Equals(token, "FUNCTION", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "PROCEDURE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "PROC", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Indicates whether a token starts the routine body rather than a header characteristic.
    /// </summary>
    private static bool IsRoutineBodyStart(string token, string previousToken)
    {
        if (string.Equals(token, "SET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(previousToken, "RETURNS", StringComparison.OrdinalIgnoreCase))
            return false;

        return token.Equals("AS", StringComparison.OrdinalIgnoreCase)
            || token.Equals("BEGIN", StringComparison.OrdinalIgnoreCase)
            || token.Equals("RETURN", StringComparison.OrdinalIgnoreCase)
            || token.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
            || token.Equals("INSERT", StringComparison.OrdinalIgnoreCase)
            || token.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)
            || token.Equals("DELETE", StringComparison.OrdinalIgnoreCase)
            || token.Equals("REPLACE", StringComparison.OrdinalIgnoreCase)
            || token.Equals("CALL", StringComparison.OrdinalIgnoreCase)
            || token.Equals("DO", StringComparison.OrdinalIgnoreCase)
            || token.Equals("START", StringComparison.OrdinalIgnoreCase)
            || token.Equals("WITH", StringComparison.OrdinalIgnoreCase)
            || token.Equals("SIGNAL", StringComparison.OrdinalIgnoreCase)
            || token.Equals("RESIGNAL", StringComparison.OrdinalIgnoreCase)
            || token.Equals("DECLARE", StringComparison.OrdinalIgnoreCase);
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