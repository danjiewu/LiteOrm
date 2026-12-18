using LiteOrm.Mcp;
using LiteOrm.Service;
using System.Text;
using System.Text.Json;

namespace LiteOrm.Cli
{
    /// <summary>
    /// 基于 <see cref="HttpClient"/> 的轻量远程网关客户端（NativeAOT 友好，不依赖 LiteOrm.Remote / Castle DynamicProxy）。
    /// <para>
    /// 将 <see cref="ILiteOrmMcpGateway"/> 的方法调用按远程调用 JSON 协议
    /// （<c>RequestID</c> / <c>ServiceName</c> / <c>Method</c> / <c>Arguments</c>）POST 到注册了
    /// <see cref="ILiteOrmMcpGateway"/> 实现的 <c>LiteOrm.Remote.Server</c> 服务端。
    /// </para>
    /// </summary>
    public sealed class RemoteLiteOrmMcpGateway : ILiteOrmMcpGateway
    {
        private readonly HttpClient _httpClient;
        private readonly string _requestPath;

        /// <summary>
        /// 初始化远程网关客户端。
        /// </summary>
        /// <param name="httpClient">已配置 BaseAddress 的 HttpClient。</param>
        /// <param name="requestPath">相对于 BaseAddress 的远程调用路径，默认为 <c>api/remote/invoke</c>。</param>
        public RemoteLiteOrmMcpGateway(HttpClient httpClient, string requestPath = "api/remote/invoke")
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _requestPath = string.IsNullOrWhiteSpace(requestPath) ? "api/remote/invoke" : requestPath;
        }

        /// <inheritdoc />
        public Task<EntityListResponse> ListEntitiesAsync(EntityListRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<EntityListRequest, EntityListResponse>(nameof(ILiteOrmMcpGateway.ListEntitiesAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<EntitySchemaResponse> DescribeEntityAsync(EntitySchemaRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<EntitySchemaRequest, EntitySchemaResponse>(nameof(ILiteOrmMcpGateway.DescribeEntityAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<EntityRelationsResponse> DescribeEntityRelationsAsync(EntityRelationsRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<EntityRelationsRequest, EntityRelationsResponse>(nameof(ILiteOrmMcpGateway.DescribeEntityRelationsAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<ServiceListResponse> ListServicesAsync(ServiceListRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ServiceListRequest, ServiceListResponse>(nameof(ILiteOrmMcpGateway.ListServicesAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<ServiceSchemaResponse> DescribeServiceAsync(ServiceSchemaRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ServiceSchemaRequest, ServiceSchemaResponse>(nameof(ILiteOrmMcpGateway.DescribeServiceAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<ServiceInvokeResponse> InvokeServiceAsync(ServiceInvokeRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ServiceInvokeRequest, ServiceInvokeResponse>(nameof(ILiteOrmMcpGateway.InvokeServiceAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<ExprValidateResponse> ValidateExprAsync(ExprValidateRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<ExprValidateRequest, ExprValidateResponse>(nameof(ILiteOrmMcpGateway.ValidateExprAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<QueryResponse> QueryEntitiesAsync(QueryRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<QueryRequest, QueryResponse>(nameof(ILiteOrmMcpGateway.QueryEntitiesAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<QueryResponse> QueryDynamicEntitiesAsync(DynamicQueryRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<DynamicQueryRequest, QueryResponse>(nameof(ILiteOrmMcpGateway.QueryDynamicEntitiesAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<CountResponse> CountEntitiesAsync(CountRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<CountRequest, CountResponse>(nameof(ILiteOrmMcpGateway.CountEntitiesAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<GetResponse> GetEntityAsync(GetRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<GetRequest, GetResponse>(nameof(ILiteOrmMcpGateway.GetEntityAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<InsertResponse> InsertEntityAsync(InsertRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<InsertRequest, InsertResponse>(nameof(ILiteOrmMcpGateway.InsertEntityAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<UpdateResponse> UpdateEntityAsync(UpdateRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<UpdateRequest, UpdateResponse>(nameof(ILiteOrmMcpGateway.UpdateEntityAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<DeleteResponse> DeleteEntityAsync(DeleteRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<DeleteRequest, DeleteResponse>(nameof(ILiteOrmMcpGateway.DeleteEntityAsync), request, cancellationToken);

        /// <inheritdoc />
        public Task<UpdateWhereResponse> UpdateWhereAsync(UpdateWhereRequest request, CancellationToken cancellationToken = default)
            => InvokeAsync<UpdateWhereRequest, UpdateWhereResponse>(nameof(ILiteOrmMcpGateway.UpdateWhereAsync), request, cancellationToken);

        private async Task<TResponse> InvokeAsync<TRequest, TResponse>(string methodName, TRequest request, CancellationToken cancellationToken)
        {
            var requestJson = BuildRequestJson(methodName, request);
            using var content = new StringContent(requestJson, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(_requestPath, content, cancellationToken).ConfigureAwait(false);
            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ServiceException(
                    $"Remote service returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}. Body: {responseJson}");
            }

            return ParseResponse<TResponse>(responseJson, methodName);
        }

        private static string BuildRequestJson<TRequest>(string methodName, TRequest request)
        {
            var typeInfo = LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(TRequest))
                ?? throw new InvalidOperationException($"JSON serialization metadata for '{typeof(TRequest)}' is not registered.");
            var argument = JsonSerializer.SerializeToElement(request, typeInfo);

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("RequestID", ShortId.NewId(10));
                writer.WriteString("ServiceName", nameof(ILiteOrmMcpGateway));
                writer.WriteString("Method", methodName);
                writer.WritePropertyName("Arguments");
                writer.WriteStartArray();
                argument.WriteTo(writer);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static TResponse ParseResponse<TResponse>(string json, string methodName)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ServiceException($"Remote gateway call '{methodName}' returned an invalid response.");

            var success = root.TryGetProperty("Success", out var successProperty) && successProperty.ValueKind == JsonValueKind.True;
            if (!success)
            {
                string? message = null;
                if (root.TryGetProperty("Error", out var errorProperty) &&
                    errorProperty.ValueKind == JsonValueKind.Object &&
                    errorProperty.TryGetProperty("Message", out var messageProperty) &&
                    messageProperty.ValueKind == JsonValueKind.String)
                {
                    message = messageProperty.GetString();
                }
                throw new ServiceException(message ?? $"Remote gateway call '{methodName}' failed.");
            }

            if (!root.TryGetProperty("Result", out var resultProperty) ||
                resultProperty.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return default!;
            }

            if (resultProperty.ValueKind == JsonValueKind.Object &&
                resultProperty.TryGetProperty("$value", out var wrappedValue) &&
                resultProperty.TryGetProperty("$type", out _))
            {
                resultProperty = wrappedValue;
            }

            var typeInfo = LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(TResponse))
                ?? throw new InvalidOperationException($"JSON serialization metadata for '{typeof(TResponse)}' is not registered.");
            return (TResponse?)JsonSerializer.Deserialize(resultProperty, typeInfo)!;
        }
    }
}
