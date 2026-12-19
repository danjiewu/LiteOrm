using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using LiteOrm.Tests.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    /// <summary>
    /// 基于标准 MCP SDK 的进程内会话：通过 StreamServerTransport / StreamClientTransport 连接服务端与客户端。
    /// </summary>
    internal sealed class McpInProcessSession : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts;
        private readonly Pipe _clientToServer;
        private readonly Pipe _serverToClient;
        private readonly Task _serverTask;
        private readonly McpClient _client;

        private McpInProcessSession(McpClient client, Task serverTask, CancellationTokenSource cts, Pipe clientToServer, Pipe serverToClient)
        {
            _client = client;
            _serverTask = serverTask;
            _cts = cts;
            _clientToServer = clientToServer;
            _serverToClient = serverToClient;
        }

        public McpClient Client => _client;

        public static async Task<McpInProcessSession> StartAsync(
            ILiteOrmMcpGateway gateway,
            LiteOrmMcpOptions options,
            IServiceProvider? services = null,
            McpClientOptions? clientOptions = null,
            CancellationToken cancellationToken = default)
        {
            var serverOptions = new McpServerOptions();
            LiteOrmMcpServerBuilder.Apply(serverOptions, gateway, options, services);

            var clientToServer = new Pipe();
            var serverToClient = new Pipe();

            var serverTransport = new StreamServerTransport(
                clientToServer.Reader.AsStream(),
                serverToClient.Writer.AsStream(),
                "liteorm-mcp-test-server",
                NullLoggerFactory.Instance);
            var server = McpServer.Create(serverTransport, serverOptions, NullLoggerFactory.Instance, services);
            var cts = new CancellationTokenSource();
            var serverTask = server.RunAsync(cts.Token);

            // StreamClientTransport 顺序为（写入服务端的流, 从服务端读取的流）
            var clientTransport = new StreamClientTransport(
                clientToServer.Writer.AsStream(),
                serverToClient.Reader.AsStream(),
                NullLoggerFactory.Instance);
            var client = await McpClient.CreateAsync(clientTransport, clientOptions, NullLoggerFactory.Instance, cancellationToken)
                .ConfigureAwait(false);

            return new McpInProcessSession(client, serverTask, cts, clientToServer, serverToClient);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // 忽略客户端关闭异常
            }

            _cts.Cancel();
            try
            {
                await _serverTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch
            {
                // 忽略服务端停止异常（包括取消）
            }

            try { await _clientToServer.Writer.CompleteAsync().ConfigureAwait(false); } catch { }
            try { await _serverToClient.Writer.CompleteAsync().ConfigureAwait(false); } catch { }
            _cts.Dispose();
        }
    }

    /// <summary>
    /// MCP 测试宿主：隔离的临时 SQLite 数据库 + AddLiteOrm + AddLiteOrmMcp + SDK 客户端。
    /// </summary>
    internal sealed class McpTestHost : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly McpInProcessSession _session;
        private readonly string _dbPath;

        private McpTestHost(ServiceProvider provider, McpInProcessSession session, string dbPath)
        {
            _provider = provider;
            _session = session;
            _dbPath = dbPath;
        }

        public static async Task<McpTestHost> CreateAsync(
            bool enableWrite = true,
            Action<LiteOrmMcpOptions>? configure = null,
            McpClientOptions? clientOptions = null,
            CancellationToken cancellationToken = default,
            Action<IServiceCollection>? configureServices = null)
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-{Guid.NewGuid():N}.db");

            var services = new ServiceCollection();
            services.AddSingleton(BuildConfiguration(dbPath));
            services.AddLiteOrm(options => options.AutoRegisterServices = false);
            services.AddLiteOrmMcp(options =>
            {
                options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                options.EntityTypes = new[] { typeof(SqliteTestUser) };
                options.ToolFilter = enableWrite ? static _ => true : null;
                options.MaxRows = 50;
                configure?.Invoke(options);
            });
            configureServices?.Invoke(services);

            var provider = services.BuildServiceProvider();
            var gateway = provider.GetRequiredService<ILiteOrmMcpGateway>();
            var options = provider.GetRequiredService<LiteOrmMcpOptions>();
            var session = await McpInProcessSession.StartAsync(gateway, options, provider, clientOptions, cancellationToken)
                .ConfigureAwait(false);
            return new McpTestHost(provider, session, dbPath);
        }

        public string DbPath => _dbPath;
        public IServiceProvider Provider => _provider;
        public ILiteOrmMcpGateway Gateway => _provider.GetRequiredService<ILiteOrmMcpGateway>();
        public McpClient Client => _session.Client;

        public static IConfiguration BuildConfiguration(string dbPath)
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["LiteOrm:Default"] = "SQLite",
                    ["LiteOrm:DataSources:0:Name"] = "SQLite",
                    ["LiteOrm:DataSources:0:ConnectionString"] = $"Data Source={dbPath}",
                    ["LiteOrm:DataSources:0:Provider"] = "Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite",
                    ["LiteOrm:DataSources:0:SyncTable"] = "true",
                })
                .Build();
        }

        public async Task<CallToolResult> CallToolRawAsync(string tool, JsonObject? arguments = null)
        {
            return await Client.CallToolAsync(new CallToolRequestParams
            {
                Name = tool,
                Arguments = ToArguments(arguments),
            }, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        public async Task<(bool IsError, JsonNode? Structured, string Text)> CallToolAsync(string tool, JsonObject? arguments = null)
        {
            var result = await CallToolRawAsync(tool, arguments).ConfigureAwait(false);
            var isError = result.IsError ?? false;
            var text = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? string.Empty;
            JsonNode? structured = result.StructuredContent is JsonElement element
                ? JsonNode.Parse(element.GetRawText())
                : null;
            return (isError, structured, text);
        }

        public async Task<JsonNode> CallToolSuccessAsync(string tool, JsonObject? arguments = null)
        {
            var (isError, structured, text) = await CallToolAsync(tool, arguments).ConfigureAwait(false);
            Assert.False(isError, $"Tool '{tool}' returned error: {text}");
            return structured ?? JsonNode.Parse(text)!;
        }

        internal static IDictionary<string, JsonElement> ToArguments(JsonObject? arguments)
        {
            var result = new Dictionary<string, JsonElement>();
            if (arguments is null) return result;
            foreach (var (key, value) in arguments)
            {
                result[key] = value is null
                    ? JsonSerializer.SerializeToElement<JsonNode?>(null)
                    : JsonSerializer.SerializeToElement(value);
            }
            return result;
        }

        public async ValueTask DisposeAsync()
        {
            await _session.DisposeAsync().ConfigureAwait(false);
            _provider.Dispose();
            try
            {
                if (File.Exists(_dbPath)) File.Delete(_dbPath);
            }
            catch
            {
                // 连接池可能仍持有文件句柄，忽略清理失败
            }
        }
    }
}
