using LiteOrm.Cli;
using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Net;
using System.Text;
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
                    options.ToolFilter = static _ => true;
                    options.MaxRows = 50;
                });
                services.AddRemoteServer(options =>
                {
                    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                });
                services.AddSingleton<IMcpCustomService>(new McpCustomService());
                services.AddScoped<IUserContext>(_ => new TestUserContext { UserPrincipal = new TestPrincipal(true, "Admin") });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = CreateRemoteGateway(dispatcher);

                // 1. 元数据
                var list = await remote.ListEntitiesAsync(new EntityListRequest { Keyword = SqliteTestUser }, ct);
                var summary = Assert.Single(list.Entities, e => e.EntityType == SqliteTestUser);
                Assert.Equal("SqliteTestUsers", summary.TableName);

                var schema = await remote.DescribeEntityAsync(new EntitySchemaRequest { Entity = SqliteTestUser }, ct);
                Assert.Equal("SqliteTestUsers", schema.TableName);
                Assert.Contains(schema.Columns, c => c.PropertyName == "Id" && c.IsPrimaryKey && c.IsIdentity);

                var invoked = await remote.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = "McpCustomService",
                    Method = "greet",
                    Arguments = JsonDocument.Parse("{\"name\":\"Remote\"}").RootElement.Clone(),
                }, ct);
                Assert.NotNull(invoked.Result);
                Assert.Equal("Hello Remote", invoked.Result!.Value.GetString());

                // 2. Expr 校验
                var validation = await remote.ValidateExprAsync(new ExprValidateRequest
                {
                    Entity = SqliteTestUser,
                    Expr = JsonDocument.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}").RootElement.Clone(),
                }, ct);
                Assert.True(validation.Valid);
                Assert.Equal("LogicBinary", validation.ExprType);

                // 3. 写入与查询（验证 JsonElement 字段跨远程协议传输）
                var insert = await remote.InsertEntityAsync(new InsertRequest
                {
                    Entity = SqliteTestUser,
                    Data = JsonDocument.Parse("{\"name\":\"alice\",\"age\":18,\"createTime\":\"2024-01-02T03:04:05\"}").RootElement.Clone(),
                }, ct);
                Assert.True(insert.Success);
                Assert.NotNull(insert.Entity);
                var id = insert.Entity!.Value.GetProperty("id").GetInt32();
                Assert.True(id > 0);

                var query = await remote.QueryEntitiesAsync(new QueryRequest
                {
                    Entity = SqliteTestUser,
                    Filter = Expr.Prop("Name") == "alice",
                    IncludeTotal = true,
                }, ct);
                Assert.Equal(1, query.Count);
                Assert.Equal(1, query.Total);
                Assert.Equal("alice", query.Items[0].GetProperty("name").GetString());

                var projectionSelect = new SelectExpr(
                    new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), Expr.Prop("Age") >= 18),
                    Expr.Prop("Name").As("UserName"),
                    Expr.Prop("Age").As("UserAge"));
                var projected = await remote.QueryDynamicEntitiesAsync(new DynamicQueryRequest
                {
                    Entity = SqliteTestUser,
                    SelectExpr = projectionSelect,
                    IncludeTotal = true,
                }, ct);
                Assert.Equal(1, projected.Count);
                Assert.Equal(1, projected.Total);
                Assert.Equal("alice", projected.Items[0].GetProperty("UserName").GetString());
                Assert.Equal(18, projected.Items[0].GetProperty("UserAge").GetInt32());

                var get = await remote.GetEntityAsync(new GetRequest { Entity = SqliteTestUser, Key = JsonSerializer.SerializeToElement(id) }, ct);
                Assert.True(get.Found);
                Assert.Equal("alice", get.Entity!.Value.GetProperty("name").GetString());

                var count = await remote.CountEntitiesAsync(new CountRequest { Entity = SqliteTestUser }, ct);
                Assert.Equal(1, count.Count);

                var delete = await remote.DeleteEntityAsync(new DeleteRequest { Entity = SqliteTestUser, Key = JsonSerializer.SerializeToElement(id) }, ct);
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
                services.AddScoped<IUserContext>(_ => new TestUserContext { UserPrincipal = new TestPrincipal(true, "Admin") });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = CreateRemoteGateway(dispatcher);

                var options = new LiteOrmMcpOptions
                {
                    ServerName = "liteorm-remote-test",
                };
                await using var session = await McpInProcessSession.StartAsync(remote, options, provider, clientOptions: null, cancellationToken: ct);
                var client = session.Client;

                // initialize
                Assert.Equal("liteorm-remote-test", client.ServerInfo?.Name);

                // tools/list：默认不暴露写工具
                var tools = await client.ListToolsAsync(new ListToolsRequestParams(), ct);
                var toolNames = tools.Tools.Select(t => t.Name).ToList();
                Assert.Contains("liteorm_list_entities", toolNames);
                Assert.DoesNotContain("liteorm_insert", toolNames);

                // tools/call：实体列表
                var call = await client.CallToolAsync(new CallToolRequestParams
                {
                    Name = "liteorm_list_entities",
                    Arguments = McpTestHost.ToArguments(new JsonObject { ["keyword"] = SqliteTestUser }),
                }, ct);
                var text = call.Content.OfType<TextContentBlock>().First().Text;
                Assert.Contains(SqliteTestUser, text);

                // resources/read：实体结构
                var read = await client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://entities/SqliteTestUser" }, ct);
                var resourceText = Assert.IsType<TextResourceContents>(read.Contents[0]).Text;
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
                services.AddScoped<IUserContext>(_ => new TestUserContext { UserPrincipal = new TestPrincipal(true, "Admin") });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = CreateRemoteGateway(dispatcher);
                var local = provider.GetRequiredService<ILiteOrmMcpGateway>();

                var remoteList = await remote.ListEntitiesAsync(new EntityListRequest(), ct);
                var localList = await local.ListEntitiesAsync(new EntityListRequest(), ct);
                Assert.Equal(
                    localList.Entities.Select(e => e.EntityType),
                    remoteList.Entities.Select(e => e.EntityType));

                var exprRequest = new ExprValidateRequest { Expr = JsonDocument.Parse("{\"#\":\"Name\"}").RootElement.Clone(), Mode = "any" };
                var remoteExpr = await remote.ValidateExprAsync(exprRequest, ct);
                var localExpr = await local.ValidateExprAsync(exprRequest, ct);
                Assert.Equal(localExpr.Valid, remoteExpr.Valid);
                Assert.Equal(localExpr.ExprType, remoteExpr.ExprType);

                var relationsRequest = new EntityRelationsRequest { Entity = "TestUserView" };
                var remoteRelations = await remote.DescribeEntityRelationsAsync(relationsRequest, ct);
                var localRelations = await local.DescribeEntityRelationsAsync(relationsRequest, ct);
                Assert.Equal(localRelations.EntityType, remoteRelations.EntityType);
                Assert.Equal(localRelations.ViewType, remoteRelations.ViewType);
                Assert.Equal(localRelations.Forward.Count, remoteRelations.Forward.Count);
                Assert.Equal(localRelations.Reverse.Count, remoteRelations.Reverse.Count);
                var remoteParent = Assert.Single(remoteRelations.Forward, r =>
                    r.SourceEntity == "TestDepartment" && r.TargetEntity == "TestDepartment");
                Assert.Contains(remoteParent.KeyPairs, p =>
                    p.SourcePropertyName == "ParentId" && p.TargetPropertyName == "Id");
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
        public async Task RemoteGateway_ShouldEnforceToolFilterOnReadMethods()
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
                    options.ToolFilter = name => name == "liteorm_list_entities";
                    options.MaxRows = 50;
                });
                services.AddRemoteServer(options =>
                {
                    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                });
                services.AddScoped<IUserContext>(_ => new TestUserContext { UserPrincipal = new TestPrincipal(true, "Admin") });

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
                var remote = CreateRemoteGateway(dispatcher);

                var list = await remote.ListEntitiesAsync(new EntityListRequest { Keyword = SqliteTestUser }, ct);
                Assert.Contains(list.Entities, e => e.EntityType == SqliteTestUser);

                var ex = await Assert.ThrowsAsync<ServiceException>(() =>
                    remote.QueryEntitiesAsync(new QueryRequest { Entity = SqliteTestUser }, ct));
                Assert.Contains("liteorm_query", ex.Message);
                Assert.Contains("disabled", ex.Message, StringComparison.OrdinalIgnoreCase);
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

        private static RemoteLiteOrmMcpGateway CreateRemoteGateway(RemoteServiceDispatcher dispatcher)
        {
            var httpClient = new HttpClient(new DispatcherHttpMessageHandler(dispatcher))
            {
                BaseAddress = new Uri("http://localhost/"),
            };
            return new RemoteLiteOrmMcpGateway(httpClient);
        }

        /// <summary>
        /// 进程内 HTTP 回环处理器：按真实 HTTP 传输的 JSON 报文路径序列化请求 / 反序列化响应，
        /// 经 <see cref="RemoteServiceDispatcher"/> 分发，用于验证远程协议兼容性。
        /// </summary>
        private sealed class DispatcherHttpMessageHandler : HttpMessageHandler
        {
            private readonly RemoteServiceDispatcher _dispatcher;
            private readonly JsonSerializerOptions _options = new()
            {
                PropertyNameCaseInsensitive = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };

            public DispatcherHttpMessageHandler(RemoteServiceDispatcher dispatcher)
            {
                _dispatcher = dispatcher;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var requestJson = request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var parsed = _dispatcher.ParseRequest(requestJson, _options);
                var response = await _dispatcher.InvokeAsync(parsed, cancellationToken).ConfigureAwait(false);
                var responseJson = JsonSerializer.Serialize(response, _options);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
                };
            }
        }
    }
}
