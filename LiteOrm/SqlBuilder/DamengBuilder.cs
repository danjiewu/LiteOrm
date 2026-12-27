using LiteOrm.Common;

namespace LiteOrm
{
    /// <summary>
    /// 达梦（DM）SQL 构建器。
    /// </summary>
    /// <remarks>
    /// 达梦数据库（DM7/DM8）SQL 语法与 Oracle 高度兼容，使用 Dm 驱动（Dm.DmProvider）接入，
    /// 故本构建器继承自 <see cref="OracleBuilder"/>。主要差异点：
    /// <list type="bullet">
    /// <item>标识列采用 <c>IDENTITY(起始值, 增量)</c> 内联语法，而非 Oracle 的 GENERATED AS IDENTITY。</item>
    /// <item>默认大小写策略与 Oracle 一致（双引号包裹、内部转大写）。</item>
    /// <item>EXCEPT 仍需翻译为 MINUS。</item>
    /// <item>布尔类型映射为 NUMBER(1)。</item>
    /// </list>
    ///
    /// 默认匹配关键字：<c>DM.</c>、<c>DAMENG</c>、<c>DMNET</c>。
    /// </remarks>
    public class DamengBuilder : OracleBuilder
    {
        /// <summary>
        /// 获取 <see cref="DamengBuilder"/> 的单例实例。
        /// </summary>
        public static readonly new DamengBuilder Instance = new DamengBuilder();

        /// <summary>
        /// 达梦使用 IDENTITY(起始值, 增量) 内联语法生成标识列，与 Oracle 的 GENERATED AS IDENTITY 不同。
        /// </summary>
        protected override string GetAutoIncrementSql(ColumnDefinition column) => $"IDENTITY({column.IdentityStart}, {column.IdentityIncreasement})";

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为达梦 CAST 表达式可用的类型名。
        /// 达梦不支持 BINARY_DOUBLE，双精度浮点使用 DOUBLE。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            if (dbValueType.StripArray() == DbValueType.Double) return "DOUBLE";
            return base.GetSqlTypeName(dbValueType);
        }

        /// <summary>
        /// 达梦不支持 Oracle 的 BINARY_DOUBLE 类型，双精度浮点列使用 DOUBLE；
        /// 标识列仅支持 INT/BIGINT/DEC(n,0)，需将 Oracle 的 NUMBER 替换为整数类型。
        /// </summary>
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            var dbValueType = column.GetDbValueType(this);
            if (column.IsIdentity) return dbValueType == DbValueType.Int64 ? "BIGINT" : "INT";
            if (dbValueType == DbValueType.Double) return "DOUBLE";
            return base.GetSqlTypeDefinition(column);
        }
    }
}
