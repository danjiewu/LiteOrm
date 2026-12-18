using System;
using System.Collections.Generic;

namespace LiteOrm.Common
{
    /// <summary>
    /// 数据库索引定义信息，描述一个联合索引（或多个列组成的索引）的名称、列顺序与唯一性。
    /// </summary>
    public class IndexDefinition
    {
        /// <summary>
        /// 初始化 <see cref="IndexDefinition"/> 类的新实例。
        /// </summary>
        /// <param name="name">索引名称；为 null 或空时由 SQL 生成器按默认规则命名。</param>
        /// <param name="columns">索引列名集合（数据库列名），按索引列顺序排列。</param>
        /// <param name="isUnique">是否为唯一索引。</param>
        public IndexDefinition(string? name, IReadOnlyList<string> columns, bool isUnique = false)
        {
            Name = string.IsNullOrWhiteSpace(name) ? null : name;
            Columns = columns ?? throw new ArgumentNullException(nameof(columns));
            IsUnique = isUnique;
        }

        /// <summary>
        /// 获取索引名称；为 null 时由 SQL 生成器按默认规则命名。
        /// </summary>
        public string? Name { get; }

        /// <summary>
        /// 获取索引列名集合（数据库列名），按索引列顺序排列。
        /// </summary>
        public IReadOnlyList<string> Columns { get; }

        /// <summary>
        /// 获取一个值，该值指示是否为唯一索引。
        /// </summary>
        public bool IsUnique { get; }
    }
}
