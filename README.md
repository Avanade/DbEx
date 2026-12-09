<br/>

![Logo](./images/Logo256x256.png "DbEx")

<br/>

## Introduction

_DbEx_ provides database extensions for [DbUp-inspired](#DbUp-inspired) database migrations.

<br/>

## Status

The build status is [![CI](https://github.com/Avanade/DbEx/workflows/CI/badge.svg)](https://github.com/Avanade/DbEx/actions?query=workflow%3ACI) with the NuGet package status as follows, including links to the underlying source code and documentation:

Package | Status | Source & documentation
-|-|-
`DbEx` | [![NuGet version](https://badge.fury.io/nu/DbEx.svg)](https://badge.fury.io/nu/DbEx) | [Link](./src/DbEx)
`DbEx.MySql` | [![NuGet version](https://badge.fury.io/nu/DbEx.MySql.svg)](https://badge.fury.io/nu/DbEx.MySql) | [Link](./src/DbEx.MySql)
`DbEx.Postgres` | [![NuGet version](https://badge.fury.io/nu/DbEx.Postgres.svg)](https://badge.fury.io/nu/DbEx.Postgres) | [Link](./src/DbEx.Postgres)
`DbEx.SqlServer` | [![NuGet version](https://badge.fury.io/nu/DbEx.SqlServer.svg)](https://badge.fury.io/nu/DbEx.SqlServer) | [Link](./src/DbEx.SqlServer)


The included [change log](CHANGELOG.md) details all key changes per published version.

<br/>

## DbUp-inspired

[DbUp](https://dbup.readthedocs.io/en/latest/philosophy-behind-dbup/) is a .NET library that is used to deploy changes to relational databases (supports multiple database technologies). It tracks which SQL scripts have been run already, and runs the change scripts in the order specified that are needed to get a database up to date. 

Traditionally, a [Data-tier Application (DAC)](https://docs.microsoft.com/en-us/sql/relational-databases/data-tier-applications/data-tier-applications) is used to provide a logical means to define all of the SQL Server objects - like tables, views, and instance objects, including logins - associated with a database. A DAC is a self-contained unit of SQL Server database deployment that enables data-tier developers and database administrators to package SQL Server objects into a portable artifact called a DAC package, also known as a DACPAC. This is largely specific to Microsoft SQL Server. Alternatively, there are other tools such as [redgate](https://www.red-gate.com/products/sql-development/sql-toolbelt-essentials/) that may be used. DbUp provides a more explicit approach, one that Microsoft similarily adopts with the likes of [EF Migrations](https://docs.microsoft.com/en-us/ef/core/managing-schemas/migrations/).

_DbEx_ provides additional functionality to improve the end-to-end experience of managing database migrations/updates leveraging the concepts of DbUp. _DbEx_ prior to version `1.0.14` exclusively leveraged DbUb; however, due to the slow uptake of some key pull requests by the maintainers of _DbUp_ which was starting to impose limitations on _DbEx_. The decision was made to emulate some functionality internally to achieve the functionality goals of _DbEx_. The changes are compatible with the underlying [journaling](./src/DbEx/Migration/IDatabaseJournal.cs) that DbUp leverages (i.e. simulates the same). As of version `3.6.0` _DbEx_ no longer has any dependency on _DbUp_; the `GO` batch splitting is provided internally by _DbEx_ and is behavior-compatible with that previously used.

<br/>

## Getting started

The easiest way to get started is to clone the repository and execute `DbEx.Test.Console` project, this will create a database with data.

``` bash
DbEx.Test.Console git:(main)> export cs="Data Source=localhost, 1433;Initial Catalog=DbEx.Console;User id=sa;Password=Xxxxxx@123;TrustServerCertificate=true"
DbEx.Test.Console git:(main)> dotnet run -- -cv cs all
```

Next, create your own console app, follow the structure of `DbEx.Test.Console` project, add reference to https://www.nuget.org/packages/DbEx, then add in your SQL scripts.

Currently, the easiest way of generating scripts from an existing database, is to use the `Generate Scripts` feature of _SQL Server Management Studio_ and copy its output.

<br/>

### Commands (functions)

The _DbEx_ [`DatabaseMigrationBase`](./src/DbEx/Migration/DatabaseMigrationBase.cs) provides the base database provider agnostic capability, with the likes of the [`SqlServerMigrator`](./src/DbEx.SqlServer/Migration/SqlServerMigration.cs) providing the specific Microsoft SQL Server implementation. This automates the functionality as specified by the [`MigrationCommand`](./src/DbEx/MigrationCommand.cs). One or more commands can be specified, and they will be executed in the order listed.

Command | Description
-|-
`Drop` | Drop the existing database (where it already exists).
`Create` | Create the database (where it does not already exist).
[`Migrate`](#Migrate) | Being the upgrading of a database overtime using order-based migration scripts; the tool is consistent with the philosophy of [DbUp](https://dbup.readthedocs.io/en/latest/philosophy-behind-dbup/) to enable.
`CodeGen` | Provides opportunity to integrate a [code-generation](#CodeGen) step; enabled automatically where a `dbex.yaml` configuration file is found.
[`Schema`](#Schema) | There are a number of database schema objects that can be managed outside of the above migrations, that are dropped and (re-)applied to the database using their native `Create` statement.
`Reset` | Resets the database by deleting all existing data (exclusions can be configured).
[`Data`](#Data) | There is data, for example *Reference Data* that needs to be applied to a database. This provides a simpler configuration than specifying the required SQL statements directly (which is also supported). This is _also_ useful for setting up Master and Transaction data for the likes of testing scenarios.

Additional commands available are:

Command | Description
-|-
`All` | Performs _all_ the primary commands as follows; `Create`, `Migrate`, `CodeGen`, `Schema` and `Data`.
`Database` | Performs `Create`, `Migrate`, `CodeGen` and `Data`.
`Deploy` | Performs `Migrate` and `Schema`.
`DeployWithData` | Performs `Deploy` and `Data`.
`DropAndAll` | Performs `Drop` and `All`.
`DropAndDatabase` | Performs `Drop` and `Database`.
`ResetAndAll` | Performs `Reset` and `All` (designed primarily for testing).
`ResetAndData` | Performs `Reset` and `Data` (designed primarily for testing).
`ResetAndDatabase` | Performs `Reset` and `Database` (designed primarily for testing).
`Execute` | Executes the SQL statement(s) passed as additional arguments (each being a file-path or raw SQL statement).
`Script` | Creates a new [`migration`](#Migrate) script file using the defined naming convention.
[`Inspect`](#Inspect) | Inspects one or more existing database tables and outputs the inferred schema (columns, types, nullability, defaults, primary key, identity, computed and unique flags) as markdown to the console.

<br/>

### Migrate

As stated, the [DbUp](https://dbup.readthedocs.io/en/latest/) approach is used enabling a database to be dropped, created and migrated. The migration is managed by tracking order-based migration scripts. It tracks which SQL scripts have been run already, and runs the change scripts that are needed to get the database up to date. 

Over time there will be more than one script updating a single object, for example a `Table`. In this case the first script operation will be a `Create`, followed by subsequent `Alter` operations. The scripts should be considered immutable, in that they cannot be changed once they have been applied; ongoing changes will need additional scripts.

The migration scripts must be marked as embedded resources, and reside under the `Migrations` folder within the c# project. A naming convention should be used to ensure they are to be executed in the correct order; it is recommended that the name be prefixed by the date and time, followed by a brief description of the purpose. For example: `20181218-081540-create-demo-person-table.sql`

During migration, DbEx also checks `<OutputDirectory>/Migrations` for script files that do not match an embedded migration resource. It fails instead of silently skipping them; rebuild the project and ensure the files are included as embedded resources.

A migration script can contain basic moustache value replacement syntax such as `{{Company}}`, this will then be replaced at runtime by the corresponding `Company` parameter value; see [`MigrationArgs.Parameters`](./src/DbEx/Migration/MigrationArgsBase.cs). These parameters (`Name=Value` pairs) can also be command-line specified.

It is recommended that each script be enclosed by a transaction that can be rolled back in the case of error; otherwise, a script could be partially applied and will then need manual intervention to resolve.

_Note_: There are _special case_ scripts that will be executed pre- and post- migration deployments. In that any scripts ending with `.pre.deploy.sql` will always be executed before the migrations are attempted, and any scripts ending with `.post.deploy.sql` will always be executed after all the migrations have successfully executed. Finally, any scripts ending with `.post.database.create.sql` will only be executed when (after) the database is created.

<br/>

### CodeGen

Database-driven by-convention code-generation (leverages [`OnRamp`](https://github.com/avanade/onramp)) is enabled where a `dbex.yaml` configuration file exists within the output directory (generally the database project root). The database schema is inferred at code-generation time, with the configuration used to select the tables and override the inferred columns where required; see the test [`dbex.yaml`](./tests/DbEx.Test.Console/dbex.yaml) for an example.

The configuration is defined by the [`dbex.json`](./schema/dbex.json) JSON schema, which can be referenced within the YAML to enable editor intellisense and validation:

``` yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/Avanade/DbEx/refs/heads/main/schema/dbex.json
```

The configuration reference documentation is as follows:

Config | Description
-|-
[`CodeGeneration`](./docs/CodeGeneration.md) | The root `dbex.yaml` configuration.
[`Table`](./docs/Table.md) | The database table configuration.
[`Column`](./docs/Column.md) | The database column configuration.

_Note_: Both the JSON schema and the documentation are generated from the underlying [configuration](./src/DbEx/CodeGen/Config) using the [`DbEx.Tooling.Console`](./tools/DbEx.Tooling.Console/generate.ps1); these should not be edited directly.

<br/>

### Schema

There are some key schema objects that can be dropped and created overtime without causing side-effects. Equally, these objects can be code-generated reducing the effort to create and maintain over time. As such, these objects fall outside of the *Migrations* above.

The currently supported objects are (order specified implies order in which they are applied, and reverse when dropped to allow for dependencies):
1. [Type](https://docs.microsoft.com/en-us/sql/t-sql/statements/create-type-transact-sql)
2. [Function](https://docs.microsoft.com/en-us/sql/t-sql/statements/create-function-transact-sql)
3. [View](https://docs.microsoft.com/en-us/sql/t-sql/statements/create-view-transact-sql)
4. [Procedure](https://docs.microsoft.com/en-us/sql/t-sql/statements/create-procedure-transact-sql)

The schema scripts must be marked as embedded resources, and reside under the `Schema` folder within the c# project. Each script should only contain a single `Create` statement. Each script will be parsed to determine type so that the appropriate order can be applied.

A schema script script can contain basic moustache value replacement syntax such as `{{Company}}`, this will then be replaced at runtime by the corresponding `Company` parameter value; see [`MigrationArgs.Parameters`](./src/DbEx/Migration/MigrationArgsBase.cs). These parameters (`Name=Value` pairs) can also be command-line specified.

The `Schema` folder is used to encourage the usage of database schemas. Therefore, directly under should be the schema name, for example `dbo` or `Ref`. Then sub-folders for the object types as per [Azure Data Studio](https://docs.microsoft.com/en-au/sql/azure-data-studio/what-is), for example `Functions`, `Stored Procedures` or `Types\User-Defined Table Types`. 

DbEx stores a SHA-256 fingerprint of the schema scripts in the journal and skips the complete `Schema` phase when the scripts and relevant execution settings have not changed. Connection and session settings that affect schema resolution (such as PostgreSQL `search_path`) are not included in the fingerprint. Any `Migrate` script that runs or an `Execute` command invalidates an existing fingerprint; standalone `Execute` does not create a journal. Each provider checks the SQL after runtime parameter substitution for a single object definition in one batch (SQL Server allows separate `SET option ON|OFF` batches). If the provider cannot confirm this, for example because of a trailing `GRANT` or a MySQL `/*!` executable comment, the phase runs every time and logs the script names. Changes made directly to the database outside DbEx are not detected. Use `--force-schema` to always execute the phase, including after changing connection or session settings, or set `MigrationArgsBase.ForceSchema = true` to retain the previous always-execute behavior. The `--drop-schema-objects` option also always executes the phase.

<br/>

### Data

Data can be defined using [YAML](https://en.wikipedia.org/wiki/YAML) or JSON to enable simplified configuration that will be used to generate the required SQL statements to apply to the database.

The data specified follows a basic indenting/levelling rule to enable:
1. **Schema** - specifies Schema name.
2. **Table** - specifies the Table name within the Schema; this will be validated to ensure it exists within the database as the underlying table schema (columns) will be inferred. The underyling rows will be [inserted](https://docs.microsoft.com/en-us/sql/t-sql/statements/insert-transact-sql) by default; or alternatively by prefixing with a `$` character a [merge](https://docs.microsoft.com/en-us/sql/t-sql/statements/merge-transact-sql) operation will be performed instead.
3. **Rows** - each row specifies the column name and the corresponding values (except for reference data described below). The tooling will parse each column value according to the underying SQL type.

Additionally, SQL script files can also be provided in addition to YAML and JSON where explicit SQL is to be executed.

<br/>

#### Reference data

*Reference Data* is treated as a special case. The first column name and value pair are treated as the `Code` and `Text` columns; as defined via the [`DataParserArgs`](./src/DbEx/Migration/Data/DataParserArgs.cs) (see `RefDataCodeColumnName` and `RefDataTextColumnName` properties). 

Where a column is a *Reference Data* reference the reference data code can be specified, with the identifier being determined at runtime (using a sub-query) as it is unlikely to be known at configuration time. The tooling determines this by the column name being suffixed by `Id` and a foreign-key constraint being defined.

Alternatively, a *Reference Data* reference could be the code itself, typically named XxxCode (e.g. `GenderCode`). This has the advantage of decoupling the reference data references from the underlying identifier. Where data is persisted as JSON then the **code** is used; this would ensure consistency. The primary disadvantage is that the **code** absolutely becomes _immutable_ and therefore not easily changed; for the most part this typically is not an issue.

<br/>

#### YAML/JSON configuration

Example YAML configuration for *merging* reference data is as follows.

``` YAML
Ref:
  - $Gender:
    - M: Male
    - F: Female
```

Example YAML configuration for *inserting* data (also inferring the `GenderId` from the specified reference data code) is as follows.

``` YAML
Demo:
  - Person:
    - { FirstName: Wendy, LastName: Jones, Gender: F, Birthday: 1985-03-18 }
    - { FirstName: Brian, LastName: Smith, Gender: M, Birthday: 1994-11-07 }
    - { FirstName: Rachael, LastName: Browne, Gender: F, Birthday: 1972-06-28, Street: 25 Upoko Road, City: Wellington }
    - { FirstName: Waylon, LastName: Smithers, Gender: M, Birthday: 1952-02-21 }
  - WorkHistory:
    - { PersonId: 2, Name: Telstra, StartDate: 2015-05-23, EndDate: 2016-04-06 }
    - { PersonId: 2, Name: Optus, StartDate: 2016-04-16 }
```

Additionally, to use an [`IIdentifierGenerator`](./src/DbEx/Migration/Data/IIdentifierGenerator.cs) to generate the identifiers the [`DataParserArgs`](./src/DbEx/Migration/Data/DataParserArgs.cs) `IdentifierGenerator` property must be specified (this defaults to  [`GuidIdentifierGenerator`](./src/DbEx/Migration/Data/GuidIdentifierGenerator.cs)). For this to be used the `^` prefix must be specified for each corresponding table (must opt-in); must occur after `$` merge character where specified. Example as follows.

``` yaml
Ref:
  - $^Gender:
    - { Code: M, Text: Male, TripCode: Male }
Demo:
  - ^Person:
    - { FirstName: Wendy, LastName: Jones, Gender: F, Birthday: 1985-03-18 }
```

Runtime values can be used within the YAML using the value lookup notation; this notation is `^(Key)`. This will either reference the [`DataParserArgs`](./src/DbEx/Migration/Data/DataParserArgs.cs) `Parameters` property using the specified key. There are two special parameters, being `UserName` and `DateTimeNow`, that reference the same named `DataParserArgs` properties. An additional special parameter being `GuidNew`, that results in a `Guid.NewGuid`. Where not found the extended notation `^(Namespace.Type.Property.Method().etc, AssemblyName)` is used. Where the `AssemblyName` is not specified then the default `mscorlib` is assumed. The `System` root namespace is optional, i.e. it will be attempted by default. The initial property or method for a `Type` must be `static`, in that the `Type` will not be instantiated. These parameters (`Name=Value` pairs) can also be command-line specified.

Additionally, a column can be set with a guid representation of an integer where specified using shorthand notation; i.e. replace `^n` values where `n` is an integer with a guid equivalent; e.g. `^1` will be converted to `00000001-0000-0000-0000-000000000000`. The `DataParserArgs.ReplaceShorthandGuids` had been added to control this behavior (defaults to `true`).

Example as follows. 

``` yaml
Demo:
  - Person:
    - { PersonId: ^1, FirstName: Wendy, Username: ^(System.Security.Principal.WindowsIdentity.GetCurrent().Name,System.Security.Principal.Windows), Birthday: ^(DateTimeNow) }
    - { PersonId: ^2, FirstName: Wendy, Username: ^(Beef.ExecutionContext.EnvironmentUsername,Beef.Core), Birthday: ^(DateTime.UtcNow) }
```

Advanced capabilities, such as nested YAML/JSON can be specified to represent hierarchical relationships (see `contact->addresses` within test [`data.yaml`](./tests/DbEx.Test.Console/Data/Data.yaml) and related [`TableNameMappings`](./tests/DbEx.Test.Console/Program.cs) to map to the correct underlying database table). [`DataConfig`](./src/Dbex/Migration/Data/DataConfig.cs) can also be specified using the `*` schema to control the behaviour within the context of a YAML/JSON file as demonstrated by the test [`ContactType.json`](./tests/DbEx.Test.Console/Data/ContactType.json).


<br/>

### Console application

[`DbEx`](./src/DbEx/Console/MigrationConsoleBase.cs) has been optimized so that a new console application can reference and inherit the underlying capabilities.

Where executing directly the default command-line options are as follows.

```
Xxx Database Tool.

Usage: Xxx [options] <command> <args>

Arguments:
  command                    Database migration command (see https://github.com/Avanade/dbex#commands-functions).
                             Allowed values are: None, Drop, Create, Migrate, CodeGen, Schema, Deploy, Reset, Data, DeployWithData, Database, DropAndDatabase, All, DropAndAll,
                             ResetAndData, ResetAndDatabase, ResetAndAll, Execute, Script, Inspect.
  args                       Additional arguments; 'Script' arguments (first being the script name) -or- 'Execute' (each being a file-path or raw SQL statement) -or- 'Inspect' (schema plus one or more table names).
Options:
  -?|-h|--help               Show help information.
  -cs|--connection-string    Database connection string.
  -cv|--connection-varname   Database connection string environment variable name.
  -so|--schema-order         Database schema name (multiple can be specified in priority order).
  -o|--output                Output directory path.
  -a|--assembly              Assembly containing embedded resources (multiple can be specified in probing order).
  -p|--param                 Parameter expressed as a 'Name=Value' pair (multiple can be specified).
  -eo|--entry-assembly-only  Use the entry assembly only (ignore all other assemblies).
  --accept-prompts           Accept prompts; command should _not_ stop and wait for user confirmation (DROP or RESET commands).
  --expect-no-changes        Indicates to expect no changes during code-generation (i.e. result in error on change).
  -v|--verbose               Indicates verbose code-generation logging; lists all templates/artefacts, including those unchanged or skipped.
```

The [`DbEx.Test.Console`](./tests/DbEx.Test.Console) demonstrates how this can be leveraged. The command-line arguments need to be passed through to support the standard options. Additional methods exist to specify defaults or change behaviour as required. An example [`Program.cs`](./tests/DbEx.Test.Console/Program.cs) is as follows.

```
using DbEx.Console;
using System.Threading.Tasks;

namespace DbEx.Test.Console
{
    public class Program 
    {
        internal static Task<int> Main(string[] args) => SqlServerMigratorConsole
            .Create<Program>("Data Source=.;Initial Catalog=DbEx.Console;Integrated Security=True")
            .RunAsync(args);
    }
}
```

_Tip:_ To ensure all files are included as embedded resources add the following to the .NET project:

``` xml
<ItemGroup>
  <EmbeddedResource Include="Schema\**\*" />
  <EmbeddedResource Include="Migrations\**\*" />
  <EmbeddedResource Include="Data\**\*" />
</ItemGroup>
```

<br/>

#### Script command

To simplify the process for the developer _DbEx_ enables the creation of new migration script files into the `Migrations` folder. This will name the script file correctly and output the basic SQL statements to perform the selected function. The date and time stamp will use [DateTime.UtcNow](https://docs.microsoft.com/en-us/dotnet/api/system.datetime.utcnow) as this should avoid conflicts where being co-developed across time zones. 

This requires the usage of the `Script` command, plus zero or more optional arguments where the first is the sub-command (these are will depend on the script being created). The optional arguments must appear in the order listed; where not specified it will default within the script file. Depending on the database provider not all of the following will be supported.

The following shows the built-in `Script` sub-commands for SQL Server. Use `--help` to discover the effective templates, their template-defined command/help text, and parameter defaults at runtime, including templates from registered assemblies. Help does not require a connection string or connect to a database.

Sub-command | Argument(s) | Description
-|-|-
[N/A](./src/DbEx.SqlServer/Resources/ScriptDefault_sql.hbs) | N/A | Creates a new empty skeleton script file.
[`Schema`](./src/DbEx.SqlServer/Resources/ScriptSchema_sql.hbs) | `Schema` | Creates a new schema create script file.
[`Create`](./src/DbEx.SqlServer/Resources/ScriptCreate_sql.hbs) | `Schema` and `Table` | Creates a new table create script file for the named schema and table.
[`RefData`](./src/DbEx.SqlServer/Resources/ScriptRefData_sql.hbs) | `Schema` and `Table` | Creates a new reference data table create script file for the named schema and table.
[`Alter`](./src/DbEx.SqlServer/Resources/ScriptAlter_sql.hbs) | `Schema` and `Table` | Creates a new table alter script file for the named schema and table.
[`CdcDb`](./src/DbEx.SqlServer/Resources/ScriptCdcDb_sql.hbs) | N/A | Creates a new `sys.sp_cdc_enable_db` script file for the database.
[`Cdc`](./src/DbEx.SqlServer/Resources/ScriptCdc_sql.hbs) | `Schema` and `Table` | Creates a new `sys.sp_cdc_enable_table` script file for the named schema and table.

Examples as follows.

```
dotnet run script
dotnet run script schema Foo
dotnet run script create Foo Bar
dotnet run script refdata Foo Gender
dotnet run script alter Foo Bar
dotnet run script cdcdb
dotnet run script cdc Foo Bar
```

##### Package-owned templates

Packages can embed templates in `Resources\Script{Name}_{provider}.hbs` (or `.hb`), where the **Script prefix is required** and the provider suffix is `sql`, `pgsql`, or `mysql`. For example, embed `Resources\ScriptWidget_sql.hbs` with a manifest resource name such as `Example.Database.Resources.ScriptWidget_sql.hbs`:

```handlebars
{{! COMMAND: script widget <Schema> <Table> }}
{{! HELP: Creates a SQL script for a widget table. }}
{{! FILENAME:create-[lower (lookup Parameters 'Param1')]-[lower (lookup Parameters 'Param2')]-table }}
{{! PARAM:Param1=Schema }}
{{! PARAM:Param2=Widget }}
CREATE TABLE [{{lookup Parameters 'Param1'}}].[{{lookup Parameters 'Param2'}}] ([Id] INT NOT NULL);
```

`COMMAND` and `HELP` define the displayed usage and description; they do not register an alternative command name. The command must match the name derived from the resource; `script [default]` is supported for `ScriptDefault`. Existing templates without this metadata remain exportable and appear as `script <name>` without a description. `FILENAME` retains its existing bracket-to-Handlebars expression syntax, and `PARAM:Name=Value` supplies a literal fallback (not an argument label). Bare or empty PARAM defaults remain null.

Register the package assembly using the existing APIs:

```csharp
var args = new MigrationArgs(MigrationCommand.Script, connectionString)
    .AddAssembly(typeof(PackageMarker).Assembly);
// Alternatively, use the migration console's .Assemblies(typeof(PackageMarker).Assembly).
```

The package must be referenced/copied into the application's output. CLI registration also accepts an assembly path or assembly name using `-a|--assembly`:

```text
dotnet run -- --help --assembly Example.Database --output .
dotnet run -- script widget --assembly Example.Database
dotnet run -- script widget Sales Orders --assembly Example.Database
dotnet run -- script widget -p Param1=Sales -p Param2=Orders --assembly Example.Database
```

`Param0` selects the script; subsequent arguments fill `Param1`, `Param2`, etc. Arguments cannot skip a positional slot, but `-p Param2=Orders` can override only that parameter. Conflicting positional and named values for the same Script parameter are rejected; equal values are accepted. Repeated `-p` values retain their existing last-value-wins behavior. Script names are case-insensitive.

For **an omitted parameter whose literal template default is exactly `Schema`**, resolution is:

1. Explicit caller input (positional, named, or API).
2. The top-level string `schema` in `dbex.yaml` under the configured output directory.
3. Literal `Schema` when the file or key is absent.

Explicit input, including explicit `Schema` or null, is not replaced. Other defaults such as `Name` are unchanged. Existing built-in templates with a `Schema` default participate in this lookup; the built-in `script schema` template defaults to `Name`, so it is unchanged. No YAML file is required for explicit-only exports or other literal defaults.

YAML is read only when a Schema default needs resolution. At that point malformed YAML, duplicate keys, a non-mapping document, or a present blank/null/non-string `schema` produces an error before writing a migration. No CodeGen, database inspection, or configuration rewrite occurs. Help uses the same resolution rules to display effective defaults and honors assembly, output, entry-assembly-only, and named parameter options even after `--help`.

Help and export use the same Script-only precedence: current-directory files, then its `Resources` directory, then registered assemblies in `Args.ProbeAssemblies` order (last registered first), then remaining migrator/provider fallbacks. The provider's built-in assembly remains a fallback even if the migrator adds it to the registered list. Each source prefers an extensionless template, then `.hb`, then `.hbs`. A higher-priority source wins regardless of extension; equal-priority ambiguous names are errors. Only the effective winner is listed in help. This does not change resolution of unrelated migration infrastructure resources, and no arbitrary loaded assemblies are scanned.

Use simple, unquoted schema/table identifier inputs such as `Sales`, `OrderHistory`, or `order_history`. The existing Handlebars renderer inserts raw values: it does **not** SQL-escape quotes, brackets, or backticks inside identifiers. Templates retain provider-specific identifier delimiters; names containing those delimiters are unsupported. Rendered migration filenames must be valid single filenames.

Exports use the existing UTC timestamp/provider extension convention under the application's migration directory and **never execute SQL**. A filename collision fails without overwriting the earlier file. Review and check in each export as an application-owned snapshot; once applied, it is immutable. A package upgrade requires a new export, not modification or automatic reapplication of an old migration.

These discovery/default-resolution enhancements are available starting with **DbEx 3.5.0**; 3.4.0 packages do not contain them. A consuming package such as CoreEx still needs to provide its own provider-specific templates and integration tests; DbEx does not provision that package's schema automatically.

#### Execute command

The execute command allows one or more SQL Statements, and/or Script files, to be executed directly against the database. This is intended for enabling commands to be executed only. No response other than success or failure will be acknowledged; as such this is not intended for performing queries. A raw SQL statement must be prefixed with a `>` character, otherwise it will be treated as a file path to a SQL script file. The SQL statement(s) or script file(s) must be specified in the order they are to be executed.

Additionally, YAML and JSON data seeding files can be specified to be executed directly against the database.

Examples as follows.

```
dotnet run execute "> create schema [Xyz] authorization [dbo]"
dotnet run execute ./schema/createscehma.sql
dotnet run execute ./data/data.yaml ./data/other.json
```

<br/>

#### Inspect command

The `Inspect` command provides a quick-and-easy way to inspect the inferred schema of one or more existing database tables. The output is a basic markdown document - written to the console - that includes whether each table exists, whether it is a view, whether it is treated as reference data, and a per-column table listing the column name, data type, nullability, default value, primary key, identity, computed and unique flags. The markdown can be copied directly into any markdown viewer or editor for further use.

The arguments are the schema name (where supported by the database provider) followed by one or more table names. For database providers that do not use schemas (for example MySQL) only the table names are required.

Examples as follows.

```
dotnet run inspect dbo Person
dotnet run inspect Demo Person WorkHistory
```

<br/>

## Infer database schema

Within a code-generation, or other context, the database schema may need to be inferred to understand the basic schema for all tables and their corresponding columns.

The [`Database`](./src/DbEx/DatabaseExtensions.cs) class provides a `SelectSchemaAsync` method to return a [`DbTableSchema`](./src/DbEx/DbSchema/DbTableSchema.cs) list, including the respective columns for each table (see [`DbColumnSchema`](./src/DbEx/DbSchema/DbColumnSchema.cs)).

### Data types

Each [`DbColumnSchema`](./src/DbEx/DbSchema/DbColumnSchema.cs) exposes the inferred .NET type, and how data is parsed:

Property | Description
-|-
`DotNetType` | The .NET type a column maps to, e.g. `string`, `int`, `Geometry` or `NpgsqlRange<int>`. Types are _not_ namespace-qualified; the consuming project is expected to have the required `global using` statements in place for the types used (e.g. NetTopologySuite, Npgsql and Pgvector types).
`IsDotNetTypeAClass` | Indicates whether `DotNetType` is a reference type (e.g. a non-nullable property that needs initializing, such as `= default!`). Value types, including structs such as `NpgsqlCidr`, return `false`.
`DataParserType` | The primitive .NET type used to parse a YAML/JSON data value for the column. For a type that has no primitive representation, e.g. spatial, vector and network types, this is `string` and the value is specified using its text form (see below); the provider then converts to the database type.
`NativeSqlType` | The full native database type (including precision, length and dimensions) where available, e.g. `vector(3)`.
`UdtName` | The underlying user-defined/extension type name where applicable (Postgres).
`IsDataComparable` | Indicates whether the database can compare values (e.g. SQL Server `xml` and `geography` cannot). Where not, the SQL Server `$` merge updates matched rows without the changed-data check.

Non-primitive types are supported by each provider, including (non-exhaustive):

Provider | Types
-|-
SQL Server | `geography` and `geometry` (`Geometry`), `hierarchyid` (`HierarchyId`), `vector` (`SqlVector<float>`), `xml` and `json` (`string`), `sql_variant` (`object`).
Postgres | network (`inet`, `cidr`, `macaddr`), text search, geometric, bit-string, range and multirange, array, `hstore`, `ltree`, `citext`, enum, plus PostGIS (`geometry`, `geography`) and pgvector (`vector`, `halfvec`, `sparsevec`) extensions.
MySQL | `mediumint`, `year`, `bit(n)`, `vector`, and the spatial types (`geometry`, `point`, `linestring`, `polygon`, etc.).

For the _data_ YAML/JSON, spatial values are specified as [well-known text](https://en.wikipedia.org/wiki/Well-known_text_representation_of_geometry) (WKT), with an optional [extended](https://postgis.net/docs/using_postgis_dbmanagement.html#EWKB_EWKT) `SRID=n;` prefix, e.g. `SRID=4326;POINT(-122.349 47.651)`. The coordinate order is _always_ longitude then latitude (x y); MySQL is explicitly instructed to use this order as it otherwise defaults to latitude then longitude for geographic coordinate systems. A vector is specified as `[1, 2, 3]`, and a multi-bit value as a bit string, e.g. `10101010`.

> Note: where a database extension is required (e.g. PostGIS, pgvector) it must be enabled by a migration script before the data is loaded. See the [`DbEx.Test.PostgresConsole`](./tests/DbEx.Test.PostgresConsole/Migrations/006-create-test-extratypes-table.pgsql) test for an example.

<br/>

## Other considerations

To simplify the database management here are some further considerations that may make life easier over time; especially where you adopt the philosophy that the underlying busines logic (within the application APIs) is primarily responsible for the consistency of the data; and the data source (the database) is being largely used for storage and advanced query:

- **Minimise constraints** - do not use database constraints unless absolutely necessary; only leverage where the database is the best and/or most efficient means to perform; i.e. uniqueness. The business logic should validate the request to ensure that any related data is provided, is valid and consistent. 
- **No cross-schema referencing** - avoid referencing across `Schemas` where possible as this may impact the Migrations as part of this tooling; and we should not be using constraints as per prior point. Each schema is considered independent of others (where using a schema per domain) except in special cases, such as `dbo` or `sec` (security where used) for example.
- **JSON for schema-less** - where there is data that needs to be persisted, but rarely searched on, a schema-less approach should be considered such that a JSON object is persisted into a single column versus having to define additional tables and/or columns. This can further simplify the database requirements where the data is hierarchical in nature. To enable the [`ObjectToJsonConverter`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx/Mapping/Converters/ObjectToJsonConverter.cs) and [`AutoMapperObjectToJsonConverter`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.AutoMapper/Converters/AutoMapperObjectToJsonConverter.cs) can be used within the corresponding mapper to enable.
- **Nullable everything** - all columns (except) the primary key should be defined as nullable. The business logic should validate the request to ensure data is provided where mandatory. Makes changes to the database schema easier over time without this constraint.

<br/>


## Other repos

These other _Avanade_ repositories leverage _DbEx_:
- [*NTangle*](https://github.com/Avanade/NTangle) - Change Data Capture (CDC) code generation tool and runtime.
- [*Beef*](https://github.com/Avanade/Beef) - Business Entity Execution Framework to enable industralisation of API development.

<br/>

## License

_DbEx_ is open source under the [MIT license](./LICENSE) and is free for commercial use.

<br/>

## Contributing

One of the easiest ways to contribute is to participate in discussions on GitHub issues. You can also contribute by submitting pull requests (PR) with code changes. Contributions are welcome. See information on [contributing](./CONTRIBUTING.md), as well as our [code of conduct](https://avanade.github.io/code-of-conduct/).

<br/>

## Security

See our [security disclosure](./SECURITY.md) policy.

<br/>

## Who is Avanade?

[Avanade](https://www.avanade.com) is the leading provider of innovative digital and cloud services, business solutions and design-led experiences on the Microsoft ecosystem, and the power behind the Accenture Microsoft Business Group.
