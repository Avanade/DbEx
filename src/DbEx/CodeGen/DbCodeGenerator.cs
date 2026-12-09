using OnRamp.Scripts;

namespace DbEx.CodeGen;

/// <summary>
/// Represents the code generator for database-related code generation, such as for models, contexts, and related code artefacts.
/// </summary>
internal class DbCodeGenerator(CodeGeneratorArgs args, CodeGenScript scripts) : CodeGenerator(args, scripts)
{
    private DatabaseMigrationBase? _migrator;

    /// <summary>
    /// Gets or sets the requisite <see cref="DatabaseMigrationBase"/>.
    /// </summary>
    public DatabaseMigrationBase Migrator { get => _migrator ?? throw new InvalidOperationException("Migrator is not set."); set => _migrator = value; }

    /// <inheritdoc/>
    protected override void OnConfigurationLoad(CodeGenScript script, string fileName, System.Text.Json.Nodes.JsonNode json)
    {
        if (script.GetConfigType() == typeof(Config.CodeGenConfig) && json is System.Text.Json.Nodes.JsonObject config
            && config.Any(x => string.Equals(x.Key, "outbox", StringComparison.OrdinalIgnoreCase) && x.Value is not null && x.Value.GetValueKind() != JsonValueKind.False))
            throw new CodeGenException("DbEx no longer provides outbox generation. Register an outbox extension with a derived CodeGen configuration, or remove 'outbox' if it is not required.");
    }
}
