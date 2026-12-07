# Change log

Represents the **NuGet** versions.

## v3.6.0
- *Enhancement:* Updated `OnRamp` to `2.5.0`; code-generation logging now only lists templates that created or updated an artefact (plus statistics where something changed), and the `CodeGen` statistics include the `GenOnceSkipped` count where non-zero.
- *Enhancement:* Added the `-v|--verbose` console option (`MigrationArgsBase.IsVerbose`) to restore the previous verbose code-generation logging; i.e. list every template and artefact, including those unchanged or skipped.
- *Enhancement:* Where `CodeGen` creates new migration scripts (within the `Migrations` directory) these can not have been applied as `Migrate` executes before `CodeGen` and only probes embedded resources. Where `Migrate` was also requested the command now fails (rebuild and re-run); otherwise, a warning is logged. Override `DatabaseMigrationBase.OnCodeGenMigrationScriptsCreated` to change this behavior.

## v3.5.0
- *Enhancement:* Discover provider-specific `Script{Name}` templates from registered assemblies and local resources, with template-owned `COMMAND`/`HELP` metadata and effective defaults in database-independent CLI help.
- *Enhancement:* Resolve omitted literal `Schema` parameter defaults from top-level `dbex.yaml` schema when available; reject invalid configuration when needed and otherwise retain existing literal defaults.
- *Fixed:* Script exports use deterministic Script-only source precedence and create-new writes, preventing collisions from overwriting application-owned migration snapshots.

