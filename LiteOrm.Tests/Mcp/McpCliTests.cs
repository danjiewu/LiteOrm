using LiteOrm.Cli;
using LiteOrm.Common;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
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
            Assert.Contains("entity relations", help);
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
            var version = typeof(CliApplication).Assembly.GetName().Version!;
            Assert.Contains($"liteorm-cli {version.Major}.{version.Minor}.{version.Build}", stdout.ToString());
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
            Assert.Contains(entities["entities"]!.AsArray(), e => e!["entityType"]!.GetValue<string>() == "SqliteTestUser");

            // entity relations
            var (relationsExit, relationsOut, relationsErr) = await RunAsync(
                new[] { "entity", "relations", "TestUser", "--remote", server.BaseAddress }, ct);
            Assert.Equal(0, relationsExit);
            Assert.Equal(string.Empty, relationsErr);
            var relations = JsonNode.Parse(relationsOut)!;
            Assert.Contains(relations["forward"]!.AsArray(), r =>
                r!["targetEntity"]!.GetValue<string>() == "TestDepartment");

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

            // data query-dynamic（未指定 resultType 时按字典读取）
            var projectionSelect = new SelectExpr(
                new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), Expr.Prop("Age") >= 18),
                Expr.Prop("Name").As("UserName"),
                Expr.Prop("Age").As("UserAge"));
            var projectionJson = System.Text.Json.JsonSerializer.Serialize<Expr>(projectionSelect);
            var (projectionExit, projectionOut, projectionErr) = await RunAsync(new[]
            {
                "data", "query-dynamic", "--entity", "SqliteTestUser", "--select-expr", projectionJson, "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, projectionExit);
            Assert.Equal(string.Empty, projectionErr);
            var projection = JsonNode.Parse(projectionOut)!;
            Assert.Equal(1, projection["count"]!.GetValue<int>());
            Assert.Equal("cli", projection["items"]![0]!["UserName"]!.GetValue<string>());
            Assert.Equal(20, projection["items"]![0]!["UserAge"]!.GetValue<int>());

            // data query-dynamic --result-type（SearchAs<TResult>）
            var typedSelect = new SelectExpr(
                new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), Expr.Prop("Name") == "cli"),
                Expr.Prop("Name").As("Name"),
                Expr.Prop("Age").As("Age"));
            var typedJson = System.Text.Json.JsonSerializer.Serialize<Expr>(typedSelect);
            var (typedExit, typedOut, typedErr) = await RunAsync(new[]
            {
                "data", "query-dynamic", "--entity", "SqliteTestUser", "--select-expr", typedJson,
                "--result-type", typeof(Models.TestUser).FullName!, "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(0, typedExit);
            Assert.Equal(string.Empty, typedErr);
            var typed = JsonNode.Parse(typedOut)!;
            Assert.Equal(1, typed["count"]!.GetValue<int>());
            Assert.Equal("cli", typed["items"]![0]!["name"]!.GetValue<string>());
            Assert.Equal(20, typed["items"]![0]!["age"]!.GetValue<int>());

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

        [Fact]
        public async Task McpServe_ShouldRunStdioServerAgainstRemoteGateway()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct);

            var cliPath = FindCliAssemblyPath();
            var transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = new List<string> { cliPath, "mcp", "serve", "--remote", server.BaseAddress },
                Name = "liteorm-cli-mcp",
            }, NullLoggerFactory.Instance);
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

            Assert.Equal("liteorm-cli-mcp", client.ServerInfo?.Name);

            var tools = await client.ListToolsAsync(new ListToolsRequestParams(), ct);
            Assert.Contains(tools.Tools, t => t.Name == "liteorm_list_entities");
            Assert.Contains(tools.Tools, t => t.Name == "liteorm_describe_entity_relations");
            Assert.DoesNotContain(tools.Tools, t => t.Name == "liteorm_insert");

            var call = await client.CallToolAsync(new CallToolRequestParams
            {
                Name = "liteorm_list_entities",
                Arguments = McpTestHost.ToArguments(new JsonObject { ["keyword"] = "SqliteTestUser" }),
            }, ct);
            var text = call.Content.OfType<TextContentBlock>().First().Text;
            Assert.Contains("SqliteTestUser", text);

            var read = await client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://entities/SqliteTestUser" }, ct);
            var resourceText = Assert.IsType<TextResourceContents>(read.Contents[0]).Text;
            Assert.Contains("SqliteTestUsers", resourceText);
        }

        [Fact]
        public void CliAssembly_ShouldNotReferenceRemoteOrDynamicProxyDependencies()
        {
            var referenced = typeof(CliApplication).Assembly.GetReferencedAssemblies()
                .Select(a => a.Name!)
                .ToList();

            Assert.DoesNotContain("LiteOrm.Remote", referenced);
            Assert.DoesNotContain(referenced, name => name.StartsWith("Castle.", StringComparison.Ordinal));
            Assert.DoesNotContain("Microsoft.Extensions.DependencyInjection", referenced);
            Assert.Contains("LiteOrm.Mcp", referenced);
        }

        private static string FindCliAssemblyPath()
        {
            var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
            var config = baseDir.Parent?.Name ?? "Debug";

            var dir = baseDir;
            while (dir is not null)
            {
                var projectDir = Path.Combine(dir.FullName, "LiteOrm.Cli");
                if (File.Exists(Path.Combine(projectDir, "LiteOrm.Cli.csproj")))
                {
                    var candidate = Path.Combine(projectDir, "bin", config, "net10.0", "liteorm-cli.dll");
                    if (File.Exists(candidate)) return candidate;
                }
                dir = dir.Parent;
            }

            return typeof(CliApplication).Assembly.Location;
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
