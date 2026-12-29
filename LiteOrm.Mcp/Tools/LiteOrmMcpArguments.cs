using System.Text.Json;

using LiteOrm.Common;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// MCP <c>tools/call</c> 入参访问器。
    /// </summary>
    public readonly struct LiteOrmMcpArguments
    {
        private readonly IDictionary<string, JsonElement>? _args;

        /// <summary>
        /// 使用参数名到 JSON 值的字典创建访问器。
        /// </summary>
        public LiteOrmMcpArguments(IDictionary<string, JsonElement>? args)
        {
            _args = args;
        }

        /// <summary>参数是否存在且非 null。</summary>
        public bool Has(string name)
        {
            return TryGet(name, out _);
        }

        /// <summary>全部参数名；无参数时为空集合。</summary>
        public ICollection<string> Keys => _args?.Keys ?? Array.Empty<string>();

        /// <summary>参数数量。</summary>
        public int Count => _args?.Count ?? 0;

        /// <summary>
        /// 写入或覆盖参数值，供工具拦截器或自定义工具改写调用参数。
        /// 底层参数字典不可写（例如使用无参构造函数创建的访问器）时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        public void Set(string name, JsonElement value)
        {
            if (_args is null)
                throw new InvalidOperationException("MCP arguments are not writable.");
            if (_args.IsReadOnly)
                throw new InvalidOperationException("MCP arguments are not writable.");
            _args[name] = value;
        }

        /// <summary>移除参数；参数不存在或底层字典不可写时返回 <c>false</c>。</summary>
        public bool Remove(string name) => _args is not null && !_args.IsReadOnly && _args.Remove(name);

        /// <summary>尝试读取参数原始 JSON 值。</summary>
        public bool TryGet(string name, out JsonElement value)
        {
            if (_args is not null &&
                _args.TryGetValue(name, out value) &&
                value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>读取字符串参数；非字符串 JSON 值返回其原始 JSON 文本。</summary>
        public string? GetString(string name)
        {
            if (!TryGet(name, out var value)) return null;
            if (value.ValueKind == JsonValueKind.String) return value.GetString();
            return value.GetRawText();
        }

        /// <summary>读取必填字符串参数。</summary>
        public string RequireString(string name)
        {
            var value = GetString(name);
            if (string.IsNullOrWhiteSpace(value))
                throw new LiteOrmMcpValidationException(name, $"Argument '{name}' is required.");
            return value;
        }

        /// <summary>
        /// 读取 JSON 值参数；<paramref name="parseJsonString"/> 为 true 时，字符串值会按 JSON 文本解析（兼容对象/数组传 JSON 字符串的旧调用方式）。
        /// </summary>
        public JsonElement? GetJsonElement(string name, bool parseJsonString = false)
        {
            if (!TryGet(name, out var value)) return null;
            if (parseJsonString && value.ValueKind == JsonValueKind.String)
                return ParseStructuredString(name, value.GetString());
            return value.Clone();
        }

        /// <summary>读取必填 JSON 值参数。</summary>
        public JsonElement RequireJsonElement(string name, bool parseJsonString = false)
        {
            var value = GetJsonElement(name, parseJsonString);
            if (value is null || value.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                throw new LiteOrmMcpValidationException(name, $"Argument '{name}' is required.");
            return value.Value;
        }

        /// <summary>将 JSON 对象/JSON 字符串形式的参数解析为强类型 <see cref="LogicExpr"/>。</summary>
        public LogicExpr? GetLogicExpr(string name)
            => McpExprParser.ParseLogicExpr(GetJsonElement(name));

        /// <summary>将 JSON 对象/JSON 字符串形式的参数解析为强类型 <see cref="QueryExpr"/>。</summary>
        public QueryExpr? GetQueryExpr(string name)
            => McpExprParser.ParseQueryExpr(GetJsonElement(name));

        /// <summary>读取整数参数。</summary>
        public int? GetInt(string name)
        {
            if (!TryGet(name, out var value)) return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
            throw new LiteOrmMcpValidationException(name, $"Argument '{name}' must be an integer.");
        }

        /// <summary>读取布尔参数。</summary>
        public bool GetBool(string name, bool defaultValue = false)
        {
            if (!TryGet(name, out var value)) return defaultValue;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
                _ => throw new LiteOrmMcpValidationException(name, $"Argument '{name}' must be a boolean."),
            };
        }

        /// <summary>读取字符串数组参数；也支持逗号分隔字符串。</summary>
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
            throw new LiteOrmMcpValidationException(name, $"Argument '{name}' must be an array of strings.");
        }

        /// <summary>读取排序参数。</summary>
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
                throw new LiteOrmMcpValidationException(name, $"Argument '{name}' must be an array or comma-separated string.");
            }

            return result.Count == 0 ? null : result;
        }

        private static JsonElement? ParseStructuredString(string name, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new McpToolException("invalid_argument", $"Invalid '{name}' JSON: {ex.Message}", "Check the tool arguments and their JSON shape.", name, ex);
            }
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
