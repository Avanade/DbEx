using DbEx.Migration;
using DbEx.Migration.Data;
using DbEx.SqlServer.Console;
using DbEx.SqlServer.Migration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;
using Assert = NUnit.Framework.Legacy.ClassicAssert;

namespace DbEx.Test
{
    [TestFixture]
    [NonParallelizable]
    public class SqlServerMigrationTest
    {
        [Test]
        public async Task A100_MigrateAll_None()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("NoneDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.DropAndAll, cs) { Logger = l };
            using var m = new SqlServerMigration(a);
            var r = await m.MigrateAsync().ConfigureAwait(false);

            Assert.IsTrue(r);
        }

        [Test]
        public async Task A110_MigrateAll_Empty()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("EmptyDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.DropAndAll, cs) { Logger = l }.AddAssembly(typeof(Empty.Test));
            using var m = new SqlServerMigration(a);
            var r = await m.MigrateAsync().ConfigureAwait(false);

            Assert.IsTrue(r);
        }

        [Test]
        public async Task A120_MigrateAll_Error()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("ErrorDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.DropAndAll, cs) { Logger = l }.AddAssembly(typeof(Error.TestError));
            using var m = new SqlServerMigration(a);
            var r = await m.MigrateAsync().ConfigureAwait(false);

            Assert.IsFalse(r);

            using var db = new SqlServerDatabase(() => new SqlConnection(cs));
            var res = await db.SqlStatement("IF (OBJECT_ID(N'Test.Gender') IS NULL) SELECT 0 ELSE SELECT 1").ScalarAsync<int>().ConfigureAwait(false);
            Assert.AreEqual(0, res, "Test.Gender script should not have been executed as prior should have failed.");
        }

        [Test]
        public async Task A120_MigrateAll_With_Log_Output()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("ErrorDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.DropAndAll, cs) { Logger = l }.AddAssembly(typeof(Error.TestError));
            using var m = new SqlServerMigration(a);
            var (Success, Output) = await m.MigrateAndLogAsync().ConfigureAwait(false);

            Assert.IsFalse(Success);
            Assert.IsTrue(Output.Length > 0);
        }

        [Test]
        public async Task A130_MigrateAll_Console()
        {
            var (cs, l, m) = await CreateConsoleDb().ConfigureAwait(false);

            // Check that the contact data was updated as expected.
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));
            var res = (await db.SqlStatement("SELECT * FROM [Test].[Contact]").SelectQueryAsync(dr => new
            {
                ContactId = dr.GetValue<int>("ContactId"),
                Name = dr.GetValue<string>("Name"),
                Phone = dr.GetValue<string>("Phone"),
                DateOfBirth = dr.GetValue<DateOnly?>("DateOfBirth"),
                ContactTypeId = dr.GetValue<int>("ContactTypeId"),
                GenderId = dr.GetValue<int?>("GenderId"),
                TenantId = dr.GetValue<string>("TenantId")
            }).ConfigureAwait(false)).ToList();

            Assert.AreEqual(3, res.Count);

            var row = res[0];
            Assert.AreEqual(1, row.ContactId);
            Assert.AreEqual("Bob", row.Name);
            Assert.AreEqual(null, row.Phone);
            Assert.AreEqual(new DateOnly(2001, 10, 22), row.DateOfBirth);
            Assert.AreEqual(1, row.ContactTypeId);
            Assert.AreEqual(2, row.GenderId);
            Assert.AreEqual("test-tenant", row.TenantId);

            row = res[1];
            Assert.AreEqual(2, row.ContactId);
            Assert.AreEqual("Jane", row.Name);
            Assert.AreEqual("1234", row.Phone);
            Assert.AreEqual(null, row.DateOfBirth);
            Assert.AreEqual(2, row.ContactTypeId);
            Assert.IsNull(row.GenderId);
            Assert.AreEqual("test-tenant", row.TenantId);

            row = res[2];
            Assert.AreEqual(3, row.ContactId);
            Assert.AreEqual("Barry", row.Name);
            Assert.AreEqual(null, row.Phone);
            Assert.AreEqual(new DateOnly(2001, 10, 22), row.DateOfBirth);
            Assert.AreEqual(1, row.ContactTypeId);
            Assert.AreEqual(2, row.GenderId);
            Assert.IsNull(row.TenantId); // Must be set within SQL script itself; the column default does not extend to SQL scripts themselves.

