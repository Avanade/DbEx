namespace DbEx.Migration;

/// <summary>
/// Represents the base capabilities for the database migration orchestrator.
/// </summary>
public abstract class DatabaseMigrationBase : IDisposable
{
    private const string NothingFoundText = "  ** Nothing found. **";
    private const string OnDatabaseCreateName = "post.database.create";
    private const int SchemaFingerprintVersion = 1;
    private const string SchemaStateInvalidated = "Invalidated";
    private const string SchemaStateHashPrefix = "Hash:";
    private HandlebarsCodeGenerator? _dataCodeGen;
    private bool _hasInitialized = false;

    /// <summary>
    /// Gets the <b>Resource</b> content from the file system and then <c>Resources</c> folder within the <paramref name="assemblies"/> until found.
    /// </summary>
    /// <param name="fileName">The file name.</param>
    /// <param name="assemblies">Assemblies to use to probe for assembly resource (in defined sequence).</param>
    /// <param name="extensions">The file extensions to also probe for.</param>
    /// <returns>The resource <see cref="StreamReader"/> where found; otherwise, throws <see cref="ArgumentException"/>.</returns>
    public static StreamReader GetRequiredResourcesStreamReader(string fileName, Assembly[]? assemblies = null, string[]? extensions = null)
    {
        var result = StreamLocator.GetResourcesStreamReader(fileName, assemblies, extensions);
        if (result.StreamReader == null)
            throw new InvalidOperationException($"Embedded resource '{fileName}' is required and was not found within the selected assemblies.");

        return result.StreamReader;
    }

    /// <summary>
    /// Initializes an instance of the <see cref="DatabaseMigrationBase"/> class.
    /// </summary>
    /// <param name="args">The <see cref="MigrationArgsBase"/>.</param>
    protected DatabaseMigrationBase(MigrationArgsBase args)
    {
        Args = args.ThrowIfNull(nameof(args));
        if (string.IsNullOrEmpty(Args.ConnectionString))
            throw new ArgumentException($"{nameof(MigrationArgsBase.ConnectionString)} property must have a value.", nameof(args));

        Args.DatabaseMigrator = this;
        Args.Logger ??= NullLogger.Instance;
        Args.OutputDirectory ??= new DirectoryInfo(CodeGenConsole.GetBaseExeDirectory());

        Journal = new DatabaseJournal(this);
        SchemaObjectTypes = [];
    }

    /// <summary>
    /// Gets the <see cref="MigrationArgsBase"/>.
    /// </summary>
    public MigrationArgsBase Args { get; }

    /// <summary>
    /// Gets the database provider name.
    /// </summary>
    /// <remarks>Used as the prefix for embedded resources.</remarks>
    public abstract string Provider { get; }

    /// <summary>
    /// Gets the database name.
    /// </summary>
    /// <remarks>This should be inferred from the <see cref="Args"/> <see cref="OnRamp.CodeGeneratorDbArgsBase.ConnectionString"/>.</remarks>
    public abstract string DatabaseName { get; }

    /// <summary>
    /// Gets the <see cref="IDatabase"/>.
    /// </summary>
    public abstract IDatabase Database { get; }

    /// <summary>
    /// Gets the 'master' <see cref="IDatabase"/>.
    /// </summary>
    /// <remarks>Returns the <see cref="Database"/> by default (unless specifically overridden).</remarks>
    public virtual IDatabase MasterDatabase => Database;

    /// <summary>
    /// Gets the <see cref="DbEx.DatabaseSchemaConfig"/>.
    /// </summary>
    public abstract DatabaseSchemaConfig SchemaConfig { get; }

    /// <summary>
    /// Gets the <see cref="IDatabaseJournal"/>.
    /// </summary>
    public virtual IDatabaseJournal Journal { get; }

    /// <summary>
    /// Gets the <see cref="ILogger"/> (references <see cref="MigrationArgsBase.Logger"/>).
    /// </summary>
    public ILogger Logger => Args.Logger!;

    /// <summary>
    /// Gets the root namespaces for the <see cref="MigrationArgsBase.Assemblies"/> (ordered by <see cref="MigrationArgsBase.ProbeAssemblies"/>).
    /// </summary>
    protected List<string> Namespaces { get; } = [];

    /// <summary>
    /// Gets or sets the <b>Migrations</b> scripts namespace part name.
    /// </summary>
    public string MigrationsNamespace { get; set; } = "Migrations";

    /// <summary>
    /// Gets or sets the <b>Migrations</b> scripts namespace part name.
    /// </summary>
    public string SchemaNamespace { get; set; } = "Schema";

    /// <summary>
    /// Gets or sets the list of supported schema object types in the order of precedence.
    /// </summary>
    /// <remarks>The objects will be added in the order specified, and removed in the reverse order. This is to allow for potential dependencies between the object types.
    /// <para>Where none are specified then the <see cref="MigrationCommand.Schema"/> phase will be skipped.</para></remarks>
    public string[] SchemaObjectTypes { get; set; } = [];

    /// <summary>
    /// Gets or sets the list of schema object types that where found must result in all schema objects being dropped and then recreated.
    /// </summary>
    public string[] MustDropSchemaObjectTypes { get; set; } = [];

    /// <summary>
    /// Gets the assemblies used for probing the requisite artefact resources (used for providing the underlying requisite database statements for the specified <see cref="Provider"/>).
    /// </summary>
    /// <remarks>Uses the <see cref="MigrationArgsBase.Assemblies"/> as the base, then adds for <c>this</c> <see cref="Type"/>.</remarks>
    public List<Assembly> ArtefactResourceAssemblies { get; } = [];

    /// <summary>
    /// Indicates whether <see cref="MigrationCommand.CodeGen"/> functionality is enabled.
    /// </summary>
    /// <remarks>The will be automatically set to <see langword="true"/> when the '<c>dbex.yaml</c>' code-generation configuration file (<see cref="CodeGenConfigFile"/>) is found.
    /// Otherwise, to implement custom code-generation functionality, this property can be manually set and the <see cref="DatabaseCodeGenAsync(CancellationToken)"/> method overridden."/></remarks>
    public bool IsCodeGenEnabled { get; protected set; }

    /// <summary>
    /// Gets the <see cref="FileInfo"/> for the '<c>dbex.yaml</c>' code-generation configuration.
    /// </summary>
    /// <remarks>Where the file is determined to exist then the <see cref="IsCodeGenEnabled"/> will automatically be set to <see langword="true"/>.</remarks>
    public FileInfo? CodeGenConfigFile { get; private set; }

    /// <summary>
    /// Orchestrates the migration steps as specified by the <see cref="MigrationCommand"/> and returns the corresponding log output.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>. Additionally, returns the log output.</returns>
    /// <remarks>This will replace the <see cref="Args"/> <see cref="MigrationArgsBase.Logger"/> to enable return of log output as a string.</remarks>
    public async Task<(bool Success, string Output)> MigrateAndLogAsync(CancellationToken cancellationToken = default)
    {
        var logger = new StringLogger();
        Args.Logger = logger;
        var result = await MigrateAsync(cancellationToken).ConfigureAwait(false);
        return (result, logger.Output);
    }

