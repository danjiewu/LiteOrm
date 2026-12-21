namespace LiteOrm.Mcp
{
    /// <summary>
    /// MCP 技能定义：客户端可在线获取的操作指南或业务说明。同名定义会覆盖内置技能。
    /// </summary>
    public sealed class LiteOrmMcpSkillDefinition
    {
        /// <summary>技能名称，作为工具参数与资源 URI 的定位标识。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>技能标题。</summary>
        public string? Title { get; init; }

        /// <summary>技能描述。</summary>
        public string? Description { get; init; }

        /// <summary>技能内容；未设置 <see cref="Handler"/> 时返回该内容。</summary>
        public string? Content { get; init; }

        /// <summary>技能内容 MIME 类型，默认为 <c>text/markdown</c>。</summary>
        public string MimeType { get; init; } = "text/markdown";

        /// <summary>可选动态内容处理委托，返回技能文本内容。</summary>
        public Func<LiteOrmMcpSkillContext, CancellationToken, ValueTask<string>>? Handler { get; init; }
    }

    /// <summary>
    /// MCP 技能内容获取上下文。
    /// </summary>
    public sealed class LiteOrmMcpSkillContext
    {
        internal LiteOrmMcpSkillContext(string name, IServiceProvider? services)
        {
            Name = name;
            Services = services;
        }

        /// <summary>技能名称。</summary>
        public string Name { get; }

        /// <summary>当前调用独立 DI 作用域的服务提供者（仅处理器执行期间有效）；非 DI 宿主为 <c>null</c>。</summary>
        public IServiceProvider? Services { get; }
    }

    /// <summary>
    /// MCP 技能摘要。
    /// </summary>
    public sealed class SkillSummaryDto
    {
        /// <summary>技能名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>技能标题。</summary>
        public string? Title { get; set; }

        /// <summary>技能描述。</summary>
        public string? Description { get; set; }

        /// <summary>技能内容 MIME 类型。</summary>
        public string MimeType { get; set; } = "text/markdown";
    }

    /// <summary>
    /// MCP 技能目录响应。
    /// </summary>
    public sealed class SkillListResponse
    {
        /// <summary>可用技能列表。</summary>
        public List<SkillSummaryDto> Skills { get; set; } = new();
    }

    /// <summary>
    /// MCP 技能内容响应。
    /// </summary>
    public sealed class SkillContentResponse
    {
        /// <summary>技能名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>技能标题。</summary>
        public string? Title { get; set; }

        /// <summary>技能描述。</summary>
        public string? Description { get; set; }

        /// <summary>技能内容 MIME 类型。</summary>
        public string MimeType { get; set; } = "text/markdown";

        /// <summary>技能文本内容。</summary>
        public string Content { get; set; } = string.Empty;
    }
}
