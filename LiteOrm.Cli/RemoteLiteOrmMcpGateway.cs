using LiteOrm.Mcp;
using LiteOrm.Remote;
using LiteOrm.Service;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LiteOrm.Cli
{
    /// <summary>
    /// 基于 <see cref="IRemoteServiceTransport"/> 的远程网关客户端。
    /// <para>
    /// 将 <see cref="ILiteOrmMcpGateway"/> 的方法调用封装为 <see cref="RemoteInvocationRequest"/>，
    /// 复用 <c>LiteOrm.Remote</c> 传输层（如 <c>HttpRemoteServiceTransport</c>）发送到
    /// 注册了 <see cref="ILiteOrmMcpGateway"/> 实现的 <c>LiteOrm.Remote.Server</c> 服务端。
    /// </para>
    /// <para>
    /// 该适配器属于客户端（CLI / MCP stdio 桥接）职责，放在 <c>LiteOrm.Cli</c> 中，
    /// 使 <c>LiteOrm.Mcp</c> 服务端扩展不依赖 <c>LiteOrm.Remote</c>；MCP 协议层由标准 SDK 提供。
    /// </para>
    /// </summary>
    public sealed class RemoteLiteOrmMcpGateway : ILiteOrmMcpGateway
    {
        private readonly IRemoteServiceTransport _transport;
        private readonly JsonSerializerOptions _jsonOptions;

        /// <summary>
        /// 初始化远程网关客户端。
        /// </summary>
        /// <param name="transport">远程调用传输层（来自 <c>AddLiteOrmRemote</c> 的 <see cref="IRemoteServiceTransport"/>）。</param>
        /// <param name="jsonOptions">响应 DTO 反序列化选项；默认为 camelCase + 大小写不敏感。</param>
        public RemoteLiteOrmMcpGateway(IRemoteServiceTransport transport, JsonSerializerOptions? jsonOptions = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _jsonOptions = jsonOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
        }

        /// <inheritdoc />
        public Task<EntityListResponse> ListEntitiesAsync(EntityListRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<EntityListResponse>(nameof(ListEntitiesAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<EntitySchemaResponse> DescribeEntityAsync(EntitySchemaRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<EntitySchemaResponse>(nameof(DescribeEntityAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<ServiceListResponse> ListServicesAsync(ServiceListRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ServiceListResponse>(nameof(ListServicesAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<ServiceSchemaResponse> DescribeServiceAsync(ServiceSchemaRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ServiceSchemaResponse>(nameof(DescribeServiceAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<ExprValidateResponse> ValidateExprAsync(ExprValidateRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ExprValidateResponse>(nameof(ValidateExprAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<QueryResponse> QueryEntitiesAsync(QueryRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<QueryResponse>(nameof(QueryEntitiesAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<CountResponse> CountEntitiesAsync(CountRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<CountResponse>(nameof(CountEntitiesAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<GetResponse> GetEntityAsync(GetRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<GetResponse>(nameof(GetEntityAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<InsertResponse> InsertEntityAsync(InsertRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<InsertResponse>(nameof(InsertEntityAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<UpdateResponse> UpdateEntityAsync(UpdateRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<UpdateResponse>(nameof(UpdateEntityAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<DeleteResponse> DeleteEntityAsync(DeleteRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<DeleteResponse>(nameof(DeleteEntityAsync), new object?[] { request }, cancellationToken);

        /// <inheritdoc />
        public Task<UpdateWhereResponse> UpdateWhereAsync(UpdateWhereRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<UpdateWhereResponse>(nameof(UpdateWhereAsync), new object?[] { request }, cancellationToken);

        private async Task<TResponse> InvokeAsync<TResponse>(string methodName, object?[] arguments, CancellationToken cancellationToken)
        {
            var method = typeof(ILiteOrmMcpGateway).GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new MissingMethodException(nameof(ILiteOrmMcpGateway), methodName);

            var request = new RemoteInvocationRequest
            {
                ServiceName = nameof(ILiteOrmMcpGateway),
                Method = method,
                Arguments = arguments,
            };

            var response = await _transport.InvokeAsync(request, cancellationToken).ConfigureAwait(false);
            if (response is null)
                throw new ServiceException($"Remote gateway call '{methodName}' returned an empty response.");
            if (!response.Success)
                throw new ServiceException(response.Error?.Message ?? $"Remote gateway call '{methodName}' failed.");

            if (response.Result is null)
                return default!;
            if (response.Result is TResponse typed)
                return typed;
            if (response.Result is JsonElement element)
            {
                if (element.ValueKind == JsonValueKind.Null) return default!;
                return JsonSerializer.Deserialize<TResponse>(element.GetRawText(), _jsonOptions)!;
            }

            var raw = JsonSerializer.Serialize(response.Result, response.Result.GetType(), _jsonOptions);
            return JsonSerializer.Deserialize<TResponse>(raw, _jsonOptions)!;
        }
    }
}
