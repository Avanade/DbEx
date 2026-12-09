using Microsoft.SqlServer.TransactSql.ScriptDom;
using System.IO;

namespace DbEx.SqlServer.Migration;

/// <summary>
/// Provides the SQL Server database schema script functionality.
/// </summary>
public class SqlServerSchemaScript : DatabaseSchemaScriptBase
{
    /// <summary>
    /// Creates the <see cref="SqlServerSchemaScript"/> from the <see cref="DatabaseMigrationScript"/>.
    /// </summary>
    /// <param name="migrationScript">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <returns>The <see cref="SqlServerSchemaScript"/>.</returns>
    public static SqlServerSchemaScript Create(DatabaseMigrationScript migrationScript)
    {
        var script = new SqlServerSchemaScript(migrationScript);

        var sql = script.ReadSqlContent(out var expandedBatches);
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

                script.IsDefinitionOnly = DetermineIsDefinitionOnly(expandedBatches);
                return script;
            }
        }

        script.ErrorMessage = "The SQL statement must be a valid 'CREATE' statement.";
        return script;
    }

    /// <summary>
    /// Checks that the expanded batches contain one object definition, allowing separate SET-only batches.
    /// </summary>
    private static bool DetermineIsDefinitionOnly(IEnumerable<string> batches)
    {
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        var foundDefinition = false;
        foreach (var batch in batches)
        {
            using var reader = new StringReader(batch);
            if (parser.Parse(reader, out var errors) is not TSqlScript script || errors.Count != 0 || script.Batches.Count > 1
                || script.ScriptTokenStream.Any(x => x.TokenType == TSqlTokenType.Go))
                return false;

            if (script.Batches.Count == 0)
                continue;

            var statements = script.Batches[0].Statements;
            if (statements.All(x => x is SetOnOffStatement))
                continue;

            if (foundDefinition || statements.Count != 1 || statements[0] is not (CreateViewStatement or CreateOrAlterViewStatement
                or CreateProcedureStatement or CreateOrAlterProcedureStatement or CreateFunctionStatement or CreateOrAlterFunctionStatement
                or CreateTriggerStatement or CreateOrAlterTriggerStatement or CreateTypeStatement))
                return false;

            foundDefinition = true;
        }

        return foundDefinition;
    }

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
