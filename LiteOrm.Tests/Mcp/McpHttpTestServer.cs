using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Claims;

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

        public static async Task<McpHttpTestServer> StartAsync(bool enableWrite, CancellationToken cancellationToken, bool enableApiKeyAuth = false)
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
                options.ToolFilter = enableWrite ? static _ => true : null;
                options.MaxRows = 50;
            });
            builder.Services.AddRemoteServer(options =>
            {
                options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
                if (enableApiKeyAuth)
                {
                    options.Authentication.ValidateApiKey = (apiKey, _) =>
                        ValueTask.FromResult(CreateApiKeyPrincipal(apiKey));
                    options.Authentication.ValidateCredentials = (credentials, _) =>
                    {
                        if (credentials.GrantType == AuthGrantType.Password &&
                            credentials.Username == "alice" &&
                            credentials.Password == "demo-password")
                        {
                            return ValueTask.FromResult<ClaimsPrincipal?>(CreatePrincipal("alice", "LiteOrmUser"));
                        }
                        return ValueTask.FromResult<ClaimsPrincipal?>(null);
                    };
                }
            });
            if (!enableApiKeyAuth)
            {
                // 非鉴权测试宿主：Remote 分发器默认 fail-closed，为 CLI 协议测试提供已认证用户上下文
                builder.Services.AddScoped<LiteOrm.Service.IUserContext>(_ => new TestUserContext
                {
                    UserPrincipal = new TestPrincipal(true, "Admin"),
                });
            }

            var app = builder.Build();
            if (enableApiKeyAuth)
            {
                app.UseRemoteAuthentication();
                app.Use(async (context, next) =>
                {
                    if (context.Request.Path.StartsWithSegments("/mcp") ||
                        context.Request.Path.StartsWithSegments("/api/remote/invoke"))
                    {
                        if (!context.User.IsInRole("LiteOrmUser"))
                        {
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            return;
                        }
                    }
                    await next();
                });
                app.MapGet("/test/whoami", (HttpContext context) => Results.Json(new
                {
                    name = context.User.Identity?.Name,
                    roles = context.User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray(),
                }));
            }
            app.MapLiteOrmMcp("/mcp");
            app.MapRemoteInvokeEndpoint();
            await app.StartAsync(cancellationToken).ConfigureAwait(false);

            var baseAddress = app.Urls.First();
            return new McpHttpTestServer(app, dbPath, baseAddress);
        }

        private static ClaimsPrincipal? CreateApiKeyPrincipal(string apiKey)
        {
            return apiKey switch
            {
                "alice-key" => CreatePrincipal("alice", "LiteOrmUser"),
                "reader-key" => CreatePrincipal("reader", "LiteOrmReader"),
                _ => null,
            };
        }

        private static ClaimsPrincipal CreatePrincipal(string name, params string[] roles)
        {
            var claims = new[] { new Claim(ClaimTypes.Name, name) }
                .Concat(roles.Select(role => new Claim(ClaimTypes.Role, role)));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "LiteOrm.Test"));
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
