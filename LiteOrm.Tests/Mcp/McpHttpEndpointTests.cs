using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpHttpEndpointTests
    {
        [Fact]
        public async Task MapLiteOrmMcp_ShouldServeMcpOverStreamableHttp()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct);

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(server.BaseAddress), "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, NullLoggerFactory.Instance);
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

            Assert.Equal("liteorm-mcp", client.ServerInfo?.Name);

            var tools = await client.ListToolsAsync(new ListToolsRequestParams(), ct);
            Assert.Contains(tools.Tools, t => t.Name == "liteorm_list_entities");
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
    }
}
