#nullable enable

using DbEx.Migration;
using DbEx.MySql.Migration;
using DbEx.Postgres.Migration;
using DbEx.SqlServer.Migration;
using DbUp.Support;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DbEx.Test;

[TestFixture]
public class SqlScriptParserTest
{
    private static readonly string[] _fragments =
    [
        "GO", "go", "Go", "GO;", "GOTO", "xGO", " ", "  ", "\t", "\n", "\r\n", "\r", ";", "'", "''", "[", "]", "]]", "--", "-", "/*", "*/", "/", "*", "a", "SELECT 1", "(", ")", ",", "=", "\"", "$$", "#", "\\"
    ];

    [Test]
    public void SplitIntoBatches_And_Tokenize_MatchDbUp_Fuzzed()
    {
        var random = new Random(20260503);
        for (int i = 0; i < 20000; i++)
        {
            var sb = new StringBuilder();
            var count = random.Next(0, 25);
            for (int j = 0; j < count; j++)
            {
                sb.Append(_fragments[random.Next(_fragments.Length)]);
            }

            AssertMatchesDbUp(sb.ToString());
        }
    }

    [Test]
    public void SplitIntoBatches_And_Tokenize_MatchDbUp_RepositoryScripts()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DbEx.sln")))
            dir = dir.Parent;

        Assert.That(dir, Is.Not.Null);

        var files = new[] { "*.sql", "*.pgsql", "*.mysql" }
            .SelectMany(p => dir!.EnumerateFiles(p, SearchOption.AllDirectories))
            .Where(f => !f.FullName.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.FullName.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).ToArray();

        Assert.That(files.Select(f => f.Extension).Distinct(), Is.EquivalentTo(new[] { ".sql", ".pgsql", ".mysql" }));

