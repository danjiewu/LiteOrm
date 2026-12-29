using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 服务扩展选项。
    /// </summary>
    public sealed class LiteOrmMcpOptions
    {
        /// <summary>
        /// 默认 MCP 服务名称。
        /// </summary>
        public const string DefaultServerName = "liteorm-mcp";

        /// <summary>
        /// 默认返回给客户端的引导说明。
        /// </summary>
        public const string DefaultInstructions =
            "LiteOrm MCP server. Use liteorm_list_entities and liteorm_describe_entity to discover schemas, "
            + "call liteorm_list_skills and liteorm_get_skill (or read liteorm://skills) for usage guides, "
            + "read liteorm://expr-format for Expr JSON syntax, and use liteorm_validate_expr before querying. "
            + "Write operations and custom service invocation are disabled unless allowed by the host ToolFilter.";

        /// <summary>
        /// 默认不允许通过筛选的内置写/服务调用工具名。
        /// </summary>
        private static readonly HashSet<string> DeniedByDefaultTools = new(StringComparer.Ordinal)
        {
            "liteorm_insert",
            "liteorm_update",
            "liteorm_delete",
            "liteorm_update_where",
            "liteorm_service_invoke",
        };

        /// <summary>
        /// MCP 服务端名称（<c>serverInfo.name</c>）。
        /// </summary>
        public string ServerName { get; set; } = DefaultServerName;

        /// <summary>
        /// MCP 服务端版本（<c>serverInfo.version</c>），默认取当前程序集版本。
        /// </summary>
        public string ServerVersion { get; set; } = GetAssemblyVersion();

        private static string GetAssemblyVersion()
        {
            var version = typeof(LiteOrmMcpOptions).Assembly.GetName().Version;
            if (version is null) return "0.0.0";
            return version.Build >= 0
                ? $"{version.Major}.{version.Minor}.{version.Build}"
                : $"{version.Major}.{version.Minor}";
        }

        /// <summary>
        /// 返回给客户端的引导说明（<c>initialize.instructions</c>）。默认提供精简引导，显式设为 <c>null</c> 可关闭。
        /// </summary>
        public string? Instructions { get; set; } = DefaultInstructions;

        /// <summary>
        /// 用于扫描实体（<see cref="TableAttribute"/>）与服务（<see cref="ServiceAttribute"/>）接口的程序集列表。
        /// 未设置时扫描所有引用程序集。
        /// </summary>
        public Assembly[]? Assemblies { get; set; }

        /// <summary>
        /// 额外显式加入目录的实体类型（不会影响程序集扫描结果）。
        /// </summary>
        public Type[]? EntityTypes { get; set; }

        /// <summary>
        /// 实体筛选委托：返回 <c>true</c> 的实体才会进入 MCP 目录、元数据与数据访问。为 <c>null</c> 时不筛选。
        /// 同时作用于程序集扫描、<see cref="EntityTypes"/> 与名称解析（含 <see cref="UseGlobalType"/> 全局回退结果）。
        /// </summary>
        public Func<Type, bool>? EntityFilter { get; set; }

        /// <summary>
        /// 服务接口筛选委托：返回 <c>true</c> 的服务接口才会进入 MCP 目录并可按名称解析。为 <c>null</c> 时不筛选。
        /// 泛型服务接口以泛型类型定义传入筛选委托；同时约束 <see cref="UseGlobalType"/> 全局回退结果。
        /// </summary>
        public Func<Type, bool>? ServiceFilter { get; set; }

        /// <summary>
        /// 服务方法筛选委托：返回 <c>true</c> 的方法才会被枚举为 MCP 服务方法。为 <c>null</c> 时不筛选。
        /// 在 <c>[ServiceMethod(IsService = false)]</c> 排除规则之后应用。
        /// </summary>
        public Func<MethodInfo, bool>? MethodFilter { get; set; }

        /// <summary>
        /// 工具筛选委托：按工具名决定是否暴露与允许调用，筛选逻辑由调用方控制。
        /// 为 <c>null</c> 时采用默认只读策略：放行内置只读工具与自定义工具，拒绝内置写工具和 <c>liteorm_service_invoke</c>。
        /// 工具列表暴露与所有网关方法（含读、写与服务调用）的调用守卫共用该判断。
        /// </summary>
        public Func<string, bool>? ToolFilter { get; set; }

        /// <summary>
        /// 是否允许目录名称解析在未命中目录时回退到全局类型查找（<c>TypeResolverHelper</c> / <c>Type.GetType</c>）。
        /// 默认为 <c>false</c>，此时实体、服务与泛型方法类型参数仅限定在目录内或基础类型白名单内；
        /// 设为 <c>true</c> 可恢复兼容行为，回退结果仍受 <see cref="EntityFilter"/> / <see cref="ServiceFilter"/> 约束。
        /// </summary>
        public bool UseGlobalType { get; set; }

        /// <summary>
        /// 自定义 MCP 工具集合。同名定义覆盖内置工具。
        /// </summary>
        public IList<LiteOrmMcpToolDefinition> Tools { get; } = new List<LiteOrmMcpToolDefinition>();

        /// <summary>
        /// 自定义 MCP 资源集合。同名 URI/模板覆盖内置资源。
        /// </summary>
        public IList<LiteOrmMcpResourceDefinition> Resources { get; } = new List<LiteOrmMcpResourceDefinition>();

        /// <summary>
        /// 自定义 MCP 技能集合。同名定义覆盖内置技能。
        /// </summary>
        public IList<LiteOrmMcpSkillDefinition> Skills { get; } = new List<LiteOrmMcpSkillDefinition>();

        /// <summary>
        /// 自定义 MCP 拦截器集合，按注册顺序拦截工具调用、资源读取与列表请求。
        /// 也可在 DI 中注册 <see cref="ILiteOrmMcpInterceptor"/>，调用时按作用域解析并追加到本集合之后执行。
        /// </summary>
        public IList<ILiteOrmMcpInterceptor> Interceptors { get; } = new List<ILiteOrmMcpInterceptor>();

        /// <summary>
        /// 添加自定义 MCP 工具。
        /// </summary>
        public LiteOrmMcpOptions AddTool(LiteOrmMcpToolDefinition tool)
        {
            Tools.Add(tool ?? throw new ArgumentNullException(nameof(tool)));
            return this;
        }

        /// <summary>
        /// 添加自定义 MCP 资源。
        /// </summary>
        public LiteOrmMcpOptions AddResource(LiteOrmMcpResourceDefinition resource)
        {
            Resources.Add(resource ?? throw new ArgumentNullException(nameof(resource)));
            return this;
        }

        /// <summary>
        /// 添加自定义 MCP 技能。
        /// </summary>
        public LiteOrmMcpOptions AddSkill(LiteOrmMcpSkillDefinition skill)
        {
            Skills.Add(skill ?? throw new ArgumentNullException(nameof(skill)));
            return this;
        }

        /// <summary>
        /// 添加自定义 MCP 拦截器。
        /// </summary>
        public LiteOrmMcpOptions AddInterceptor(ILiteOrmMcpInterceptor interceptor)
        {
            Interceptors.Add(interceptor ?? throw new ArgumentNullException(nameof(interceptor)));
            return this;
        }

        /// <summary>
        /// 判断指定工具是否被允许暴露和调用。
        /// </summary>
        public bool IsToolEnabled(string toolName)
            => ToolFilter is null ? !DeniedByDefaultTools.Contains(toolName) : ToolFilter(toolName);

        /// <summary>
        /// 单次查询允许返回的最大行数（<c>take</c> 上限与默认值）。默认为 200；必须为正整数，注册时校验。
        /// </summary>
        public int MaxRows { get; set; } = 200;

        /// <summary>
        /// 动态投影查询 <c>QueryExpr</c> 允许的最大投影项数量（含集合运算后续 Select 的投影项）。默认为 64；必须为正整数，注册时校验。
        /// </summary>
        public int MaxSelectItems { get; set; } = 64;

        /// <summary>
        /// 所有数据工具（<c>liteorm_query</c> / <c>liteorm_query_dynamic</c> / <c>liteorm_count</c> / <c>liteorm_get</c>）
        /// 与所有资源读取输出序列化后允许的最大字符数；超限返回 <c>output_too_large</c> 错误而不截断。默认为 1,000,000；必须为正整数，注册时校验。
        /// </summary>
        public int MaxOutputCharacters { get; set; } = 1_000_000;

        /// <summary>
        /// 实体与工具结果使用的 JSON 序列化选项。
        /// 默认采用 Web 约定（camelCase 属性名、大小写不敏感读取、宽松字符转义）。
        /// </summary>
        public JsonSerializerOptions JsonSerializerOptions { get; set; } = CreateDefaultJsonOptions();

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Reflection resolver is only combined when JsonSerializer reflection serialization is enabled (non-AOT hosts); AOT hosts use the source-generated LiteOrmMcpJsonContext.")]
        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Reflection resolver is only combined when JsonSerializer reflection serialization is enabled (non-AOT hosts); AOT hosts use the source-generated LiteOrmMcpJsonContext.")]
        internal static JsonSerializerOptions CreateDefaultJsonOptions()
        {
            IJsonTypeInfoResolver resolver = LiteOrmMcpJsonContext.Default;
            if (JsonSerializer.IsReflectionEnabledByDefault)
                resolver = JsonTypeInfoResolver.Combine(resolver, new DefaultJsonTypeInfoResolver());

            return new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = resolver,
            };
        }

        /// <summary>
        /// 校验选项合法性：必填项非空、正数约束（<see cref="MaxRows"/>、<see cref="MaxSelectItems"/>、
        /// <see cref="MaxOutputCharacters"/>）在注册与服务端装配阶段统一校验。
        /// </summary>
        /// <exception cref="ArgumentException">必填字符串为空时抛出。</exception>
        /// <exception cref="ArgumentOutOfRangeException">数值约束不满足时抛出。</exception>
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(ServerName))
                throw new ArgumentException("ServerName is required.", nameof(ServerName));
            if (string.IsNullOrWhiteSpace(ServerVersion))
                throw new ArgumentException("ServerVersion is required.", nameof(ServerVersion));
            if (MaxRows <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxRows), MaxRows, "MaxRows must be a positive integer.");
            if (MaxSelectItems <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxSelectItems), MaxSelectItems, "MaxSelectItems must be a positive integer.");
            if (MaxOutputCharacters <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxOutputCharacters), MaxOutputCharacters, "MaxOutputCharacters must be a positive integer.");
            if (Interceptors.Any(interceptor => interceptor is null))
                throw new ArgumentException("Interceptors cannot contain null entries.", nameof(Interceptors));
        }

        internal LiteOrmMcpOptions Clone()
        {
            var clone = new LiteOrmMcpOptions
            {
                ServerName = ServerName,
                ServerVersion = ServerVersion,
                Instructions = Instructions,
                Assemblies = Assemblies,
                EntityTypes = EntityTypes,
                EntityFilter = EntityFilter,
                ServiceFilter = ServiceFilter,
                MethodFilter = MethodFilter,
                ToolFilter = ToolFilter,
                UseGlobalType = UseGlobalType,
                MaxRows = MaxRows,
                MaxSelectItems = MaxSelectItems,
                MaxOutputCharacters = MaxOutputCharacters,
                JsonSerializerOptions = JsonSerializerOptions,
            };
            foreach (var tool in Tools) clone.Tools.Add(tool);
            foreach (var resource in Resources) clone.Resources.Add(resource);
            foreach (var skill in Skills) clone.Skills.Add(skill);
            foreach (var interceptor in Interceptors) clone.Interceptors.Add(interceptor);
            return clone;
        }
    }
}
