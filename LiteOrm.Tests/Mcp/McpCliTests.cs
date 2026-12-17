using LiteOrm.Cli;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpCliTests
    {
        [Fact]
        public async Task Help_ShouldSucceedAndListCommands()
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exitCode = await CliApplication.RunAsync(new[] { "--help" }, stdout, stderr, TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            var help = stdout.ToString();
            Assert.Contains("entity list", help);
            Assert.Contains("expr validate", help);
            Assert.DoesNotContain("sql preview", help);
            Assert.DoesNotContain("dialect list", help);
            Assert.Contains("data query", help);
            Assert.Contains("mcp serve", help);
            Assert.Equal(string.Empty, stderr.ToString());
        }

        [Fact]
        public async Task Version_ShouldPrintVersion()
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exitCode = await CliApplication.RunAsync(new[] { "--version" }, stdout, stderr, TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            Assert.Contains("8.2.6", stdout.ToString());
        }

        [Fact]
        public async Task CommandWithoutRemote_ShouldReturnUsageError()
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exitCode = await CliApplication.RunAsync(new[] { "entity", "list" }, stdout, stderr, TestContext.Current.CancellationToken);

            Assert.Equal(2, exitCode);
            Assert.Contains("--remote", stderr.ToString());
        }

        [Fact]
        public async Task WriteCommandWithoutAllowWrite_ShouldReturnUsageError()
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exitCode = await CliApplication.RunAsync(
                new[] { "data", "insert", "--entity", "SqliteTestUser", "--data", "{}", "--remote", "http://127.0.0.1:1" },
                stdout, stderr, TestContext.Current.CancellationToken);

            Assert.Equal(2, exitCode);
            Assert.Contains("--allow-write", stderr.ToString());
        }

        [Fact]
        public async Task CliCommands_ShouldExecuteAgainstRemoteServerOverHttp()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: true, ct);

            // entity list
            var (listExit, listOut, listErr) = await RunAsync(
                new[] { "entity", "list", "--keyword", "SqliteTestUser", "--remote", server.BaseAddress }, ct);
            Assert.Equal(0, listExit);
            Assert.Equal(string.Empty, listErr);
            var entities = JsonNode.Parse(listOut)!;
            Assert.Contains(entities["entities"]!.AsArray(), e => e!["name"]!.GetValue<string>() == "SqliteTestUser");

            // data insert
            var (insertExit, insertOut, insertErr) = await RunAsync(new[]
            {
                "data", "insert", "--entity", "SqliteTestUser",
                "--data", "{\"name\":\"cli\",\"age\":20,\"createTime\":\"2024-01-01T00:00:00\"}",
                "--allow-write",
                "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, insertExit);
            Assert.Equal(string.Empty, insertErr);
            var insert = JsonNode.Parse(insertOut)!;
            Assert.True(insert["success"]!.GetValue<bool>());

            // data query
            var (queryExit, queryOut, queryErr) = await RunAsync(new[]
            {
                "data", "query", "--entity", "SqliteTestUser", "--include-total", "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, queryExit);
            Assert.Equal(string.Empty, queryErr);
            var query = JsonNode.Parse(queryOut)!;
            Assert.Equal(1, query["count"]!.GetValue<int>());
            Assert.Equal(1, query["total"]!.GetValue<int>());
            Assert.Equal("cli", query["items"]![0]!["name"]!.GetValue<string>());

            // data get（--id 标量）
            var insertedId = insert["entity"]!["id"]!.GetValue<int>();
            var (getExit, getOut, getErr) = await RunAsync(new[]
            {
                "data", "get", "--entity", "SqliteTestUser", "--id", insertedId.ToString(), "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, getExit);
            Assert.Equal(string.Empty, getErr);
            var get = JsonNode.Parse(getOut)!;
            Assert.True(get["found"]!.GetValue<bool>());
            Assert.Equal("cli", get["entity"]!["name"]!.GetValue<string>());

            // data delete（--id 标量）
            var (deleteExit, deleteOut, deleteErr) = await RunAsync(new[]
            {
                "data", "delete", "--entity", "SqliteTestUser", "--id", insertedId.ToString(), "--allow-write", "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, deleteExit);
            Assert.Equal(string.Empty, deleteErr);
            var delete = JsonNode.Parse(deleteOut)!;
            Assert.Equal(1, delete["affected"]!.GetValue<int>());
        }

        private static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string[] args, CancellationToken cancellationToken)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exitCode = await CliApplication.RunAsync(args, stdout, stderr, cancellationToken);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
    }
}
