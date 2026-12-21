using LiteOrm.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpProtocolTests
    {
        [Fact]
        public async Task Initialize_ShouldExposeServerInfoCapabilitiesAndInstructions()
        {
            await using var host = await McpTestHost.CreateAsync(configure: options => options.Instructions = "test instructions", cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("liteorm-mcp", host.Client.ServerInfo?.Name);
            var serverVersion = typeof(LiteOrmMcpOptions).Assembly.GetName().Version!;
            Assert.Equal($"{serverVersion.Major}.{serverVersion.Minor}.{serverVersion.Build}", host.Client.ServerInfo?.Version);
            Assert.Equal("test instructions", host.Client.ServerInstructions);
            Assert.NotNull(host.Client.ServerCapabilities.Tools);
            Assert.NotNull(host.Client.ServerCapabilities.Resources);
        }

        [Theory]
        [InlineData("2026-07-28")]
        [InlineData("2025-06-18")]
        public async Task Initialize_ShouldSupportCurrentAndLegacyProtocolVersions(string protocolVersion)
        {
            await using var host = await McpTestHost.CreateAsync(clientOptions: new McpClientOptions
            {
                ProtocolVersion = protocolVersion,
            }, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("liteorm-mcp", host.Client.ServerInfo?.Name);
            var tools = await host.Client.ListToolsAsync(new ListToolsRequestParams(), TestContext.Current.CancellationToken);
            Assert.NotEmpty(tools.Tools);
        }

        [Fact]
        public async Task ToolsList_ShouldHideWriteToolsWhenDisabled()
        {
            await using var readOnly = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: TestContext.Current.CancellationToken);
            var names = await GetToolNamesAsync(readOnly);

            Assert.Contains("liteorm_list_entities", names);
            Assert.Contains("liteorm_describe_entity", names);
            Assert.Contains("liteorm_describe_entity_relations", names);
            Assert.Contains("liteorm_validate_expr", names);
            Assert.Contains("liteorm_list_skills", names);
            Assert.Contains("liteorm_get_skill", names);
            Assert.DoesNotContain("liteorm_list_dialects", names);
            Assert.DoesNotContain("liteorm_expr_to_sql", names);
            Assert.Contains("liteorm_query", names);
            Assert.Contains("liteorm_query_dynamic", names);
            Assert.Contains("liteorm_get", names);
            Assert.DoesNotContain("liteorm_insert", names);
            Assert.DoesNotContain("liteorm_update", names);
            Assert.DoesNotContain("liteorm_delete", names);
            Assert.DoesNotContain("liteorm_update_where", names);
            Assert.DoesNotContain("liteorm_service_invoke", names);
            Assert.Equal(12, names.Count);
        }

        [Fact]
        public async Task ToolsList_ShouldIncludeWriteToolsWhenEnabled()
        {
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: TestContext.Current.CancellationToken);
            var names = await GetToolNamesAsync(host);

            Assert.Contains("liteorm_insert", names);
            Assert.Contains("liteorm_update", names);
            Assert.Contains("liteorm_delete", names);
            Assert.Contains("liteorm_update_where", names);
            Assert.Contains("liteorm_service_invoke", names);
            Assert.Equal(17, names.Count);
        }

        [Fact]
        public async Task ToolsList_ShouldExposeInputSchema()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var result = await host.Client.ListToolsAsync(new ListToolsRequestParams(), TestContext.Current.CancellationToken);
            var describe = result.Tools.First(t => t.Name == "liteorm_describe_entity");

            Assert.NotNull(describe.Description);
            var schema = JsonNode.Parse(describe.InputSchema.GetRawText())!;
            Assert.Equal("object", schema["type"]!.GetValue<string>());
            Assert.Contains("entity", schema["required"]!.AsArray().Select(n => n!.GetValue<string>()));

            var querySchema = JsonNode.Parse(result.Tools.First(t => t.Name == "liteorm_query").InputSchema.GetRawText())!;
            var queryProps = querySchema["properties"]!.AsObject();
            Assert.False(queryProps.ContainsKey("selectExpr"));
            Assert.False(queryProps.ContainsKey("resultType"));
            Assert.False(queryProps.ContainsKey("asDict"));

            var dynamicSchema = JsonNode.Parse(result.Tools.First(t => t.Name == "liteorm_query_dynamic").InputSchema.GetRawText())!;
            var dynamicProps = dynamicSchema["properties"]!.AsObject();
            Assert.True(dynamicProps.ContainsKey("selectExpr"));
            Assert.True(dynamicProps.ContainsKey("resultType"));
            Assert.False(dynamicProps.ContainsKey("asDict"));
            Assert.Contains("selectExpr", dynamicSchema["required"]!.AsArray().Select(n => n!.GetValue<string>()));

            var invokeSchema = JsonNode.Parse(result.Tools.First(t => t.Name == "liteorm_service_invoke").InputSchema.GetRawText())!;
            var invokeProps = invokeSchema["properties"]!.AsObject();
            Assert.True(invokeProps.ContainsKey("service"));
            Assert.True(invokeProps.ContainsKey("method"));
            Assert.True(invokeProps.ContainsKey("arguments"));
            Assert.Contains("service", invokeSchema["required"]!.AsArray().Select(n => n!.GetValue<string>()));
            Assert.Contains("method", invokeSchema["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        }

        [Fact]
        public async Task UnknownTool_ShouldReturnInvalidParams()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var ex = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.CallToolRawAsync("liteorm_not_exists"));

            Assert.Contains("liteorm_not_exists", ex.Message);
        }

        [Fact]
        public async Task ToolMissingArgument_ShouldReturnToolErrorResult()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var (isError, structured, text) = await host.CallToolAsync("liteorm_describe_entity", new JsonObject());

            Assert.True(isError);
            Assert.Contains("entity", text, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(structured);
            Assert.Equal("invalid_argument", structured!["errorCode"]!.GetValue<string>());
        }

        [Fact]
        public async Task Resources_ShouldListTemplatesAndReadEntitySchema()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);
            var ct = TestContext.Current.CancellationToken;

            var list = await host.Client.ListResourcesAsync(new ListResourcesRequestParams(), ct);
            var uris = list.Resources.Select(r => r.Uri).ToList();
            Assert.Contains("liteorm://entities", uris);
            Assert.Contains("liteorm://services", uris);
            Assert.Contains("liteorm://skills", uris);

            var templates = await host.Client.ListResourceTemplatesAsync(new ListResourceTemplatesRequestParams(), ct);
            var templateUris = templates.ResourceTemplates.Select(r => r.UriTemplate).ToList();
            Assert.Contains("liteorm://entities/{entity}", templateUris);
            Assert.Contains("liteorm://relations/{entity}", templateUris);
            Assert.Contains("liteorm://services/{service}", templateUris);
            Assert.Contains("liteorm://skills/{name}", templateUris);

            var read = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://entities/SqliteTestUser" }, ct);
            var schemaContent = Assert.IsType<TextResourceContents>(read.Contents[0]);
            var schema = JsonNode.Parse(schemaContent.Text!)!;
            Assert.Equal("SqliteTestUsers", schema["tableName"]!.GetValue<string>());
            Assert.Equal("application/json", schemaContent.MimeType);

            var index = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://entities" }, ct);
            var indexContent = Assert.IsType<TextResourceContents>(index.Contents[0]);
            Assert.Contains("SqliteTestUser", indexContent.Text);

            var relationsRead = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://relations/TestUser" }, ct);
            var relationsContent = Assert.IsType<TextResourceContents>(relationsRead.Contents[0]);
            var relations = JsonNode.Parse(relationsContent.Text!)!;
            Assert.Contains(relations["forward"]!.AsArray(), r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestUser" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment");
        }

        private static async Task<List<string>> GetToolNamesAsync(McpTestHost host)
        {
            var result = await host.Client.ListToolsAsync(new ListToolsRequestParams(), TestContext.Current.CancellationToken);
            return result.Tools.Select(t => t.Name).ToList();
        }
    }
}
