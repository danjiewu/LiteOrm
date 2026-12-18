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
        /// 将 JSON 解析为 <see cref="LogicExpr"/>；空字符串返回 null。
        /// </summary>
        public static LogicExpr? ParseLogicExpr(string? json)
        {
            var expr = ParseExpr(json, "filter");
            if (expr is null) return null;
            if (expr is LogicExpr logicExpr) return logicExpr;
            throw new ArgumentException($"Argument 'filter' must be a logic expression (LogicExpr), but got '{expr.GetType().Name}'.");
        }

        /// <summary>
        /// 将 JSON 解析为 <see cref="SelectExpr"/>；空字符串返回 null。
        /// </summary>
        public static SelectExpr? ParseSelectExpr(string? json)
        {
            var expr = ParseExpr(json, "selectExpr");
            if (expr is null) return null;
            if (expr is SelectExpr selectExpr) return selectExpr;
            throw new ArgumentException($"Argument 'selectExpr' must be a SelectExpr, but got '{expr.GetType().Name}'.");
        }

        private static Expr? ParseExpr(string? json, string argumentName)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var exprTypeInfo = (JsonTypeInfo<Expr>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(Expr))!;
                var expr = JsonSerializer.Deserialize(json, exprTypeInfo);
                if (expr is null)
                    throw new ArgumentException($"Argument '{argumentName}' JSON evaluated to null.");
                return expr;
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid '{argumentName}' Expr JSON: {ex.Message}", ex);
            }
        }
    }
}
