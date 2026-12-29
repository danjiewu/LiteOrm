using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 拦截器：以中间件方式拦截工具调用、资源读取与列表请求，可用于鉴权、审计、参数改写、结果缓存或裁剪等定制。
    /// 多个拦截器按注册顺序依次执行（<see cref="LiteOrmMcpOptions.Interceptors"/> 在前，DI 注册的拦截器在后）；
    /// 调用 <c>next</c> 继续执行后续拦截器与内置处理，不调用 <c>next</c> 即短路本次请求。
    /// </summary>
    public interface ILiteOrmMcpInterceptor
    {
        /// <summary>拦截 <c>tools/list</c>，可过滤、改写或直接返回工具列表。</summary>
        ValueTask<ListToolsResult> OnListToolsAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListToolsResult>> next) => next();

        /// <summary>拦截 <c>tools/call</c>，可改写参数、短路调用、处理结果或异常。</summary>
        ValueTask<CallToolResult> OnCallToolAsync(LiteOrmMcpToolInterceptorContext context, Func<ValueTask<CallToolResult>> next) => next();

        /// <summary>拦截 <c>resources/list</c>，可过滤、改写或直接返回资源列表。</summary>
        ValueTask<ListResourcesResult> OnListResourcesAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListResourcesResult>> next) => next();

        /// <summary>拦截 <c>resources/templates/list</c>，可过滤、改写或直接返回资源模板列表。</summary>
        ValueTask<ListResourceTemplatesResult> OnListResourceTemplatesAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListResourceTemplatesResult>> next) => next();

        /// <summary>拦截 <c>resources/read</c>，可短路读取或改写结果内容。</summary>
        ValueTask<ReadResourceResult> OnReadResourceAsync(LiteOrmMcpResourceInterceptorContext context, Func<ValueTask<ReadResourceResult>> next) => next();
    }

    /// <summary>
    /// 基于委托的 <see cref="ILiteOrmMcpInterceptor"/> 实现，便于通过对象初始化器快速注册单个或多个回调。
    /// 未设置的回调会直接调用 <c>next</c> 继续执行后续管道。
    /// </summary>
    public sealed class LiteOrmMcpInterceptor : ILiteOrmMcpInterceptor
    {
        /// <summary>拦截 <c>tools/list</c> 的回调。</summary>
        public Func<LiteOrmMcpListInterceptorContext, Func<ValueTask<ListToolsResult>>, ValueTask<ListToolsResult>>? OnListTools { get; init; }

        /// <summary>拦截 <c>tools/call</c> 的回调。</summary>
        public Func<LiteOrmMcpToolInterceptorContext, Func<ValueTask<CallToolResult>>, ValueTask<CallToolResult>>? OnCallTool { get; init; }

        /// <summary>拦截 <c>resources/list</c> 的回调。</summary>
        public Func<LiteOrmMcpListInterceptorContext, Func<ValueTask<ListResourcesResult>>, ValueTask<ListResourcesResult>>? OnListResources { get; init; }

        /// <summary>拦截 <c>resources/templates/list</c> 的回调。</summary>
        public Func<LiteOrmMcpListInterceptorContext, Func<ValueTask<ListResourceTemplatesResult>>, ValueTask<ListResourceTemplatesResult>>? OnListResourceTemplates { get; init; }

        /// <summary>拦截 <c>resources/read</c> 的回调。</summary>
        public Func<LiteOrmMcpResourceInterceptorContext, Func<ValueTask<ReadResourceResult>>, ValueTask<ReadResourceResult>>? OnReadResource { get; init; }

        ValueTask<ListToolsResult> ILiteOrmMcpInterceptor.OnListToolsAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListToolsResult>> next)
            => OnListTools is null ? next() : OnListTools(context, next);

        ValueTask<CallToolResult> ILiteOrmMcpInterceptor.OnCallToolAsync(LiteOrmMcpToolInterceptorContext context, Func<ValueTask<CallToolResult>> next)
            => OnCallTool is null ? next() : OnCallTool(context, next);

        ValueTask<ListResourcesResult> ILiteOrmMcpInterceptor.OnListResourcesAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListResourcesResult>> next)
            => OnListResources is null ? next() : OnListResources(context, next);

        ValueTask<ListResourceTemplatesResult> ILiteOrmMcpInterceptor.OnListResourceTemplatesAsync(LiteOrmMcpListInterceptorContext context, Func<ValueTask<ListResourceTemplatesResult>> next)
            => OnListResourceTemplates is null ? next() : OnListResourceTemplates(context, next);

        ValueTask<ReadResourceResult> ILiteOrmMcpInterceptor.OnReadResourceAsync(LiteOrmMcpResourceInterceptorContext context, Func<ValueTask<ReadResourceResult>> next)
            => OnReadResource is null ? next() : OnReadResource(context, next);
    }

    /// <summary>
    /// MCP 工具调用拦截器上下文。同一拦截器管道内的拦截器与工具处理器共享该上下文中的参数与作用域服务；
    /// 通过 <see cref="LiteOrmMcpArguments.Set"/> / <see cref="LiteOrmMcpArguments.Remove"/> 修改的参数对后续拦截器与工具处理器生效。
    /// </summary>
    public sealed class LiteOrmMcpToolInterceptorContext
    {
        private readonly Dictionary<string, JsonElement> _arguments;

        internal LiteOrmMcpToolInterceptorContext(
            string toolName,
            IDictionary<string, JsonElement>? arguments,
            IServiceProvider? services,
            CancellationToken cancellationToken)
        {
            ToolName = toolName;
            _arguments = arguments is null
                ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                : new Dictionary<string, JsonElement>(arguments, StringComparer.Ordinal);
            Arguments = new LiteOrmMcpArguments(_arguments);
            Services = services;
            CancellationToken = cancellationToken;
        }

        /// <summary>被调用的工具名称。</summary>
        public string ToolName { get; }

        /// <summary>
        /// 工具参数访问器。可在拦截器中通过 <see cref="LiteOrmMcpArguments.Set"/> / <see cref="LiteOrmMcpArguments.Remove"/>
        /// 改写参数，改写结果对后续拦截器与工具处理器可见。
        /// </summary>
        public LiteOrmMcpArguments Arguments { get; }

        /// <summary>当前调用独立 DI 作用域的服务提供者（拦截器与工具处理器共用，仅调用期间有效）；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }

        /// <summary>请求取消令牌。</summary>
        public CancellationToken CancellationToken { get; }

        internal LiteOrmMcpArguments CreateArguments() => new(_arguments);
    }

    /// <summary>
    /// MCP 资源读取拦截器上下文。
    /// </summary>
    public sealed class LiteOrmMcpResourceInterceptorContext
    {
        internal LiteOrmMcpResourceInterceptorContext(
            string uri,
            IReadOnlyDictionary<string, string> variables,
            string mimeType,
            IServiceProvider? services,
            CancellationToken cancellationToken)
        {
            Uri = uri;
            Variables = variables;
            MimeType = mimeType;
            Services = services;
            CancellationToken = cancellationToken;
        }

        /// <summary>请求的完整资源 URI。</summary>
        public string Uri { get; }

        /// <summary>URI 模板匹配出的变量。</summary>
        public IReadOnlyDictionary<string, string> Variables { get; }

        /// <summary>匹配到的资源定义 MIME 类型。</summary>
        public string MimeType { get; }

        /// <summary>当前读取独立 DI 作用域的服务提供者（拦截器与资源处理器共用，仅读取期间有效）；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }

        /// <summary>请求取消令牌。</summary>
        public CancellationToken CancellationToken { get; }
    }

    /// <summary>
    /// MCP 列表请求类型。
    /// </summary>
    public enum LiteOrmMcpListKind
    {
        /// <summary><c>tools/list</c>。</summary>
        Tools,

        /// <summary><c>resources/list</c>。</summary>
        Resources,

        /// <summary><c>resources/templates/list</c>。</summary>
        ResourceTemplates,
    }

    /// <summary>
    /// MCP 列表拦截器上下文。
    /// </summary>
    public sealed class LiteOrmMcpListInterceptorContext
    {
        internal LiteOrmMcpListInterceptorContext(LiteOrmMcpListKind kind, IServiceProvider? services, CancellationToken cancellationToken)
        {
            Kind = kind;
            Services = services;
            CancellationToken = cancellationToken;
        }

        /// <summary>当前列表请求类型。</summary>
        public LiteOrmMcpListKind Kind { get; }

        /// <summary>当前调用独立 DI 作用域的服务提供者；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }

        /// <summary>请求取消令牌。</summary>
        public CancellationToken CancellationToken { get; }
    }

    /// <summary>
    /// 拦截器管道解析与组装辅助。
    /// </summary>
    internal static class LiteOrmMcpInterceptorPipeline
    {
        public static ILiteOrmMcpInterceptor[] Capture(LiteOrmMcpOptions options) => options.Interceptors.ToArray();

        public static List<ILiteOrmMcpInterceptor> Resolve(ILiteOrmMcpInterceptor[] configuredInterceptors, IServiceProvider? services)
        {
            if (services is null)
                return configuredInterceptors.Length == 0 ? new List<ILiteOrmMcpInterceptor>() : new List<ILiteOrmMcpInterceptor>(configuredInterceptors);

            var interceptors = new List<ILiteOrmMcpInterceptor>(configuredInterceptors.Length + 4);
            interceptors.AddRange(configuredInterceptors);
            interceptors.AddRange(services.GetServices<ILiteOrmMcpInterceptor>());
            return interceptors;
        }

        public static Func<ValueTask<TResult>> Build<TContext, TResult>(
            List<ILiteOrmMcpInterceptor> interceptors,
            TContext context,
            Func<ILiteOrmMcpInterceptor, TContext, Func<ValueTask<TResult>>, ValueTask<TResult>> invoker,
            Func<ValueTask<TResult>> terminal)
        {
            var next = terminal;
            for (int i = interceptors.Count - 1; i >= 0; i--)
            {
                var interceptor = interceptors[i];
                var inner = next;
                next = () => invoker(interceptor, context, inner);
            }
            return next;
        }
    }
}