## v3.4.0
- *Enhancement:* Added `net11.0` support across builds, tests and NuGet packages.
- *Fixed:* Updated the `MySqlConnector` transitive dependency to `2.6.1` to address [GHSA-473q-m89c-ghf8](https://github.com/advisories/GHSA-473q-m89c-ghf8).

## v3.3.1
- *Fixed:* Updated package dependencies to the latest compatible versions within their existing major versions.
- *Fixed:* Updated `System.Security.Cryptography.Pkcs` to patched versions (`8.0.2` for `net8.0`; `9.0.21` for `net9.0` and `net10.0`) to address known vulnerabilities.

## v3.3.0
- *Enhancement:* Non-primitive database types are now mapped to their correct .NET types (unqualified; a `global using` is expected) instead of throwing `Database data type 'x' does not have corresponding .NET type mapping defined`, which previously failed the `Data`, `Reset` and `Inspect` commands for the whole database. Originated from PR #72 by Wesley Teixeira.
  - SQL Server: `geography`/`geometry` (`Geometry`), `hierarchyid` (`HierarchyId`), `vector` (`SqlVector<float>`), `xml`/`json` (`string`) and `sql_variant` (`object`).
  - Postgres: network, text-search, geometric, bit-string, range/multirange, array, `hstore`, `ltree`, `citext`, enum, PostGIS and pgvector types.
  - MySql: `mediumint`, `year`, `bit(n)`, `vector` and spatial types (a spatial value with an `SRID=n;` prefix is interpreted as longitude then latitude, consistent with Postgres and SQL Server).
- *Enhancement:* Added `DbColumnSchema.DataParserType` (the primitive type the data parser uses to parse YAML/JSON values; `DotNetType` remains the true EF type), `IsDotNetTypeAClass` (generated EF models now emit `= default!` for non-nullable class types), `IsDataComparable`, `UdtName` and `NativeSqlType`. The provider `DatabaseSchemaConfig` has corresponding virtual methods.
- *Fixed:* SQL Server `BINARY(n)` and `VECTOR(n)` columns are now formatted with their length/dimensions.
- *Fixed:* SQL Server data merge no longer compares non-comparable columns (e.g. `xml`, `geography`) using `EXCEPT`.
- *Note:* Test databases are now SQL Server 2025, MySQL 9 and Postgres 17 with PostGIS and pgvector (see `.github/postgres/Dockerfile`).

## v3.2.0
- *Enhancement:* The `MigrationCommand.Execute` has been enhanced to support the execution of YAML/JSON data files. Raw SQL must _now_ be prefixed by `>` to explicitly differentiate from a file path.
- *Enhancement:* The `MigrationCommand.Inspect` has been enhanced to also report whether each column has been identified as a JSON column (i.e. `DbColumnSchema.IsJson`).

## v3.1.2
- *Fixed:* Where a `DbException` occurs executing a command, only the exception message is now logged; not the full stack trace as this is misleading (experience improvement).
- *Fixed:* Prior to executing a command that requires the database, its existence will be checked first and an appropriate error emitted where not found (experience improvement).
- *Fixed:* Unify the default primary key type as a string for the create and reference-data scripts across the database providers (consistency correction).

## v3.1.1
- *Fixed:* Updated `OnRamp` to version `2.2.5` which emits JSON schema arrays allowing null values.
- *Fixed:* Updated `DataParser` to support JSON arrays allowing null values.

## v3.1.0
- *Enhancement:* Added new `MigrationCommand.Inspect` to inspect the specified database tables and outputs schema-based markdown to the console. 
  - This is intended to be a quick-and-easy way to inspect the inferred database schema based on the current database state. It is not intended to be a full-blown documentation generator; therefore, the output is limited to basic markdown tables that show the column names, data types, nullability, default values, and primary key, identity, computed and unique status for the specified tables. The markdown output can be copied and pasted into any markdown viewer or editor for further formatting or documentation purposes.
  - Command line execution is as: `dotnet run -- inspect schema table1 table2`

## v3.0.2
- *Fixed:* The SQL Server outbox stored procedures, where applicable, have had redundant, dead code, removed.
- *Fixed:* Add name of entry assembly to the generated code file header comments to provide better visibility of generation source process.

## v3.0.1
- *Fixed:* The PostgreSQL `*_partition_order` index now correctly excludes the `event` column.
- *Fixed:* The PostgreSQL `NOW()` function has removed incorrect `AT TIME ZONE 'UTC'` as this is not required when the database timezone is set to UTC (which is the recommended configuration).
- *Fixed:* The JSON/YAML data correctly supports `^xxx` and the legacy `^(xxx)` replacement formats.

## v3.0.0
All internal dependencies to [`CoreEx`](https://github.com/avanade/coreex) have been removed. This is intended to further generalize the capabilities of `DbEx`; but more importantly, break the pseudo circular dependency reference between the two repositories. 
- *Enhancement:* Added `net10.0` support and updated all related package dependencies to latest; now supports only `net8.0`, `net9.0` and `net10.0`.
- *Enhancement:* List of key **breaking changes** as follows:
  - `DatabaseSchemaConfig.CreatedDate` renamed to `DatabaseSchemaConfig.CreatedOn`.
  - `DatabaseSchemaConfig.UpdatedDate` renamed to `DatabaseSchemaConfig.UpdatedOn`.
  - `MigrationArgsBase.CreatedDateColumnName` renamed to `MigrationArgsBase.CreatedOnColumnName`.
  - `MigrationArgsBase.UpdatedDateColumnName` renamed to `MigrationArgsBase.UpdatedOnColumnName`.
  - `DateTimeOffset` is the preferred .NET type for date/time auditing/timestamping.
- *Enhancement:* Added script suffix to discern the database-type; e.g. `*.sql` (SQL Server), `*.pgsql` (PostgreSQL) and `*.mysql` (MySQL), etc. This is a standard convention-based approach to enable support for multiple databases within the same project/assembly, specifically the likes of intellisense. Breaking change implications:
  - As the name suffix has changed, the existing convention-based discovery of scripts will not find any scripts until they have been renamed to include the correct suffix; e.g. `MyScript.sql`, `MyScript.pgsql` and `MyScript.mysql`.
  - Additionally, existing journal entries will not be found as the script name is used as the journal identifier; i.e. the existing journal entries will need to be updated to include the updated suffix.
- *Enhancement:* Introduced basic code-generation (leverages [`OnRamp`](https://github.com/avanade/onramp)).
  - Entity Framework (EF) convention-based model and model-builder code generation added (all supported databases included).
  - Transactional `Outbox` and corresponding `OutboxLease` code-generation added (SQL Server and PostgreSQL only).
  - The existence of the code-generation configuration file `dbex.yaml` is required to enable.
  - Added `dbex.yaml` support for `$schema` reference; see [`dbex.json`](./schema/dbex.json) (JSON-schema).

The enhancements have been made in a manner to maximize backwards compatibility with previous versions of `DbEx` where possible; however, some breaking changes were unfortunately unavoidable (and made to improve overall).

## v2.8.1
- *Fixed:* All related package dependencies updated to latest.

## v2.8.0
- *Enhancement:* Added `net9.0` support.
- *Enhancement:* Deprecated `net7.0` support; no longer supported by [Microsoft](https://dotnet.microsoft.com/en-us/platform/support/policy).
- *Enhancement:* Updated dependencies to latest; including transitive where applicable.

## v2.7.1
- *Fixed:* Re-publish of packages.

## v2.7.0
- *Enhancement:* Require a means to add an explicitly named resource-based script outside of the automatic convention-based discovery; see new `MigrationArgs.AddScript`.
- *Enhancement:* Moving the [_Beef_](https://github.com/Avanade/beef)-based standardized SQL Server scripts (functions and stored procedures) to _DbEx_ to enable greater usage. New `MigrationArgs.IncludeExtendedSchemaScripts` extension method will add (leverages new `MigrationArgs.AddScript`).
- *Enhancement:* Added PostgreSQL equivalent standardized SQL Server scripts (functions and stored procedures).
- *Enhancement:* Added command-line option `-dso|--drop-schema-objects` to set `MigrationArgs.DropSchemaObjects` directly from the console.

## v2.6.1
- *Fixed:* Added `MigrationCommand.CreateMigrateAndCodeGen`. This can be useful in development scenarios where the `CodeGen` phase results in a new migration script that needs to be applied before any corresponding `Schema` operations are performed; in this case, a secondary migration will be required.

## v2.6.0
- *Enhancement:* Added a `DbColumnSchema.SqlType2` that does _not_ include nullability.
- *Enhancement:* The `SqlServerSchemaScript.SupportsReplace` is enabled where a `CREATE OR ALTER` is specified.
- *Enhancement:* The SQL Server [Event Outbox](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.Database.SqlServer/Outbox/EventOutboxEnqueueBase.cs) (_CoreEx_ `v3.25.6`) capabilities now support events as JSON versus existing TVP removing database dependency on a UDT (user-defined type).
- *Fixed:* The logic for finding file-based SQL schema scripts has been corrected.

## v2.5.9
- *Fixed:* All related package dependencies updated to latest.

## v2.5.8
- *Fixed:* SQL Server `data` merge statement fixed to include the `TenantIdColumn` where applicable to avoid possible duplicate key.

## v2.5.7
- *Fixed:* Corrected issue introduced in version `2.5.5` where some strings were being incorrectly converted to a GUID.

## v2.5.6
- *Fixed:* Release build and publish; version `2.5.5` was not published correctly.

## v2.5.5
- *Fixed:* Updated `DataParser` to set column with a guid representation of an integer where specified using shorthand notation; i.e. replace `^n` values where `n` is an integer with a guid equivalent; e.g. `^1` will be converted to `00000001-0000-0000-0000-000000000000`. A new `DataParserArgs.ReplaceShorthandGuids` had been added to control this behavior (defaults to `true`).

## v2.5.4
- *Fixed:* Updated `CoreEx` to version `3.21.0`.
- *Fixed:* Updated `DataParser` to set column with JSON (`JsonElement.GetRawText`) value versus throwing an exception when the JSON is an object or an array.

## v2.5.3
- *Fixed:* Updated `CoreEx` to version `3.20.0`.
- *Fixed:* Fixed logging of SQL statements to include the source: `FILE`, `RES` (embedded resource) or `SQL` (specified statement).

## v2.5.2
- *Fixed:* Updated `CoreEx` to version `3.18.0`.
  - Includes removal of `Azure.Identity` dependency; related to `https://github.com/advisories/GHSA-wvxc-855f-jvrv`.

## v2.5.1
- *Fixed:* Updated `CoreEx` to version `3.15.0`.
- *Fixed* Simplify event outbox C# code-generation templates for primary constructor usage.

## v2.5.0
- *Enhancement:* Added [PostgreSQL](https://www.postgresql.org/) database migrations support.
- *Enhancement:* Added `DateOnly` and `TimeOnly` support (requires `net7.0`+) (see also `MigrationArgs.EmitDotNetDateOnly` and `MigrationArgs.EmitDotNetTimeOnly` to explicitly enable).
- *Enhamcement:* Improved the `MigrationArgs` support throughout to simplify usage, and improve configurablility and consistency; enabling greater flexibility to control the migration process/activities.
- *Internal*: 
  - All `throw new ArgumentNullException` checking migrated to the `xxx.ThrowIfNull` extension method equivalent.
  - All	_Run Code Analysis_ issues resolved.

## v2.4.0
- *Enhancement:* Added `MigrationAssemblyArgs` to allow for the specification of zero or more `Data` folder names.
- *Fixed:* Updated `CoreEx` to version `3.9.0`.

## v2.3.15
- *Fixed:* Updated `CoreEx` to version `3.8.0`.
- *Fixed:* Updated `OnRamp` to version `2.0.0` which necessitated internal change from `Newtonsoft.Json` (now deprecated) to `System.Text.Json`; additionally, the `DataParser` was refactored accordingly.

## v2.3.14
- *Fixed:* All related package dependencies updated to latest.

## v2.3.13
- *Fixed:* Updated `CoreEx` to version `3.6.1`.
- *Fixed:* Added `net8.0` support.

## v2.3.12
- *Fixed:* The `OutBox.EventOutbox` table clustered/non-clustered indexes changed to simplify default implementation. Implementors of this capability should review the indexing, etc., based on usage to optimize. 
	- _Note:_ it is also expected that the _Outbox_ tables are regularly purged, i.e. dequeued events should be removed. This is the responsibility of the implementor to perform as required.

## v2.3.11
- *Enhancement:* `DataParser.ParseJsonAsync` added to support JSON data file parsing in addition to the existing YAML. Files (embedded resources) can be mixed and matched as required.
- *Enhancement:* `DataParser` supports specified schema of `*` to provide `DataConfig` that is applied to all tables in the YAML/JSON file.
- *Enhancement:* `DataParser` supports hierarchical data (i.e parent/child) where the child row(s) are specified as a parent column value (must be an array). Will also attempt to update the child related column from the parent primary key where not specified to simplify specification.
- *Fixed:* `DataParser` supports `bit` values of `0` and `1`, in addition to `false` and `true` respectively.
- *Fixed:* `DataParser` constraint of table only being specified once in the YAML/JSON file has been removed; this is now supported. The underlying database insert or merge operations will be consolidated and executed in the sequence of initial specification.

## v2.3.10
- *Fixed:* `DbTableSchema`, `DbColumnSchema` and `DataParserArgs` now correctly support the full range of by-convention properties (e.g. `RowVersion`, `TenantId` and `IsDeleted`). Both the `SqlServerSchemaConfig` and `MySqlSchemaConfig` updated to default names as appropriate. Additional properties added to `Db*Schema` to support additional code-generation scenarios, etc.

## v2.3.9
- *Fixed:* The YAML-based `MigrationCommand.Data` logic previously set the `CreatedBy`, `CreatedDate`, `UpdatedBy` and `UpdatedDate` (or specified equivalent) regardless of whether the data was being inserted or merged (insert/update). This has been corrected such that the appropriate values are only set for the specific type of operation being performed; i.e. `Created*`-only or `Updated*`-only.
- *Fixed:* Enabled additional command-line arguments to be passed for `MigrationCommand.CodeGen` to enable inherited usage flexibility. Removed `MigrationArgsBase.ScriptName` and `MigrationArgsBase.ScriptArguments` and included within existing `MigrationArgsBase.Parameters` as singular dictionary of key/value pairs (simplification).

## v2.3.8
- *Fixed:* `SqlServerMigration` has been fixed to handle column size of `MAX` correctly.

## v2.3.7
- *Fixed:* `SqlServerMigration` updated to correct the `DataResetFilterPredicate` to exclude all tables within schema `cdc`, and exclude all tables within the `dbo` schema where the table name starts with `sys`. This is to ensure that the internal Change Data tables are not reset, and that any SQL Server system tables are not inadvertently reset.

## v2.3.6
- *Enhancement:* Updated `CoreEx` to version `3.3.0`.

## v2.3.5
- *Enhancement:* Updated `CoreEx` to version `3.0.0`.
- *Enhancement:* Updated all dependent packages to latest versions.
- *Enhancement:* Added `net6.0` and `net7.0` support in addition to [.NET Standard](https://learn.microsoft.com/en-us/dotnet/standard/net-standard#when-to-target-net50-or-net60-vs-netstandard) to the `DbEx` packages. This will allow access to additional features per version where required, and overall performance improvements.
- *Enhancement:* Included C# code-generation templates updated; target `net6.0`+ only.

## v2.3.4
- *Fixed:* `MigrationArgsBase.Assemblies` internal list management simplified; all order/sequencing managed within `DatabaseMigrationBase` implementation to limit issues. Added a new `AddAssemblyAfter` to support explicit positioning where needed.

## v2.3.3
- *Fixed:* The unquoting of identifiers whilst parsing schema objects resulted in an empty identifier where the quote was not specified; i.e. for SQL Server `[dbo].[name]` worked, whereas, `dbo.name` did not; this has been corrected.

## v2.3.2
- *Fixed:* The `DotNetType` and `SqlType` property value determination has been improved; removed explicit `Prepare` to simplify.
- *Fixed:* Added `MigrationArgsBase.AcceptPrompts` to programmatically set the equivalent of the `--accept-prompts` command-line option. 

## v2.3.1
- *Fixed:* Added `IDisposable` to `DatabaseMigrationBase` to ensure underlying database connections are correctly disposed (via `IDatabase.Dispose`).
- *Fixed:* `DatabaseJournal` updated to use `DatabaseMigrationBase.ReplaceSqlRuntimeParameters` versus own limited implementation.
- *Fixed:* Throw `InvalidOperationException` versus _errant_ `NullReferenceException` where required embedded resource is not found.

## v2.3.0
- *Enhancement:* Support the execution of `*.post.database.create.sql` migration scripts that will _only_ get invoked after the creation of the database (i.e. a potential one-time only execution).

## v2.2.0
- *Enhancement:* Enable `Parameters` to be passed via the command line; either adding, or overridding any pre-configured values. Use `-p|--param Name=Value` syntax; e.g. `--param JournalSchema=dbo`.
- *Enhancement:* Enable moustache syntax property placeholder replacements (e.g`{{ParameterName}}`), from the `Parameters`, within SQL scripts to allow changes during execution into the database at runtime.
- *Enhancement:* Added command-line confirmation prompt for a `Drop` or `Reset` as these are considered highly destructive actions. Supports `--accept-prompts` option to bypass prompts within scripted scenarios.

## v2.1.1
- *Fixed:* Multibyte support added to the `DataParser` insert and merge for SQL Server strings using the `N` prefix.

## v2.1.0
- *Enhancement:* Added `DataParserArgs.ColumnDefaults` so that _any_ table column(s) can be defaulted where required (where not directly specified).
- *Enhancement:* Improved help text to include the schema command and arguments.

## v2.0.0
- *Enhancement:* Added MySQL database migrations.
- *Note:* Given the extent of this and previous change a major version change is warranted (published version `v1.1.1` should be considered as deprecated as a result).

## v1.1.1
- *Enhancement:* **Breaking change:** Refactored the implementation/internals/naming to be largely database agnostic, have improved extensibility, to simplify introduction of additional databases (beyond current SQL Server implementation). As part of this exercise `DbUp` was re-introduced to provide the likes of SQL command parsing. The database connection management and implementation of `IDatabaseJournal` remains custom (using `DbUp` convention to enable). The `SqlServerMigrationConsole` implementation moved to `DbEx.Console.SqlServer` for separation and consistency.

## v1.0.18
- *Fixed:* Corrected issue where comments were removed from the SQL statement when executed against the database; i.e. they were missing from the likes of stored procedures, etc.
- *Fixed:* Schema create template updated to remove transaction wrap which was invalid.
- *Enhancement:* Existing namespace `Schema` renamed to `DbSchema`.
- *Enhancement:* Updated the outbox code generation templates to support the `Key` column.

## v1.0.17
- *Fixed:* Updated to `CoreEx` version `1.0.9` and `OnRamp` version `1.0.6`.

## v1.0.16
- *Fixed:* SQL using batch, i.e. `GO` statement, were not being split and executed (indepently) correctly.
- *Fixed:* Standard pattern of `CancellationToken` added to all `Async` methods.

## v1.0.15
- *Fixed:* `Reset` command updated to load embedded SQL resource correctly.

## v1.0.14
- *Enhancement:* Removed `DbUp` package dependencies and implemented equivalent (basics) that is compatible with `[dbo].[SchemaVersion]` journal management. Primary reason is related to the slow uptake of pull requests by the maintainers of `DbUp` that imposes limitations on `DbEx`.
- *Fixed:* `DbTypeMapper` updated to support `SMALLDATETIME` and `IMAGE` Microsoft Sql Server types.

## v1.0.13
- *Fixed:* `Int32.ToGuid` extension method changed to `DataValueConverter.IntToGuid` to be more explicit.

## v1.0.12
- *Fixed:* `Reset` command fixed to load embedded resource file correctly.

## v1.0.11
- *Enhancement:* Updated to `CoreEx.Database` version `1.0.7`.

## v1.0.10
- *Enhancement:* Removed generic database functionality as this has been ported to `CoreEx.Database`. `DbEx` is now focused on tooling only.

## v1.0.9
- *Enhancement:* Updated the `EventOutboxEnqueueBase` to handle new `EventSendException` and enqueue each individual message as either sent or unsent within the outbox.
- *Fixed:* Updated to `CoreEx` version `1.0.5`.

## v1.0.8
- *Fixed:* Updated to `CoreEx` version `1.0.3`.

## v1.0.7
- *Fixed:* Previous version `1.0.6` fix was incorrect; Data import order should not have been reversed. This previous change has been corrected. 

## v1.0.6
- *Fixed:* [Issue 12](https://github.com/Avanade/DbEx/issues/12) fixed. Data import order has been reversed.

## v1.0.5
- *Enhancement:* The `EventOutboxEnqueueBase` is the SQL Server event outbox enqueue `IEventSender`. To minimize send latency (increasing real-time event delivery) a primary (alternate) `IEventSender` can be specified (`SetPrimaryEventSender`). This changes the event behaviour whereby the events will be sent via the specified primary first, then enqueued only where the primary fails. The events will still be written to the event outbox but as sent for audit purposes.

## v1.0.4
- *Enhancement:* Integrated SQL Server-based `EventOutbox` code-generation (both database and C#) into _DbEx_ to enable re-use and consistency.

## v1.0.3
- *Enhancement:* Changed the project to be .NET Standard 2.1 versus targeting specific framework version. This has had the side-effect of losing the ability to execute directly from the command-line. Given this should typically be inherited and then executed, this functionality loss is considered a minor inconvenience.

## v1.0.2
- *Fixed:* [Issue 7](https://github.com/Avanade/DbEx/issues/7) fixed. Documentation corrected and support for SQL files for both `Data` and `Execute` commands added.

## v1.0.1
- *New:* Initial publish to GitHub/NuGet. This was originally harvested from, and will replace, the core database tooling within [Beef](https://github.com/Avanade/Beef/tree/master/tools/Beef.Database.Core).