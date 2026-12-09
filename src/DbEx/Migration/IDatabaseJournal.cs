namespace DbEx.Migration;

/// <summary>
/// Enables the database journaling capability to ensure selected scripts are only executed once.
/// </summary>
public interface IDatabaseJournal
{
    /// <summary>
    /// Gets the journal schema name.
    /// </summary>
    string? Schema { get; }

    /// <summary>
    /// Gets the journal table name.
    /// </summary>
    string? Table { get; }

    /// <summary>
    /// Ensures that the <see cref="IDatabaseJournal"/> exists within the database.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    Task EnsureExistsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the list of all the previously executed scripts.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The list of all the previously executed scripts.</returns>
    Task<IEnumerable<string>> GetExecutedScriptsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Audits (persists) the execution of a <paramref name="script"/>.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <param name="script">The <see cref="DatabaseMigrationScript"/>.</param>
    Task AuditScriptExecutionAsync(DatabaseMigrationScript script, CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional journal capability for persisting the last successful schema-script fingerprint.
/// </summary>
public interface IDatabaseSchemaStateJournal
{
    /// <summary>
    /// Gets the most recently recorded DbEx schema state, or <see langword="null"/> when none exists, without creating the journal.
    /// </summary>
    Task<string?> GetLatestSchemaStateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a DbEx schema state after ensuring the journal exists.
    /// </summary>
    /// <param name="state">The schema state marker.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    Task RecordSchemaStateAsync(string state, CancellationToken cancellationToken = default);
}