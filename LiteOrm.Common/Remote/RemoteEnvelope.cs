using System;
using System.Text.Json;

namespace LiteOrm.Remote
{
    /// <summary>
    /// 远程调用请求信封（AOT 安全解析结果）。
    /// </summary>
    public sealed class RemoteRequestEnvelope
    {
        /// <summary>请求唯一标识。</summary>
        public string? RequestID { get; set; }

        /// <summary>服务名称。</summary>
        public string? ServiceName { get; set; }

        /// <summary>方法名（泛型方法形如 <c>GetConfigAsync&lt;String&gt;</c>）。</summary>
        public string? Method { get; set; }

        /// <summary>参数 JSON 数组；未提供时为 null。</summary>
        public JsonElement? Arguments { get; set; }
    }

    /// <summary>
    /// 远程调用响应信封（AOT 安全解析结果）。
    /// </summary>
    public sealed class RemoteResponseEnvelope
    {
        /// <summary>对应的请求唯一标识。</summary>
        public string? RequestID { get; set; }

        /// <summary>调用是否成功。</summary>
        public bool Success { get; set; }

        /// <summary>远程异常类型全名。</summary>
        public string? ErrorType { get; set; }

        /// <summary>远程异常消息。</summary>
        public string? ErrorMessage { get; set; }

        /// <summary>远程异常堆栈（服务端未开启时可能为 null）。</summary>
        public string? ErrorStackTrace { get; set; }

        /// <summary>结果 JSON；未提供时为 null。</summary>
        public JsonElement? Result { get; set; }

        /// <summary>回写参数 JSON 对象；未提供或非对象时为 null。</summary>
        public JsonElement? OutArguments { get; set; }
    }

    /// <summary>
    /// 远程调用协议信封的 AOT 安全读写工具：仅使用 <see cref="Utf8JsonWriter"/> 与 <see cref="JsonDocument"/>，
    /// 统一请求/响应字段名、<c>$type</c>/<c>$value</c> 解包与错误提取，供 Remote 客户端、服务端与 CLI 共用。
    /// </summary>
    public static class RemoteEnvelope
    {
        /// <summary>请求/响应字段：请求 ID。</summary>
        public const string RequestIdProperty = "RequestID";
        /// <summary>请求字段：服务名称。</summary>
        public const string ServiceNameProperty = "ServiceName";
        /// <summary>请求字段：方法名。</summary>
        public const string MethodProperty = "Method";
        /// <summary>请求字段：参数数组。</summary>
        public const string ArgumentsProperty = "Arguments";
        /// <summary>响应字段：是否成功。</summary>
        public const string SuccessProperty = "Success";
        /// <summary>响应字段：错误信息。</summary>
        public const string ErrorProperty = "Error";
        /// <summary>响应字段：返回值。</summary>
        public const string ResultProperty = "Result";
        /// <summary>响应字段：回写参数。</summary>
        public const string OutArgumentsProperty = "OutArguments";
        /// <summary>错误字段：异常类型。</summary>
        public const string ErrorTypeProperty = "Type";
        /// <summary>错误字段：异常消息。</summary>
        public const string ErrorMessageProperty = "Message";
        /// <summary>错误字段：异常堆栈。</summary>
        public const string ErrorStackTraceProperty = "StackTrace";
        /// <summary>类型包装字段：实际类型名。</summary>
        public const string TypeMarkProperty = "$type";
        /// <summary>类型包装字段：实际值。</summary>
        public const string ValueProperty = "$value";

