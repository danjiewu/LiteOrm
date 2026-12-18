using System.Text.Json.Serialization;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 契约 DTO 的源生成 JSON 序列化上下文（NativeAOT / 裁剪友好）。
    /// </summary>
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(EntityListRequest))]
    [JsonSerializable(typeof(EntityListResponse))]
    [JsonSerializable(typeof(EntitySummaryDto))]
    [JsonSerializable(typeof(EntitySchemaRequest))]
    [JsonSerializable(typeof(EntitySchemaResponse))]
    [JsonSerializable(typeof(ColumnSchemaDto))]
    [JsonSerializable(typeof(JoinSchemaDto))]
    [JsonSerializable(typeof(EntityRelationsRequest))]
    [JsonSerializable(typeof(EntityRelationsResponse))]
    [JsonSerializable(typeof(EntityRelationDto))]
    [JsonSerializable(typeof(RelationKeyPairDto))]
    [JsonSerializable(typeof(ServiceListRequest))]
    [JsonSerializable(typeof(ServiceListResponse))]
    [JsonSerializable(typeof(ServiceSummaryDto))]
    [JsonSerializable(typeof(ServiceSchemaRequest))]
    [JsonSerializable(typeof(ServiceSchemaResponse))]
    [JsonSerializable(typeof(ServiceMethodSchemaDto))]
    [JsonSerializable(typeof(ServiceParameterSchemaDto))]
    [JsonSerializable(typeof(ExprValidateRequest))]
    [JsonSerializable(typeof(ExprValidateResponse))]
    [JsonSerializable(typeof(OrderBySpecDto))]
    [JsonSerializable(typeof(QueryRequest))]
    [JsonSerializable(typeof(QueryResponse))]
    [JsonSerializable(typeof(CountRequest))]
    [JsonSerializable(typeof(CountResponse))]
    [JsonSerializable(typeof(GetRequest))]
    [JsonSerializable(typeof(GetResponse))]
    [JsonSerializable(typeof(InsertRequest))]
    [JsonSerializable(typeof(InsertResponse))]
    [JsonSerializable(typeof(UpdateRequest))]
    [JsonSerializable(typeof(UpdateResponse))]
    [JsonSerializable(typeof(DeleteRequest))]
    [JsonSerializable(typeof(DeleteResponse))]
    [JsonSerializable(typeof(UpdateWhereRequest))]
    [JsonSerializable(typeof(UpdateWhereResponse))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(string[]))]
    [JsonSerializable(typeof(System.Text.Json.JsonElement))]
    public partial class LiteOrmMcpJsonContext : JsonSerializerContext
    {
    }
}