        foreach (var file in files)
        {
            AssertMatchesDbUp(File.ReadAllText(file.FullName), file.FullName);
        }
    }

    [Test]
    public void SplitIntoBatches_Edges()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SqlScriptParser.SplitIntoBatches("SELECT 1\nGO\nSELECT 2"), Is.EqualTo(new[] { "SELECT 1", "SELECT 2" }));
            Assert.That(SqlScriptParser.SplitIntoBatches("SELECT 1 GO; SELECT 2 go"), Is.EqualTo(new[] { "SELECT 1", "SELECT 2" }));
            Assert.That(SqlScriptParser.SplitIntoBatches("SELECT 'GO'\n-- GO\n/* GO /* GO */ GO */ [GO]"), Is.EqualTo(new[] { "SELECT 'GO'\n-- GO\n/* GO /* GO */ GO */ [GO]" }));
            Assert.That(SqlScriptParser.SplitIntoBatches("GOTO x\nGO--x"), Is.EqualTo(new[] { "GOTO x\nGO--x" }));
            Assert.That(SqlScriptParser.SplitIntoBatches("GO\nGO\n  \nGO"), Is.Empty);
        }
    }

    [Test]
    public void Lex_Postgres()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(PostgresSqlLexer.Default.Lex("CREATE FUNCTION f() RETURNS int AS $body$ SELECT 1; SELECT 2; $body$ LANGUAGE sql;"), Is.EqualTo(new[] { "CREATE", "FUNCTION", "f", "(", ")", "RETURNS", "int", "AS", "$$", "LANGUAGE", "sql", ";" }));
            Assert.That(PostgresSqlLexer.Default.Lex("SELECT E'it\\'s;', 'a''b', \"x\"\"y\" /* a /* nested */ ; */ -- ;"), Is.EqualTo(new[] { "SELECT", "''", ",", "''", ",", "\"\"" }));
            Assert.That(PostgresSqlLexer.Default.Lex("SELECT 'unterminated"), Is.Null);
            Assert.That(PostgresSqlLexer.Default.Lex("SELECT $$ unterminated"), Is.Null);
            Assert.That(PostgresSqlLexer.Default.Lex("SELECT /* /* */"), Is.Null);
        }
    }

    [Test]
    public void Lex_MySql()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MySqlSqlLexer.Default.Lex("SELECT 'it\\'s', \"a\"\"b\", `x``y` # ;\n-- ;\n/* ; */ /*+ hint */ 1--1"), Is.EqualTo(new[] { "SELECT", "''", ",", "\"\"", ",", "``", "1", "-", "-", "1" }));
            Assert.That(MySqlSqlLexer.Default.Lex("SELECT 1 /*!50000 ; DROP TABLE t */"), Is.Null);
            Assert.That(MySqlSqlLexer.Default.Lex("SELECT `unterminated"), Is.Null);
        }
    }

    [TestCase("CREATE VIEW v AS SELECT 1", true)]
    [TestCase("CREATE VIEW v AS SELECT 1;", true)]
    [TestCase("CREATE VIEW v AS SELECT 1; GRANT SELECT ON v TO x;", false)]
    [TestCase("CREATE PROCEDURE p() BEGIN IF 1 THEN SELECT 1; END IF; WHILE 1 DO SELECT 2; END WHILE; SELECT CASE WHEN 1 THEN 2 END; END;", true)]
    [TestCase("CREATE PROCEDURE p() BEGIN CASE x WHEN 1 THEN SELECT 1; END CASE; END", true)]
    [TestCase("CREATE PROCEDURE p() BEGIN SELECT 1; END; DROP TABLE t;", false)]
    [TestCase("CREATE PROCEDURE p() BEGIN SELECT 1;", false)]
    [TestCase("CREATE FUNCTION f() RETURNS int BEGIN ATOMIC SELECT 1; END;", true)]
    [TestCase("SELECT (1; 2)", true)]
    [TestCase("SELECT 1)", false)]
    public void IsSingleStatement(string sql, bool expected) => Assert.That(MySqlSqlLexer.Default.IsSingleStatement(MySqlSqlLexer.Default.Lex(sql)!), Is.EqualTo(expected));

    [TestCase("CREATE PROCEDURE [dbo].[p] AS BEGIN CREATE TABLE #t (id INT); TRUNCATE TABLE #t; DROP TABLE #t; END", true)]
    [TestCase("SET ANSI_NULLS ON\nGO\nSET QUOTED_IDENTIFIER, ANSI_PADDING ON\nGO\nCREATE OR ALTER VIEW [dbo].[v] AS SELECT 1 AS [GO]\nGO", true)]
    [TestCase("CREATE PROCEDURE [dbo].[p] AS SELECT 1\nGO\nGRANT EXECUTE ON [dbo].[p] TO [x]", false)]
    [TestCase("CREATE TYPE [dbo].[t] AS TABLE ([id] INT)", true)]
    [TestCase("CREATE TYPE [dbo].[t] AS TABLE ([id] INT) GRANT EXECUTE ON TYPE::[dbo].[t] TO [x]", false)]
    [TestCase("CREATE OR ALTER VIEW dbo.v AS SELECT 1 AS x; GRANT SELECT ON dbo.v TO reader;", false)]
    [TestCase("CREATE OR ALTER VIEW dbo.v AS SELECT 1 AS x GRANT SELECT ON dbo.v TO reader;", false)]
    [TestCase("CREATE TYPE [dbo].[IdType] FROM INT; CHECKPOINT;", false)]
    [TestCase("CREATE VIEW [dbo].[v] AS SELECT ';' AS x; -- trailing comment", true)]
    [TestCase("SET NOCOUNT ON; DELETE FROM x\nGO\nCREATE VIEW [dbo].[v] AS SELECT 1", false)]
    public void SqlServer_IsDefinitionOnly(string sql, bool expected)
    {
        using var m = new SqlServerMigration(new MigrationArgs(MigrationCommand.Schema, "Data Source=.;Initial Catalog=DbEx.Test.NotUsed"));
        var script = SqlServerSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.sql"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(script.HasError, Is.False);
            Assert.That(script.IsDefinitionOnly, Is.EqualTo(expected));
            Assert.That(script.ContentHash, Is.Not.Null);
        }
    }

    [TestCase("CREATE OR REPLACE FUNCTION \"public\".\"f\"() RETURNS int LANGUAGE plpgsql AS $$ BEGIN DROP TABLE t; RETURN 1; END; $$;", true)]
    [TestCase("CREATE OR REPLACE FUNCTION f() RETURNS int RETURN 1; GRANT EXECUTE ON FUNCTION f TO x;", false)]
    [TestCase("CREATE OR REPLACE VIEW v AS SELECT ';' AS x\nGO\nCREATE OR REPLACE VIEW v2 AS SELECT 1", false)]
    [TestCase("DO $$ BEGIN CREATE OR REPLACE VIEW public.v AS SELECT 1 AS x; DELETE FROM public.t; END $$;", false)]
    [TestCase("CREATE OR REPLACE VIEW public.v AS SELECT 1 AS begin; UPDATE public.counter SET n = n + 1; END;", false)]
    [TestCase("CREATE OR REPLACE VIEW public.v AS SELECT 'a\\'b' AS x; UPDATE public.counter SET n=n+1; -- '", false)]
    [TestCase("CREATE OR REPLACE VIEW v AS SELECT CASE WHEN 1 = 1 THEN 1 ELSE 0 END AS n;", true)]
    public void Postgres_IsDefinitionOnly(string sql, bool expected)
    {
        using var m = new PostgresMigration(new MigrationArgs(MigrationCommand.Schema, "Host=localhost;Database=DbEx.Test.NotUsed;Username=test;Password=test"));
        Assert.That(PostgresSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.sql")).IsDefinitionOnly, Is.EqualTo(expected));
    }

    [Test]
    public void Postgres_ExpandedParametersAreAnalyzedAndHashed()
    {
        using var m = new PostgresMigration(new MigrationArgs(MigrationCommand.Schema, "Host=localhost;Database=DbEx.Test.NotUsed;Username=test;Password=test"));
        const string sql = "CREATE OR REPLACE VIEW v AS SELECT '{{Literal}}' AS x{{AfterDefinition}}";

        m.Args.Parameters["Literal"] = "a\r\nb";
        m.Args.Parameters["AfterDefinition"] = ";";
        var crlf = PostgresSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.pgsql"));
        m.Args.Parameters["Literal"] = "a\nb";
        var lf = PostgresSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.pgsql"));
        m.Args.Parameters["AfterDefinition"] = "; UPDATE public.counter SET n = n + 1;";
        var withUpdate = PostgresSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.pgsql"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(crlf.IsDefinitionOnly && lf.IsDefinitionOnly, Is.True);
            Assert.That(crlf.ContentHash, Is.Not.EqualTo(lf.ContentHash));
            Assert.That(withUpdate.IsDefinitionOnly, Is.False);
        }
    }

    [Test]
    public void Postgres_SearchPathAffectsSchemaFingerprint()
    {
        const string sql = "CREATE OR REPLACE VIEW v AS SELECT 1 AS n;";
        using var tenantA = new PostgresMigration(new MigrationArgs(MigrationCommand.Schema, "Host=localhost;Database=DbEx.Test.NotUsed;Username=test;Password=test;Search Path=tenant_a"));
        using var tenantB = new PostgresMigration(new MigrationArgs(MigrationCommand.Schema, "Host=localhost;Database=DbEx.Test.NotUsed;Username=test;Password=test;Search Path=tenant_b"));
        var scriptA = PostgresSchemaScript.Create(new DatabaseMigrationScript(tenantA, sql, "test.pgsql"));
        var scriptB = PostgresSchemaScript.Create(new DatabaseMigrationScript(tenantB, sql, "test.pgsql"));

        Assert.That(tenantA.CalculateSchemaFingerprint([scriptA]), Is.Not.EqualTo(tenantB.CalculateSchemaFingerprint([scriptB])));
    }

    [TestCase("CREATE PROCEDURE `p`() BEGIN DECLARE x INT; IF x THEN DELETE FROM t; END IF; END", true)]
    [TestCase("CREATE PROCEDURE `p`() BEGIN SELECT 1; END; DROP TABLE t;", false)]
    [TestCase("CREATE PROCEDURE `p`() BEGIN SELECT 1; END /*!50000 ; DROP TABLE t */", false)]
    [TestCase(@"CREATE VIEW v AS SELECT 'a\' AS x; UPDATE counter SET n = n + 1; -- '", false)]
    [TestCase("create procedure p() begin select 1; end;", true)]
    [TestCase("CREATE FUNCTION public.begin() RETURNS int LANGUAGE sql AS $$ SELECT 1 $$; UPDATE public.counter SET n=n+1; END;", false)]
    [TestCase("CREATE VIEW v AS SELECT CASE WHEN 1 = 1 THEN 1 ELSE 0 END AS n;", true)]
    public void MySql_IsDefinitionOnly(string sql, bool expected)
    {
        using var m = new MySqlMigration(new MigrationArgs(MigrationCommand.Schema, "Server=localhost;Database=DbEx.Test.NotUsed;Uid=test;Pwd=test"));
        Assert.That(MySqlSchemaScript.Create(new DatabaseMigrationScript(m, sql, "test.sql")).IsDefinitionOnly, Is.EqualTo(expected));
    }

    [Test]
    public void RepositorySchemaScripts_AreDefinitionOnly()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DbEx.sln")))
            dir = dir.Parent;

        using var sqlServer = new SqlServerMigration(new MigrationArgs(MigrationCommand.Schema, "Data Source=.;Initial Catalog=DbEx.Test.NotUsed"));
        using var postgres = new PostgresMigration(new MigrationArgs(MigrationCommand.Schema, "Host=localhost;Database=DbEx.Test.NotUsed;Username=test;Password=test"));
        using var mySql = new MySqlMigration(new MigrationArgs(MigrationCommand.Schema, "Server=localhost;Database=DbEx.Test.NotUsed;Uid=test;Pwd=test"));

        var providers = new (string Extension, Func<DatabaseMigrationScript, DatabaseSchemaScriptBase> Create, DatabaseMigrationBase Migration)[]
        {
            (".sql", SqlServerSchemaScript.Create, sqlServer),
            (".pgsql", PostgresSchemaScript.Create, postgres),
            (".mysql", MySqlSchemaScript.Create, mySql)
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var (extension, create, migration) in providers)
            {
                var files = dir!.EnumerateFiles($"*{extension}", SearchOption.AllDirectories)
                    .Where(f => f.Directory!.FullName.Contains($"{Path.DirectorySeparatorChar}Schema") || f.Directory.FullName.Contains($"{Path.DirectorySeparatorChar}ExtendedSchema"))
                    .Where(f => !f.FullName.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.FullName.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                    .ToArray();

                Assert.That(files, Is.Not.Empty, extension);
                foreach (var file in files)
                {
                    var script = create(new DatabaseMigrationScript(migration, file, file.Name));
                    Assert.That(script.HasError, Is.False, file.FullName);
                    Assert.That(script.IsDefinitionOnly, Is.True, file.FullName);
                }
            }
        }
    }

    /// <summary>
    /// Asserts that the <see cref="SqlScriptParser"/> results match the previously used DbUp implementation.
    /// </summary>
    private static void AssertMatchesDbUp(string sql, string? source = null)
    {
        var expectedBatches = new SqlCommandSplitter().SplitScriptIntoCommands(sql).ToArray();
        var expectedTokens = new DbUpTokenizer(sql).ReadAllTokens();
        var message = source ?? Escape(sql);

        Assert.That(SqlScriptParser.SplitIntoBatches(sql), Is.EqualTo(expectedBatches), $"Batches: {message}");
        Assert.That(SqlScriptParser.Tokenize(sql), Is.EqualTo(expectedTokens), $"Tokens: {message}");
    }

    /// <summary>
    /// Escapes the control characters for readability.
    /// </summary>
    private static string Escape(string sql) => sql.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    /// <summary>
    /// The tokenizer previously used by each provider schema script (based on DbUp).
    /// </summary>
    private class DbUpTokenizer(string sqlText) : SqlCommandReader(sqlText)
    {
        private readonly char[] delimiters = ['(', ')', ';', ',', '='];

        public string[] ReadAllTokens()
        {
            var words = new List<string>();
            var sb = new StringBuilder();

            while (!HasReachedEnd)
            {
                ReadCharacter += (type, c) =>
                {
                    switch (type)
                    {
                        case CharacterType.Command:
                            if (char.IsWhiteSpace(c))
                            {
                                if (sb.Length > 0)
                                    words.Add(sb.ToString());

                                sb.Clear();
                                break;
                            }
                            else if (delimiters.Contains(c))
                            {
                                if (sb.Length > 0)
                                    words.Add(sb.ToString());

                                sb.Clear();
                            }

                            sb.Append(c);
                            break;

                        case CharacterType.BracketedText:
                        case CharacterType.QuotedString:
                            sb.Append(c);
                            break;
                    }
                };

                Parse();
            }

            if (sb.Length > 0)
                words.Add(sb.ToString());

            return [.. words];
        }
    }
}