        /// <summary>
        /// 写入请求信封：<c>RequestID</c> / <c>ServiceName</c> / <c>Method</c> / <c>Arguments</c> 数组。
        /// </summary>
        /// <param name="writer">JSON 写入器。</param>
        /// <param name="requestId">请求唯一标识。</param>
        /// <param name="serviceName">服务名称。</param>
        /// <param name="methodName">方法名。</param>
        /// <param name="writeArguments">写入每个参数元素的回调（在数组上下文中调用）。</param>
        public static void WriteRequest(
            Utf8JsonWriter writer,
            string? requestId,
            string? serviceName,
            string? methodName,
            Action<Utf8JsonWriter> writeArguments)
        {
            if (writer is null) throw new ArgumentNullException(nameof(writer));
            if (writeArguments is null) throw new ArgumentNullException(nameof(writeArguments));

            writer.WriteStartObject();
            writer.WriteString(RequestIdProperty, requestId);
            writer.WriteString(ServiceNameProperty, serviceName);
            writer.WriteString(MethodProperty, methodName);
            writer.WritePropertyName(ArgumentsProperty);
            writer.WriteStartArray();
            writeArguments(writer);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        /// <summary>
        /// 写入响应信封：<c>RequestID</c> / <c>Success</c> / <c>Result</c> / <c>OutArguments</c> / <c>Error</c>。
        /// </summary>
        /// <param name="writer">JSON 写入器。</param>
        /// <param name="requestId">请求唯一标识。</param>
        /// <param name="success">调用是否成功。</param>
        /// <param name="result">返回值 JSON；为 null 时写入 null。</param>
        /// <param name="error">错误信息；为 null 时省略 Error 字段。</param>
        /// <param name="writeOutArguments">写入回写参数键值的回调（在对象上下文中调用）；为 null 时省略。</param>
        public static void WriteResponse(
            Utf8JsonWriter writer,
            string? requestId,
            bool success,
            JsonElement? result = null,
            RemoteErrorInfo? error = null,
            Action<Utf8JsonWriter>? writeOutArguments = null)
        {
            if (writer is null) throw new ArgumentNullException(nameof(writer));

            writer.WriteStartObject();
            writer.WriteString(RequestIdProperty, requestId);
            writer.WriteBoolean(SuccessProperty, success);

            writer.WritePropertyName(ResultProperty);
            if (result.HasValue) result.Value.WriteTo(writer);
            else writer.WriteNullValue();

            if (writeOutArguments is not null)
            {
                writer.WritePropertyName(OutArgumentsProperty);
                writer.WriteStartObject();
                writeOutArguments(writer);
                writer.WriteEndObject();
            }

            if (error is not null)
            {
                writer.WritePropertyName(ErrorProperty);
                writer.WriteStartObject();
                writer.WriteString(ErrorTypeProperty, error.Type);
                writer.WriteString(ErrorMessageProperty, error.Message);
                writer.WriteString(ErrorStackTraceProperty, error.StackTrace);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        /// <summary>
        /// 解析请求信封 JSON 字符串。
        /// </summary>
        /// <param name="json">请求 JSON 字符串。</param>
        /// <returns>请求信封。</returns>
        /// <exception cref="JsonException">JSON 格式非法或缺少必需字段。</exception>
        public static RemoteRequestEnvelope ReadRequest(string json)
        {
            if (string.IsNullOrEmpty(json)) throw new JsonException("Remote request JSON is empty.");
            using var document = JsonDocument.Parse(json);
            return ReadRequest(document.RootElement);
        }

        /// <summary>
        /// 解析请求信封 JSON 元素。
        /// </summary>
        /// <param name="root">请求根元素（须为 JSON 对象）。</param>
        /// <returns>请求信封。</returns>
        /// <exception cref="JsonException">JSON 格式非法或缺少必需字段。</exception>
        public static RemoteRequestEnvelope ReadRequest(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException("Remote request must be a JSON object.");

            if (!root.TryGetProperty(ServiceNameProperty, out var serviceNameProperty))
                throw new JsonException("Remote request is missing the 'ServiceName' property.");

            JsonElement? arguments = null;
            if (root.TryGetProperty(ArgumentsProperty, out var argumentsProperty))
                arguments = argumentsProperty.Clone();

            return new RemoteRequestEnvelope
            {
                RequestID = ReadString(root, RequestIdProperty),
                ServiceName = ReadString(root, ServiceNameProperty),
                Method = ReadString(root, MethodProperty),
                Arguments = arguments,
            };
        }

        /// <summary>
        /// 解析响应信封 JSON 字符串。
        /// </summary>
        /// <param name="json">响应 JSON 字符串。</param>
        /// <returns>响应信封。</returns>
        /// <exception cref="JsonException">JSON 格式非法或缺少 <c>Success</c> 字段。</exception>
        public static RemoteResponseEnvelope ReadResponse(string json)
        {
            if (string.IsNullOrEmpty(json)) throw new JsonException("Remote response JSON is empty.");
            using var document = JsonDocument.Parse(json);
            return ReadResponse(document.RootElement);
        }

        /// <summary>
        /// 解析响应信封 JSON 元素。
        /// </summary>
        /// <param name="root">响应根元素（须为 JSON 对象）。</param>
        /// <returns>响应信封。</returns>
        /// <exception cref="JsonException">JSON 格式非法或缺少 <c>Success</c> 字段。</exception>
        public static RemoteResponseEnvelope ReadResponse(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException("Remote response must be a JSON object.");

            if (!root.TryGetProperty(SuccessProperty, out var successProperty) ||
                (successProperty.ValueKind != JsonValueKind.True && successProperty.ValueKind != JsonValueKind.False))
            {
                throw new JsonException("Remote response is missing a boolean 'Success' property.");
            }

            string? errorType = null;
            string? errorMessage = null;
            string? errorStackTrace = null;
            if (root.TryGetProperty(ErrorProperty, out var errorProperty) && errorProperty.ValueKind == JsonValueKind.Object)
            {
                errorType = ReadString(errorProperty, ErrorTypeProperty);
                errorMessage = ReadString(errorProperty, ErrorMessageProperty);
                errorStackTrace = ReadString(errorProperty, ErrorStackTraceProperty);
            }

            JsonElement? result = null;
            if (root.TryGetProperty(ResultProperty, out var resultProperty))
                result = resultProperty.Clone();

            JsonElement? outArguments = null;
            if (root.TryGetProperty(OutArgumentsProperty, out var outArgumentsProperty) &&
                outArgumentsProperty.ValueKind == JsonValueKind.Object)
            {
                outArguments = outArgumentsProperty.Clone();
            }

            return new RemoteResponseEnvelope
            {
                RequestID = ReadString(root, RequestIdProperty),
                Success = successProperty.ValueKind == JsonValueKind.True,
                ErrorType = errorType,
                ErrorMessage = errorMessage,
                ErrorStackTrace = errorStackTrace,
                Result = result,
                OutArguments = outArguments,
            };
        }

        /// <summary>
        /// 解包 <c>{"$type": "...", "$value": ...}</c> 类型包装；非包装值原样返回。
        /// </summary>
        /// <param name="element">待解包元素。</param>
        /// <returns>解包后的元素。</returns>
        public static JsonElement UnwrapValue(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(TypeMarkProperty, out _) &&
                element.TryGetProperty(ValueProperty, out var value))
            {
                return value;
            }
            return element;
        }

        private static string? ReadString(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
    }
}