            // Check that the person data was updated as expected - converted and auto-assigned id, plus createdby and createddate columns, and finally runtime variable.
            var res2 = (await db.SqlStatement("SELECT * FROM [Test].[Person]").SelectQueryAsync(dr => new
            {
                PersonId = dr.GetValue<Guid>("PersonId"),
                Name = dr.GetValue<string>("Name"),
                CreatedBy = dr.GetValue<string>("CreatedBy"),
                CreatedOn = dr.GetValue<DateTimeOffset>("CreatedOn"),
                AddressJson = dr.GetValue<string>("AddressJson"),
                NicknamesJson = dr.GetValue<string>("NicknamesJson")
            }).ConfigureAwait(false)).ToList();

            Assert.AreEqual(3, res.Count);
            var row2 = res2[0];
            Assert.AreEqual(DataValueConverter.IntToGuid(88), row2.PersonId);
            Assert.AreEqual("RUNTIME", row2.Name);
            Assert.AreEqual(m.Args.DataParserArgs.UserName, row2.CreatedBy);
            Assert.AreEqual(m.Args.DataParserArgs.DateTimeNow, row2.CreatedOn);

            row2 = res2[1];
            Assert.AreNotEqual(Guid.Empty, row2.PersonId);
            Assert.AreEqual("Bazza", row2.Name);
            Assert.AreEqual(m.Args.DataParserArgs.UserName, row2.CreatedBy);
            Assert.AreEqual(m.Args.DataParserArgs.DateTimeNow, row2.CreatedOn);
            Assert.AreEqual("{\"Street\": \"Main St\", \"City\": \"Maine\"}", row2.AddressJson);
            Assert.AreEqual("[\"Gaz\", \"Baz\"]", row2.NicknamesJson);

            // Check that the stored procedure script was migrated and works!
            res = [.. (await db.StoredProcedure("[Test].[spGetContact]").Param("@ContactId", 2).SelectQueryAsync(dr => new
            {
                ContactId = dr.GetValue<int>("ContactId"),
                Name = dr.GetValue<string>("Name"),
                Phone = dr.GetValue<string>("Phone"),
                DateOfBirth = dr.GetValue<DateOnly?>("DateOfBirth"),
                ContactTypeId = dr.GetValue<int>("ContactTypeId"),
                GenderId = dr.GetValue<int?>("GenderId"),
                TenantId = dr.GetValue<string>("TenantId")
            }).ConfigureAwait(false))];

