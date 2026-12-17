using System;

namespace LiteOrm.Common
{
    /// <summary>
    /// 数据库表索引特性，用于在实体类上声明联合索引（也可声明单列索引）。
    /// 索引列按声明顺序排列，可通过 <see cref="Name"/> 指定索引名，通过 <see cref="IsUnique"/> 指定唯一索引。
    /// 同一实体类可多次声明该特性以创建多个索引。
    /// </summary>
    /// <example>
    /// <code>
    /// [TableIndex("CustomerId", "OrderDate", Name = "IX_Orders_Customer_Date")]
    /// [TableIndex("OrderNo", IsUnique = true)]
    /// public class Order { ... }
    /// </code>
    /// </example>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface, AllowMultiple = true, Inherited = true)]
    public class TableIndexAttribute : Attribute
    {
        /// <summary>
        /// 初始化 <see cref="TableIndexAttribute"/> 类的新实例，并指定参与索引的属性名（按索引列顺序排列）。
        /// 既可用多个参数分别指定，也可在单个参数中用逗号分隔多个属性名。
        /// </summary>
        /// <param name="propertyNames">参与索引的实体属性名（或数据库列名），按索引列顺序排列。</param>
        public TableIndexAttribute(params string[] propertyNames)
        {
            PropertyNames = propertyNames ?? Array.Empty<string>();
        }

        /// <summary>
        /// 获取参与索引的实体属性名（或数据库列名）数组，按索引列顺序排列。
        /// </summary>
        public string[] PropertyNames { get; }

        /// <summary>
        /// 获取或设置索引名称。为 null 或空时由 SQL 生成器使用默认命名规则
        /// <c>IX_{表名}_{列名...}</c> 生成。
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// 获取或设置一个值，该值指示是否为唯一索引。
        /// </summary>
        public bool IsUnique { get; set; }
    }
}
