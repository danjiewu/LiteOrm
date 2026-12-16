using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// MCP stdio 传输：按行读取 JSON-RPC 消息（每行一条完整 JSON），
    /// 处理后将响应以单行 JSON 写回，适用于本地 AI 客户端拉起的子进程。
    /// </summary>
    public static class McpStdioTransport
    {
        /// <summary>
        /// 基于字节流运行 stdio 消息循环（通常为 Console 标准输入/输出）。
        /// </summary>
        public static Task RunAsync(McpServer server, Stream input, Stream output, CancellationToken cancellationToken = default)
        {
            if (server is null) throw new ArgumentNullException(nameof(server));
            if (input is null) throw new ArgumentNullException(nameof(input));
            if (output is null) throw new ArgumentNullException(nameof(output));

            using var reader = new StreamReader(input, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            using var writer = new StreamWriter(output, new UTF8Encoding(false), bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
            return RunAsync(server, reader, writer, cancellationToken);
        }

        /// <summary>
        /// 基于文本读写器运行 stdio 消息循环（便于测试与嵌入）。
        /// </summary>
        public static async Task RunAsync(McpServer server, TextReader input, TextWriter output, CancellationToken cancellationToken = default)
        {
            if (server is null) throw new ArgumentNullException(nameof(server));
            if (input is null) throw new ArgumentNullException(nameof(input));
            if (output is null) throw new ArgumentNullException(nameof(output));

            while (true)
            {
                string? line;
                try
                {
                    line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                JsonNode? response;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    response = await server.HandleAsync(document.RootElement, cancellationToken).ConfigureAwait(false);
                }
                catch (JsonException ex)
                {
                    response = new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = null,
                        ["error"] = new JsonObject
                        {
                            ["code"] = -32700,
                            ["message"] = $"Parse error: {ex.Message}",
                        },
                    };
                }

                if (response is null) continue;

                await output.WriteLineAsync(response.ToJsonString()).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
        }
    }
}