            Assert.AreEqual(1, res.Count);
            row = res[0];
            Assert.AreEqual(2, row.ContactId);
            Assert.AreEqual("Jane", row.Name);
            Assert.AreEqual("1234", row.Phone);
            Assert.AreEqual(null, row.DateOfBirth);
            Assert.AreEqual(2, row.ContactTypeId);
            Assert.IsNull(row.GenderId);
        }

        [Test]
        public async Task A135_MigrateAll_Console_ExtraTypes_RoundTrip()
        {
            var (cs, _, _) = await CreateConsoleDb().ConfigureAwait(false);
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));

            async Task AssertRowsAsync()
            {
                var rows = (await db.SqlStatement(
                    "SELECT [ExtraTypesId], [Location].STAsText() AS [Location], [Location].STSrid AS [LocationSrid], [Shape].STAsText() AS [Shape], [Path].ToString() AS [Path], " +
                    "CAST([Document] AS NVARCHAR(MAX)) AS [Document], CAST([Embedding] AS NVARCHAR(MAX)) AS [Embedding], CAST([Variant] AS VARCHAR(50)) AS [Variant], CAST([Payload] AS NVARCHAR(MAX)) AS [Payload] " +
                    "FROM [Test].[ExtraTypes] ORDER BY [ExtraTypesId]").SelectQueryAsync(dr => new
                    {
                        Id = dr.GetValue<int>("ExtraTypesId"),
                        Location = dr.GetValue<string>("Location"),
                        LocationSrid = dr.GetValue<int?>("LocationSrid"),
                        Shape = dr.GetValue<string>("Shape"),
                        Path = dr.GetValue<string>("Path"),
                        Document = dr.GetValue<string>("Document"),
                        Embedding = dr.GetValue<string>("Embedding"),
                        Variant = dr.GetValue<string>("Variant"),
                        Payload = dr.GetValue<string>("Payload")
                    }).ConfigureAwait(false)).ToList();

                Assert.AreEqual(4, rows.Count);

                Assert.AreEqual("POINT (-122.349 47.651)", rows[0].Location);
                Assert.AreEqual("POLYGON ((0 0, 4 0, 4 4, 0 4, 0 0))", rows[0].Shape);
                Assert.AreEqual("/1/2/", rows[0].Path);
                Assert.AreEqual("<root><item>1</item></root>", rows[0].Document);
                Assert.That(rows[0].Embedding, Does.Contain("1.5"));
                Assert.AreEqual("variant", rows[0].Variant);
                Assert.That(rows[0].Payload, Does.Contain("\"a\""));

                Assert.AreEqual(4326, rows[1].LocationSrid);
                Assert.IsNull(rows[1].Shape);
                Assert.IsNull(rows[1].Document);

                Assert.AreEqual(3, rows[2].Id);
                Assert.IsNull(rows[2].Location);
                Assert.IsNull(rows[2].Path);
                Assert.IsNull(rows[2].Embedding);
                Assert.IsNull(rows[2].Variant);
                Assert.IsNull(rows[2].Payload);
            }

            // Data2.yaml merges ExtraTypes (existing row 1 plus new row 4) during the migration, so the merge path with non-comparable columns is exercised by these assertions.
            await AssertRowsAsync().ConfigureAwait(false);
        }

        private static async Task<(string cs, ILogger l, SqlServerMigration m)> CreateConsoleDb()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("ConsoleDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.DropAndAll, cs) { Logger = l }.AddAssembly(typeof(Console.Program)).IncludeExtendedSchemaScripts();
            using var m = new SqlServerMigration(a);

            ConfigureMigrationArgs(m);

            var r = await m.MigrateAsync().ConfigureAwait(false);

            Assert.IsTrue(r);

            return (cs, l, m);
        }

        private static void ConfigureMigrationArgs(SqlServerMigration m)
        {
            m.Args.DataParserArgs.Parameters.Add("DefaultName", "Bazza");
            m.Args.DataParserArgs.Parameters.Add("jane_name", "Jane");
            m.Args.DataParserArgs.RefDataColumnDefaults.Add("SortOrder", i => i);
            m.Args.DataParserArgs.ColumnDefaults.Add(new DataParserColumnDefault("*", "*", "TenantId", _ => "test-tenant"));
            m.Args.DataParserArgs.TableNameMappings.Add("XTest", "XContactType", "Test", "ContactType", new() { { "XNumber", "Number" } })
                                                   .Add("Test", "Addresses", "Test", "ContactAddress");
        }

        [Test]
        public async Task SchemaHash_SkipsUnchangedPhaseAndRunsAfterExecute()
        {
            var csb = new SqlConnectionStringBuilder(UnitTest.GetConfig("DbEx_").GetConnectionString("ConsoleDb"))
            {
                InitialCatalog = $"DbEx.SchemaHash.{Guid.NewGuid():N}"
            };
            var cs = csb.ConnectionString;
            var logger = UnitTest.GetLogger<SqlServerMigrationTest>();

            try
            {
                var setupCommand = MigrationCommand.Drop | MigrationCommand.Create | MigrationCommand.Migrate | MigrationCommand.Schema;
                var allArgs = new MigrationArgs(setupCommand, cs) { Logger = logger }
                    .AddAssembly(typeof(Console.Program))
                    .IncludeExtendedSchemaScripts();
                using (var setup = new SqlServerMigration(allArgs))
                    Assert.That(await setup.MigrateAsync().ConfigureAwait(false), Is.True);

                MigrationArgs CreateSchemaArgs() => new MigrationArgs(MigrationCommand.Schema, cs) { Logger = logger }
                    .AddAssembly(typeof(Console.Program))
                    .IncludeExtendedSchemaScripts();

                using (var first = new SqlServerMigration(CreateSchemaArgs()))
                {
                    var (success, output) = await first.MigrateAndLogAsync().ConfigureAwait(false);
                    Assert.That(success, Is.True, output);
                    Assert.That(output, Does.Contain("Schema unchanged; skipped."));
                }

                var executeArgs = new MigrationArgs(MigrationCommand.Execute, cs)
                {
                    Logger = logger,
                    ExecuteStatements = [">SELECT 1"]
                };
                using (var execute = new SqlServerMigration(executeArgs))
                {
                    var (success, output) = await execute.MigrateAndLogAsync().ConfigureAwait(false);
                    Assert.That(success, Is.True, output);
                }

                using (var afterExecute = new SqlServerMigration(CreateSchemaArgs()))
                {
                    var (success, output) = await afterExecute.MigrateAndLogAsync().ConfigureAwait(false);
                    Assert.That(success, Is.True, output);
                    Assert.That(output, Does.Contain("previous migration, SQL execution, or schema run was incomplete"));
                }

                using (var final = new SqlServerMigration(CreateSchemaArgs()))
                {
                    var (success, output) = await final.MigrateAndLogAsync().ConfigureAwait(false);
                    Assert.That(success, Is.True, output);
                    Assert.That(output, Does.Contain("Schema unchanged; skipped."));
                }
            }
            finally
            {
                using var drop = new SqlServerMigration(new MigrationArgs(MigrationCommand.Drop, cs) { Logger = logger });
                await drop.MigrateAsync().ConfigureAwait(false);
            }
        }

        [Test]
        public async Task C110_Throw_Exceptions()
        {
            var (cs, l, m) = await CreateConsoleDb().ConfigureAwait(false);
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));

            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowAuthorizationException").Param("message", (string)null).NonQueryAsync())).Number, 56003);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowBusinessException").Param("message", (string)null).NonQueryAsync())).Number, 56002);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowConcurrencyException").Param("message", (string)null).NonQueryAsync())).Number, 56004);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowConflictException").Param("message", (string)null).NonQueryAsync())).Number, 56006);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowDuplicateException").Param("message", (string)null).NonQueryAsync())).Number, 56007);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowNotFoundException").Param("message", (string)null).NonQueryAsync())).Number, 56005);
            Assert.AreEqual(Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowValidationException").Param("message", (string)null).NonQueryAsync())).Number, 56001);

            var vex = Assert.ThrowsAsync<SqlException>((AsyncTestDelegate)(() => db.StoredProcedure("spThrowValidationException").Param("message", "On no!").NonQueryAsync()));
            Assert.AreEqual("On no!", vex.Message);
        }

        [Test]
        public async Task C120_Set_Session_Context()
        {
            var (cs, l, m) = await CreateConsoleDb().ConfigureAwait(false);
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));

            var now = DateTimeOffset.UtcNow;
            var ts = new DateTimeOffset(2024, 09, 30, 23, 45, 08, 123, TimeSpan.FromHours(8));
            var tsUtc = ts.ToUniversalTime();

            await db.StoredProcedure("[dbo].[spSetSessionContext]")
                .Param("@Username", "bob@gmail.com")
                .Param("@Timestamp", ts)
                .Param("@TenantId", "banana")
                .Param("@UserId", "bob2")
                .NonQueryAsync().ConfigureAwait(false);

            Assert.That(await db.SqlStatement("select dbo.fnGetTimestamp(null)").ScalarAsync<DateTimeOffset>(), Is.EqualTo(tsUtc));
            Assert.That(await db.SqlStatement("select dbo.fnGetUsername(null)").ScalarAsync<string>(), Is.EqualTo("bob@gmail.com"));
            Assert.That(await db.SqlStatement("select dbo.fnGetTenantId(null)").ScalarAsync<string>(), Is.EqualTo("banana"));
            Assert.That(await db.SqlStatement("select dbo.fnGetUserId(null)").ScalarAsync<string>(), Is.EqualTo("bob2"));

            // Make sure the session context doesn't leak between connections.
            using var db2 = new SqlServerDatabase(() => new SqlConnection(cs));
            Assert.That(await db2.SqlStatement("select dbo.fnGetTimestamp(null)").ScalarAsync<DateTimeOffset>(), Is.GreaterThanOrEqualTo(now));
            Assert.That(await db2.SqlStatement("select dbo.fnGetUsername(null)").ScalarAsync<string>(), Is.Not.Null.And.Not.EqualTo("bob@gmail.com"));
            Assert.That(await db2.SqlStatement("select dbo.fnGetTenantId(null)").ScalarAsync<string>(), Is.Null);
            Assert.That(await db2.SqlStatement("select dbo.fnGetUserId(null)").ScalarAsync<string>(), Is.Null);
        }

        [Test]
        public async Task A140_Reset_None()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("NoneDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.Reset, cs) { Logger = l };
            using var m = new SqlServerMigration(a);
            var r = await m.MigrateAsync().ConfigureAwait(false);

            Assert.IsTrue(r);
        }

        [Test]
        public async Task A150_Reset_Console()
        {
            var (cs, l, m) = await CreateConsoleDb().ConfigureAwait(false);
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));

            // There should be data loaded in Test.Contact.
            var c = await db.SqlStatement("SELECT COUNT(*) FROM Test.Contact").ScalarAsync<int>().ConfigureAwait(false);
            Assert.That(c, Is.GreaterThanOrEqualTo(1));

            // Execute Reset.
            var a = new MigrationArgs(MigrationCommand.Reset, cs) { Logger = l };
            m = new SqlServerMigration(a);
            var r = await m.MigrateAsync().ConfigureAwait(false);
            Assert.IsTrue(r);

            // There should now be no data in Test.Contact.
            c = await db.SqlStatement("SELECT COUNT(*) FROM Test.Contact").ScalarAsync<int>().ConfigureAwait(false);
            Assert.That(c, Is.EqualTo(0));

            // Tables in dbo schema should not be touched.
            c = await db.SqlStatement("SELECT COUNT(*) FROM [dbo].[SchemaVersions]").ScalarAsync<int>().ConfigureAwait(false);
            Assert.That(c, Is.GreaterThanOrEqualTo(1));

            m.Dispose();
        }

        [Test]
        public async Task Execute_OnlyInvalidatesAnExistingSchemaFingerprint()
        {
            var cs = new SqlConnectionStringBuilder(UnitTest.GetConfig("DbEx_").GetConnectionString("ConsoleDb")) { InitialCatalog = "tempdb" }.ConnectionString;
            using var db = new SqlServerDatabase(() => new SqlConnection(cs));
            var table = $"SchemaVersions_{Guid.NewGuid():N}";
            var args = new MigrationArgs(MigrationCommand.Execute, cs) { Logger = UnitTest.GetLogger<SqlServerMigrationTest>() };
            args.Parameters[MigrationArgs.JournalTableParamName] = table;
            using var migration = new SqlServerMigration(args);
            var journal = (IDatabaseSchemaStateJournal)migration.Journal;

            try
            {
                Assert.IsTrue(await migration.ExecuteSqlStatementsAsync([">SELECT 1"]).ConfigureAwait(false));
                Assert.IsNull(await journal.GetLatestSchemaStateAsync().ConfigureAwait(false));
                Assert.IsNull(await db.SqlStatement($"SELECT OBJECT_ID(N'dbo.{table}', N'U')").ScalarAsync<int?>().ConfigureAwait(false));

                await journal.RecordSchemaStateAsync("Hash:Previous").ConfigureAwait(false);
                Assert.IsTrue(await migration.ExecuteSqlStatementsAsync([">SELECT 1"]).ConfigureAwait(false));
                Assert.AreEqual("Invalidated", await journal.GetLatestSchemaStateAsync().ConfigureAwait(false));
            }
            finally
            {
                await db.SqlStatement($"DROP TABLE IF EXISTS [dbo].[{table}]").NonQueryAsync().ConfigureAwait(false);
            }
        }

        [Test]
        public async Task B100_Execute_Console_Success()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var r = await m.ExecuteSqlStatementsAsync([">SELECT * FROM Test.Contact"]).ConfigureAwait(false);
            Assert.IsTrue(r);
        }

        [Test]
        public async Task B110_Execute_Console_Error()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var r = await m.ExecuteSqlStatementsAsync([">SELECT * FROM Test.Contact", ">SELECT BANANAS"]).ConfigureAwait(false);
            Assert.IsFalse(r);
        }

        [Test]
        public async Task B120_Execute_Console_Batch_Error()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var r = await m.ExecuteSqlStatementsAsync([@">SELECT * FROM Test.ContactBad; /* end */ GO; SELECT * FROM Test.Contact -- comment"]).ConfigureAwait(false);
            Assert.IsFalse(r);
        }

        [Test]
        public async Task B130_Execute_Console_Batch_Success()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var r = await m.ExecuteSqlStatementsAsync([ @"> SELECT * FROM Test.Contact;
/* end */ 
GO 
SELECT * FROM Test.Contact -- comment" ]).ConfigureAwait(false);
            Assert.IsTrue(r);
        }

        [Test]
        public async Task B140_Execute_Console_YAML_File()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);
            ConfigureMigrationArgs(m);

            var r = await m.ExecuteSqlStatementsAsync(["Data.yaml"]).ConfigureAwait(false);
            Assert.IsTrue(r);
        }

        [Test]
        public async Task SqlServerSchemaScript_SchemaAndObject()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var ss = SqlServerSchemaScript.Create(new Migration.DatabaseMigrationScript(m, "CREATE PROC [Ref].[USStates] ( )", "blah"));
            Assert.That(ss.HasError, Is.False);
            Assert.That(ss.Schema, Is.EqualTo("Ref"));
            Assert.That(ss.Name, Is.EqualTo("USStates"));
            Assert.That(ss.SupportsReplace, Is.False);
        }

        [Test]
        public async Task SqlServerSchemaScript_SchemaAndObjectWithAlter()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var ss = SqlServerSchemaScript.Create(new Migration.DatabaseMigrationScript(m, "CREATE OR ALTER PROC [Ref].[USStates] ( )", "blah"));
            Assert.That(ss.HasError, Is.False);
            Assert.That(ss.Schema, Is.EqualTo("Ref"));
            Assert.That(ss.Name, Is.EqualTo("USStates"));
            Assert.That(ss.SupportsReplace, Is.True);
        }

        [Test]
        public async Task SqlServerSchemaScript_NoSchemaAndObject()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var ss = SqlServerSchemaScript.Create(new Migration.DatabaseMigrationScript(m, "CREATE PROC [USStates] ( )", "blah"));
            Assert.That(ss.HasError, Is.False);
            Assert.That(ss.Schema, Is.EqualTo("dbo"));
            Assert.That(ss.Name, Is.EqualTo("USStates"));
        }

        [Test]
        public async Task SqlServerSchemaScript_FunctionWithBrackets()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var ss = SqlServerSchemaScript.Create(new Migration.DatabaseMigrationScript(m, "CREATE FUNCTION [Sec].[fnGetUserHasPermission]( some, other='stuf', num = 1.3 );", "blah"));
            Assert.That(ss.HasError, Is.False);
            Assert.That(ss.Schema, Is.EqualTo("Sec"));
            Assert.That(ss.Name, Is.EqualTo("fnGetUserHasPermission"));
        }

        [Test]
        public async Task SqlServerSchemaScript_FunctionWithBrackets2()
        {
            var c = await CreateConsoleDb().ConfigureAwait(false);
            var a = new MigrationArgs(MigrationCommand.Execute, c.cs) { Logger = c.l }.AddAssembly(typeof(Console.Program).Assembly);
            using var m = new SqlServerMigration(a);

            var ss = SqlServerSchemaScript.Create(new Migration.DatabaseMigrationScript(m, @"CREATE FUNCTION [Sec].[fnGetUserHasPermission]()
some other stuf", "blah"));

            Assert.That(ss.HasError, Is.False);
            Assert.That(ss.Schema, Is.EqualTo("Sec"));
            Assert.That(ss.Name, Is.EqualTo("fnGetUserHasPermission"));
        }

        [Test]
        public async Task SqlServerInspect()
        {
            var cs = UnitTest.GetConfig("DbEx_").GetConnectionString("ConsoleDb");
            var l = UnitTest.GetLogger<SqlServerMigrationTest>();
            var a = new MigrationArgs(MigrationCommand.Inspect, cs) { Logger = l };
            a.Parameters.Add("Param0", "test");
            a.Parameters.Add("Param1", "unknown");
            a.Parameters.Add("Param2", "gender");
            a.Parameters.Add("Param3", "CONTACT");
            a.Parameters.Add("Param4", "ExtraTypes");

            using var m = new SqlServerMigration(a);
            var (Success, Output) = await m.MigrateAndLogAsync().ConfigureAwait(false);

            Assert.IsTrue(Success);
            Assert.IsTrue(Output.Length > 0);

            using var sr = SqlServerMigration.GetRequiredResourcesStreamReader("SqlServerInspect.md", [typeof(SqlServerMigrationTest).Assembly]);
            MarkdownAssert.AreEqual(sr.ReadToEnd(), Output);
        }
    }
}