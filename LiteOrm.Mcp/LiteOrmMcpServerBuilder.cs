using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// 不依赖 DI 的 LiteOrm MCP 服务端装配辅助：将 LiteOrm 工具与资源注册到 SDK 的 <see cref="McpServerOptions"/>。
    /// 供 <c>LiteOrm.Remote.Server</c> 宿主与 <c>LiteOrm.Cli</c> stdio 服务共用。
    /// </summary>
    public static class LiteOrmMcpServerBuilder
    {
        /// <summary>
        /// 应用 LiteOrm 服务信息、指令，并注册工具与资源处理器。
        /// </summary>
        /// <param name="serverOptions">SDK MCP 服务端选项。</param>
        /// <param name="gateway">LiteOrm MCP 网关。</param>
        /// <param name="options">LiteOrm MCP 选项。</param>
        /// <param name="services">可选宿主服务提供者，用于自定义工具/资源访问 DI 服务。</param>
        public static void Apply(McpServerOptions serverOptions, ILiteOrmMcpGateway gateway, LiteOrmMcpOptions options, IServiceProvider? services = null)
        {
            if (serverOptions is null) throw new ArgumentNullException(nameof(serverOptions));
            if (gateway is null) throw new ArgumentNullException(nameof(gateway));
            if (options is null) throw new ArgumentNullException(nameof(options));

            ValidateOptions(options);

            serverOptions.ServerInfo = new Implementation
            {
                Name = options.ServerName,
                Version = options.ServerVersion,
            };

            if (options.Instructions is not null)
                serverOptions.ServerInstructions = options.Instructions;

            var tools = new LiteOrmMcpTools(gateway, options, services: services);
            var resources = new LiteOrmMcpResources(gateway, options, services: services);
            serverOptions.Handlers = new McpServerHandlers
            {
                ListToolsHandler = tools.ListToolsAsync,
                CallToolHandler = tools.CallToolAsync,
                ListResourcesHandler = resources.ListResourcesAsync,
                ListResourceTemplatesHandler = resources.ListResourceTemplatesAsync,
                ReadResourceHandler = resources.ReadResourceAsync,
            };
        }

        internal static void ValidateOptions(LiteOrmMcpOptions options)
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
