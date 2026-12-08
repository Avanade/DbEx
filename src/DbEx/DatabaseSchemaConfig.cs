namespace DbEx;

/// <summary>
/// Enables database provider specific configuration and capabilities.
/// </summary>
/// <param name="migration">The owning <see cref="DatabaseMigrationBase"/>.</param>
/// <param name="supportsSchema">Indicates whether the database supports per-database schema-based separation.</param>
/// <param name="defaultSchema">The default schema name used where not explicitly specified.</param>
/// <param name="scriptSuffix">The suffix of the migration script files (e.g. "sql").</param>
public abstract class DatabaseSchemaConfig(DatabaseMigrationBase migration, bool supportsSchema = false, string? defaultSchema = null, string? scriptSuffix = "sql")
{
    private readonly string? _defaultSchema = defaultSchema;

    /// <summary>
    /// Gets the owning <see cref="DatabaseMigrationBase"/>.
    /// </summary>
    public DatabaseMigrationBase Migration { get; } = migration.ThrowIfNull(nameof(migration));

    /// <summary>
    /// Indicates whether the database supports per-database schema-based separation.
    /// </summary>
    public bool SupportsSchema { get; } = supportsSchema;

    /// <summary>
    /// Gets the default schema name used where not explicitly specified.
    /// </summary>
    /// <remarks>Will throw an appropriate exception where accessed incorrectly.</remarks>
    public string DefaultSchema => SupportsSchema
        ? (_defaultSchema ?? throw new InvalidOperationException("The database supports per-database schema-based separation and a default is required."))
        : throw new NotSupportedException("The database does not support per-database schema-based separation.");

    /// <summary>
    /// Gets or sets the suffix of the migration script files (e.g. "sql").
    /// </summary>
    public string ScriptSuffix { get; } = scriptSuffix.ThrowIfNull(nameof(scriptSuffix));

    /// <summary>
    /// Gets the suffix of the identifier column.
    /// </summary>
    /// <remarks>Where matching reference data columns and the specified column is not found, then the suffix will be appended to the specified column name and an additional match will be performed.</remarks>
    public abstract string IdColumnNameSuffix { get; }

    /// <summary>
    /// Gets the suffix of the code column.
    /// </summary>
    /// <remarks>Where matching reference data columns and the specified column is not found, then the suffix will be appended to the specified column name and an additional match will be performed.</remarks>
    public abstract string CodeColumnNameSuffix { get; }

    /// <summary>
    /// Gets the suffix of the JSON column.
    /// </summary>
    public abstract string JsonColumnNameSuffix { get; }

    /// <summary>
    /// Gets the name of the <c>CreatedOn</c> audit column (where it exists).
    /// </summary>
    public abstract string CreatedOnColumnName { get; }

    /// <summary>
    /// Gets the name of the <c>CreatedBy</c> audit column (where it exists).
    /// </summary>
    public abstract string CreatedByColumnName { get; }

    /// <summary>
    /// Gets the name of the <c>UpdatedOn</c> audit column (where it exists).
    /// </summary>
    public abstract string UpdatedOnColumnName { get; }

    /// <summary>
    /// Gets the name of the <c>UpdatedBy</c> audit column (where it exists).
    /// </summary>
    public abstract string UpdatedByColumnName { get; }

    /// <summary>
    /// Gets the name of the <c>TenantId</c> column (where it exists).
    /// </summary>
    public abstract string TenantIdColumnName { get; }

    /// <summary>
    /// Gets the name of the row-version (ETag) column (where it exists).
    /// </summary>
    public abstract string RowVersionColumnName { get; }

    /// <summary>
    /// Gets the name of the logically <c>IsDeleted</c> column (where it exists).
    /// </summary>
    public abstract string IsDeletedColumnName { get; }

    /// <summary>
    /// Gets the name of the reference-data code column (where it exists);
    /// </summary>
    public abstract string RefDataCodeColumnName { get; }

    /// <summary>
    /// Gets the name of the reference-data text column (where it exists);
    /// </summary>
    public abstract string RefDataTextColumnName { get; }

