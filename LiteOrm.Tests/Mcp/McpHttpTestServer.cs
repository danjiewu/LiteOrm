using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiteOrm.Tests.Mcp
{
    /// <summary>
    /// 集成了 LiteOrm.Mcp HTTP 端点与 LiteOrm.Remote.Server 远程调用端点的测试宿主。
    /// </summary>
    internal sealed class McpHttpTestServer : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _dbPath;

        private McpHttpTestServer(WebApplication app, string dbPath, string baseAddress)
        {
            _app = app;
            _dbPath = dbPath;
            BaseAddress = baseAddress;
        }

        public string BaseAddress { get; }

        public static async Task<McpHttpTestServer> StartAsync(bool enableWrite, CancellationToken cancellationToken)
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-mcp-http-{Guid.NewGuid():N}.db");

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(McpTestHost.BuildConfiguration(dbPath));
            builder.Services.AddLiteOrm(options => options.AutoRegisterServices = false);
            builder.Services.AddLiteOrmMcpGateway(options =>
            {
                options.Assemblies = new[] { typeof(McpTestHost).Assembly };
                options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                options.EnableWriteOperations = enableWrite;
                options.MaxRows = 50;
            });
            builder.Services.AddRemoteServer(options =>
            {
                options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
            });

            var app = builder.Build();
            app.MapLiteOrmMcp("/mcp");
            app.MapRemoteInvokeEndpoint();
            await app.StartAsync(cancellationToken).ConfigureAwait(false);

            var baseAddress = app.Urls.First();
            return new McpHttpTestServer(app, dbPath, baseAddress);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _app.StopAsync().ConfigureAwait(false);
            }
            catch
            {
                // 忽略停止异常
            }
            await _app.DisposeAsync().ConfigureAwait(false);

            try
            {
                if (File.Exists(_dbPath)) File.Delete(_dbPath);
            }
            catch
            {
                // 忽略文件清理失败
            }
        }
    }
}
