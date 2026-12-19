using LiteOrm.Common;
using LiteOrm.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// LiteOrm MCP 服务端宿主扩展：基于标准 Model Context Protocol SDK 提供 Streamable HTTP 与 stdio 服务。
    /// </summary>
    public static class LiteOrmMcpExtensions
    {
        /// <summary>
        /// 注册 LiteOrm MCP 服务扩展（网关、工具/资源适配与标准 SDK 服务端）。
        /// <para>
        /// 进程内宿主用法：
        /// <code>
        /// builder.Services.AddLiteOrm();
        /// builder.Services.AddLiteOrmMcp(options =>
        /// {
        ///     options.Assemblies = new[] { typeof(MyEntity).Assembly };
        ///     options.ToolFilter = name => name != "liteorm_delete";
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
            if (services is null) throw new ArgumentNullException(nameof(services));

            var options = new LiteOrmMcpOptions();
            configure?.Invoke(options);
            ValidateOptions(options);

            services.TryAddSingleton(options);
            services.TryAddSingleton<LiteOrmMcpCatalog>();
            services.TryAddSingleton<LiteOrmMcpService>(sp => new LiteOrmMcpService(
                sp,
                sp.GetRequiredService<LiteOrmMcpOptions>(),
                sp.GetRequiredService<LiteOrmMcpCatalog>()));
            services.TryAddSingleton<ILiteOrmMcpGateway>(sp => sp.GetRequiredService<LiteOrmMcpService>());

            services.AddMcpServer().WithHttpTransport(httpOptions => httpOptions.Stateless = true);
            services.AddOptions<McpServerOptions>()
                .Configure<ILiteOrmMcpGateway, LiteOrmMcpOptions, IServiceProvider>((serverOptions, gateway, mcpOptions, serviceProvider) =>
                    LiteOrmMcpServerBuilder.Apply(serverOptions, gateway, mcpOptions, serviceProvider));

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
        /// builder.Services.AddLiteOrmMcpGateway(opts => opts.ToolFilter = _ => true);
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
        /// 映射 MCP Streamable HTTP 端点（默认路径 <c>/mcp</c>），委托给标准 SDK 的 <c>MapMcp</c>。
        /// </summary>
        /// <param name="endpoints">端点路由构建器。</param>
        /// <param name="path">MCP 端点路径，默认为 <c>/mcp</c>。</param>
        /// <returns>端点路由构建器。</returns>
        public static IEndpointRouteBuilder MapLiteOrmMcp(this IEndpointRouteBuilder endpoints, string path = "/mcp")
        {
            if (endpoints is null) throw new ArgumentNullException(nameof(endpoints));
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("MCP endpoint path is required.", nameof(path));
            if (!path.StartsWith('/'))
                path = "/" + path;

            endpoints.MapMcp(path);
            return endpoints;
        }

        /// <summary>
        /// 通过标准输入输出运行 MCP stdio 服务，使用标准 SDK 的 <see cref="StdioServerTransport"/>。
        /// stdout 仅输出 MCP JSON-RPC 消息，日志写入 stderr。
        /// </summary>
        /// <param name="serviceProvider">服务提供者。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public static async Task RunStdioAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
        {
            if (serviceProvider is null) throw new ArgumentNullException(nameof(serviceProvider));

            var gateway = serviceProvider.GetRequiredService<ILiteOrmMcpGateway>();
            var options = serviceProvider.GetRequiredService<LiteOrmMcpOptions>();
            var serverOptions = new McpServerOptions();
            LiteOrmMcpServerBuilder.Apply(serverOptions, gateway, options, serviceProvider);

            var loggerFactory = serviceProvider.GetService<ILoggerFactory>();
            var transport = new StdioServerTransport(serverOptions, loggerFactory);
            var server = McpServer.Create(transport, serverOptions, loggerFactory, serviceProvider);
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
        }

        private static void ValidateOptions(LiteOrmMcpOptions options)
        {
            if (options.MaxRows <= 0)
                throw new ArgumentOutOfRangeException(nameof(LiteOrmMcpOptions.MaxRows), options.MaxRows, "MaxRows must be a positive integer.");
            if (options.MaxSelectItems <= 0)
                throw new ArgumentOutOfRangeException(nameof(LiteOrmMcpOptions.MaxSelectItems), options.MaxSelectItems, "MaxSelectItems must be a positive integer.");
            if (options.MaxOutputCharacters <= 0)
                throw new ArgumentOutOfRangeException(nameof(LiteOrmMcpOptions.MaxOutputCharacters), options.MaxOutputCharacters, "MaxOutputCharacters must be a positive integer.");
        }
    }
}
