namespace DbEx.Migration;

/// <summary>
/// Provides the database-agnostic journaling capability to ensure selected scripts are only executed once.
/// </summary>
/// <remarks>Journaling is the recording/auditing of migration scripts executed against the database to ensure they are executed only once. This is implemented in a manner compatible, same-as, 
/// <see href="https://github.com/DbUp/DbUp/blob/master/src/dbup-core/Support/TableJournal.cs">DbUp</see> to ensure consistency.
/// <para>The <see cref="Schema"/> and <see cref="Table"/> values are used to replace the '<c>{{JournalSchema}}</c>' and '<c>{{JournalTable}}</c>' placeholders respectively.</para></remarks>
/// <param name="migrator">The <see cref="DatabaseMigrationBase"/>.</param>
public class DatabaseJournal(DatabaseMigrationBase migrator) : IDatabaseJournal, IDatabaseSchemaStateJournal
{
    private const string SchemaStatePrefix = "DbEx:Schema:";
    private bool _journalExists;

    /// <inheritdoc/>
    public string? Schema => Migrator.Args.Parameters[MigrationArgs.JournalSchemaParamName]?.ToString();

    /// <inheritdoc/>
    public string? Table => Migrator.Args.Parameters[MigrationArgs.JournalTableParamName]?.ToString();

    /// <summary>
    /// Gets the <see cref="DatabaseMigrationBase"/>.
    /// </summary>
    public DatabaseMigrationBase Migrator { get; } = migrator.ThrowIfNull(nameof(migrator));

    /// <inheritdoc/>
    public async Task EnsureExistsAsync(CancellationToken cancellationToken = default)
    {
        if (_journalExists)
            return;

        if (await ExistsAsync(cancellationToken).ConfigureAwait(false))
            return;

        using var sr = DatabaseMigrationBase.GetRequiredResourcesStreamReader($"JournalCreate.{Migrator.SchemaConfig.ScriptSuffix}", [.. Migrator.ArtefactResourceAssemblies])!;
        await Migrator.Database.SqlStatement(Migrator.ReplaceSqlRuntimeParameters(sr.ReadToEnd())).NonQueryAsync(cancellationToken).ConfigureAwait(false);

        Migrator.Logger.LogInformation("    *Journal table did not exist within the database and was automatically created.");

        _journalExists = true;
    }

    /// <summary>
    /// Checks for the journal without creating it.
    /// </summary>
    private async Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        if (_journalExists)
            return true;

        using var sr = DatabaseMigrationBase.GetRequiredResourcesStreamReader($"JournalExists.{Migrator.SchemaConfig.ScriptSuffix}", [.. Migrator.ArtefactResourceAssemblies])!;
        var exists = await Migrator.Database.SqlStatement(Migrator.ReplaceSqlRuntimeParameters(sr.ReadToEnd())).ScalarAsync<object?>(cancellationToken).ConfigureAwait(false);
        return _journalExists = exists is not null;
    }

    /// <inheritdoc/>
    public async Task AuditScriptExecutionAsync(DatabaseMigrationScript script, CancellationToken cancellationToken = default)
    {
        await EnsureExistsAsync(cancellationToken).ConfigureAwait(false);

        using var sr = DatabaseMigrationBase.GetRequiredResourcesStreamReader($"JournalAudit.{Migrator.SchemaConfig.ScriptSuffix}", [.. Migrator.ArtefactResourceAssemblies])!;
        await Migrator.Database.SqlStatement(Migrator.ReplaceSqlRuntimeParameters(sr.ReadToEnd()))
            .Param("@scriptname", script.Name)
            .Param("@applied", DateTime.UtcNow)
            .NonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<string>> GetExecutedScriptsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureExistsAsync(cancellationToken).ConfigureAwait(false);

        using var sr = DatabaseMigrationBase.GetRequiredResourcesStreamReader($"JournalPrevious.{Migrator.SchemaConfig.ScriptSuffix}", [.. Migrator.ArtefactResourceAssemblies])!;
        return await Migrator.Database.SqlStatement(Migrator.ReplaceSqlRuntimeParameters(sr.ReadToEnd())).SelectQueryAsync(dr => dr.GetValue<string>("scriptname")!, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<string?> GetLatestSchemaStateAsync(CancellationToken cancellationToken = default)
    {
        if (!await ExistsAsync(cancellationToken).ConfigureAwait(false))
            return null;

        using var sr = DatabaseMigrationBase.GetRequiredResourcesStreamReader($"JournalSchemaState.{Migrator.SchemaConfig.ScriptSuffix}", [.. Migrator.ArtefactResourceAssemblies])!;
        var state = await Migrator.Database.SqlStatement(Migrator.ReplaceSqlRuntimeParameters(sr.ReadToEnd())).ScalarAsync<string?>(cancellationToken).ConfigureAwait(false);
        return state?[SchemaStatePrefix.Length..];
    }

    /// <inheritdoc/>
    public Task RecordSchemaStateAsync(string state, CancellationToken cancellationToken = default)
    {
        var script = new DatabaseMigrationScript(Migrator, string.Empty, $"{SchemaStatePrefix}{state.ThrowIfNullOrEmpty(nameof(state))}");
        return AuditScriptExecutionAsync(script, cancellationToken);
    }
}