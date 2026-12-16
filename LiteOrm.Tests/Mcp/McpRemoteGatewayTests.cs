using LiteOrm.Cli;
using LiteOrm.Mcp;
using LiteOrm.Remote;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpRemoteGatewayTests
    {
        private const string SqliteTestUser = "SqliteTestUser";

        [Fact]
        public async Task RemoteGateway_ShouldRoundTripMetadataAndData()
        {
            var ct = TestContext.Current.CancellationToken;
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-remote-{Guid.NewGuid():N}.db");
            try
            {
                var services = new ServiceCollection();
                services.AddSingleton(McpTestHost.BuildConfiguration(dbPath));
                services.AddLiteOrm(options => options.AutoRegisterServices = false);
                services.AddLiteOrmMcpGateway(options =>
                {
                    options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                    options.EnableWriteOperations = true;
                    options.MaxRows = 50;
                });
                services.AddRemoteServer(options =>
                {
                    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = new RemoteLiteOrmMcpGateway(new LoopbackTransport(dispatcher));

                // 1. 元数据
                var list = await remote.ListEntitiesAsync(new EntityListRequest { Keyword = SqliteTestUser }, ct);
                var summary = Assert.Single(list.Entities, e => e.Name == SqliteTestUser);
                Assert.Equal("SqliteTestUsers", summary.TableName);

                var schema = await remote.DescribeEntityAsync(new EntitySchemaRequest { Entity = SqliteTestUser }, ct);
                Assert.Equal("SqliteTestUsers", schema.TableName);
                Assert.Contains(schema.Columns, c => c.PropertyName == "Id" && c.IsPrimaryKey && c.IsIdentity);

                // 2. Expr 校验
                var validation = await remote.ValidateExprAsync(new ExprValidateRequest
                {
                    Entity = SqliteTestUser,
                    ExprJson = "{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}",
                }, ct);
                Assert.True(validation.Valid);
                Assert.Equal("LogicBinary", validation.ExprType);

                // 3. 写入与查询（验证 JsonElement 字段跨远程协议传输）
                var insert = await remote.InsertEntityAsync(new InsertRequest
                {
                    Entity = SqliteTestUser,
                    DataJson = "{\"name\":\"alice\",\"age\":18,\"createTime\":\"2024-01-02T03:04:05\"}",
                }, ct);
                Assert.True(insert.Success);
                Assert.NotNull(insert.Entity);
                var id = insert.Entity!.Value.GetProperty("id").GetInt32();
                Assert.True(id > 0);

                var query = await remote.QueryEntitiesAsync(new QueryRequest
                {
                    Entity = SqliteTestUser,
                    IncludeTotal = true,
                }, ct);
                Assert.Equal(1, query.Count);
                Assert.Equal(1, query.Total);
                Assert.Equal("alice", query.Items[0].GetProperty("name").GetString());

                var get = await remote.GetEntityAsync(new GetRequest { Entity = SqliteTestUser, KeyJson = id.ToString() }, ct);
                Assert.True(get.Found);
                Assert.Equal("alice", get.Entity!.Value.GetProperty("name").GetString());

                var count = await remote.CountEntitiesAsync(new CountRequest { Entity = SqliteTestUser }, ct);
                Assert.Equal(1, count.Count);

                var delete = await remote.DeleteEntityAsync(new DeleteRequest { Entity = SqliteTestUser, KeyJson = id.ToString() }, ct);
                Assert.True(delete.Success);
                Assert.Equal(1, delete.Affected);

                // 4. 错误传播
                var ex = await Assert.ThrowsAsync<ServiceException>(() =>
                    remote.DescribeEntityAsync(new EntitySchemaRequest { Entity = "NoSuchEntity" }, ct));
                Assert.Contains("NoSuchEntity", ex.Message);
            }
            finally
            {
                try
                {
                    if (File.Exists(dbPath)) File.Delete(dbPath);
                }
                catch
                {
                    // 忽略文件清理失败
                }
            }
        }

        [Fact]
        public async Task McpServer_WithRemoteGateway_ShouldServeToolsAndResources()
        {
            var ct = TestContext.Current.CancellationToken;
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-remote-{Guid.NewGuid():N}.db");
            try
            {
                var services = new ServiceCollection();
                services.AddSingleton(McpTestHost.BuildConfiguration(dbPath));
                services.AddLiteOrm(options => options.AutoRegisterServices = false);
                services.AddLiteOrmMcpGateway(options =>
                {
                    options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                    options.MaxRows = 50;
                });
                services.AddRemoteServer(options =>
                {
                    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = new RemoteLiteOrmMcpGateway(new LoopbackTransport(dispatcher));

                var server = new McpServer(new LiteOrmMcpOptions
                {
                    ServerName = "liteorm-remote-test",
                    EnableWriteOperations = false,
                }, remote);

                // initialize
                var init = await CallAsync(server, "initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" }, ct);
                Assert.Equal("liteorm-remote-test", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());

                // tools/list：默认不暴露写工具
                var tools = await CallAsync(server, "tools/list", null, ct);
                var toolNames = tools["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
                Assert.Contains("liteorm_list_entities", toolNames);
                Assert.DoesNotContain("liteorm_insert", toolNames);

                // tools/call：实体列表
                var call = await CallAsync(server, "tools/call", new JsonObject
                {
                    ["name"] = "liteorm_list_entities",
                    ["arguments"] = new JsonObject { ["keyword"] = SqliteTestUser },
                }, ct);
                var text = call["result"]!["content"]![0]!["text"]!.GetValue<string>();
                Assert.Contains(SqliteTestUser, text);

                // resources/read：实体结构
                var read = await CallAsync(server, "resources/read", new JsonObject { ["uri"] = "liteorm://entities/SqliteTestUser" }, ct);
                var resourceText = read["result"]!["contents"]![0]!["text"]!.GetValue<string>();
                Assert.Contains("SqliteTestUsers", resourceText);
            }
            finally
            {
                try
                {
                    if (File.Exists(dbPath)) File.Delete(dbPath);
                }
                catch
                {
                    // 忽略文件清理失败
                }
            }
        }

        [Fact]
        public async Task RemoteGateway_ResponseDto_ShouldMatchInProcessGateway()
        {
            var ct = TestContext.Current.CancellationToken;
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-remote-{Guid.NewGuid():N}.db");
            try
            {
                var services = new ServiceCollection();
                services.AddSingleton(McpTestHost.BuildConfiguration(dbPath));
                services.AddLiteOrm(options => options.AutoRegisterServices = false);
                services.AddLiteOrmMcpGateway(options =>
                {
                    options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                });
                services.AddRemoteServer(options =>
                {
                    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = new RemoteLiteOrmMcpGateway(new LoopbackTransport(dispatcher));
                var local = provider.GetRequiredService<ILiteOrmMcpGateway>();

                var remoteList = await remote.ListEntitiesAsync(new EntityListRequest(), ct);
                var localList = await local.ListEntitiesAsync(new EntityListRequest(), ct);
                Assert.Equal(
                    localList.Entities.Select(e => e.Name),
                    remoteList.Entities.Select(e => e.Name));

                var exprRequest = new ExprValidateRequest { ExprJson = "{\"#\":\"Name\"}", Mode = "any" };
                var remoteExpr = await remote.ValidateExprAsync(exprRequest, ct);
                var localExpr = await local.ValidateExprAsync(exprRequest, ct);
                Assert.Equal(localExpr.Valid, remoteExpr.Valid);
                Assert.Equal(localExpr.ExprType, remoteExpr.ExprType);
            }
            finally
            {
                try
                {
                    if (File.Exists(dbPath)) File.Delete(dbPath);
                }
                catch
                {
                    // 忽略文件清理失败
                }
            }
        }

        private static async Task<JsonNode> CallAsync(McpServer server, string method, JsonNode? parameters, CancellationToken cancellationToken)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = method,
            };
            if (parameters is not null) message["params"] = parameters;
            using var document = JsonDocument.Parse(message.ToJsonString());
            var response = await server.HandleAsync(document.RootElement, cancellationToken);
            Assert.NotNull(response);
            Assert.Null(response!["error"]);
            return response;
        }

        /// <summary>
        /// 进程内回环传输：按真实 HTTP 传输的 JSON 报文路径序列化请求 / 反序列化响应，
        /// 经 <see cref="RemoteServiceDispatcher"/> 分发，用于验证远程协议兼容性。
        /// </summary>
        private sealed class LoopbackTransport : IRemoteServiceTransport
        {
            private readonly RemoteServiceDispatcher _dispatcher;
            private readonly JsonSerializerOptions _options = new()
            {
                PropertyNameCaseInsensitive = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };

            public LoopbackTransport(RemoteServiceDispatcher dispatcher)
            {
                _dispatcher = dispatcher;
            }

            public async Task<RemoteInvocationResponse> InvokeAsync(RemoteInvocationRequest request, CancellationToken cancellationToken = default)
            {
                var requestJson = JsonSerializer.Serialize(request, _options);
                var parsed = _dispatcher.ParseRequest(requestJson, _options);
                var response = await _dispatcher.InvokeAsync(parsed, cancellationToken).ConfigureAwait(false);
                var responseJson = JsonSerializer.Serialize(response, _options);
                return JsonSerializer.Deserialize<RemoteInvocationResponse>(responseJson, _options)!;
            }
        }
    }
}
