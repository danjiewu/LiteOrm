using LiteOrm.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 服务扩展的 DI 注册与宿主挂载方法。
    /// </summary>
    public static class LiteOrmMcpExtensions
    {
        /// <summary>
        /// 注册 LiteOrm MCP 服务扩展（工具内核、网关与 <see cref="McpServer"/>）。
        /// <para>
        /// 进程内宿主用法：
        /// <code>
        /// builder.Services.AddLiteOrm();
        /// builder.Services.AddLiteOrmMcp(options =>
        /// {
        ///     options.Assemblies = new[] { typeof(MyEntity).Assembly };
        ///     options.EnableWriteOperations = false;
        /// });
        /// var app = builder.Build();
        /// app.MapLiteOrmMcp("/mcp"); // Streamable HTTP
        /// </code>
        /// </para>
        /// </summary>
        /// <param name="services">服务集合。</param>
        /// <param name="configure">选项配置回调。</param>
        /// <returns>服务集合。</returns>
        public static IServiceCollection AddLiteOrmMcp(this IServiceCollection services, Action<LiteOrmMcpOptions>? configure = null)
        {
            var options = new LiteOrmMcpOptions();
            configure?.Invoke(options);

            services.TryAddSingleton(options);
            services.TryAddSingleton<LiteOrmMcpCatalog>();
            services.TryAddSingleton<LiteOrmMcpService>(sp => new LiteOrmMcpService(
                sp,
                sp.GetRequiredService<LiteOrmMcpOptions>(),
                sp.GetRequiredService<LiteOrmMcpCatalog>()));
            services.TryAddSingleton<ILiteOrmMcpGateway>(sp => sp.GetRequiredService<LiteOrmMcpService>());
            services.TryAddSingleton(sp => new McpServer(
                sp.GetRequiredService<LiteOrmMcpOptions>(),
                sp.GetRequiredService<ILiteOrmMcpGateway>()));
            return services;
        }

        /// <summary>
        /// 在 <c>LiteOrm.Remote.Server</c> 服务端注册 MCP 网关契约 <see cref="ILiteOrmMcpGateway"/>。
        /// <para>
        /// 注册后，独立部署的 CLI / MCP stdio 进程可通过 <c>LiteOrm.Remote</c> 的远程调用协议
        /// （默认端点 <c>api/remote/invoke</c>）访问该服务端的元数据、Expr/SQL 与数据访问能力。
        /// </para>
        /// <para>
        /// 需与 <c>AddRemoteServer()</c>（可选 <c>MapRemoteInvokeEndpoint()</c>）配合使用：
        /// <code>
        /// builder.Services.AddLiteOrm();
        /// builder.Services.AddRemoteServer();
        /// builder.Services.AddLiteOrmMcpGateway(opts => opts.EnableWriteOperations = true);
        /// </code>
        /// </para>
        /// </summary>
        /// <param name="services">服务集合。</param>
        /// <param name="configure">选项配置回调。</param>
        /// <returns>服务集合。</returns>
        public static IServiceCollection AddLiteOrmMcpGateway(this IServiceCollection services, Action<LiteOrmMcpOptions>? configure = null)
        {
            TypeResolverHelper.Register(nameof(ILiteOrmMcpGateway), typeof(ILiteOrmMcpGateway));
            return services.AddLiteOrmMcp(configure);
        }

        /// <summary>
        /// 映射 MCP Streamable HTTP 端点（默认路径 <c>/mcp</c>）。
        /// <para>
        /// 客户端通过 <c>POST</c> 发送 JSON-RPC 2.0 消息，服务端以 <c>application/json</c> 返回单条响应；
        /// 通知消息返回 <c>202 Accepted</c> 且无响应体。本实现为无状态模式，不提供 <c>GET</c> SSE 流
        /// 与 <c>DELETE</c> 会话终止（返回 <c>405 Method Not Allowed</c>）。
        /// </para>
        /// </summary>
        /// <param name="endpoints">端点路由构建器。</param>
        /// <param name="path">MCP 端点路径，默认为 <c>/mcp</c>。</param>
        /// <returns>端点路由构建器。</returns>
        public static IEndpointRouteBuilder MapLiteOrmMcp(this IEndpointRouteBuilder endpoints, string path = "/mcp")
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("MCP endpoint path is required.", nameof(path));
            if (!path.StartsWith('/'))
                path = "/" + path;

            endpoints.MapPost(path, HandleHttpRequestAsync);
            endpoints.MapMethods(path, new[] { "GET", "DELETE" }, context =>
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                context.Response.Headers.Allow = "POST";
                return Task.CompletedTask;
            });

            return endpoints;
        }

        /// <summary>
        /// 通过标准输入输出运行 MCP stdio 服务（从 DI 解析已注册的 <see cref="McpServer"/>）。
        /// </summary>
        /// <param name="serviceProvider">服务提供者。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public static async Task RunStdioAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
        {
            var server = serviceProvider.GetRequiredService<McpServer>();
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            await McpStdioTransport.RunAsync(server, stdin, stdout, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 使用指定的文本读写器运行 MCP stdio 服务（便于测试与嵌入）。
        /// </summary>
        /// <param name="serviceProvider">服务提供者。</param>
        /// <param name="input">输入读取器。</param>
        /// <param name="output">输出写入器。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public static Task RunStdioAsync(this IServiceProvider serviceProvider, TextReader input, TextWriter output, CancellationToken cancellationToken = default)
        {
            var server = serviceProvider.GetRequiredService<McpServer>();
            return McpStdioTransport.RunAsync(server, input, output, cancellationToken);
        }

        private static async Task HandleHttpRequestAsync(HttpContext context)
        {
            var server = context.RequestServices.GetRequiredService<McpServer>();
            var cancellationToken = context.RequestAborted;
            context.Response.ContentType = "application/json; charset=utf-8";

            string requestBody;
            using (var reader = new StreamReader(context.Request.Body, System.Text.Encoding.UTF8))
            {
                requestBody = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }

            JsonNode? response;
            try
            {
                using var document = JsonDocument.Parse(requestBody);
                response = await server.HandleAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                var error = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = null,
                    ["error"] = new JsonObject
                    {
                        ["code"] = -32700,
                        ["message"] = $"Parse error: {ex.Message}",
                    },
                };
                await context.Response.WriteAsync(error.ToJsonString(), cancellationToken).ConfigureAwait(false);
                return;
            }

            if (response is null)
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            await context.Response.WriteAsync(response.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }
    }
}
