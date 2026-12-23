using System.Text.Json.Serialization;

namespace LiteOrm.Common
{
    /// <summary>
    /// Sql 片段基类，表示 SQL 查询中的一个部分，支持链式调用和表达式树构建
    /// </summary>
    [JsonConverter(typeof(ExprJsonConverterFactory))]
    public abstract class SqlSegment : Expr
    {
        /// <summary>
        /// 获取当前片段的源片段，表示当前片段依赖的上一个片段
        /// </summary>
        public virtual SqlSegment? Source { get; set; }
    }
}
