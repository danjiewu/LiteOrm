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
        /// MCP 服务端名称（<c>serverInfo.name</c>）。
        /// </summary>
        public string ServerName { get; set; } = DefaultServerName;

        /// <summary>
        /// MCP 服务端版本（<c>serverInfo.version</c>）。
        /// </summary>
        public string ServerVersion { get; set; } = "8.2.6";

        /// <summary>
        /// 返回给客户端的引导说明（<c>initialize.instructions</c>）。
        /// </summary>
        public string? Instructions { get; set; }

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
        /// 是否启用写操作（insert / update / delete / update-where）。
        /// 默认为 <c>false</c>：只暴露元数据、Expr 校验与只读数据访问工具。
        /// </summary>
        public bool EnableWriteOperations { get; set; }

        /// <summary>
        /// 单次查询允许返回的最大行数（<c>take</c> 上限与默认值）。默认为 200。
        /// </summary>
        public int MaxRows { get; set; } = 200;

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

        internal LiteOrmMcpOptions Clone()
        {
            return new LiteOrmMcpOptions
            {
                ServerName = ServerName,
                ServerVersion = ServerVersion,
                Instructions = Instructions,
                Assemblies = Assemblies,
                EntityTypes = EntityTypes,
                EnableWriteOperations = EnableWriteOperations,
                MaxRows = MaxRows,
                JsonSerializerOptions = JsonSerializerOptions,
            };
        }
    }
}
