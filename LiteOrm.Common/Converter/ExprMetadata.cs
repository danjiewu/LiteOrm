using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace LiteOrm.Common
{
    /// <summary>
    /// 表达式转换器共用的只读元数据表（操作符映射与基础类型标记）。
    /// 集中维护避免 Lambda/JSON/Remote 转换器各自复制同一组映射。
    /// </summary>
    internal static class ExprMetadata
    {
        /// <summary>
        /// <see cref="ExpressionType"/> 到逻辑/值操作符的映射。
        /// </summary>
        internal static readonly IReadOnlyDictionary<ExpressionType, object> OperatorMappings = new Dictionary<ExpressionType, object>
        {
            { ExpressionType.Equal, LogicOperator.Equal },
            { ExpressionType.NotEqual, LogicOperator.NotEqual },
            { ExpressionType.GreaterThan, LogicOperator.GreaterThan },
            { ExpressionType.GreaterThanOrEqual, LogicOperator.GreaterThanOrEqual },
            { ExpressionType.LessThan, LogicOperator.LessThan },
            { ExpressionType.LessThanOrEqual, LogicOperator.LessThanOrEqual },
            { ExpressionType.Add, ValueOperator.Add },
            { ExpressionType.AddChecked, ValueOperator.Add },
            { ExpressionType.Subtract, ValueOperator.Subtract },
            { ExpressionType.SubtractChecked, ValueOperator.Subtract },
            { ExpressionType.Multiply, ValueOperator.Multiply },
            { ExpressionType.MultiplyChecked, ValueOperator.Multiply },
            { ExpressionType.Divide, ValueOperator.Divide },
            { ExpressionType.Modulo, ValueOperator.Modulo }
        };

        /// <summary>
        /// 需要类型标记的基础类型 → JSON 缩写标记。
        /// </summary>
        internal static readonly IReadOnlyDictionary<Type, string> NativeTypeMarks = new Dictionary<Type, string>
        {
            { typeof(DateTime), "datetime" },
            { typeof(DateTimeOffset), "datetimeoffset" },
            { typeof(TimeSpan), "timespan" },
            { typeof(Guid), "guid" },
            { typeof(byte[]), "bytes" }
        };

        /// <summary>
        /// JSON 缩写标记 → 基础类型（不区分大小写）。
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, Type> MarkToNativeType = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            { "datetime", typeof(DateTime) },
            { "datetimeoffset", typeof(DateTimeOffset) },
            { "timespan", typeof(TimeSpan) },
            { "guid", typeof(Guid) },
            { "bytes", typeof(byte[]) }
        };
    }
}
