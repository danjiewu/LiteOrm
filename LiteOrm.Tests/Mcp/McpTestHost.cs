using LiteOrm.Mcp;
using LiteOrm.Tests.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    /// <summary>
    /// MCP 测试宿主：隔离的临时 SQLite 数据库 + AddLiteOrm + AddLiteOrmMcp。
    /// </summary>
    internal sealed class McpTestHost : IDisposable
    {
        public McpTestHost(bool enableWrite = true, Action<LiteOrmMcpOptions>? configure = null)
        {
            DbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-{Guid.NewGuid():N}.db");

            var services = new ServiceCollection();
            services.AddSingleton(BuildConfiguration(DbPath));
            services.AddLiteOrm(options => options.AutoRegisterServices = false);
            services.AddLiteOrmMcp(options =>
            {
                options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                options.EntityTypes = new[] { typeof(SqliteTestUser) };
                options.EnableWriteOperations = enableWrite;
                options.MaxRows = 50;
                configure?.Invoke(options);
            });

            Provider = services.BuildServiceProvider();
            Gateway = Provider.GetRequiredService<ILiteOrmMcpGateway>();
            Server = Provider.GetRequiredService<McpServer>();
        }

        public string DbPath { get; }
        public ServiceProvider Provider { get; }
        public ILiteOrmMcpGateway Gateway { get; }
        public McpServer Server { get; }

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

        public async Task<JsonNode?> RawCallAsync(string method, JsonNode? parameters = null, int? id = 1)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
            };
            if (id is not null) message["id"] = id.Value;
            if (parameters is not null) message["params"] = parameters;

            using var document = JsonDocument.Parse(message.ToJsonString());
            return await Server.HandleAsync(document.RootElement, TestContext.Current.CancellationToken);
        }

        public async Task<JsonNode> CallAsync(string method, JsonNode? parameters = null)
        {
            var response = await RawCallAsync(method, parameters);
            Assert.NotNull(response);
            Assert.Null(response!["error"]);
            return response["result"]!;
        }

        public async Task<(bool IsError, JsonNode? Structured, string Text)> CallToolAsync(string tool, JsonNode? arguments = null)
        {
            var result = await CallAsync("tools/call", new JsonObject
            {
                ["name"] = tool,
                ["arguments"] = arguments ?? new JsonObject(),
            });
            var isError = result["isError"]?.GetValue<bool>() ?? false;
            var text = result["content"]![0]!["text"]!.GetValue<string>();
            return (isError, result["structuredContent"], text);
        }

        public async Task<JsonNode> CallToolSuccessAsync(string tool, JsonNode? arguments = null)
        {
            var (isError, structured, text) = await CallToolAsync(tool, arguments);
            Assert.False(isError, $"Tool '{tool}' returned error: {text}");
            return structured ?? JsonNode.Parse(text)!;
        }

        public void Dispose()
        {
            Provider.Dispose();
            try
            {
                if (File.Exists(DbPath)) File.Delete(DbPath);
            }
            catch
            {
                // 连接池可能仍持有文件句柄，忽略清理失败
            }
        }
    }
}
