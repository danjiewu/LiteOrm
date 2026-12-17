using LiteOrm.Common;
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm.Remote
{
    /// <summary>
    /// 远程鉴权协议默认值（Remote 客户端、Remote.Server 与 CLI 共用）。
    /// </summary>
    public static class RemoteAuthDefaults
    {
        /// <summary>API Key 默认请求头名称。</summary>
        public const string ApiKeyHeader = "X-Api-Key";

        /// <summary>Authorization 请求头名称。</summary>
        public const string AuthorizationHeader = "Authorization";

        /// <summary>Bearer 票据头前缀。</summary>
        public const string BearerPrefix = "Bearer ";

        /// <summary>Bearer 票据头格式模板。</summary>
        public const string BearerFormat = "Bearer {0}";

        /// <summary>默认登录端点路径。</summary>
        public const string SignInPath = "api/remote/signin";

        /// <summary>默认远程调用端点路径。</summary>
        public const string InvokePath = "api/remote/invoke";
    }

    /// <summary>
    /// 远程鉴权协议的轻量共用实现：用户名/密码登录换取票据，以及 API Key / Bearer 票据请求头写入。
    /// </summary>
    public static class RemoteAuthProtocol
    {
        /// <summary>
        /// 向远程服务端 SignIn 端点提交 <see cref="RemoteCredentials"/>，成功返回票据字符串，失败返回 <c>null</c>。
        /// </summary>
        public static async Task<string?> SignInAsync(
            HttpClient httpClient,
            RemoteCredentials credentials,
            string signInPath = RemoteAuthDefaults.SignInPath,
            CancellationToken cancellationToken = default)
        {
            if (httpClient is null) throw new ArgumentNullException(nameof(httpClient));
            if (credentials is null) throw new ArgumentNullException(nameof(credentials));

            var json = SerializeCredentials(credentials);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await httpClient
                .PostAsync(string.IsNullOrWhiteSpace(signInPath) ? RemoteAuthDefaults.SignInPath : signInPath, content, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

#if NETSTANDARD2_0 || NETSTANDARD2_1
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#else
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#endif
            return ParseTicket(body);
        }

        /// <summary>
        /// 在请求头中写入 API Key（默认请求头 <see cref="RemoteAuthDefaults.ApiKeyHeader"/>）。
        /// </summary>
        public static void SetApiKey(HttpRequestHeaders headers, string apiKey, string headerName = RemoteAuthDefaults.ApiKeyHeader)
        {
            if (headers is null) throw new ArgumentNullException(nameof(headers));
            if (string.IsNullOrWhiteSpace(apiKey)) throw new ArgumentException("API key is required.", nameof(apiKey));
            if (string.IsNullOrWhiteSpace(headerName)) headerName = RemoteAuthDefaults.ApiKeyHeader;

            headers.Remove(headerName);
            if (!headers.TryAddWithoutValidation(headerName, apiKey))
                throw new ArgumentException($"Invalid API key header name '{headerName}'.", nameof(headerName));
        }

        /// <summary>
        /// 在请求头中写入 <c>Authorization: Bearer &lt;ticket&gt;</c>。
        /// </summary>
        public static void SetBearerTicket(HttpRequestHeaders headers, string ticket)
        {
            if (headers is null) throw new ArgumentNullException(nameof(headers));
            if (string.IsNullOrWhiteSpace(ticket)) throw new ArgumentException("Authentication ticket is required.", nameof(ticket));

            headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        }

        private static string SerializeCredentials(RemoteCredentials credentials)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("grantType", (int)credentials.GrantType);
                if (credentials.Username is not null) writer.WriteString("username", credentials.Username);
                if (credentials.Password is not null) writer.WriteString("password", credentials.Password);
                if (credentials.ApiKey is not null) writer.WriteString("apiKey", credentials.ApiKey);
                if (credentials.Extensions is { Count: > 0 })
                {
                    writer.WriteStartObject("extensions");
                    foreach (var pair in credentials.Extensions)
                        writer.WriteString(pair.Key, pair.Value);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static string? ParseTicket(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (string.Equals(property.Name, "Ticket", StringComparison.OrdinalIgnoreCase) &&
                        property.Value.ValueKind == JsonValueKind.String)
                        return property.Value.GetString();
                }
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
