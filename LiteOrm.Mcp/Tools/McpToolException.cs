namespace LiteOrm.Mcp
{
    /// <summary>
    /// 携带结构化错误码的 MCP 工具执行异常。
    /// </summary>
    public sealed class McpToolException : InvalidOperationException
    {
        /// <summary>创建带错误码的工具异常。</summary>
        public McpToolException(string errorCode, string message, string? hint = null, string? field = null, Exception? innerException = null)
            : base(message, innerException)
        {
            ErrorCode = errorCode;
            Hint = hint;
            Field = field;
        }

        /// <summary>结构化错误码。</summary>
        public string ErrorCode { get; }

        /// <summary>修正建议。</summary>
        public string? Hint { get; }

        /// <summary>相关字段名。</summary>
        public string? Field { get; }
    }

    /// <summary>
    /// 携带字段名的 MCP 参数校验异常。
    /// </summary>
    public sealed class LiteOrmMcpValidationException : ArgumentException
    {
        /// <summary>创建参数校验异常。</summary>
        public LiteOrmMcpValidationException(string field, string message)
            : base(message, field)
        {
            Field = field;
        }

        /// <summary>创建带字段名与内部异常的参数校验异常。</summary>
        public LiteOrmMcpValidationException(string field, string message, Exception innerException)
            : base(message, field, innerException)
        {
            Field = field;
        }

        /// <summary>相关字段名。</summary>
        public string Field { get; }
    }
}
