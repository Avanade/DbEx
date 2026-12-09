#nullable enable

using DbEx.Migration;
using DbEx.SqlServer.Migration;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DbEx.Test;

[TestFixture]
public class CodeGenMigrationScriptTest
{
    private static readonly DirectoryInfo _output = new(Path.Combine(Path.GetTempPath(), "dbex-output"));

    [Test]
    public void IsMigrationScriptPath_ClassifiesPaths()
    {
        using var migrator = new TestMigration(MigrationCommand.CodeGen, new RecordingLogger());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName, "Migrations", "20260101-000000-create-x.sql")), Is.True);
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName, "Migrations", "Nested", "20260101-000000-create-x.sql")), Is.True);
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName, "Schema", "dbo", "Stored Procedures", "spX.sql")), Is.False);
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName, "MigrationsOther", "x.sql")), Is.False);
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName, "Migrations")), Is.False);
            Assert.That(migrator.IsMigration(string.Empty), Is.False);
        }

        if (OperatingSystem.IsWindows())
            Assert.That(migrator.IsMigration(Path.Combine(_output.FullName.ToUpperInvariant(), "MIGRATIONS", "x.sql")), Is.True);
    }

    [Test]
    public void IsMigrationScriptPath_NoOutputDirectory()
    {
        using var migrator = new TestMigration(MigrationCommand.CodeGen, new RecordingLogger());
        migrator.Args.OutputDirectory = null;
        Assert.That(migrator.IsMigration(Path.Combine(Path.GetTempPath(), "Migrations", "x.sql")), Is.False);
    }

    [Test]
    public void GetUnembeddedMigrationScripts_FindsFilesWithoutMatchingEmbeddedResourcePath()
    {
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), $"DbEx-{Guid.NewGuid():N}"));
        var migrations = Path.Combine(root.FullName, "Migrations");
        var embedded = Path.Combine(migrations, "Nested", "create.sql");
        var unembedded = Path.Combine(migrations, "Other", "create.sql");
        var hyphenatedDirectory = Path.Combine(migrations, "Release-1", "create.sql");
        var spacedDirectory = Path.Combine(migrations, "My Folder", "another-script.sql");
        var numericDirectory = Path.Combine(migrations, "2026", "create.sql");
        var databaseCreate = Path.Combine(migrations, "post.database.create.sql");
        var prefixedDatabaseCreate = Path.Combine(migrations, "000.post.database.create.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(embedded)!);
        Directory.CreateDirectory(Path.GetDirectoryName(unembedded)!);
        Directory.CreateDirectory(Path.GetDirectoryName(hyphenatedDirectory)!);
        Directory.CreateDirectory(Path.GetDirectoryName(spacedDirectory)!);
        Directory.CreateDirectory(Path.GetDirectoryName(numericDirectory)!);
        File.WriteAllText(embedded, string.Empty);
        File.WriteAllText(unembedded, string.Empty);
        File.WriteAllText(hyphenatedDirectory, string.Empty);
        File.WriteAllText(spacedDirectory, string.Empty);
        File.WriteAllText(numericDirectory, string.Empty);
        File.WriteAllText(databaseCreate, string.Empty);
        File.WriteAllText(prefixedDatabaseCreate, string.Empty);

        try
        {
            var result = DatabaseMigrationBase.GetUnembeddedMigrationScripts(
                root,
                "Migrations",
                "sql",
                [
                    "Some.Migrations.Nested.create.sql",
                    "Some.Migrations.Release_1.create.sql",
                    "Some.Migrations.My_Folder.another-script.sql",
                    "Some.Migrations._2026.create.sql"
                ]);

            Assert.That(result, Has.Count.EqualTo(1), string.Join(Environment.NewLine, result.ConvertAll(x => x.FullName)));
            Assert.That(result[0].FullName, Is.EqualTo(unembedded));
        }
        finally
        {
            Directory.Delete(root.FullName, true);
        }
    }

    [Test]
    public void MigrationArgs_CopyFromCopiesCodeGenerationRunOptions()
    {
        Action<OnRamp.CodeGenArtefact> callback = _ => { };
        var source = new MigrationArgs { IsVerbose = true, ArtefactProcessed = callback, IsDeletedColumnName = "Deleted" };
        var destination = new MigrationArgs();

        destination.CopyFrom(source);

        Assert.That(destination.IsVerbose, Is.True);
        Assert.That(destination.ArtefactProcessed, Is.SameAs(callback));
        Assert.That(destination.IsDeletedColumnName, Is.EqualTo("Deleted"));
    }

    [TestCase(MigrationCommand.All, false)]
    [TestCase(MigrationCommand.Migrate | MigrationCommand.CodeGen, false)]
    [TestCase(MigrationCommand.CodeGen, true)]
    [TestCase(MigrationCommand.CodeGen | MigrationCommand.Schema, true)]
    public void OnCodeGenMigrationScriptsCreated_FailsWhereMigrateRequested(MigrationCommand command, bool expected)
    {
        var logger = new RecordingLogger();
        using var migrator = new TestMigration(command, logger);
        var file = new FileInfo(Path.Combine(_output.FullName, "Migrations", "20260101-000000-create-x.sql"));
        Assert.That(migrator.ScriptsCreated([file]), Is.EqualTo(expected));
        Assert.That(logger.Output, Does.Contain(file.FullName).And.Contain("Rebuild"));
        Assert.That(logger.Levels, Does.Contain(expected ? LogLevel.Warning : LogLevel.Error));
    }

    private sealed class TestMigration(MigrationCommand command, ILogger logger, DirectoryInfo? output = null) : SqlServerMigration(new MigrationArgs(command, "Data Source=.;Initial Catalog=DbEx.Test.NotUsed") { Logger = logger, OutputDirectory = output })
    {
        public TestMigration(MigrationCommand command, ILogger logger) : this(command, logger, _output) { }

        public bool IsMigration(string path) => IsMigrationScriptPath(path);

        public bool ScriptsCreated(IReadOnlyList<FileInfo> scripts) => OnCodeGenMigrationScriptsCreated(scripts);
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly StringBuilder _output = new();
        public string Output => _output.ToString();
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            _output.AppendLine(formatter(state, exception));
        }
    }
}
