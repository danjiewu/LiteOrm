using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpHttpEndpointTests
    {
        [Fact]
        public async Task MapLiteOrmMcp_ShouldHandleJsonRpcOverHttp()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct);
            using var client = new HttpClient { BaseAddress = new Uri(server.BaseAddress) };

            // initialize
            using var initResponse = await client.PostAsync("/mcp",
                new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}", Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.OK, initResponse.StatusCode);
            Assert.Contains("application/json", initResponse.Content.Headers.ContentType!.ToString());
            var initNode = JsonNode.Parse(await initResponse.Content.ReadAsStringAsync(ct))!;
            Assert.Equal("2025-06-18", initNode["result"]!["protocolVersion"]!.GetValue<string>());

            // notification -> 202
            using var notificationResponse = await client.PostAsync("/mcp",
                new StringContent("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.Accepted, notificationResponse.StatusCode);

            // tools/call
            using var callResponse = await client.PostAsync("/mcp",
                new StringContent("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"liteorm_list_entities\",\"arguments\":{\"keyword\":\"SqliteTestUser\"}}}", Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.OK, callResponse.StatusCode);
            var callNode = JsonNode.Parse(await callResponse.Content.ReadAsStringAsync(ct))!;
            Assert.Contains("SqliteTestUser", callNode["result"]!["content"]![0]!["text"]!.GetValue<string>());

            // GET -> 405
            using var getResponse = await client.GetAsync("/mcp", ct);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, getResponse.StatusCode);

            // parse error -> 400 + JSON-RPC -32700
            using var badResponse = await client.PostAsync("/mcp", new StringContent("{bad", Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, badResponse.StatusCode);
            var badNode = JsonNode.Parse(await badResponse.Content.ReadAsStringAsync(ct))!;
            Assert.Equal(-32700, badNode["error"]!["code"]!.GetValue<int>());
        }
    }
}
