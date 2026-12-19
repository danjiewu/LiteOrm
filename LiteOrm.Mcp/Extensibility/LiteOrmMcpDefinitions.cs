using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// 自定义 MCP 工具定义。同名定义会覆盖内置工具。
    /// </summary>
    public sealed class LiteOrmMcpToolDefinition
    {
        /// <summary>工具名称。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>工具描述。</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>工具输入 JSON Schema。</summary>
        public JsonObject InputSchema { get; init; } = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject(),
        };

        /// <summary>工具处理委托，返回可 JSON 序列化对象、<see cref="JsonNode"/> 或 <see cref="System.Text.Json.JsonElement"/>。</summary>
        public Func<LiteOrmMcpToolContext, CancellationToken, ValueTask<object?>> Handler { get; init; }
            = static (_, _) => ValueTask.FromResult<object?>(null);
    }

    /// <summary>
    /// 自定义 MCP 资源定义；<see cref="Uri"/> 支持 <c>{name}</c> 形式的路由变量。
    /// </summary>
    public sealed class LiteOrmMcpResourceDefinition
    {
        /// <summary>资源 URI 或 URI 模板。</summary>
        public string Uri { get; init; } = string.Empty;

        /// <summary>资源名称。</summary>
        public string? Name { get; init; }

        /// <summary>资源标题。</summary>
        public string? Title { get; init; }

        /// <summary>资源描述。</summary>
        public string? Description { get; init; }

        /// <summary>资源 MIME 类型。</summary>
        public string MimeType { get; init; } = "application/json";

        /// <summary>资源读取处理委托，返回文本或可 JSON 序列化对象。</summary>
        public Func<LiteOrmMcpResourceContext, CancellationToken, ValueTask<object?>> Handler { get; init; }
            = static (_, _) => ValueTask.FromResult<object?>(null);

        internal bool IsTemplate => Uri.Contains('{', StringComparison.Ordinal);
    }

    /// <summary>
    /// MCP 工具调用上下文。
    /// </summary>
    public sealed class LiteOrmMcpToolContext
    {
        internal LiteOrmMcpToolContext(LiteOrmMcpArguments arguments, IServiceProvider? services, CancellationToken cancellationToken)
        {
            Arguments = arguments;
            Services = services;
            CancellationToken = cancellationToken;
        }

        /// <summary>工具参数访问器。</summary>
        public LiteOrmMcpArguments Arguments { get; }

        /// <summary>当前调用独立 DI 作用域的服务提供者（仅处理器执行期间有效）；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }

        /// <summary>请求取消令牌。</summary>
        public CancellationToken CancellationToken { get; }
    }

    /// <summary>
    /// MCP 资源读取上下文。
    /// </summary>
    public sealed class LiteOrmMcpResourceContext
    {
        internal LiteOrmMcpResourceContext(string uri, IReadOnlyDictionary<string, string> variables, IServiceProvider? services)
        {
            Uri = uri;
            Variables = variables;
            Services = services;
        }

        /// <summary>请求的完整资源 URI。</summary>
        public string Uri { get; }

        /// <summary>URI 模板匹配出的变量。</summary>
        public IReadOnlyDictionary<string, string> Variables { get; }

        /// <summary>当前读取独立 DI 作用域的服务提供者（仅处理器执行期间有效）；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }
    }
}
