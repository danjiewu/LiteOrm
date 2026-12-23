using System;
using System.Text.Json.Serialization;

namespace LiteOrm.Common
{
    /// <summary>
    /// 选择项表达式，表示 SELECT 字段及其可选别名
    /// </summary>
    [JsonConverter(typeof(ExprJsonConverterFactory))]
    public class SelectItemExpr : ValueTypeExpr
    {
        /// <summary>
        /// 默认构造函数
        /// </summary>
        public SelectItemExpr() { }

        /// <summary>
        /// 使用指定的值表达式初始化 SelectItemExpr 类的新实例
        /// </summary>
        /// <param name="value">值表达式</param>
        /// <exception cref="ArgumentNullException">当 value 为 null 时抛出</exception>
        public SelectItemExpr(ValueTypeExpr value)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            Value = value;
        }

        /// <summary>
        /// 使用指定的值表达式和别名初始化 SelectItemExpr 类的新实例
        /// </summary>
        /// <param name="value">值表达式</param>
        /// <param name="aliasName">别名名称</param>
        /// <exception cref="ArgumentNullException">当 value 为 null 时抛出</exception>
        public SelectItemExpr(ValueTypeExpr value, string? aliasName)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            Value = value;
            Alias = aliasName;
        }

        /// <summary>
        /// 获取或设置选择项的值表达式
        /// </summary>
        public new ValueTypeExpr? Value { get; set; }

        private string? _alias;

        /// <summary>
        /// 获取或设置选择项的别名
        /// </summary>
        public string? Alias
        {
            get => _alias;
            set
            {
                ThrowIfInvalidSqlName(nameof(Alias), value);
                _alias = value;
            }
        }

        /// <summary>
        /// 判断两个 SelectItemExpr 是否相等
        /// </summary>
        /// <param name="obj">要比较的对象</param>
        /// <returns>如果相等返回 true，否则返回 false</returns>
        public override bool Equals(object? obj) => obj is SelectItemExpr other && SqlNameEquals(Alias, other.Alias) && Equals(Value, other.Value);

        /// <summary>
        /// 获取当前对象的哈希码
        /// </summary>
        /// <returns>哈希码值</returns>
        public override int GetHashCode() => OrderedHashCodes(typeof(SelectItemExpr).GetHashCode(), SqlNameHashCode(Alias), Value?.GetHashCode() ?? 0);

        /// <summary>
        /// 返回选择项的字符串表示
        /// </summary>
        /// <returns>字符串表示</returns>
        public override string ToString()
        {
            var valueText = Value?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(valueText)) return string.Empty;
            return string.IsNullOrEmpty(Alias) ? valueText : $"{valueText} AS {Alias}";
        }

        /// <summary>
        /// 表达式类型标识
        /// </summary>
        public override ExprType ExprType => ExprType.SelectItem;

        /// <summary>
        /// 克隆 SelectItemExpr
        /// </summary>
        public override Expr Clone()
        {
            return new SelectItemExpr((ValueTypeExpr)Value!.Clone(), Alias);
        }
    }
}