    /// <summary>
    /// Prepares the <see cref="DatabaseMigrationBase"/> <see cref="MigrationArgs"/> as the final opportunity to finalize any standard defaults.
    /// </summary>
    /// <remarks>Where overriding this base method should be invoked first to perform the standardized preparation.</remarks>
    public virtual void PrepareMigrationArgs()
    {
        // Override/set the values - ensure consistency between the two.
        Migration.Args.IdColumnNameSuffix ??= IdColumnNameSuffix;
        Migration.Args.CodeColumnNameSuffix ??= CodeColumnNameSuffix;
        Migration.Args.JsonColumnNameSuffix ??= JsonColumnNameSuffix;
        Migration.Args.CreatedByColumnName ??= CreatedByColumnName;
        Migration.Args.CreatedOnColumnName ??= CreatedOnColumnName;
        Migration.Args.UpdatedByColumnName ??= UpdatedByColumnName;
        Migration.Args.UpdatedOnColumnName ??= UpdatedOnColumnName;
        Migration.Args.TenantIdColumnName ??= TenantIdColumnName;
        Migration.Args.RowVersionColumnName ??= RowVersionColumnName;
        Migration.Args.IsDeletedColumnName ??= IsDeletedColumnName;
        Migration.Args.RefDataCodeColumnName ??= RefDataCodeColumnName;
        Migration.Args.RefDataTextColumnName ??= RefDataTextColumnName;

        // Where the database has a default schema then this should be ordered first where not already set.
        if (SupportsSchema && !string.IsNullOrEmpty(DefaultSchema) && !Migration.Args.SchemaOrder.Contains(DefaultSchema))
            Migration.Args.SchemaOrder.Insert(0, DefaultSchema);
    }

    /// <summary>
    /// Creates the <see cref="DbColumnSchema"/> from the `InformationSchema.Columns` <see cref="DatabaseRecord"/>.
    /// </summary>
    /// <param name="table">The corresponding <see cref="DbTableSchema"/>.</param>
    /// <param name="dr">The <see cref="DatabaseRecord"/>.</param>
    /// <returns>The <see cref="DbColumnSchema"/>.</returns>
    public abstract DbColumnSchema CreateColumnFromInformationSchema(DbTableSchema table, DatabaseRecord dr);

