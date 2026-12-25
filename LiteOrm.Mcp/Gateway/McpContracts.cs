using System.Text.Json;
using LiteOrm.Common;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 网关契约。
    /// <para>
    /// 该接口同时承担两种角色：
    /// 1. 进程内：由 <c>LiteOrm.Remote.Server</c> 中的 <c>LiteOrmMcpService</c> 直接实现，MCP 工具/CLI 直接调用；
    /// 2. 远程：服务端注册到 DI 后，可由 <c>LiteOrm.Remote.Server</c> 通过现有远程调用协议
    ///    （<c>RemoteInvocationRequest</c>）分发；客户端可参考 <c>LiteOrm.Cli</c> 中的
    ///    <c>RemoteLiteOrmMcpGateway</c>，经 <c>LiteOrm.Remote</c> 的 <c>IRemoteServiceTransport</c> 调用。
    /// </para>
    /// <para>
    /// 方法名不使用重载，保证远程分发器按简单方法名即可唯一定位。
    /// </para>
    /// </summary>
    [Service(Name = nameof(ILiteOrmMcpGateway))]
    [ServicePermission(false)]
    public interface ILiteOrmMcpGateway
    {
        /// <summary>列出可用的实体（表/视图）元数据摘要。</summary>
        Task<EntityListResponse> ListEntitiesAsync(EntityListRequest request, CancellationToken cancellationToken = default);

        /// <summary>描述单个实体的完整表结构（列、主键、自增、时间戳、可写列、关联表）。</summary>
        Task<EntitySchemaResponse> DescribeEntityAsync(EntitySchemaRequest request, CancellationToken cancellationToken = default);

        /// <summary>查询单个实体的正向与反向表关联关系。</summary>
        Task<EntityRelationsResponse> DescribeEntityRelationsAsync(EntityRelationsRequest request, CancellationToken cancellationToken = default);

        /// <summary>列出带 <see cref="ServiceAttribute"/> 的服务接口摘要。</summary>
        Task<ServiceListResponse> ListServicesAsync(ServiceListRequest request, CancellationToken cancellationToken = default);

        /// <summary>描述单个服务接口的方法与参数元数据。</summary>
        Task<ServiceSchemaResponse> DescribeServiceAsync(ServiceSchemaRequest request, CancellationToken cancellationToken = default);

        /// <summary>调用自定义服务接口的方法（需要 ToolFilter 允许 liteorm_service_invoke）。</summary>
        Task<ServiceInvokeResponse> InvokeServiceAsync(ServiceInvokeRequest request, CancellationToken cancellationToken = default);

        /// <summary>反序列化并校验 Expr JSON。</summary>
        Task<ExprValidateResponse> ValidateExprAsync(ExprValidateRequest request, CancellationToken cancellationToken = default);

        /// <summary>按实体查询数据（支持 LogicExpr 条件、排序、分页、分表参数）。</summary>
        Task<QueryResponse> QueryEntitiesAsync(QueryRequest request, CancellationToken cancellationToken = default);

        /// <summary>按 QueryExpr 执行动态投影查询；未指定 ResultType 时按字典读取。</summary>
        Task<QueryResponse> QueryDynamicEntitiesAsync(DynamicQueryRequest request, CancellationToken cancellationToken = default);

        /// <summary>按实体与条件统计记录数。</summary>
        Task<CountResponse> CountEntitiesAsync(CountRequest request, CancellationToken cancellationToken = default);

        /// <summary>按主键读取单个实体。</summary>
        Task<GetResponse> GetEntityAsync(GetRequest request, CancellationToken cancellationToken = default);

        /// <summary>新增实体（需要启用写操作）。</summary>
        Task<InsertResponse> InsertEntityAsync(InsertRequest request, CancellationToken cancellationToken = default);

        /// <summary>更新实体（需要启用写操作）。</summary>
        Task<UpdateResponse> UpdateEntityAsync(UpdateRequest request, CancellationToken cancellationToken = default);

        /// <summary>按主键或条件删除实体（需要启用写操作）。</summary>
        Task<DeleteResponse> DeleteEntityAsync(DeleteRequest request, CancellationToken cancellationToken = default);

        /// <summary>按 UpdateExpr 批量更新（需要启用写操作）。</summary>
        Task<UpdateWhereResponse> UpdateWhereAsync(UpdateWhereRequest request, CancellationToken cancellationToken = default);
    }

    #region 元数据契约

    /// <summary>实体列表请求。</summary>
    public sealed class EntityListRequest
    {
        /// <summary>按实体名/视图名/全名/表名模糊过滤（不区分大小写）。</summary>
        public string? Keyword { get; set; }

        /// <summary>按数据源名称精确过滤（不区分大小写）。</summary>
        public string? DataSource { get; set; }
    }

    /// <summary>实体列表响应。</summary>
    public sealed class EntityListResponse
    {
        /// <summary>实体摘要列表。</summary>
        public List<EntitySummaryDto> Entities { get; set; } = new();

        /// <summary>元数据读取失败而被跳过的实体。</summary>
        public List<EntitySkipDto> Skipped { get; set; } = new();
    }

    /// <summary>元数据读取失败而被跳过的实体。</summary>
    public sealed class EntitySkipDto
    {
        /// <summary>实体类型名称。</summary>
        public string EntityType { get; set; } = string.Empty;

        /// <summary>跳过原因。</summary>
        public string Reason { get; set; } = string.Empty;
    }

    /// <summary>实体摘要（按基础实体聚合，每个基础实体返回一行）。</summary>
    public sealed class EntitySummaryDto
    {
        /// <summary>基础实体完整类型名。</summary>
        public string FullName { get; set; } = string.Empty;

        /// <summary>基础实体类型短名，作为工具入参 <c>entity</c> 的规范名称（对应写操作）。</summary>
        public string EntityType { get; set; } = string.Empty;

        /// <summary>对应的视图类型短名（查询时优先使用，也可作为 <c>entity</c> 入参）；没有对应视图时为 null。</summary>
        public string? ViewType { get; set; }

        /// <summary>实体描述（来自实体类型上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>实体显示名称（来自实体类型上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>数据库表名。</summary>
        public string? TableName { get; set; }

        /// <summary>数据源名称。</summary>
        public string? DataSource { get; set; }

        /// <summary>列数量。</summary>
        public int ColumnCount { get; set; }

        /// <summary>主键属性名列表。</summary>
        public List<string> PrimaryKeyColumns { get; set; } = new();
    }

    /// <summary>实体结构请求。</summary>
    public sealed class EntitySchemaRequest
    {
        /// <summary>实体名称（短名、全名或类型名）。</summary>
        public string Entity { get; set; } = string.Empty;
    }

    /// <summary>实体结构响应。</summary>
    public sealed class EntitySchemaResponse
    {
        /// <summary>完整类型名（存在对应视图时为视图类型全名）。</summary>
        public string FullName { get; set; } = string.Empty;

        /// <summary>基础实体类型短名（对应写操作及元数据中的实体类型）。</summary>
        public string EntityType { get; set; } = string.Empty;

        /// <summary>对应的视图类型短名（查询时优先使用）；没有对应视图时为 null。</summary>
        public string? ViewType { get; set; }

        /// <summary>实体描述（来自实体类型上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>实体显示名称（来自实体类型上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>数据库表名。</summary>
        public string? TableName { get; set; }

        /// <summary>数据源名称。</summary>
        public string? DataSource { get; set; }

        /// <summary>表结构同步模式。</summary>
        public string SyncTable { get; set; } = string.Empty;

        /// <summary>是否定义了固定筛选（ConstFilter）。</summary>
        public bool HasConstFilter { get; set; }

        /// <summary>列定义列表。</summary>
        public List<ColumnSchemaDto> Columns { get; set; } = new();

        /// <summary>主键属性名列表。</summary>
        public List<string> PrimaryKeyColumns { get; set; } = new();

        /// <summary>自增列属性名。</summary>
        public string? IdentityColumn { get; set; }

        /// <summary>时间戳列属性名。</summary>
        public string? TimestampColumn { get; set; }

        /// <summary>可插入列属性名列表。</summary>
        public List<string> InsertableColumns { get; set; } = new();

        /// <summary>可更新列属性名列表。</summary>
        public List<string> UpdatableColumns { get; set; } = new();

        /// <summary>关联表列表。</summary>
        public List<JoinSchemaDto> Joins { get; set; } = new();

        /// <summary>表级索引列表（对应 <see cref="TableIndexAttribute"/>）。</summary>
        public List<IndexSchemaDto> Indexes { get; set; } = new();
    }

    /// <summary>表级索引结构。</summary>
    public sealed class IndexSchemaDto
    {
        /// <summary>索引名称；为 null 时使用默认命名规则。</summary>
        public string? Name { get; set; }

        /// <summary>索引列名列表（数据库列名，按索引列顺序排列）。</summary>
        public List<string> Columns { get; set; } = new();

        /// <summary>是否唯一索引。</summary>
        public bool IsUnique { get; set; }
    }

    /// <summary>列结构。</summary>
    public sealed class ColumnSchemaDto
    {
        /// <summary>实体属性名。</summary>
        public string PropertyName { get; set; } = string.Empty;

        /// <summary>数据库列名。</summary>
        public string ColumnName { get; set; } = string.Empty;

        /// <summary>CLR 属性类型名。</summary>
        public string PropertyType { get; set; } = string.Empty;

        /// <summary>列描述（来自属性上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>列显示名称（来自属性上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>显式指定的数据库值类型。</summary>
        public string DbType { get; set; } = string.Empty;

        /// <summary>列映射模式。</summary>
        public string Mode { get; set; } = string.Empty;

        /// <summary>是否主键。</summary>
        public bool IsPrimaryKey { get; set; }

        /// <summary>是否自增。</summary>
        public bool IsIdentity { get; set; }

        /// <summary>是否计算列。</summary>
        public bool IsComputed { get; set; }

        /// <summary>是否时间戳列（乐观并发）。</summary>
        public bool IsTimestamp { get; set; }

        /// <summary>是否建索引。</summary>
        public bool IsIndex { get; set; }

        /// <summary>是否唯一约束。</summary>
        public bool IsUnique { get; set; }

        /// <summary>是否允许为空。</summary>
        public bool AllowNull { get; set; }

        /// <summary>列长度。</summary>
        public int Length { get; set; }

        /// <summary>默认值表达式。</summary>
        public string? DefaultValue { get; set; }

        /// <summary>是否定义了计算列表达式。</summary>
        public bool HasExpression { get; set; }

        /// <summary>是否配置了固定筛选值。</summary>
        public bool HasConstantFilter { get; set; }
    }

    /// <summary>关联表结构。</summary>
    public sealed class JoinSchemaDto
    {
        /// <summary>关联别名。</summary>
        public string Alias { get; set; } = string.Empty;

        /// <summary>目标表名。</summary>
        public string? TableName { get; set; }

        /// <summary>目标实体类型名。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>目标实体描述（来自目标实体类型上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>目标实体显示名称（来自目标实体类型上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>连接类型。</summary>
        public string JoinType { get; set; } = string.Empty;
    }

    /// <summary>实体关联关系请求。</summary>
    public sealed class EntityRelationsRequest
    {
        /// <summary>实体名称（短名、全名或类型名）。</summary>
        public string Entity { get; set; } = string.Empty;
    }

    /// <summary>实体关联关系响应：正向与反向关联图。</summary>
    public sealed class EntityRelationsResponse
    {
        /// <summary>基础实体类型短名。</summary>
        public string EntityType { get; set; } = string.Empty;

        /// <summary>对应的视图类型短名（查询时优先使用）；没有对应视图时为 null。</summary>
        public string? ViewType { get; set; }

        /// <summary>当前实体声明的正向关联（来源实体 → 目标实体）。</summary>
        public List<EntityRelationDto> Forward { get; set; } = new();

        /// <summary>指向当前实体的反向关联（引用实体 → 当前实体）。</summary>
        public List<EntityRelationDto> Reverse { get; set; } = new();
    }

    /// <summary>实体关联边。</summary>
    public sealed class EntityRelationDto
    {
        /// <summary>关联来源实体短名。</summary>
        public string SourceEntity { get; set; } = string.Empty;

        /// <summary>关联目标实体短名。</summary>
        public string TargetEntity { get; set; } = string.Empty;

        /// <summary>关联键属性映射（来源属性 → 目标属性）。</summary>
        public List<RelationKeyPairDto> KeyPairs { get; set; } = new();
    }

    /// <summary>关联键属性映射。</summary>
    public sealed class RelationKeyPairDto
    {
        /// <summary>来源实体属性名。</summary>
        public string SourcePropertyName { get; set; } = string.Empty;

        /// <summary>目标实体属性名。</summary>
        public string TargetPropertyName { get; set; } = string.Empty;
    }

    /// <summary>服务列表请求。</summary>
    public sealed class ServiceListRequest
    {
        /// <summary>按名称/全名模糊过滤（不区分大小写）。</summary>
        public string? Keyword { get; set; }
    }

    /// <summary>服务列表响应。</summary>
    public sealed class ServiceListResponse
    {
        /// <summary>服务摘要列表。</summary>
        public List<ServiceSummaryDto> Services { get; set; } = new();
    }

    /// <summary>服务摘要。</summary>
    public sealed class ServiceSummaryDto
    {
        /// <summary>服务名称（与远程调用 ServiceName 一致）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>完整类型名。</summary>
        public string FullName { get; set; } = string.Empty;

        /// <summary>服务描述（来自服务接口上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>服务显示名称（来自服务接口上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>公开方法数量。</summary>
        public int MethodCount { get; set; }

        /// <summary>是否允许匿名访问。</summary>
        public bool AllowAnonymous { get; set; }

        /// <summary>允许访问的角色（逗号分隔）。</summary>
        public string? AllowRoles { get; set; }
    }

    /// <summary>服务结构请求。</summary>
    public sealed class ServiceSchemaRequest
    {
        /// <summary>服务名称（支持 <c>IEntityViewService&lt;User&gt;</c> 形式的泛型服务名）。</summary>
        public string Service { get; set; } = string.Empty;
    }

    /// <summary>服务结构响应。</summary>
    public sealed class ServiceSchemaResponse
    {
        /// <summary>服务名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>完整类型名。</summary>
        public string FullName { get; set; } = string.Empty;

        /// <summary>服务描述（来自服务接口上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>服务显示名称（来自服务接口上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>是否为开放泛型定义。</summary>
        public bool IsGeneric { get; set; }

        /// <summary>是否允许匿名访问。</summary>
        public bool AllowAnonymous { get; set; }

        /// <summary>允许访问的角色（逗号分隔）。</summary>
        public string? AllowRoles { get; set; }

        /// <summary>方法列表。</summary>
        public List<ServiceMethodSchemaDto> Methods { get; set; } = new();
    }

    /// <summary>服务方法结构。</summary>
    public sealed class ServiceMethodSchemaDto
    {
        /// <summary>调用名（<see cref="ServiceMethodAttribute.MethodName"/> 或方法名）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>声明方法名。</summary>
        public string DeclaredName { get; set; } = string.Empty;

        /// <summary>返回类型名。</summary>
        public string ReturnType { get; set; } = string.Empty;

        /// <summary>方法描述（来自方法上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>方法显示名称（来自方法上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>是否异步方法（返回 Task/Task&lt;T&gt;）。</summary>
        public bool IsAsync { get; set; }

        /// <summary>参数列表。</summary>
        public List<ServiceParameterSchemaDto> Parameters { get; set; } = new();
    }

    /// <summary>服务方法参数结构。</summary>
    public sealed class ServiceParameterSchemaDto
    {
        /// <summary>参数名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>参数类型名。</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>参数描述（来自参数上的 <see cref="System.ComponentModel.DescriptionAttribute"/>）。</summary>
        public string? Description { get; set; }

        /// <summary>参数显示名称（来自参数上的 <see cref="System.ComponentModel.DisplayNameAttribute"/>）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>是否带 <see cref="ArgumentOutAttribute"/> 回写标记。</summary>
        public bool HasOutArgument { get; set; }

        /// <summary>是否为取消令牌参数。</summary>
        public bool IsCancellationToken { get; set; }
    }

    /// <summary>服务方法调用请求。</summary>
    public sealed class ServiceInvokeRequest
    {
        /// <summary>服务名称（非泛型短名/全名/<c>[Service].Name</c>，或泛型服务名）。</summary>
        public string Service { get; set; } = string.Empty;

        /// <summary>调用名（<see cref="ServiceMethodAttribute.MethodName"/> 或方法名；泛型方法可写 <c>Method&lt;T&gt;</c>）。</summary>
        public string Method { get; set; } = string.Empty;

        /// <summary>参数 JSON：按参数名传参的对象，或按参数声明顺序传参的数组；为空表示无参数。</summary>
        public JsonElement? Arguments { get; set; }
    }

    /// <summary>服务方法调用响应。</summary>
    public sealed class ServiceInvokeResponse
    {
        /// <summary>方法返回值；返回类型为 void/Task 时为 null。</summary>
        public JsonElement? Result { get; set; }

        /// <summary>带 <see cref="ArgumentOutAttribute"/> 标记参数的输出值列表。</summary>
        public List<ServiceOutArgumentDto>? OutArguments { get; set; }
    }

    /// <summary>服务方法输出参数值。</summary>
    public sealed class ServiceOutArgumentDto
    {
        /// <summary>参数名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>输出值。</summary>
        public JsonElement Value { get; set; }
    }

    #endregion

    #region Expr 契约

    /// <summary>Expr 校验请求。</summary>
    public sealed class ExprValidateRequest
    {
        /// <summary>Expr JSON（简洁模式或正常模式）。</summary>
        public JsonElement Expr { get; set; }

        /// <summary>可选实体验证上下文（保留字段，当前用于校验实体是否存在）。</summary>
        public string? Entity { get; set; }

        /// <summary>校验模式：<c>query</c>（默认，完整查询片段）、<c>minimum</c>（基础逻辑表达式）、<c>any</c>（仅反序列化）。</summary>
        public string? Mode { get; set; }
    }

    /// <summary>Expr 校验响应。</summary>
    public sealed class ExprValidateResponse
    {
        /// <summary>是否通过校验。</summary>
        public bool Valid { get; set; }

        /// <summary>解析出的表达式类型。</summary>
        public string? ExprType { get; set; }

        /// <summary>校验失败或反序列化失败时的错误信息。</summary>
        public string? Error { get; set; }
    }

    #endregion

    #region 数据访问契约

    /// <summary>查询排序项。</summary>
    public sealed class OrderBySpecDto
    {
        /// <summary>属性名。</summary>
        public string Field { get; set; } = string.Empty;

        /// <summary>是否降序。</summary>
        public bool Descending { get; set; }
    }

    /// <summary>常规数据查询请求（执行 SearchAsync，不支持动态投影）。</summary>
    public sealed class QueryRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>过滤条件（强类型逻辑表达式）。</summary>
        public LogicExpr? Filter { get; set; }

        /// <summary>排序项列表。</summary>
        public List<OrderBySpecDto>? OrderBy { get; set; }

        /// <summary>跳过行数。</summary>
        public int? Skip { get; set; }

        /// <summary>返回行数上限；未设置或超过 <see cref="LiteOrmMcpOptions.MaxRows"/> 时取上限。</summary>
        public int? Take { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }

        /// <summary>是否同时统计符合过滤条件的总数。</summary>
        public bool IncludeTotal { get; set; }
    }

    /// <summary>动态投影查询请求（执行 SearchAs 或 SearchAsDict）。</summary>
    public sealed class DynamicQueryRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>完整动态查询表达式（包含来源、过滤、排序、分页与投影列）。</summary>
        public QueryExpr? QueryExpr { get; set; }

        /// <summary>SearchAs 目标类型名称；未指定或空白时按字典读取（SearchAsDict）。</summary>
        public string? ResultType { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }

        /// <summary>是否同时统计符合 QueryExpr 过滤条件的总数。</summary>
        public bool IncludeTotal { get; set; }
    }

    /// <summary>数据查询响应。</summary>
    public sealed class QueryResponse
    {
        /// <summary>当页记录（JSON 数组）。</summary>
        public JsonElement Items { get; set; }

        /// <summary>当页记录数。</summary>
        public int Count { get; set; }

        /// <summary>符合过滤条件的总记录数（仅 <c>IncludeTotal</c> 为 true 时有值）。</summary>
        public int? Total { get; set; }

        /// <summary>跳过的行数。</summary>
        public int Skip { get; set; }

        /// <summary>实际使用的返回行数上限。</summary>
        public int Take { get; set; }
    }

    /// <summary>计数请求。</summary>
    public sealed class CountRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>过滤条件（强类型逻辑表达式）。</summary>
        public LogicExpr? Filter { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>计数响应。</summary>
    public sealed class CountResponse
    {
        /// <summary>记录数。</summary>
        public int Count { get; set; }
    }

    /// <summary>按主键读取请求。</summary>
    public sealed class GetRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>主键值 JSON（单主键可传标量，复合主键传数组）。</summary>
        public JsonElement Key { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>按主键读取响应。</summary>
    public sealed class GetResponse
    {
        /// <summary>是否找到记录。</summary>
        public bool Found { get; set; }

        /// <summary>实体 JSON；未找到时为 null。</summary>
        public JsonElement? Entity { get; set; }
    }

    /// <summary>新增请求。</summary>
    public sealed class InsertRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>实体 JSON。</summary>
        public JsonElement Data { get; set; }

        /// <summary>分表表名参数（Common <c>IEntityServiceAsync.InsertAsync</c> 不接受显式 tableArgs，仅当实体实现 <c>IArged</c> 时按其 <c>TableArgs</c> 分表）。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>新增响应。</summary>
    public sealed class InsertResponse
    {
        /// <summary>是否成功。</summary>
        public bool Success { get; set; }

        /// <summary>写入后的实体 JSON（包含回写的自增主键等）。</summary>
        public JsonElement? Entity { get; set; }
    }

    /// <summary>更新请求。</summary>
    public sealed class UpdateRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>实体 JSON。</summary>
        public JsonElement Data { get; set; }

        /// <summary>分表表名参数（Common <c>IEntityServiceAsync.UpdateAsync</c> 不接受显式 tableArgs，仅当实体实现 <c>IArged</c> 时按其 <c>TableArgs</c> 分表）。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>更新响应。</summary>
    public sealed class UpdateResponse
    {
        /// <summary>是否成功。</summary>
        public bool Success { get; set; }
    }

    /// <summary>删除请求。</summary>
    public sealed class DeleteRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>主键值 JSON（与 <see cref="Filter"/> 二选一）。</summary>
        public JsonElement? Key { get; set; }

        /// <summary>过滤条件（强类型逻辑表达式；为空时拒绝执行以免误删全表）。</summary>
        public LogicExpr? Filter { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>删除响应。</summary>
    public sealed class DeleteResponse
    {
        /// <summary>操作是否成功。</summary>
        public bool Success { get; set; }

        /// <summary>删除的记录数（按主键删除时为 1 或 0）。</summary>
        public int Affected { get; set; }
    }

    /// <summary>按 UpdateExpr 批量更新请求。</summary>
    public sealed class UpdateWhereRequest
    {
        /// <summary>实体名称。</summary>
        public string Entity { get; set; } = string.Empty;

        /// <summary>UpdateExpr JSON。</summary>
        public JsonElement UpdateExpr { get; set; }

        /// <summary>分表表名参数。</summary>
        public string[]? TableArgs { get; set; }
    }

    /// <summary>按 UpdateExpr 批量更新响应。</summary>
    public sealed class UpdateWhereResponse
    {
        /// <summary>更新的记录数。</summary>
        public int Affected { get; set; }
    }

    /// <summary>MCP 工具错误载荷。</summary>
    public sealed class McpToolError
    {
        /// <summary>错误码。</summary>
        public string ErrorCode { get; set; } = string.Empty;

        /// <summary>错误消息。</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>修正建议。</summary>
        public string? Hint { get; set; }

        /// <summary>相关字段名。</summary>
        public string? Field { get; set; }
    }

    #endregion
}
