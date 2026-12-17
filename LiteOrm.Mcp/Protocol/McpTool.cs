using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// MCP 工具描述。
    /// </summary>
    internal sealed class McpTool
    {
        public required string Name { get; init; }
        public required string Description { get; init; }
        public required JsonObject InputSchema { get; init; }
        public required Func<McpToolArguments, CancellationToken, Task<object?>> Handler { get; init; }
    }

    /// <summary>
    /// 工具调用错误（以 <c>isError: true</c> 的 MCP 工具结果返回）。
    /// </summary>
    internal sealed class McpToolException : Exception
    {
        public McpToolException(string message) : base(message) { }
    }

    /// <summary>
    /// MCP <c>tools/call</c> 入参访问器。
    /// </summary>
    internal readonly struct McpToolArguments
    {
        private readonly JsonElement _args;

        public McpToolArguments(JsonElement? args)
        {
            _args = args is { ValueKind: JsonValueKind.Object } element ? element : default;
        }

        public bool Has(string name)
        {
            return TryGet(name, out _);
        }

        public bool TryGet(string name, out JsonElement value)
        {
            if (_args.ValueKind == JsonValueKind.Object &&
                _args.TryGetProperty(name, out value) &&
                value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                return true;
            }
            value = default;
            return false;
        }

        public string? GetString(string name)
        {
            if (!TryGet(name, out var value)) return null;
            if (value.ValueKind == JsonValueKind.String) return value.GetString();
            return value.GetRawText();
        }

        public string RequireString(string name)
        {
            var value = GetString(name);
            if (string.IsNullOrWhiteSpace(value))
                throw new McpToolException($"Argument '{name}' is required.");
            return value;
        }

        /// <summary>
        /// 读取 JSON 结构入参：允许直接传 JSON 对象/数组，也允许传包含 JSON 的字符串。
        /// </summary>
        public string? GetJsonString(string name)
        {
            if (!TryGet(name, out var value)) return null;
            return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        }

        public string RequireJsonString(string name)
        {
            var value = GetJsonString(name);
            if (string.IsNullOrWhiteSpace(value))
                throw new McpToolException($"Argument '{name}' is required.");
            return value;
        }

        /// <summary>
        /// 读取任意 JSON 值并返回其原始 JSON 文本（用于主键值、实体数据等）。
        /// </summary>
        public string RequireRawJson(string name)
        {
            if (!TryGet(name, out var value))
                throw new McpToolException($"Argument '{name}' is required.");
            return value.GetRawText();
        }

        public int? GetInt(string name)
        {
            if (!TryGet(name, out var value)) return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
            throw new McpToolException($"Argument '{name}' must be an integer.");
        }

        public bool GetBool(string name, bool defaultValue = false)
        {
            if (!TryGet(name, out var value)) return defaultValue;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
                _ => throw new McpToolException($"Argument '{name}' must be a boolean."),
            };
        }

        public string[]? GetStringArray(string name)
        {
            if (!TryGet(name, out var value)) return null;
            if (value.ValueKind == JsonValueKind.Array)
            {
                return value.EnumerateArray()
                    .Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText())
                    .ToArray();
            }
            if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (string.IsNullOrWhiteSpace(text)) return null;
                return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            throw new McpToolException($"Argument '{name}' must be an array of strings.");
        }

        public List<OrderBySpecDto>? GetOrderBy(string name)
        {
            if (!TryGet(name, out var value)) return null;

            var result = new List<OrderBySpecDto>();
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var text = item.GetString();
                        if (!string.IsNullOrWhiteSpace(text)) result.Add(ParseOrder(text));
                    }
                    else if (item.ValueKind == JsonValueKind.Object)
                    {
                        var field = item.TryGetProperty("field", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                        if (string.IsNullOrWhiteSpace(field)) continue;

                        bool descending = false;
                        if (item.TryGetProperty("descending", out var d) || item.TryGetProperty("desc", out d))
                        {
                            descending = d.ValueKind == JsonValueKind.True ||
                                (d.ValueKind == JsonValueKind.String && IsDesc(d.GetString()));
                        }
                        else if (item.TryGetProperty("ascending", out var asc))
                        {
                            descending = asc.ValueKind == JsonValueKind.False;
                        }
                        else if (item.TryGetProperty("direction", out var dir) && dir.ValueKind == JsonValueKind.String)
                        {
                            descending = IsDesc(dir.GetString());
                        }

                        result.Add(new OrderBySpecDto { Field = field!.Trim(), Descending = descending });
                    }
                }
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        result.Add(ParseOrder(part));
                }
            }
            else
            {
                throw new McpToolException($"Argument '{name}' must be an array or comma-separated string.");
            }

            return result.Count == 0 ? null : result;
        }

        private static bool IsDesc(string? direction)
        {
            return string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase) || direction == "-";
        }

        private static OrderBySpecDto ParseOrder(string text)
        {
            text = text.Trim();
            bool descending = false;
            if (text.StartsWith("-", StringComparison.Ordinal))
            {
                descending = true;
                text = text.Substring(1).Trim();
            }

            var parts = text.Split(new[] { ' ', ':' }, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var field = parts.Length > 0 ? parts[0] : text;
            if (parts.Length > 1 && IsDesc(parts[1])) descending = true;
            return new OrderBySpecDto { Field = field, Descending = descending };
        }
    }
}