    /// <summary>
    /// Orchestrates the migration steps as specified by the <see cref="MigrationCommand"/>.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    public virtual async Task<bool> MigrateAsync(CancellationToken cancellationToken = default)
    {
        // Initialize for migration execution.
        PreExecutionInitialization();

        // Where only creating a new script, then quickly do it and get out of here!
        if (Args.MigrationCommand.HasFlag(MigrationCommand.Script))
            return await CreateScriptAsync(Args.Parameters.TryGetValue("Param0", out var p0) ? p0?.ToString() : null, Args.CreateStringParameters(), cancellationToken).ConfigureAwait(false);

        // Where only executing SQL statement, then execute and get out of here!
        if (Args.MigrationCommand.HasFlag(MigrationCommand.Execute))
            return await ExecuteSqlStatementsAsync(Args.ExecuteStatements?.ToArray() ?? [], cancellationToken).ConfigureAwait(false);

        if (Args.MigrationCommand.HasFlag(MigrationCommand.Inspect))
            return await InspectAsync(Args.CreateStringParameters(), cancellationToken).ConfigureAwait(false);

        /* The remaining commands are executed in sequence as defined (where selected) to enable multiple in the correct run order. */

        // Database drop.
        if (!await CommandExecuteAsync(MigrationCommand.Drop, "DATABASE DROP: Checking database existence and dropping where found...", DatabaseDropAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        if (Args.MigrationCommand == MigrationCommand.Drop)
            return true;    // Where only dropping the database, then exit here to avoid errant database exists check coming up.

        // Database create.
        if (!await CommandExecuteAsync(MigrationCommand.Create, "DATABASE CREATE: Checking database existence and creating where not found...", DatabaseCreateAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        // Check database existence as there is no point continuing if the database was not created successfully or does not exist for some reason.
        var exists = await DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
        if (!exists)
        {
            Logger.LogError("{Content}", $"Database '{DatabaseName}' does not exist; cannot continue with command.");
            return false;
        }

        // Database migration scripts.
        if (!await CommandExecuteAsync(MigrationCommand.Migrate, "DATABASE MIGRATE: Migrating the database...", DatabaseMigrateAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        // Code-generation (where supported).
        if (Args.MigrationCommand == MigrationCommand.CodeGen && !IsCodeGenEnabled)
        {
            Logger.LogWarning("Code-generation has not been enabled for the database migrator; this feature must be explicitly enabled.");
            return false;
        }

        if (IsCodeGenEnabled)
        {
            string? statistics = null;
            string func() => statistics ?? throw new InvalidOperationException("Internal error; expected summary text output from code-generation.");
            if (!await CommandExecuteAsync(MigrationCommand.CodeGen, "DATABASE CODEGEN: Code-gen database objects...", async ct =>
            {
                var (Success, Statistics) = await DatabaseCodeGenAsync(ct).ConfigureAwait(false);
                statistics = Statistics;
                return Success;
            }, func, cancellationToken).ConfigureAwait(false))
                return false;
        }

        // Database schema scripts.
        if (!await CommandExecuteAsync(MigrationCommand.Schema, "DATABASE SCHEMA: Drops and creates/replaces the database objects...", DatabaseSchemaAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        // Database reset.
        if (!await CommandExecuteAsync(MigrationCommand.Reset, "DATABASE RESET: Resets database by dropping data from all tables...", DatabaseResetAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        // Database data load.
        if (!await CommandExecuteAsync(MigrationCommand.Data, "DATABASE DATA: Insert or merge the embedded data [yaml|json|sql]...", DatabaseDataAsync, null, cancellationToken).ConfigureAwait(false))
            return false;

        return true;
    }

    /// <summary>
    /// Performs the pre-execution initialization.
    /// </summary>
    public void PreExecutionInitialization()
    {
        if (_hasInitialized)
            return;

        _hasInitialized = true;
        SchemaConfig.PrepareMigrationArgs();

        var list = (List<string>)Namespaces;
        Args.ProbeAssemblies.ForEach(x => list.Add(x.Assembly.GetName().Name!));

        // Walk the assembly hierarchy.
        var alist = new List<Assembly>();
        var type = GetType();
        do
        {
            if (!alist.Contains(type.Assembly))
                alist.Add(type.Assembly);

            type = type.BaseType;
        } while (type != null && type != typeof(object));

        var list2 = (List<Assembly>)ArtefactResourceAssemblies;
        list2.AddRange(alist);

        // Determine whether code-gen is enabled by checking for the presence of the 'dbex.yaml' file.
        CodeGenConfigFile = new FileInfo(Path.Combine(Args.OutputDirectory?.FullName ?? string.Empty, "dbex.yaml"));
        if (CodeGenConfigFile.Exists)
            IsCodeGenEnabled = true;
    }

    /// <summary>
    /// Verifies execution, then wraps and times the command execution.
    /// </summary>
    private async Task<bool> CommandExecuteAsync(MigrationCommand command, string title, Func<CancellationToken, Task<bool>> action, Func<string>? summary, CancellationToken cancellationToken)
    {
        var isSelected = Args.MigrationCommand.HasFlag(command);

        if (!await OnBeforeCommandAsync(command, isSelected).ConfigureAwait(false))
            return false;

        if (isSelected)
        {
            if (!await CommandExecuteAsync(title, action, summary, cancellationToken).ConfigureAwait(false))
                return false;
        }

        return await OnAfterCommandAsync(command, isSelected).ConfigureAwait(false);
    }

    /// <summary>
    /// Provides an opportunity to perform additional processing <i>before</i> the <paramref name="command"/> is executed.
    /// </summary>
    /// <param name="command">The <see cref="MigrationCommand"/>.</param>
    /// <param name="isSelected">Indicates whether the <paramref name="command"/> is selected (see <see cref="MigrationArgsBase.MigrationCommand"/>).</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This will be invoked for a command even where not selected for execution.</remarks>
    protected virtual Task<bool> OnBeforeCommandAsync(MigrationCommand command, bool isSelected) => Task.FromResult(true);

    /// <summary>
    /// Provides an opportunity to perform additional processing <i>after</i> the <paramref name="command"/> is executed.
    /// </summary>
    /// <param name="command">The <see cref="MigrationCommand"/>.</param>
    /// <param name="isSelected">Indicates whether the <paramref name="command"/> is selected (see <see cref="MigrationArgsBase.MigrationCommand"/>).</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This will be invoked for a command even where not selected for execution, or unless the command execution failed.</remarks>
    protected virtual Task<bool> OnAfterCommandAsync(MigrationCommand command, bool isSelected) => Task.FromResult(true);

    /// <summary>
    /// Wraps and times the command execution.
    /// </summary>
    /// <param name="title">The title text.</param>
    /// <param name="action">The primary action to be performed.</param>
    /// <param name="summary">Optional summary text appended to the complete log text.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <remarks>This will also catch any unhandled exceptions and log accordingly.</remarks>
    protected Task<bool> CommandExecuteAsync(string title, Func<CancellationToken, Task<bool>> action, Func<string>? summary, CancellationToken cancellationToken)
        => CommandExecuteAsync(title, action, summary, cancellationToken, propagateCancellation: false);

    private async Task<bool> CommandExecuteAsync(string title, Func<CancellationToken, Task<bool>> action, Func<string>? summary, CancellationToken cancellationToken, bool propagateCancellation)
    {
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", new string('-', 80));
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", title.ThrowIfNull(nameof(title)));

        try
        {
            var sw = Stopwatch.StartNew();
            if (!await action.ThrowIfNull(nameof(action)).Invoke(cancellationToken).ConfigureAwait(false))
                return false;

            sw.Stop();
            Logger.LogInformation("{Content}", string.Empty);
            Logger.LogInformation("{Content}", $"Complete. [{sw.Elapsed.TotalMilliseconds}ms{summary?.Invoke() ?? string.Empty}]");
            return true;
        }
        catch (OperationCanceledException) when (propagateCancellation && cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbException dbex)
        {
            // DbException is the base exception for database related exceptions across ADO.NET providers (e.g. SqlException for SQL Server, NpgsqlException for PostgreSQL, MySqlException for MySQL etc.)
            // and as such is the most appropriate to catch here to log any database related errors that may occur during the execution of the command. No stacktrace is required for these types of exceptions
            // as the message will contain the relevant details of the error that occurred.
            Logger.LogError("{Content}", $"A database error occurred: {dbex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            Logger.LogCritical(ex, "{Content}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Execute the <paramref name="scripts"/>.
    /// </summary>
    /// <param name="scripts">The <see cref="DatabaseMigrationScript"/> list.</param>
    /// <param name="includeExecutionLogging">Indicates whether to include detailed execution logging.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    protected virtual async Task<bool> ExecuteScriptsAsync(IEnumerable<DatabaseMigrationScript> scripts, bool includeExecutionLogging, CancellationToken cancellationToken)
    {
        await Journal.EnsureExistsAsync(cancellationToken).ConfigureAwait(false);
        HashSet<string>? previous = null;
        bool somethingExecuted = false;

        foreach (var script in scripts.OrderBy(x => x.GroupOrder).ThenBy(x => x.Name))
        {
            if (!script.RunAlways)
            {
                previous ??= [.. await Journal.GetExecutedScriptsAsync(default).ConfigureAwait(false)];
                if (previous.Contains(script.Name))
                    continue;
            }

            if (includeExecutionLogging)
                Logger.LogInformation("{Content}", $"    {script.Name} ({script.Source}){(string.IsNullOrEmpty(script.Tag) ? "" : $" > {script.Tag}")}");

            try
            {
                await ExecuteScriptAsync(script, cancellationToken).ConfigureAwait(false);
            }
            catch (DbException dbex)
            {
                Logger.LogError("{Content}", $"A database error occurred: {dbex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Logger.LogCritical(ex, "{Content}", ex.Message);
                return false;
            }

            await Journal.AuditScriptExecutionAsync(script, default).ConfigureAwait(false);
            somethingExecuted = true;
        }

        if (includeExecutionLogging && !somethingExecuted)
            Logger.LogInformation("{Content}", "    No new scripts found to execute.");

        return true;
    }

    /// <summary>
    /// Records that the schema scripts must run again.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    private async Task InvalidateSchemaStateAsync(CancellationToken cancellationToken)
    {
        if (Journal is IDatabaseSchemaStateJournal schemaStateJournal)
            await schemaStateJournal.RecordSchemaStateAsync(SchemaStateInvalidated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Execute the <paramref name="script"/> (which may contain multiple commands).
    /// </summary>
    /// <param name="script">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    protected abstract Task ExecuteScriptAsync(DatabaseMigrationScript script, CancellationToken cancellationToken);

    /// <summary>
    /// Determines whether the database exists; used by the <see cref="MigrationCommand.Drop"/> and <see cref="MigrationCommand.Create"/> commands.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates that the database exists; otherwise, <c>false</c>.</returns>
    /// <remarks>The <c>@DatabaseName</c> literal within the resulting (embedded resource) command is replaced by the <see cref="DatabaseName"/> using a <see cref="string.Replace(string, string)"/> (i.e. not database parameterized as not all databases support).</remarks>
    protected virtual async Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default)
    {
        using var sr = GetRequiredResourcesStreamReader($"DatabaseExists.{SchemaConfig.ScriptSuffix}", [.. ArtefactResourceAssemblies]);
        var name = await MasterDatabase.SqlStatement(ReplaceSqlRuntimeParameters(sr.ReadToEnd())).ScalarAsync<string?>(cancellationToken);
        return name != null;
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Drop"/> command.
    /// </summary>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <remarks>This is invoked by using the <see cref="CommandExecuteAsync(string, Func{CancellationToken, Task{bool}}, Func{string}?, CancellationToken)"/>.
    /// <para>The <c>@DatabaseName</c> literal within the resulting (embedded resource) command is replaced by the <see cref="DatabaseName"/> using a <see cref="string.Replace(string, string)"/> (i.e. not database parameterized as not all databases support).</para></remarks>
    protected virtual async Task<bool> DatabaseDropAsync(CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("{Content}", "  Drop database...");

        var exists = await DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
        if (!exists)
        {
            Logger.LogInformation("{Content}", $"    Database '{DatabaseName}' does not exist and therefore not dropped.");
            return true;
        }

        using var sr = GetRequiredResourcesStreamReader($"DatabaseDrop.{SchemaConfig.ScriptSuffix}", [.. ArtefactResourceAssemblies]);
        await MasterDatabase.SqlStatement(ReplaceSqlRuntimeParameters(sr.ReadToEnd())).NonQueryAsync(cancellationToken);

        Logger.LogInformation("{Content}", $"    Database '{DatabaseName}' dropped.");
        return true;
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Create"/> command.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This is invoked by using the <see cref="CommandExecuteAsync(string, Func{CancellationToken, Task{bool}}, Func{string}?, CancellationToken)"/>.
    /// <para>The <c>@DatabaseName</c> literal within the resulting (embedded resource) is replaced by the <see cref="DatabaseName"/> using a <see cref="string.Replace(string, string)"/> (i.e. not database parameterized as not all databases support).</para></remarks>
    protected virtual async Task<bool> DatabaseCreateAsync(CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("{Content}", "  Create database...");

        var exists = await DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
        if (exists)
        {
            Logger.LogInformation("{Content}", $"    Database '{DatabaseName}' already exists and therefore not created.");
            return true;
        }

        using var sr = GetRequiredResourcesStreamReader($"DatabaseCreate.{SchemaConfig.ScriptSuffix}", [.. ArtefactResourceAssemblies]);
        await MasterDatabase.SqlStatement(ReplaceSqlRuntimeParameters(sr.ReadToEnd())).NonQueryAsync(cancellationToken);

        Logger.LogInformation("{Content}", $"    Database '{DatabaseName}' did not exist and was created.");
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", $"  Probing for '{OnDatabaseCreateName}' embedded resources: {string.Join(", ", GetNamespacesWithSuffix($"{MigrationsNamespace}.*.{SchemaConfig.ScriptSuffix}"))}");

        var scripts = new List<DatabaseMigrationScript>();
        foreach (var ass in Args.ProbeAssemblies)
        {
            foreach (var name in ass.Assembly.GetManifestResourceNames().Where(rn => Namespaces.Any(ns => rn.StartsWith($"{ns}.{MigrationsNamespace}.", StringComparison.InvariantCulture) && rn.EndsWith($".{OnDatabaseCreateName}.{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase))).OrderBy(x => x))
            {
                scripts.Add(new DatabaseMigrationScript(this, ass.Assembly, name) { RunAlways = true });
            }
        }

        if (scripts.Count == 0)
        {
            Logger.LogInformation("{Content}", NothingFoundText);
            return true;
        }

        Logger.LogInformation("{Content}", "  Execute the embedded resources...");
        return await ExecuteScriptsAsync(scripts, true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Migrate"/> command.
    /// </summary>
    private async Task<bool> DatabaseMigrateAsync(CancellationToken cancellationToken)
    {
        Logger.LogInformation("{Content}", $"  Probing for embedded resources: {string.Join(", ", GetNamespacesWithSuffix($"{MigrationsNamespace}.*.{SchemaConfig.ScriptSuffix}"))}");

        // Function to add the script in a consistent manner.
        void AddScript(List<DatabaseMigrationScript> scripts, Assembly assembly, string name)
        {
            // A name should be unique; always use the first version.
            if (scripts.Any(x => x.Name == name))
                return;

            // Determine run order and add script to list.
            var order = name.EndsWith($".pre.deploy.{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase) ? 1 :
                        name.EndsWith($".post.deploy.{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase) ? 3 : 2;

            scripts.Add(new DatabaseMigrationScript(this, assembly, name) { GroupOrder = order, RunAlways = order != 2 });
        };

        // Get all the resources and their included scripts from the assemblies.
        var scripts = new List<DatabaseMigrationScript>();
        foreach (var ass in Args.ProbeAssemblies)
        {
            foreach (var name in ass.Assembly.GetManifestResourceNames().Where(rn => Namespaces.Any(ns => rn.StartsWith($"{ns}.{MigrationsNamespace}.", StringComparison.InvariantCulture))).OrderBy(x => x))
            {
                // Ignore any/all database create scripts.
                if (name.EndsWith($".{OnDatabaseCreateName}.{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase))
                    continue;

                AddScript(scripts, ass.Assembly, name);
            }
        }

        // Include any explicitly named scripts.
        foreach (var s in Args.Scripts.Where(x => x.Command == MigrationCommand.Migrate))
        {
            AddScript(scripts, s.Assembly, s.Name);
        }

        var unembeddedScripts = GetUnembeddedMigrationScripts(Args.OutputDirectory, MigrationsNamespace, SchemaConfig.ScriptSuffix, scripts.Select(x => x.Name));
        if (unembeddedScripts.Count > 0)
        {
            Logger.LogError("{Content}", $"  Found {unembeddedScripts.Count} migration script(s) on disk that are not embedded and will not be applied:");
            foreach (var script in unembeddedScripts)
            {
                Logger.LogError("{Content}", $"    {script.FullName}");
            }

            Logger.LogError("{Content}", "  Rebuild the project and ensure the migration script(s) are included as embedded resources.");
            Logger.LogInformation("{Content}", string.Empty);
            return false;
        }

        if (scripts.Count == 0)
        {
            Logger.LogInformation("{Content}", NothingFoundText);
            return true;
        }

        var previous = new HashSet<string>(await Journal.GetExecutedScriptsAsync(cancellationToken).ConfigureAwait(false), StringComparer.Ordinal);
        if (scripts.Any(x => x.RunAlways || !previous.Contains(x.Name)))
            await InvalidateSchemaStateAsync(cancellationToken).ConfigureAwait(false);

        Logger.LogInformation("{Content}", "  Execute the embedded resources...");
        return await ExecuteScriptsAsync(scripts, true, cancellationToken).ConfigureAwait(false);
    }

    internal static List<FileInfo> GetUnembeddedMigrationScripts(DirectoryInfo? outputDirectory, string migrationsNamespace, string scriptSuffix, IEnumerable<string> embeddedMigrationNames)
    {
        if (outputDirectory is null)
            return [];

        var migrationsDirectory = new DirectoryInfo(Path.Combine(outputDirectory.FullName, migrationsNamespace));
        if (!migrationsDirectory.Exists)
            return [];

        var embeddedNames = embeddedMigrationNames.ToArray();
        return migrationsDirectory.GetFiles($"*.{scriptSuffix}", SearchOption.AllDirectories)
            .Where(file => !file.Name.Equals($"{OnDatabaseCreateName}.{scriptSuffix}", StringComparison.InvariantCultureIgnoreCase)
                && !file.Name.EndsWith($".{OnDatabaseCreateName}.{scriptSuffix}", StringComparison.InvariantCultureIgnoreCase))
            .Where(file =>
            {
                var relativePath = Path.GetRelativePath(migrationsDirectory.FullName, file.FullName);
                var relativeDirectory = Path.GetDirectoryName(relativePath);
                var normalizedDirectory = string.IsNullOrEmpty(relativeDirectory)
                    ? string.Empty
                    : string.Join('.', relativeDirectory.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                        .Select(segment =>
                        {
                            var normalized = segment.Replace(' ', '_').Replace('-', '_');
                            return normalized.Length > 0 && char.IsDigit(normalized[0]) ? $"_{normalized}" : normalized;
                        })) + ".";
                var resourceSuffix = $".{migrationsNamespace}.{normalizedDirectory}{Path.GetFileName(relativePath)}";
                return !embeddedNames.Any(name => name.EndsWith(resourceSuffix, StringComparison.InvariantCultureIgnoreCase));
            })
            .ToList();
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.CodeGen"/> command.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>. Additionally, on success the code-generation statistics summary should be returned to append to the log.</returns>
    /// <remarks>This will only be invoked where <see cref="IsCodeGenEnabled"/> is set to <c>true</c>.</remarks>
    protected async virtual Task<(bool Success, string? Statistics)> DatabaseCodeGenAsync(CancellationToken cancellationToken = default)
    {
        if (CodeGenConfigFile == null || !CodeGenConfigFile.Exists)
            throw new InvalidOperationException("Internal error; expected code-gen configuration file to be set and to exist; or alternatively, this method can be overridden to provide the custom code-generation functionality.");

        // Create the code-generator arguments; tracking any newly created migration scripts as these will not have been applied by the preceding Migrate command.
        var createdMigrationScripts = new List<FileInfo>();
        var cga = new CodeGeneratorArgs
        {
            Logger = Args.Logger,
            OutputDirectory = Args.OutputDirectory,
            ScriptFileName = "Database.yaml",
            ConfigFileName = CodeGenConfigFile.FullName,
            ExpectNoChanges = Args.ExpectNoChanges,
            IsVerbose = Args.IsVerbose,
            ArtefactProcessed = artefact =>
            {
                if (artefact.Outcome == CodeGenOutcome.Created && !artefact.IsSimulation && IsMigrationScriptPath(artefact.FullPath))
                    createdMigrationScripts.Add(new FileInfo(artefact.FullPath));

                Args.ArtefactProcessed?.Invoke(artefact);
            }
        };

        cga.Parameters.Add("__migrator", this);

        // Add the assemblies in reverse order to ensure the assembly with the highest precedence is processed last (as the code-gen will use the first found resource where duplicates exist).
        cga.Assemblies.AddRange(Args.Assemblies.Select(x => x.Assembly).Reverse());

        // Create the code-generator and set the reference to this migrator for use during code-generation.
        var codeGenerator = await CodeGenerator.CreateAsync<CodeGen.DbCodeGenerator>(cga).ConfigureAwait(false);
        codeGenerator.Migrator = this;

        // Execute the code-generation.
        try
        {
            var stats = await codeGenerator.GenerateAsync(cga.ConfigFileName).ConfigureAwait(false);
            if (createdMigrationScripts.Count > 0 && !OnCodeGenMigrationScriptsCreated(createdMigrationScripts))
                return (false, null);

            var skipped = stats.GenOnceSkippedCount == 0 ? string.Empty : $", GenOnceSkipped = {stats.GenOnceSkippedCount}";
            return (true, $", Files: Unchanged = {stats.NotChangedCount}, Updated = {stats.UpdatedCount}, Created = {stats.CreatedCount}{skipped}, TotalLines = {stats.LinesOfCodeCount}");
        }
        catch (CodeGenException cgex)
        {
            Logger.LogError("{Content}", cgex.Message);
            Logger.LogInformation("{Content}", string.Empty);
            return (false, null);
        }
        catch (CodeGenChangesFoundException cgcfex)
        {
            Logger.LogError("{Content}", cgcfex.Message);
            Logger.LogInformation("{Content}", string.Empty);
            return (false, null);
        }
    }

    /// <summary>
    /// Invoked after code-generation where one or more new migration scripts (see <see cref="MigrationsNamespace"/>) were created.
    /// </summary>
    /// <param name="scripts">The newly created migration script files.</param>
    /// <returns><c>true</c> to continue; otherwise, <c>false</c> to fail the command.</returns>
    /// <remarks>Code-generation is executed after the <see cref="MigrationCommand.Migrate"/> command and migration scripts are only probed as embedded resources; as such, newly created scripts
    /// can not be applied until the project has been rebuilt. Where <see cref="MigrationCommand.Migrate"/> was requested the default implementation will log an error and return <c>false</c>
    /// to avoid subsequent commands executing against a partially migrated database; otherwise, a warning is logged and <c>true</c> is returned.</remarks>
    protected virtual bool OnCodeGenMigrationScriptsCreated(IReadOnlyList<FileInfo> scripts)
    {
        var fail = Args.MigrationCommand.HasFlag(MigrationCommand.Migrate);
        var level = fail ? LogLevel.Error : LogLevel.Warning;
        Logger.Log(level, "{Content}", $"  Code-generation created {scripts.Count} new migration script(s) that have not been applied to the database:");
        foreach (var script in scripts)
        {
            Logger.Log(level, "{Content}", $"    {script.FullName}");
        }

        Logger.Log(level, "{Content}", "  Rebuild the project (to embed the new script(s)) and re-run the migration to apply.");
        Logger.LogInformation("{Content}", string.Empty);
        return !fail;
    }

    /// <summary>
    /// Indicates whether the <paramref name="path"/> is located within the <see cref="MigrationArgsBase.OutputDirectory"/> <see cref="MigrationsNamespace"/> directory (including sub-directories).
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <returns><c>true</c> where a migration script path; otherwise, <c>false</c>.</returns>
    protected bool IsMigrationScriptPath(string path)
    {
        if (Args.OutputDirectory is null || string.IsNullOrEmpty(path))
            return false;

        var directory = Path.GetFullPath(Path.Combine(Args.OutputDirectory.FullName, MigrationsNamespace)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(directory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Schema"/> command.
    /// </summary>
    private async Task<bool> DatabaseSchemaAsync(CancellationToken cancellationToken)
    {
        if (SchemaObjectTypes.Length == 0)
        {
            Logger.LogWarning("{Content}", $"  No schema object types have been configured for support; as such this command will not be executed.");
            return true;
        }

        // Build list of all known schema type objects to be dropped and created.
        var scripts = new List<DatabaseMigrationScript>();

        // See if there are any files out there that should take precedence over embedded resources.
        var dir = new DirectoryInfo(CodeGenConsole.GetBaseExeDirectory());
        if (dir != null && dir.Exists)
        {
            var di = new DirectoryInfo(Path.Combine(dir.FullName, SchemaNamespace));
            Logger.LogInformation("{Content}", $"  Probing for files (recursively): {Path.Combine(di.FullName, "*", $"*.{SchemaConfig.ScriptSuffix}")}");

            if (di.Exists)
            {
                foreach (var fi in di.GetFiles($"*.{SchemaConfig.ScriptSuffix}", SearchOption.AllDirectories))
                {
                    var rn = $"{fi.FullName[((dir.Parent?.FullName.Length + 1) ?? 0)..]}".Replace(' ', '_').Replace('-', '_').Replace('\\', '.').Replace('/', '.');
                    scripts.Add(new DatabaseMigrationScript(this, fi, rn));
                }
            }
        }

        // Get all the resources from the assemblies.
        Logger.LogInformation("{Content}", $"  Probing for embedded resources: {string.Join(", ", GetNamespacesWithSuffix($"{SchemaNamespace}.*.{SchemaConfig.ScriptSuffix}"))}");
        foreach (var ass in Args.ProbeAssemblies)
        {
            foreach (var rn in ass.Assembly.GetManifestResourceNames().OrderBy(x => x))
            {
                // Filter on schema namespace prefix and suffix of '.<SchemaConfig.ScriptSuffix>'.
                if (!(Namespaces.Any(x => rn.StartsWith($"{x}.{SchemaNamespace}.", StringComparison.InvariantCulture) && rn.EndsWith($".{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase))))
                    continue;

                // Filter out any picked up from file system probe above.
                if (scripts.Any(x => x.Name == rn))
                    continue;

                scripts.Add(new DatabaseMigrationScript(this, ass.Assembly, rn));
            }
        }

        // Include any explicitly named scripts.
        foreach (var ss in Args.Scripts.Where(x => x.Command == MigrationCommand.Schema))
        {
            if (scripts.Any(x => x.Name == ss.Name))
                continue;

            scripts.Add(new DatabaseMigrationScript(this, ss.Assembly, ss.Name));
        }

        // Make sure there is work to be done.
        if (scripts.Count == 0)
        {
            Logger.LogInformation("{Content}", NothingFoundText);
            return true;
        }

        // Execute the database specific logic.
        return await DatabaseSchemaAsync(scripts, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Schema"/> command.
    /// </summary>
    /// <param name="migrationScripts">The <see cref="DatabaseMigrationScript"/> list discovered during the file and resource probes.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This is invoked by using the <see cref="CommandExecuteAsync(string, Func{CancellationToken, Task{bool}}, Func{string}?, CancellationToken)"/>.</remarks>
    protected virtual async Task<bool> DatabaseSchemaAsync(List<DatabaseMigrationScript> migrationScripts, CancellationToken cancellationToken = default)
    {
        // Parse each migration script and convert to the corresponding schema script.
        var list = new List<DatabaseSchemaScriptBase>();
        foreach (var migrationScript in migrationScripts)
        {
            var script = ValidateAndReadySchemaScript(CreateSchemaScript(migrationScript));
            if (script.HasError)
            {
                Logger.LogError("{Content}", $"SQL script '{migrationScript.Name}' is not valid: {script.ErrorMessage}");
                return false;
            }

            list.Add(script);
        }

        var orderedSchemaScripts = list.OrderBy(x => x.SchemaOrder).ThenBy(x => x.TypeOrder).ThenBy(x => x.Schema).ThenBy(x => x.Name).ToList();
        var unsafeScripts = orderedSchemaScripts.Where(x => !x.IsDefinitionOnly || x.ContentHash is null).Select(x => x.MigrationScript).ToList();
        var fingerprint = unsafeScripts.Count == 0 ? CalculateSchemaFingerprint(orderedSchemaScripts) : null;
        var schemaStateJournal = Journal as IDatabaseSchemaStateJournal;

        if (Args.ForceSchema)
            Logger.LogInformation("{Content}", "  Schema execution forced by configuration or command line.");
        else if (Args.DropSchemaObjects)
            Logger.LogInformation("{Content}", "  Schema execution forced because schema objects are configured to be dropped.");
        else if (unsafeScripts.Count > 0)
            Logger.LogInformation("{Content}", $"  Schema execution enabled because the following script(s) could not be confirmed as containing only the object definition (e.g. additional batches or statements): {string.Join(", ", unsafeScripts.Select(x => x.Name))}");
        else if (schemaStateJournal is null)
            Logger.LogWarning("{Content}", "  The configured journal does not support schema-state tracking; schema scripts will run every time.");
        else
        {
            var lastState = await schemaStateJournal.GetLatestSchemaStateAsync(cancellationToken).ConfigureAwait(false);
            if (string.Equals(lastState, $"{SchemaStateHashPrefix}{fingerprint}", StringComparison.Ordinal))
            {
                Logger.LogInformation("{Content}", "  Schema unchanged; skipped. Use --force-schema to execute.");
                return true;
            }

            Logger.LogInformation("{Content}", lastState == SchemaStateInvalidated
                ? "  Schema execution enabled because a previous migration, SQL execution, or schema run was incomplete."
                : lastState == null
                    ? "  Schema execution enabled because no successful schema fingerprint exists."
                    : "  Schema execution enabled because the schema scripts or execution settings have changed.");
        }

        // Drop all existing (in reverse order).
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", "  Drop known schema objects...");

        if (schemaStateJournal is not null)
            await schemaStateJournal.RecordSchemaStateAsync(SchemaStateInvalidated, cancellationToken).ConfigureAwait(false);

        var fullDrop = Args.DropSchemaObjects;
        if (!fullDrop && MustDropSchemaObjectTypes.Length > 0)
            fullDrop = list.Where(x => MustDropSchemaObjectTypes.Contains(x.Type, StringComparer.OrdinalIgnoreCase)).Any();

        int i = 0;
        var ss = new List<DatabaseMigrationScript>();
        if (fullDrop || list.Where(x => !x.SupportsReplace).Any())
        {
            foreach (var sor in list.Where(x => fullDrop || !x.SupportsReplace).OrderByDescending(x => x.SchemaOrder).ThenByDescending(x => x.TypeOrder).ThenByDescending(x => x.Schema).ThenByDescending(x => x.Name))
            {
                ss.Add(new DatabaseMigrationScript(this, sor.SqlDropStatement, sor.SqlDropStatement) { GroupOrder = i++, RunAlways = true });
            }

            if (!await ExecuteScriptsAsync(ss, true, cancellationToken).ConfigureAwait(false))
                return false;
        }
        else
            Logger.LogInformation("{Content}", "    ** Note: All schema objects implement replace functionality and therefore there is no need to drop existing. **");

        // Execute each migration script proper (i.e. create 'em as scripted).
        i = 0;
        ss.Clear();
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", "  Create (or replace) known schema objects...");
        foreach (var sor in orderedSchemaScripts)
        {
            var migrationScript = sor.MigrationScript;
            migrationScript.GroupOrder = i++;
            migrationScript.RunAlways = true;
            migrationScript.Tag = sor.SqlCreateStatement;
            ss.Add(migrationScript);
        }

        if (!await ExecuteScriptsAsync(ss, true, cancellationToken).ConfigureAwait(false))
            return false;

        if (schemaStateJournal is not null && fingerprint is not null)
            await schemaStateJournal.RecordSchemaStateAsync($"{SchemaStateHashPrefix}{fingerprint}", cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Calculates the fingerprint for the ordered schema scripts and settings that affect their execution.
    /// </summary>
    /// <param name="scripts">The schema scripts in execution order.</param>
    /// <returns>The SHA-256 fingerprint.</returns>
    internal string CalculateSchemaFingerprint(IEnumerable<DatabaseSchemaScriptBase> scripts)
    {
        var content = new StringBuilder();
        void Append(string? value)
        {
            value ??= string.Empty;
            content.Append(value.Length).Append(':').Append(value);
        }

        Append($"DbEx.SchemaFingerprint.{SchemaFingerprintVersion}");
        Append(Provider);
        Append(SchemaObjectTypes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var value in SchemaObjectTypes)
            Append(value);

        Append(MustDropSchemaObjectTypes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var value in MustDropSchemaObjectTypes)
            Append(value);

        Append(Args.SchemaOrder.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var value in Args.SchemaOrder)
            Append(value);

        var orderedScripts = scripts.ToList();
        Append(orderedScripts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var schemaScript in orderedScripts)
        {
            Append(schemaScript.MigrationScript.Name);
            Append(schemaScript.ContentHash);
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
    }

    /// <summary>
    /// Creates a corresponding <see cref="DatabaseSchemaScriptBase"/> from the <paramref name="migrationScript"/>.
    /// </summary>
    /// <param name="migrationScript">The <see cref="DatabaseMigrationScript"/>.</param>
    /// <returns>The corresponding <see cref="DatabaseSchemaScriptBase"/>.</returns>
    protected abstract DatabaseSchemaScriptBase CreateSchemaScript(DatabaseMigrationScript migrationScript);

    /// <summary>
    /// Validate and ready schema (assign type and schema order) script.
    /// </summary>
    private DatabaseSchemaScriptBase ValidateAndReadySchemaScript(DatabaseSchemaScriptBase script)
    {
        if (script.HasError)
            return script;

        var index = Array.FindIndex(SchemaObjectTypes, x => string.Compare(x, script.Type, StringComparison.OrdinalIgnoreCase) == 0);
        if (index < 0)
        {
            script.ErrorMessage = $"The SQL statement `CREATE` with object type '{script.Type}' is not supported; only the following are supported: {string.Join(", ", SchemaObjectTypes)}.";
            return script;
        }

        script.TypeOrder = index;

        if (script.Schema != null)
            script.SchemaOrder = Args.SchemaOrder.IndexOf(script.Schema);

        if (script.SchemaOrder < 0)
            script.SchemaOrder = Args.SchemaOrder.Count;

        return script;
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Reset"/> command.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This is invoked by using the <see cref="CommandExecuteAsync(string, Func{CancellationToken, Task{bool}}, Func{string}?, CancellationToken)"/>.</remarks>
    protected virtual async Task<bool> DatabaseResetAsync(CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("{Content}", "  Querying database to infer table(s) schema...");

        var tables = await Database.SelectSchemaAsync(this, cancellationToken).ConfigureAwait(false);
        var query = tables.Where(DataResetFilterPredicate);
        if (Args.DataResetFilterPredicate != null)
            query = query.Where(Args.DataResetFilterPredicate);

        Logger.LogInformation("{Content}", "  Deleting data from all tables (except filtered)...");
        var delete = query.Where(x => !x.IsAView).ToList();
        if (delete.Count == 0)
        {
            Logger.LogInformation("{Content}", "    None.");
            return true;
        }

        using var sr = GetRequiredResourcesStreamReader($"DatabaseReset_{SchemaConfig.ScriptSuffix}", [.. ArtefactResourceAssemblies], StreamLocator.HandlebarsExtensions);
        var cg = new HandlebarsCodeGenerator(sr);
        var sql = cg.Generate(delete);

        using var sr2 = new StringReader(sql);
        string? line;
        while ((line = sr2.ReadLine()) != null)
        {
            Logger.LogInformation("{Content}", $"    {line}");
        }

        await Database.SqlStatement(ReplaceSqlRuntimeParameters(sql)).SelectQueryAsync(dr => { Logger.LogInformation("{Content}", $"    {dr.GetValue<string>("FQN")}"); return 0; }, cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Gets the <see cref="MigrationCommand.Reset"/> table filtering predicate.
    /// </summary>
    /// <remarks>Used to filter out any system or internal tables that should not be reset. The <see cref="MigrationArgsBase.DataResetFilterPredicate"/> is applied after this predicate (i.e. it can not override the base filtering).</remarks>
    protected abstract Func<DbSchema.DbTableSchema, bool> DataResetFilterPredicate { get; }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Data"/> command.
    /// </summary>
    private async Task<bool> DatabaseDataAsync(CancellationToken cancellationToken)
    {
        var names = new List<string>();
        foreach (var ass in Args.Assemblies)
        {
            foreach (var dns in ass.DataNamespaces)
            {
                names.Add($"{ass.Assembly.GetName().Name}.{dns}.*");
            }
        }

        Logger.LogInformation("{Content}", $"  Probing for embedded resources: {string.Join(", ", names)}");

        var list = new List<(Assembly Assembly, string ResourceName)>();
        foreach (var ass in Args.Assemblies)
        {
            foreach (var rn in ass.Assembly.GetManifestResourceNames().OrderBy(x => x))
            {
                foreach (var dns in ass.DataNamespaces)
                {
                    // Filter on schema namespace prefix and supported suffixes.
                    if (!Namespaces.Any(x => rn.StartsWith($"{x}.{dns}.", StringComparison.InvariantCulture) && (rn.EndsWith($".{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase)
                        || rn.EndsWith(".yaml", StringComparison.InvariantCultureIgnoreCase) || rn.EndsWith(".yml", StringComparison.InvariantCultureIgnoreCase)
                        || rn.EndsWith(".json", StringComparison.InvariantCultureIgnoreCase) || rn.EndsWith(".jsn", StringComparison.InvariantCultureIgnoreCase))))
                        continue;

                    // Filter on named resources where specified; otherwise, include by default.
                    if (!Args.DataParserArgs.NamedResources.TryGetValue(ass.Assembly, out var namedResources) || namedResources.Any(nr => rn.EndsWith(nr, StringComparison.InvariantCulture)))
                        list.Add((ass.Assembly, rn));
                }
            }
        }

        // Make sure there is work to be done.
        if (list.Count == 0)
        {
            Logger.LogInformation("{Content}", NothingFoundText);
            return true;
        }

        // Infer database schema.
        Logger.LogInformation("{Content}", "  Querying database to infer table(s)/column(s) schema...");
        var dbTables = await Database.SelectSchemaAsync(this, cancellationToken).ConfigureAwait(false);

        // Iterate through each resource - parse the data, then insert/merge as requested.
        var parser = new DataParser(this, dbTables);
        foreach (var item in list)
        {
            using var sr = new StreamReader(item.Assembly.GetManifestResourceStream(item.ResourceName)!);

            if (item.ResourceName.EndsWith($".{SchemaConfig.ScriptSuffix}", StringComparison.InvariantCultureIgnoreCase))
            {
                // Execute the SQL script directly.
                Logger.LogInformation("{Content}", string.Empty);
                Logger.LogInformation("{Content}", $"** Executing: {item.ResourceName}");

                var ss = new DatabaseMigrationScript(this, item.Assembly, item.ResourceName) { RunAlways = true };
                if (!await ExecuteScriptsAsync([ss], false, cancellationToken).ConfigureAwait(false))
                    return false;
            }
            else
            {
                // Handle the YAML/JSON - parse and execute.
                try
                {
                    Logger.LogInformation("{Content}", string.Empty);
                    Logger.LogInformation("{Content}", $"** Parsing and executing: {item.ResourceName}");

                    var tables = item.ResourceName.EndsWith(".json", StringComparison.InvariantCultureIgnoreCase) || item.ResourceName.EndsWith(".jsn", StringComparison.InvariantCultureIgnoreCase)
                        ? await parser.ParseJsonAsync(sr, cancellationToken).ConfigureAwait(false) 
                        : await parser.ParseYamlAsync(sr, cancellationToken).ConfigureAwait(false);

                    if (!await DatabaseDataAsync(tables, cancellationToken).ConfigureAwait(false))
                        return false;
                }
                catch (DataParserException dpex)
                {
                    Logger.LogError("{Content}", dpex.Message);
                    return false;
                }
            }
        }

        // All good if we got this far!
        return true;
    }

    /// <summary>
    /// Performs the <see cref="MigrationCommand.Data"/> command.
    /// </summary>
    /// <param name="dataTables">The <see cref="DataTable"/> list that contains the parsed data to be inserted/merged.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>This is invoked by using the <see cref="CommandExecuteAsync(string, Func{CancellationToken, Task{bool}}, Func{string}?, CancellationToken)"/>.</remarks>
    protected virtual async Task<bool> DatabaseDataAsync(List<DataTable> dataTables, CancellationToken cancellationToken = default)
    {
        // Cache the compiled code-gen template.
        if (_dataCodeGen == null)
        {
            using var sr = GetRequiredResourcesStreamReader($"DatabaseData_{SchemaConfig.ScriptSuffix}", [.. ArtefactResourceAssemblies], StreamLocator.HandlebarsExtensions);
#if NET7_0_OR_GREATER
            _dataCodeGen = new HandlebarsCodeGenerator(await sr.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
#else
            _dataCodeGen = new HandlebarsCodeGenerator(await sr.ReadToEndAsync().ConfigureAwait(false));
#endif
        }

        foreach (var table in dataTables)
        {
            Logger.LogInformation("{Content}", string.Empty);
            Logger.LogInformation("{Content}", $"---- Executing {table.Schema}{(table.Schema == string.Empty ? "" : ".")}{table.Name} SQL:");

            if (table.PreConditionSql is not null)
            {
                var csql = ReplaceSqlRuntimeParameters(table.PreConditionSql);
                Logger.LogInformation("{Content}", "Execute pre-condition SQL:");
                Logger.LogInformation("{Content}", csql);
                Logger.LogInformation("{Content}", string.Empty);

                var result = await Database.SqlStatement(ReplaceSqlRuntimeParameters(csql)).ScalarAsync<int>(cancellationToken).ConfigureAwait(false);
                if (result == 0)
                {
                    Logger.LogInformation("{Content}", $"Result: Pre-condition was _not_ satisfied.");
                    continue;
                }

                Logger.LogInformation("{Content}", $"Result: Pre-condition was satisfied.");
                Logger.LogInformation("{Content}", string.Empty);
            }

            var sql = ReplaceSqlRuntimeParameters(_dataCodeGen.Generate(table));
            Logger.LogInformation("{Content}", sql);

            var rows = await Database.SqlStatement(sql).ScalarAsync<object>(cancellationToken).ConfigureAwait(false);
            Logger.LogInformation("{Content}", $"Result: {rows} rows affected.");
        }

        return true;
    }

    /// <summary>
    /// Gets the <see cref="Namespaces"/> with the specified namespace suffix applied.
    /// </summary>
    private string[] GetNamespacesWithSuffix(string suffix, bool reverse = false)
    {
        suffix.ThrowIfNull(nameof(suffix));

        var list = new List<string>();
        foreach (var ns in reverse ? Namespaces.AsEnumerable().Reverse() : Namespaces)
        {
            list.Add($"{ns}.{suffix}");
        }

        return list.Count == 0 ? ["(none)"] : [.. list];
    }

    /// <summary>
    /// Creates a new script using the <paramref name="name"/> template within the <see cref="MigrationsNamespace"/> folder.
    /// </summary>
    /// <param name="name">The script resource template name; defaults to '<c>default</c>'.</param>
    /// <param name="parameters">The optional parameters.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    public async Task<bool> CreateScriptAsync(string? name = null, IDictionary<string, string?>? parameters = null, CancellationToken cancellationToken = default)
    {
        PreExecutionInitialization();
        return await CommandExecuteAsync("DATABASE SCRIPT: Create a new database script...", async ct => await CreateScriptInternalAsync(name, parameters, ct).ConfigureAwait(false), null, cancellationToken, propagateCancellation: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the new script.
    /// </summary>
    private async Task<bool> CreateScriptInternalAsync(string? name, IDictionary<string, string?>? parameters, CancellationToken cancellationToken)
    {
        name ??= "Default";
        cancellationToken.ThrowIfCancellationRequested();
        var providerType = GetType();
        while (providerType.BaseType != null && providerType.BaseType != typeof(DatabaseMigrationBase))
            providerType = providerType.BaseType;

        var template = ScriptTemplate.Discover(SchemaConfig.ScriptSuffix, Args, providerType.Assembly, ArtefactResourceAssemblies)
            .FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (template == null)
        {
            Logger.LogError("{Content}", $"The Script '{name}' does not exist. Use --help to list available scripts.");
            return false;
        }

        if (Args.OutputDirectory == null)
            throw new InvalidOperationException("Args.OutputDirectory has not been correctly determined.");

        var data = new { Parameters = template.ResolveParameters(parameters, Args.OutputDirectory, out _) };
        var fn = $"{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)}-{template.FileName.Replace("[", "{{").Replace("]", "}}")}.{SchemaConfig.ScriptSuffix}";
        fn = new HandlebarsCodeGenerator(fn).Generate(data).Replace(" ", "-").ToLowerInvariant();
        if (fn.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fn.Contains('/') || fn.Contains('\\'))
            throw new CodeGenException($"Script template '{template.Source}' rendered an invalid migration filename '{fn}'. Use simple identifier inputs.");

        var content = new HandlebarsCodeGenerator(template.Content).Generate(data);
        var fi = new FileInfo(Path.Combine(Args.OutputDirectory.FullName, MigrationsNamespace, fn));
        if (!fi.Directory!.Exists)
            fi.Directory.Create();

        FileStream stream;
        try
        {
            stream = new FileStream(fi.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        }
        catch (IOException) when (File.Exists(fi.FullName))
        {
            throw new CodeGenException($"Script file '{fi.FullName}' already exists and was not changed. Retry with a different timestamp or filename.");
        }

        try
        {
            await using (stream.ConfigureAwait(false))
            {
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true);
                await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            File.Delete(fi.FullName);
            throw;
        }

        Logger.LogWarning("{Content}", $"Script file created: {fi.FullName}");
        return true;
    }

    /// <summary>
    /// Executes the raw SQL statements by creating the equivalent <see cref="DatabaseMigrationScript"/> and invoking <see cref="ExecuteScriptsAsync"/>.
    /// </summary>
    /// <param name="statements">The SQL statements.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    /// <remarks>A maximum of 999 SQL statements may be executed at one-time. Each script is run independently (i.e. not within an overall database transaction); therefore, any preceding scripts before error will have executed successfully.</remarks>
    public async Task<bool> ExecuteSqlStatementsAsync(string[]? statements, CancellationToken cancellationToken = default)
    {
        PreExecutionInitialization();
        return await CommandExecuteAsync($"DATABASE EXECUTE: Executing the {statements?.Length ?? 0} statement(s)...", async ct => await ExecuteSqlStatementsInternalAsync(statements, ct).ConfigureAwait(false), null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the SQL statements (files or raw SQL).
    /// </summary>
    private async Task<bool> ExecuteSqlStatementsInternalAsync(string[]? statements, CancellationToken cancellationToken)
    {
        if (statements == null || statements.Length == 0)
        {
            Logger.LogInformation("{Content}", "  No statements to execute.");
            return true;
        }

        if (statements.Length >= 1000)
            throw new ArgumentException("A maximum of 999 SQL statements may be executed at one-time.", nameof(statements));

        if (Journal is IDatabaseSchemaStateJournal schemaStateJournal && (await schemaStateJournal.GetLatestSchemaStateAsync(cancellationToken).ConfigureAwait(false))?.StartsWith(SchemaStateHashPrefix, StringComparison.Ordinal) == true)
            await InvalidateSchemaStateAsync(cancellationToken).ConfigureAwait(false);

        for (int i = 0; i < statements.Length; i++)
        {
            Logger.LogInformation("{Content}", string.Empty);

            if (i > 0)
            {
                Logger.LogInformation("{Content}", $"  {new string('-', 78)}");
                Logger.LogInformation("{Content}", string.Empty);
            }

            if (!await ExecuteSqlStatementInternalAsync(statements[i], i, cancellationToken).ConfigureAwait(false))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Executes an individual SQL statement (file or raw SQL).
    /// </summary>
    private async Task<bool> ExecuteSqlStatementInternalAsync(string statement, int index, CancellationToken cancellationToken)
    {
        // If the statement is not a file, assume it is a raw SQL statement and create a temporary script to execute it.
        if (!File.Exists(statement))
        {
            if (string.IsNullOrWhiteSpace(statement))
            {
                Logger.LogWarning("{Content}", $"** Statement is empty; skipping... [#{index + 1}]");
                return true;
            }

            if (statement.StartsWith('>'))
                statement = statement[1..];
            else
            {
                Logger.LogError("{Content}", $"Error: Statement is not a file (does not exist) or does not start with '>' (raw SQL). [#{index + 1}]");
                return false;
            }

            if (string.IsNullOrWhiteSpace(statement))
            {
                Logger.LogWarning("{Content}", $"** Statement is empty; skipping... [#{index + 1}]");
                return true;
            }

            Logger.LogInformation("{Content}", $"** Executing: Raw SQL [#{index + 1}]...");
            var script = new DatabaseMigrationScript(this, statement, $"{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)}-console-execute.{index + 1:000}.{SchemaConfig.ScriptSuffix}");
            await ExecuteScriptAsync(script, cancellationToken).ConfigureAwait(false);
            return true;
        }

        var fi = new FileInfo(statement);

        // If the statement is a YAML or JSON file, parse it and execute the data insert/merge.
        if (statement.EndsWith(".yaml", StringComparison.InvariantCultureIgnoreCase) || statement.EndsWith(".yml", StringComparison.InvariantCultureIgnoreCase))
        {
            Logger.LogInformation("{Content}", $"** Parsing and executing: {fi.FullName} [#{index + 1}]...");
            using var sr = new StreamReader(statement);
            var schema = await Database.SelectSchemaAsync(this, cancellationToken).ConfigureAwait(false);
            var tables = await new DataParser(this, schema).ParseYamlAsync(sr, cancellationToken).ConfigureAwait(false);
            return await DatabaseDataAsync(tables, cancellationToken).ConfigureAwait(false);
        }

        if (statement.EndsWith(".json", StringComparison.InvariantCultureIgnoreCase) || statement.EndsWith(".jsn", StringComparison.InvariantCultureIgnoreCase))
        {
            Logger.LogInformation("{Content}", $"** Parsing and executing: {fi.FullName} [#{index + 1}]...");
            using var sr = new StreamReader(statement);
            var tables = await new DataParser(this, await Database.SelectSchemaAsync(this, cancellationToken).ConfigureAwait(false)).ParseJsonAsync(sr, cancellationToken).ConfigureAwait(false);
            return await DatabaseDataAsync(tables, cancellationToken).ConfigureAwait(false);
        }

        // Assume the statement is a SQL file, create a script to execute it.
        Logger.LogInformation("{Content}", $"** Executing: {fi.FullName} [#{index + 1}] ...");
        var sqlScript = new DatabaseMigrationScript(this, new FileInfo(statement), Path.GetFileName(statement));
        await ExecuteScriptAsync(sqlScript, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Inspects the database table and outputs schema-based markdown to the console.
    /// </summary>
    /// <param name="parameters">The optional parameters.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><c>true</c> indicates success; otherwise, <c>false</c>.</returns>
    public async Task<bool> InspectAsync(IDictionary<string, string?>? parameters = null, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("{Content}", $"# DATABASE INSPECT (provider: {Provider})");
        Logger.LogInformation("{Content}", string.Empty);

        // Ensure database exists before trying to query the schema.
        var dbExists = await DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
        if (!dbExists)
        {
            Logger.LogWarning("{Content}", $"Database '{DatabaseName}' does not exist; as such there is no schema to inspect.");
            return false;
        }

        Logger.LogInformation("{Content}", "This command is intended to be used as a quick-and-easy way to inspect the inferred database schema based on the current database state. It is not intended to be a full-blown documentation generator; therefore, the output is limited to basic markdown tables that show the column names, data types, nullability, and primary key status for the specified tables. The markdown output can be copied and pasted into any markdown viewer or editor for further formatting or documentation purposes.");
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", "**Note**: The following is based on querying the database system tables/views; it may not be 100% accurate. Always refer to the actual database for the source of truth.");
        Logger.LogInformation("{Content}", string.Empty);

        if (parameters is null || parameters.Count == 0)
            return true;

        // Extract the schema and table names from the parameters.
        string? schema = null;
        string[] names = [];
        if (SchemaConfig.SupportsSchema)
        {
            if (parameters?.TryGetValue("Param0", out schema) ?? false)
                names = [.. parameters.Where(x => x.Key.StartsWith("Param") && x.Key != "Param0" && !string.IsNullOrEmpty(x.Value)).Select(x => x.Value!)];

            if (string.IsNullOrEmpty(schema))
                return true;
        }
        else
            names = [.. parameters.Where(x => x.Key.StartsWith("Param") && !string.IsNullOrEmpty(x.Value)).Select(x => x.Value!)];

        if (names.Length == 0) return true;

        // Query the database schema and find the matching tables to output the markdown for.
        var dbTables = await Database.SelectSchemaAsync(this, cancellationToken).ConfigureAwait(false);
        foreach (string name in names)
        {
            var table = dbTables.Where(x => (schema == null || string.Compare(x.Schema, schema, StringComparison.OrdinalIgnoreCase) == 0) && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            InspectTableMarkdown(schema, name, table);
        }

        return true;
    }

    /// <summary>
    /// Outputs the markdown for the specified table schema.
    /// </summary>
    private void InspectTableMarkdown(string? schema, string name, DbSchema.DbTableSchema? table)
    {
        Logger.LogInformation("{Content}", $"## {(string.IsNullOrEmpty(schema) ? "" : $"{schema.ToUpperInvariant()}.")}{name.ToUpperInvariant()} - Exists: {(table != null ? "Yes" : "No")}");
        Logger.LogInformation("{Content}", string.Empty);

        if (table is null) return;

        Logger.LogInformation("{Content}", $"- Schema: {table.Schema ?? "n/a"}");
        Logger.LogInformation("{Content}", $"- Name: {table.Name}");
        Logger.LogInformation("{Content}", $"- Qualified Name: {SchemaConfig.ToFullyQualifiedTableName(table.Schema, table.Name)}");
        Logger.LogInformation("{Content}", $"- Table or View: {(table.IsAView ? "View" : "Table")}");
        Logger.LogInformation("{Content}", $"- Reference Data: {(table.IsRefData ? "Yes" : "No")}");
        Logger.LogInformation("{Content}", string.Empty);
        Logger.LogInformation("{Content}", "### Columns");
        Logger.LogInformation("{Content}", string.Empty);
        
        var columns = new List<List<string>>();
        foreach (var c in table?.Columns ?? [])
        {
            columns.Add(
            [
                c.Name,
                c.SqlType2,
                c.IsNullable ? "Yes" : "No",
                c.DefaultValue ?? string.Empty,
                c.IsPrimaryKey ? "Yes" : "No",
                c.IsIdentity ? "Yes" : "No",
                c.IsComputed ? "Yes" : "No",
                c.IsUnique ? "Yes" : "No",
                c.IsJsonContent ? "Yes" : "No"
            ]);
        }

        var columnMaxLength = Math.Max("Column".Length, columns.Max(x => x[0].Length));
        var typeMaxLength = Math.Max("Type".Length, columns.Max(x => x[1].Length));
        var isNullMaxLength = Math.Max("Null".Length, columns.Max(x => x[2].Length));
        var defaultMaxLength = Math.Max("Default".Length, columns.Max(x => x[3].Length));
        var pkMaxLength = Math.Max("PK".Length, columns.Max(x => x[4].Length));
        var identityMaxLength = Math.Max("Identity".Length, columns.Max(x => x[5].Length));
        var computedMaxLength = Math.Max("Computed".Length, columns.Max(x => x[6].Length));
        var uniqueMaxLength = Math.Max("Unique".Length, columns.Max(x => x[7].Length));
        var jsonMaxLength = Math.Max("JSON".Length, columns.Max(x => x[8].Length));

        Logger.LogInformation("{Content}", $"| Column{new string(' ', columnMaxLength - "Column".Length)} | Type{new string(' ', typeMaxLength - "Type".Length)} | Null{new string(' ', isNullMaxLength - "Null".Length)} | Default{new string(' ', defaultMaxLength - "Default".Length)} | PK{new string(' ', pkMaxLength - "PK".Length)} | Identity{new string(' ', identityMaxLength - "Identity".Length)} | Computed{new string(' ', computedMaxLength - "Computed".Length)} | Unique{new string(' ', uniqueMaxLength - "Unique".Length)} | JSON{new string(' ', jsonMaxLength - "JSON".Length)} |");
        Logger.LogInformation("{Content}", $"|-{"".PadRight(columnMaxLength, '-')}-|-{"".PadRight(typeMaxLength, '-')}-|-{"".PadRight(isNullMaxLength, '-')}-|-{"".PadRight(defaultMaxLength, '-')}-|-{"".PadRight(pkMaxLength, '-')}-|-{"".PadRight(identityMaxLength, '-')}-|-{"".PadRight(computedMaxLength, '-')}-|-{"".PadRight(uniqueMaxLength, '-')}-|-{"".PadRight(jsonMaxLength, '-')}-|");
        foreach (var column in columns)
        {
            Logger.LogInformation("{Content}", $"| {column[0].PadRight(columnMaxLength)} | {column[1].PadRight(typeMaxLength)} | {column[2].PadRight(isNullMaxLength)} | {column[3].PadRight(defaultMaxLength)} | {column[4].PadRight(pkMaxLength)} | {column[5].PadRight(identityMaxLength)} | {column[6].PadRight(computedMaxLength)} | {column[7].PadRight(uniqueMaxLength)} | {column[8].PadRight(jsonMaxLength)} |");
        }

        Logger.LogInformation("{Content}", string.Empty);
    }

    /// <summary>
    /// Performs a SQL command text runtime parameters (see <see cref="MigrationArgsBase.Parameters"/>) replacement.
    /// </summary>
    /// <param name="sql">The SQL command.</param>
    /// <returns>The resulting SQL command with runtime replacements make.</returns>
    public string ReplaceSqlRuntimeParameters(string sql) => Args.Parameters.Count == 0 
        ? sql : Regex.Replace(sql, "(" + string.Join("|", [.. Args.Parameters.Select(x => $"{{{{{x.Key}}}}}")]) + ")",
            m => Args.Parameters.TryGetValue(m.Value[2..^2], out var pv) ? pv?.ToString()! : throw new InvalidOperationException($"Runtime Parameter '{m.Value}' found within SQL command; a corresponding Parameter value has not been configured."));

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Dispose of the resources.
    /// </summary>
    /// <param name="disposing">Indicates whether to dispose.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;

        Database.Dispose();
        MasterDatabase.Dispose();
    }
}