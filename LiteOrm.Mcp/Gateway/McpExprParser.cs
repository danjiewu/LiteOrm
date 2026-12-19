using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using LiteOrm.Common;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// MCP JSON 表达式解析与校验辅助。
    /// </summary>
    public static class McpExprParser
    {
        /// <summary>
        /// 将 JSON 文本解析为 <see cref="LogicExpr"/>；空字符串返回 null。
        /// </summary>
        public static LogicExpr? ParseLogicExpr(string? json)
            => ParseLogicExpr(ParseString(json, "filter"));

        /// <summary>
        /// 将 JSON 元素解析为 <see cref="LogicExpr"/>；null 返回 null。
        /// </summary>
        public static LogicExpr? ParseLogicExpr(JsonElement? json)
        {
            var expr = ParseExpr(json, "filter");
            if (expr is null) return null;
            if (expr is LogicExpr logicExpr) return logicExpr;
            throw new LiteOrmMcpValidationException("filter", $"Argument 'filter' must be a logic expression (LogicExpr), but got '{expr.GetType().Name}'.");
        }

        /// <summary>
        /// 将 JSON 文本解析为 <see cref="SelectExpr"/>；空字符串返回 null。
        /// </summary>
        public static SelectExpr? ParseSelectExpr(string? json)
            => ParseSelectExpr(ParseString(json, "selectExpr"));

        /// <summary>
        /// 将 JSON 元素解析为 <see cref="SelectExpr"/>；null 返回 null。
        /// </summary>
        public static SelectExpr? ParseSelectExpr(JsonElement? json)
        {
            var expr = ParseExpr(json, "selectExpr");
            if (expr is null) return null;
            if (expr is SelectExpr selectExpr) return selectExpr;
            throw new LiteOrmMcpValidationException("selectExpr", $"Argument 'selectExpr' must be a SelectExpr, but got '{expr.GetType().Name}'.");
        }

        /// <summary>
        /// 将 JSON 元素解析为指定 Expr 派生类型；null/Undefined 返回 null。
        /// </summary>
        internal static TExpr? ParseExpr<TExpr>(JsonElement? json, string argumentName) where TExpr : Expr
        {
            if (json is null || json.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            var element = json.Value;
            if (element.ValueKind == JsonValueKind.String)
            {
                var text = element.GetString();
                if (string.IsNullOrWhiteSpace(text)) return null;
                try
                {
                    using var document = JsonDocument.Parse(text);
                    element = document.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    throw new LiteOrmMcpValidationException(argumentName, $"Invalid '{argumentName}' Expr JSON: {ex.Message}", ex);
                }
            }

            try
            {
                var typeInfo = (JsonTypeInfo<TExpr>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(TExpr))!;
                var expr = JsonSerializer.Deserialize(element, typeInfo);
                if (expr is null)
                    throw new LiteOrmMcpValidationException(argumentName, $"Argument '{argumentName}' JSON evaluated to null.");
                return expr;
            }
            catch (JsonException ex)
            {
                throw new LiteOrmMcpValidationException(argumentName, $"Invalid '{argumentName}' Expr JSON: {ex.Message}", ex);
            }
        }

        private static Expr? ParseExpr(JsonElement? json, string argumentName)
            => ParseExpr<Expr>(json, argumentName);

        private static JsonElement? ParseString(string? json, string argumentName)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var document = JsonDocument.Parse(json);
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new LiteOrmMcpValidationException(argumentName, $"Invalid '{argumentName}' Expr JSON: {ex.Message}", ex);
            }
        }
    }
}
