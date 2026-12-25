using System;

namespace LiteOrm.Common
{
    /// <summary>
    /// 数据源特性。标注在程序集上时，作为该程序集内实体 <see cref="TableAttribute"/> 未显式设置时的默认值，
    /// 仅用于覆盖表属性，不用于定义数据源连接配置。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Assembly, AllowMultiple = false, Inherited = true)]
    public class DataSourceAttribute : System.Attribute
    {
        /// <summary>
        /// 默认构造函数
        /// </summary>
        public DataSourceAttribute() { }
        /// <summary>
        /// 指定数据源名称的构造函数
        /// </summary>
        /// <param name="dataSourceName">数据源名称</param>
        public DataSourceAttribute(string dataSourceName) { DataSourceName = dataSourceName; }

        /// <summary>
        /// 数据源名称，对应 <see cref="TableAttribute.DataSource"/>。程序集级作为实体未设置时的默认值。
        /// </summary>
        public string? DataSourceName { get; set; }

        /// <summary>
        /// 程序集级默认表结构同步模式，对应 <see cref="TableAttribute.SyncTable"/>。
        /// 默认为 <see cref="SyncTableMode.Default"/>，表示不覆盖。
        /// </summary>
        public SyncTableMode SyncTable { get; set; } = SyncTableMode.Default;

        /// <summary>
        /// 程序集级默认列自动映射开关，对应 <see cref="TableAttribute.AutoGenerateColumns"/>。
        /// 默认为 <c>true</c>；实体显式设置 <see cref="TableAttribute.AutoGenerateColumns"/> 时以实体为准。
        /// </summary>
        public bool AutoGenerateColumns { get; set; } = true;
    }
}
