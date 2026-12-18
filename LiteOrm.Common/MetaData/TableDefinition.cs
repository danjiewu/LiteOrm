using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace LiteOrm.Common
{
    /// <summary>
    /// 数据库表定义信息。
    /// 包含表的结构信息，如对应的实体类型、列定义、数据源等。
    /// </summary>
    public class TableDefinition : SqlTable
    {
        /// <summary>
        /// 初始化 <see cref="TableDefinition"/> 类的新实例。
        /// </summary>
        /// <param name="objectType">对应的实体类型。</param>
        /// <param name="columns">列定义集合。</param>
        public TableDefinition([DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
        Type objectType, ICollection<ColumnDefinition> columns) :
            base(new List<ColumnDefinition>(columns).ConvertAll<SqlColumn>(column => column))
        {
            this.ObjectType = objectType;
            Columns = new List<ColumnDefinition>(columns).AsReadOnly();
        }

        /// <summary>
        /// 获取当前表的定义信息。
        /// </summary>
        public override TableDefinition Definition
        {
            get { return this; }
        }

        private TableView? _view;
        /// <summary>
        /// 获取当前表的视图定义信息。
        /// </summary>

        public override TableView View
        {
            get => _view!;
        }

        internal void SetView(TableView view)
        {
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (view.Definition != this) throw new ArgumentException("The view's definition does not match this table definition.", nameof(view));
            _view = view;
        }

        /// <summary>
        /// 获取对应的实体类型。
        /// </summary>
        [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
        public Type ObjectType { get; }

        /// <summary>
        /// 获取或设置数据源名称。
        /// 该名称通常对应于配置文件中 ConnectionStrings 节点的名称。
        /// 若为空，则使用默认数据源。
        /// </summary>
        public string? DataSource { get; set; }

        /// <summary>
        /// 获取或设置该表的表结构同步模式。
        /// 默认为 <see cref="SyncTableMode.Default"/>，即沿用数据源（连接池）级别的 <see cref="DataSourceConfig.SyncTable"/> 配置；
        /// 设为 <see cref="SyncTableMode.Never"/> 或 <see cref="SyncTableMode.Always"/> 时将覆盖数据源配置。
        /// 该值通常由 <see cref="TableAttribute.SyncTable"/> 映射而来。
        /// </summary>
        public SyncTableMode SyncTable { get; set; }

        /// <summary>
        /// 获取数据库表的列定义集合。
        /// </summary>
        public new ReadOnlyCollection<ColumnDefinition> Columns { get; }
        private ColumnDefinition? _dentityColumn;
        private ColumnDefinition[]? _insertableColumns;
        private ColumnDefinition[]? _updatableColumns;
        private ColumnDefinition? _timestampColumn;

        /// <summary>
        /// 获取可插入的列定义数组，排除计算列、自增列和不可插入的列。
        /// </summary>
        public ColumnDefinition[] InsertableColumns
        {
            get
            {
                if (_insertableColumns is null)
                {
                    _insertableColumns = Columns.Where(column => !column.IsComputed && !column.IsIdentity && column.Mode.CanInsert()).ToArray();
                }
                return _insertableColumns;
            }
        }

        /// <summary>
        /// 获取可更新的列定义数组，排除计算列、主键列和不可更新的列。
        /// </summary>
        public ColumnDefinition[] UpdatableColumns
        {
            get
            {
                if (_updatableColumns is null)
                {
                    _updatableColumns = Columns.Where(column => !column.IsComputed && !column.IsPrimaryKey && column.Mode.CanUpdate()).ToArray();
                }
                return _updatableColumns;
            }
        }

        /// <summary>
        /// 识别列
        /// </summary>
        public ColumnDefinition? IdentityColumn
        {
            get
            {
                if (_dentityColumn is null) _dentityColumn = Columns.FirstOrDefault(col => col.IsIdentity);
                return _dentityColumn;
            }
        }

        /// <summary>
        /// 时间戳列（用于乐观并发控制）
        /// </summary>
        public ColumnDefinition? TimestampColumn
        {
            get
            {
                if (_timestampColumn is null) _timestampColumn = Columns.FirstOrDefault(col => col.IsTimestamp);
                return _timestampColumn;
            }
        }

        /// <summary>
        /// 获取或设置该表的固定筛选条件。
        /// </summary>
        public LogicExpr? ConstFilter { get; set; }

        /// <summary>
        /// 获取或设置该表的索引定义集合（对应类级 <see cref="TableIndexAttribute"/> 声明的联合索引）。
        /// 由列级 <see cref="ColumnAttribute.IsIndex"/> / <see cref="ColumnAttribute.IsUnique"/> 生成的单列索引不在其中。
        /// </summary>
        public IReadOnlyList<IndexDefinition> Indexes { get; set; } = Array.Empty<IndexDefinition>();

        /// <summary>
        /// 根据属性名获取对应的列定义，忽略大小写。
        /// </summary>
        /// <param name="propertyName">属性名称。</param>
        /// <returns>列定义，若不存在则返回null。</returns>
        public new ColumnDefinition? GetColumn(string propertyName)
        {
            return base.GetColumn(propertyName) as ColumnDefinition;
        }
    }
}