    /// <summary>
    /// Opportunity to load additional native column type information that is specific to the database (for example, <see cref="DbColumnSchema.NativeSqlType"/>).
    /// </summary>
    /// <param name="database">The <see cref="IDatabase"/>.</param>
    /// <param name="tables">The <see cref="DbTableSchema"/> list to load additional data into.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <remarks>This is invoked immediately after the tables and columns are inferred, and before any other schema inference that may require the <see cref="DbColumnSchema.DotNetType"/> (for example, reference data detection); as the
    /// <see cref="DbColumnSchema.DotNetType"/> is cached on first access, anything required to determine the type must be loaded here and not within <see cref="LoadAdditionalInformationSchema(IDatabase, List{DbTableSchema}, CancellationToken)"/>.</remarks>
    public virtual Task LoadNativeTypesSchema(IDatabase database, List<DbTableSchema> tables, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Opportunity to load additional `InformationSchema` related data that is specific to the database.
    /// </summary>
    /// <param name="database">The <see cref="IDatabase"/>.</param>
    /// <param name="tables">The <see cref="DbTableSchema"/> list to load additional data into.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    public virtual Task LoadAdditionalInformationSchema(IDatabase database, List<DbTableSchema> tables, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Gets the <paramref name="schema"/> and <paramref name="table"/> formatted as the fully qualified name.
    /// </summary>
    /// <param name="schema">The schema name.</param>
    /// <param name="table">The table name.</param>
    /// <returns>The fully qualified name.</returns>
    public abstract string ToFullyQualifiedTableName(string? schema, string table);

    /// <summary>
    /// Gets the provider-standard database identifier for a .NET-style name.
    /// </summary>
    /// <param name="name">The name to convert.</param>
    /// <returns>The database identifier.</returns>
    public virtual string ToDatabaseIdentifier(string name) => name.ThrowIfNullOrEmpty(nameof(name));

    /// <summary>
    /// Converts a .NET-style name to lower snake case.
    /// </summary>
    /// <param name="name">The name to convert.</param>
    /// <returns>The lower snake-case name.</returns>
    protected static string ToSnakeCaseIdentifier(string name)
    {
        name.ThrowIfNullOrEmpty(nameof(name));

        var result = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var character = name[i];
            if (character is '_' or '-')
            {
                if (result.Length > 0 && result[^1] != '_')
                    result.Append('_');
                continue;
            }

            if (char.IsUpper(character) && result.Length > 0 && result[^1] != '_' &&
                (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) ||
                 (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                result.Append('_');

            result.Append(char.ToLowerInvariant(character));
        }

        while (result.Length > 0 && result[^1] == '_')
            result.Length--;

        return result.ToString();
    }

    /// <summary>
    /// Gets the corresponding .NET <see cref="Type"/> name for the specified <see cref="DbColumnSchema"/>.
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <returns>The .NET <see cref="Type"/> name.</returns>
    public abstract string ToDotNetTypeName(DbColumnSchema schema);

    /// <summary>
    /// Gets the .NET <see cref="Type"/> name that the data parser (see <see cref="Migration.Data.DataParser"/>) uses to convert the textual (JSON/YAML) value for the specified <see cref="DbColumnSchema"/>.
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <returns>The data parser .NET <see cref="Type"/> name.</returns>
    /// <remarks>Defaults to <see cref="ToDotNetTypeName(DbColumnSchema)"/> where the data parser supports the type; otherwise, <c>string</c>. A database type that has no sensible textual .NET representation (for example, spatial types) is therefore parsed as text and
    /// the database is then responsible for converting the text (see <see cref="ToFormattedSqlStatementValue(DbColumnSchema, object?)"/>). Override to change this behavior.</remarks>
    public virtual string ToDataParserTypeName(DbColumnSchema schema)
    {
        var type = ToDotNetTypeName(schema);
        return DataParserTypeNames.Contains(type) ? type : "string";
    }

    /// <summary>
    /// Indicates whether the .NET <see cref="Type"/> (see <see cref="ToDotNetTypeName(DbColumnSchema)"/>) for the specified <see cref="DbColumnSchema"/> is a reference type (class); otherwise, a value type (struct).
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <returns><c>true</c> where a class; otherwise, <c>false</c>.</returns>
    /// <remarks>Defaults to <c>false</c> for the known .NET primitive and other value types (e.g. <c>int</c>, <c>DateTime</c>, <c>Guid</c>); otherwise, <c>true</c> (the safe default as initializing a struct using <c>default!</c> is harmless).</remarks>
    public virtual bool IsDotNetTypeAClass(DbColumnSchema schema) => !DotNetValueTypeNames.Contains(schema.ThrowIfNull(nameof(schema)).DotNetType);

    /// <summary>
    /// Indicates whether the column value can be compared for equality within the database (for example, using <c>EXCEPT</c>) when determining whether data has changed.
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <returns><c>true</c> where comparable (default); otherwise, <c>false</c>.</returns>
    public virtual bool IsDataComparable(DbColumnSchema schema) => true;

    /// <summary>
    /// Gets the known .NET primitive and other value type names (unqualified and without nullability).
    /// </summary>
    protected static HashSet<string> DotNetValueTypeNames { get; } = ["bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal", "char", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan", "Guid"];

    /// <summary>
    /// Gets the .NET type names that are natively supported by the data parser (see <see cref="Migration.Data.DataParser"/>).
    /// </summary>
    protected static HashSet<string> DataParserTypeNames { get; } = ["string", "bool", "byte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan", "Guid", "byte[]"];

    /// <summary>
    /// Gets the long-form formatted SQL type; includes size, precision, etc.
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <param name="includeNullability">Indicates whether to include the nullability within the formatted value.</param>
    /// <returns>The long-form formatted SQL type.</returns>
    /// <remarks>This resulting text is intended for usage within SQL statements.</remarks>
    public abstract string ToFormattedSqlType(DbColumnSchema schema, bool includeNullability = true);

    /// <summary>
    /// Gets the formatted text representation of the <paramref name="value"/> used for parsing (see <see cref="Migration.Data.DataParser"/>).
    /// </summary>
    /// <param name="args">The <see cref="DataParserArgs"/>.</param>
    /// <param name="value">The value.</param>
    /// <returns>The formatted SQL statement representation.</returns>
    /// <remarks>This resulting text is intended for usage within JSON/YAML data formatting/parsing.</remarks>
    public virtual string ToFormattedDataParserValue(DataParserArgs args, object? value)
    {
        args.ThrowIfNull(nameof(args));

        return value switch
        {
            DateTime dt => dt.ToString(args.DateTimeFormat),
            DateTimeOffset dto => dto.ToString(args.DateTimeOffsetFormat),
#if NET7_0_OR_GREATER
            DateOnly d => d.ToString(args.DateOnlyFormat),
            TimeOnly t => t.ToString(args.TimeOnlyFormat),
#endif
            _ => value?.ToString() ?? string.Empty,
        };
    }

    /// <summary>
    /// Gets the formatted SQL statement representation (where required) of the <paramref name="value"/>.
    /// </summary>
    /// <param name="schema">The <see cref="DbColumnSchema"/>.</param>
    /// <param name="value">The value.</param>
    /// <returns>The formatted SQL statement representation.</returns>
    /// <remarks>This resulting text is intended for usage when generating/outputting SQL statements.</remarks>
    public abstract string ToFormattedSqlStatementValue(DbColumnSchema schema, object? value);
}