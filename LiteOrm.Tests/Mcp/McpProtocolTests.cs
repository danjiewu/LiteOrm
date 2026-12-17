using LiteOrm.Mcp;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpProtocolTests
    {
        [Fact]
        public async Task Initialize_ShouldNegotiateProtocolAndCapabilities()
        {
            using var host = new McpTestHost();

            var result = await host.CallAsync("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "xunit", ["version"] = "1.0" },
            });

            Assert.Equal("2025-06-18", result["protocolVersion"]!.GetValue<string>());
            Assert.Equal("liteorm-mcp", result["serverInfo"]!["name"]!.GetValue<string>());
            Assert.NotNull(result["capabilities"]!["tools"]);
            Assert.NotNull(result["capabilities"]!["resources"]);
        }

        [Fact]
        public async Task Initialize_UnknownVersion_ShouldFallbackToLatestSupported()
        {
            using var host = new McpTestHost();

            var result = await host.CallAsync("initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" });

            Assert.Equal("2025-06-18", result["protocolVersion"]!.GetValue<string>());
        }

        [Fact]
        public async Task Ping_ShouldReturnEmptyObject()
        {
            using var host = new McpTestHost();

            var result = await host.CallAsync("ping");

            Assert.IsType<JsonObject>(result);
            Assert.Empty(result.AsObject());
        }

        [Fact]
        public async Task ToolsList_ShouldHideWriteToolsWhenDisabled()
        {
            using var readOnly = new McpTestHost(enableWrite: false);
            var names = await GetToolNamesAsync(readOnly);

            Assert.Contains("liteorm_list_entities", names);
            Assert.Contains("liteorm_describe_entity", names);
            Assert.Contains("liteorm_validate_expr", names);
            Assert.DoesNotContain("liteorm_list_dialects", names);
            Assert.DoesNotContain("liteorm_expr_to_sql", names);
            Assert.Contains("liteorm_query", names);
            Assert.Contains("liteorm_get", names);
            Assert.DoesNotContain("liteorm_insert", names);
            Assert.DoesNotContain("liteorm_update", names);
            Assert.DoesNotContain("liteorm_delete", names);
            Assert.DoesNotContain("liteorm_update_where", names);
            Assert.Equal(8, names.Count);
        }

        [Fact]
        public async Task ToolsList_ShouldIncludeWriteToolsWhenEnabled()
        {
            using var host = new McpTestHost(enableWrite: true);
            var names = await GetToolNamesAsync(host);

            Assert.Contains("liteorm_insert", names);
            Assert.Contains("liteorm_update", names);
            Assert.Contains("liteorm_delete", names);
            Assert.Contains("liteorm_update_where", names);
            Assert.Equal(12, names.Count);
        }

        [Fact]
        public async Task ToolsList_ShouldExposeInputSchema()
        {
            using var host = new McpTestHost();

            var result = await host.CallAsync("tools/list");
            var describe = result["tools"]!.AsArray()
                .First(t => t!["name"]!.GetValue<string>() == "liteorm_describe_entity")!;

            Assert.NotNull(describe["description"]);
            Assert.Equal("object", describe["inputSchema"]!["type"]!.GetValue<string>());
            Assert.Contains("entity", describe["inputSchema"]!["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        }

        [Fact]
        public async Task UnknownMethod_ShouldReturnMethodNotFound()
        {
            using var host = new McpTestHost();

            var response = await host.RawCallAsync("does/not/exist");

            Assert.Equal(-32601, response!["error"]!["code"]!.GetValue<int>());
            Assert.Equal(1, response["id"]!.GetValue<int>());
        }

        [Fact]
        public async Task UnknownTool_ShouldReturnInvalidParams()
        {
            using var host = new McpTestHost();

            var response = await host.RawCallAsync("tools/call", new JsonObject
            {
                ["name"] = "liteorm_not_exists",
                ["arguments"] = new JsonObject(),
            });

            Assert.Equal(-32602, response!["error"]!["code"]!.GetValue<int>());
            Assert.Contains("liteorm_not_exists", response["error"]!["message"]!.GetValue<string>());
        }

        [Fact]
        public async Task InvalidJsonRpcVersion_ShouldReturnInvalidRequest()
        {
            using var host = new McpTestHost();
            using var document = JsonDocument.Parse("{\"jsonrpc\":\"1.0\",\"id\":7,\"method\":\"ping\"}");

            var response = await host.Server.HandleAsync(document.RootElement, TestContext.Current.CancellationToken);

            Assert.Equal(7, response!["id"]!.GetValue<int>());
            Assert.Equal(-32600, response["error"]!["code"]!.GetValue<int>());
        }

        [Fact]
        public async Task ToolMissingArgument_ShouldReturnToolErrorResult()
        {
            using var host = new McpTestHost();

            var (isError, _, text) = await host.CallToolAsync("liteorm_describe_entity", new JsonObject());

            Assert.True(isError);
            Assert.Contains("entity", text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Notification_ShouldNotReturnResponse()
        {
            using var host = new McpTestHost();

            var response = await host.RawCallAsync("notifications/initialized", id: null);

            Assert.Null(response);
        }

        [Fact]
        public async Task BatchRequest_ShouldReturnOnlyResponsesForRequests()
        {
            using var host = new McpTestHost();
            var batch = new JsonArray(
                new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18" } },
                new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" },
                new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "ping" });
            using var document = JsonDocument.Parse(batch.ToJsonString());

            var response = await host.Server.HandleAsync(document.RootElement, TestContext.Current.CancellationToken);

            var array = Assert.IsType<JsonArray>(response);
            Assert.Equal(2, array.Count);
            Assert.Equal(1, array[0]!["id"]!.GetValue<int>());
            Assert.Equal(2, array[1]!["id"]!.GetValue<int>());
        }

        [Fact]
        public async Task StdioTransport_ShouldHandleRequestNotificationAndParseError()
        {
            using var host = new McpTestHost();
            const string input =
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\"}}\n" +
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n" +
                "not-json\n" +
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}\n";

            var output = new StringWriter();
            await McpStdioTransport.RunAsync(host.Server, new StringReader(input), output, TestContext.Current.CancellationToken);

            var lines = output.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal(3, lines.Length);

            var initialize = JsonNode.Parse(lines[0])!;
            Assert.Equal("2024-11-05", initialize["result"]!["protocolVersion"]!.GetValue<string>());

            var parseError = JsonNode.Parse(lines[1])!;
            Assert.Equal(-32700, parseError["error"]!["code"]!.GetValue<int>());
            Assert.Null(parseError["id"]);

            var ping = JsonNode.Parse(lines[2])!;
            Assert.Equal(2, ping["id"]!.GetValue<int>());
            Assert.NotNull(ping["result"]);
        }

        [Fact]
        public async Task Resources_ShouldListTemplatesAndReadEntitySchema()
        {
            using var host = new McpTestHost();

            var list = await host.CallAsync("resources/list");
            var uris = list["resources"]!.AsArray().Select(r => r!["uri"]!.GetValue<string>()).ToList();
            Assert.Contains("liteorm://entities", uris);
            Assert.Contains("liteorm://services", uris);

            var templates = await host.CallAsync("resources/templates/list");
            var templateUris = templates["resourceTemplates"]!.AsArray().Select(r => r!["uriTemplate"]!.GetValue<string>()).ToList();
            Assert.Contains("liteorm://entities/{entity}", templateUris);
            Assert.Contains("liteorm://services/{service}", templateUris);

            var read = await host.CallAsync("resources/read", new JsonObject { ["uri"] = "liteorm://entities/SqliteTestUser" });
            var text = read["contents"]![0]!["text"]!.GetValue<string>();
            var schema = JsonNode.Parse(text)!;
            Assert.Equal("SqliteTestUsers", schema["tableName"]!.GetValue<string>());
            Assert.Equal("application/json", read["contents"]![0]!["mimeType"]!.GetValue<string>());

            var index = await host.CallAsync("resources/read", new JsonObject { ["uri"] = "liteorm://entities" });
            var entitiesText = index["contents"]![0]!["text"]!.GetValue<string>();
            Assert.Contains("SqliteTestUser", entitiesText);
        }

        private static async Task<List<string>> GetToolNamesAsync(McpTestHost host)
        {
            var result = await host.CallAsync("tools/list");
            return result["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        }
    }
}
