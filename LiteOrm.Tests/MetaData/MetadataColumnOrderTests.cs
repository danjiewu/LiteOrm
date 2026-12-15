using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using LiteOrm.Common;
using Xunit;

namespace LiteOrm.Common.UnitTests
{
    /// <summary>
    /// 元数据列顺序基线（Phase 0）。
    /// <para>
    /// 本阶段只锁定现有行为，不修改产品代码：
    /// <list type="bullet">
    /// <item><c>[PropertyOrder]</c> 已由 <see cref="AttributeTableInfoProvider"/> 通过 <see cref="AttributeUtil.SortProperty"/> 生效；
    /// <see cref="CommonTableInfoProvider"/> 目前只按注册的 <see cref="TableInfo.Columns"/> 顺序建列，尚不认识 <c>[PropertyOrder]</c>。</item>
    /// <item>给 <see cref="ColumnInfo"/> 增加 <c>Order</c>（3a/3b）之后才成立的断言，先用 <see cref="FactAttribute.Skip"/> 挂起。</item>
    /// </list>
    /// </para>
    /// </summary>
    public class MetadataColumnOrderTests
    {
        [Fact]
        public void PropertyOrder_OrderBeforeAfter_DefineViewSelectColumnsOrder()
        {
            var view = new AttributeTableInfoProvider().GetTableView(typeof(PropertyOrderView))!;

            string[] expected = [nameof(PropertyOrderView.Zeta), nameof(PropertyOrderView.Beta), nameof(PropertyOrderView.Alpha),
                nameof(PropertyOrderView.Gamma), nameof(PropertyOrderView.Delta), nameof(PropertyOrderView.Epsilon)];

            Assert.Equal(expected, view.Definition.Columns.Select(column => column.PropertyName));
            Assert.Equal(expected, view.SelectColumns.Select(column => column.PropertyName));
        }

        [Fact]
        public void WithoutPropertyOrder_KeepsDeclarationOrder()
        {
            var view = new AttributeTableInfoProvider().GetTableView(typeof(PlainOrderView))!;

            string[] expected = [nameof(PlainOrderView.First), nameof(PlainOrderView.Second),
                nameof(PlainOrderView.Third), nameof(PlainOrderView.Fourth)];

            Assert.Equal(expected, view.Definition.Columns.Select(column => column.PropertyName));
            Assert.Equal(expected, view.SelectColumns.Select(column => column.PropertyName));
        }

        [Fact]
        public void ForeignColumn_ProjectionColumnKeepsDeclaredPosition()
        {
            var view = new AttributeTableInfoProvider().GetTableView(typeof(ForeignProjectionView))!;

            Assert.Equal(
                [nameof(ForeignProjectionView.Id), nameof(ForeignProjectionView.DeptCode),
                 nameof(ForeignProjectionView.DeptName), nameof(ForeignProjectionView.Note)],
                view.SelectColumns.Select(column => column.PropertyName));

            // 投影列仍是 ForeignColumn，且位置就是它在实体上的声明位置（外键列之后、普通列之前）
            Assert.IsType<ForeignColumn>(view.GetColumn(nameof(ForeignProjectionView.DeptName)));
            Assert.Equal(2, view.SelectColumns.ToList().FindIndex(column => column.PropertyName == nameof(ForeignProjectionView.DeptName)));
        }

        /// <summary>
        /// 继承属性顺序基线：当前两个提供者都是“派生类声明的属性在前、基类属性在后”。
        /// 这里分别记录两边现状；3a/3b 若调整顺序，需同步更新本基线，而不是为了让测试通过去改产品代码。
        /// </summary>
        [Fact]
        public void InheritedProperties_RecordCurrentOrderForBothProviders()
        {
            string[] expected = [nameof(InheritedOrderView.DerivedAlpha), nameof(InheritedOrderView.DerivedBeta),
                nameof(InheritedOrderBase.BaseAlpha), nameof(InheritedOrderBase.BaseBeta)];

            var attributeView = new AttributeTableInfoProvider().GetTableView(typeof(InheritedOrderView))!;
            Assert.Equal(expected, attributeView.Definition.Columns.Select(column => column.PropertyName));
            Assert.Equal(expected, attributeView.SelectColumns.Select(column => column.PropertyName));

            // 源生成器按“派生类型到基类”逐层收集属性，手工按同样顺序注册元数据即可还原编译期产物
            var aotProvider = new CommonTableInfoProvider();
            aotProvider.Register(new TableInfo(
                typeof(InheritedOrderView),
                "MetadataInheritedOrderViews",
                null,
                SyncTableMode.Never,
                new List<ColumnInfo>
                {
                    CreateColumnInfo(nameof(InheritedOrderView.DerivedAlpha)),
                    CreateColumnInfo(nameof(InheritedOrderView.DerivedBeta)),
                    CreateColumnInfo(nameof(InheritedOrderBase.BaseAlpha)),
                    CreateColumnInfo(nameof(InheritedOrderBase.BaseBeta))
                }));

            var aotView = aotProvider.GetTableView(typeof(InheritedOrderView))!;
            Assert.Equal(expected, aotView.Definition.Columns.Select(column => column.PropertyName));
            Assert.Equal(expected, aotView.SelectColumns.Select(column => column.PropertyName));
        }

        /// <summary>
        /// 全 0 Order（当前即默认值）的 <see cref="TableInfo"/> 不重排输入顺序：
        /// <see cref="TableDefinition.Columns"/> 与 <see cref="TableView.SelectColumns"/> 都保持注册顺序。
        /// </summary>
        [Fact]
        public void ManualTableInfoWithDefaultOrder_KeepsRegisteredColumnOrder()
        {
            var provider = new CommonTableInfoProvider();
            provider.Register(new TableInfo(
                typeof(ManualOrderEntity),
                "MetadataManualOrderEntities",
                null,
                SyncTableMode.Never,
                new List<ColumnInfo>
                {
                    CreateColumnInfo(nameof(ManualOrderEntity.Gamma)),
                    CreateColumnInfo(nameof(ManualOrderEntity.Alpha)),
                    CreateColumnInfo(nameof(ManualOrderEntity.Delta)),
                    CreateColumnInfo(nameof(ManualOrderEntity.Beta))
                }));

            string[] expected = [nameof(ManualOrderEntity.Gamma), nameof(ManualOrderEntity.Alpha),
                nameof(ManualOrderEntity.Delta), nameof(ManualOrderEntity.Beta)];

            var definition = provider.GetTableDefinition(typeof(ManualOrderEntity))!;
            Assert.Equal(expected, definition.Columns.Select(column => column.PropertyName));

            var view = provider.GetTableView(typeof(ManualOrderEntity))!;
            Assert.Equal(expected, view.SelectColumns.Select(column => column.PropertyName));
        }

        /// <summary>
        /// <c>[PropertyOrder]</c> 让表定义列重排后，插入列与更新列跟随同一顺序（现有 Attribute 路径行为）。
        /// </summary>
        [Fact]
        public void PropertyOrder_ReordersInsertableAndUpdatableColumns()
        {
            var definition = new AttributeTableInfoProvider().GetTableDefinition(typeof(PropertyOrderWritableEntity))!;

            Assert.Equal(
                [nameof(PropertyOrderWritableEntity.Code), nameof(PropertyOrderWritableEntity.Amount),
                 nameof(PropertyOrderWritableEntity.Name), nameof(PropertyOrderWritableEntity.Id)],
                definition.Columns.Select(column => column.PropertyName));

            Assert.Equal(
                [nameof(PropertyOrderWritableEntity.Code), nameof(PropertyOrderWritableEntity.Amount),
                 nameof(PropertyOrderWritableEntity.Name), nameof(PropertyOrderWritableEntity.Id)],
                definition.InsertableColumns.Select(column => column.PropertyName));

            Assert.Equal(
                [nameof(PropertyOrderWritableEntity.Code), nameof(PropertyOrderWritableEntity.Amount),
                 nameof(PropertyOrderWritableEntity.Name)],
                definition.UpdatableColumns.Select(column => column.PropertyName));
        }

        /// <summary>
        /// 待启用：显式乱序 Order 时，表定义列与视图 SELECT 列同步按升序稳定重排。
        /// 依赖 <see cref="ColumnInfo"/> 新增 <c>Order</c>（3a/3b），当前属性尚不存在，故挂起。
        /// </summary>
        [Fact(Skip = "待启用：ColumnInfo.Order 落地（3a/3b）后移除 Skip")]
        public void ExplicitOrder_ReordersDefinitionAndViewColumnsTogether()
        {
            var provider = new CommonTableInfoProvider();
            provider.Register(new TableInfo(
                typeof(ManualOrderEntity),
                "MetadataManualOrderEntities",
                null,
                SyncTableMode.Never,
                new List<ColumnInfo>
                {
                    CreateColumnInfo(nameof(ManualOrderEntity.Alpha), 30),
                    CreateColumnInfo(nameof(ManualOrderEntity.Beta), 10),
                    CreateColumnInfo(nameof(ManualOrderEntity.Gamma), 20),
                    CreateColumnInfo(nameof(ManualOrderEntity.Delta), 20)
                }));

            string[] expected = [nameof(ManualOrderEntity.Beta), nameof(ManualOrderEntity.Gamma),
                nameof(ManualOrderEntity.Delta), nameof(ManualOrderEntity.Alpha)];

            var definition = provider.GetTableDefinition(typeof(ManualOrderEntity))!;
            Assert.Equal(expected, definition.Columns.Select(column => column.PropertyName));

            var view = provider.GetTableView(typeof(ManualOrderEntity))!;
            Assert.Equal(expected, view.SelectColumns.Select(column => column.PropertyName));
        }

        /// <summary>
        /// 待启用：插入列 / 更新列跟随显式 Order（更新列仍排除主键）。
        /// 依赖 <see cref="ColumnInfo"/> 新增 <c>Order</c>（3a/3b），当前属性尚不存在，故挂起。
        /// </summary>
        [Fact(Skip = "待启用：ColumnInfo.Order 落地（3a/3b）后移除 Skip")]
        public void ExplicitOrder_ReordersInsertableAndUpdatableColumns()
        {
            var provider = new CommonTableInfoProvider();
            provider.Register(new TableInfo(
                typeof(ManualOrderWritableEntity),
                "MetadataManualOrderWritableEntities",
                null,
                SyncTableMode.Never,
                new List<ColumnInfo>
                {
                    CreateColumnInfo(nameof(ManualOrderWritableEntity.Id), 40, isPrimaryKey: true),
                    CreateColumnInfo(nameof(ManualOrderWritableEntity.Name), 30),
                    CreateColumnInfo(nameof(ManualOrderWritableEntity.Code), 10),
                    CreateColumnInfo(nameof(ManualOrderWritableEntity.Amount), 20)
                }));

            var definition = provider.GetTableDefinition(typeof(ManualOrderWritableEntity))!;

            Assert.Equal(
                [nameof(ManualOrderWritableEntity.Code), nameof(ManualOrderWritableEntity.Amount),
                 nameof(ManualOrderWritableEntity.Name), nameof(ManualOrderWritableEntity.Id)],
                definition.InsertableColumns.Select(column => column.PropertyName));

            Assert.Equal(
                [nameof(ManualOrderWritableEntity.Code), nameof(ManualOrderWritableEntity.Amount),
                 nameof(ManualOrderWritableEntity.Name)],
                definition.UpdatableColumns.Select(column => column.PropertyName));
        }

        private static ColumnInfo CreateColumnInfo(string propertyName, int? order = null, bool isPrimaryKey = false)
        {
            var columnInfo = new ColumnInfo
            {
                PropertyName = propertyName,
                ColumnName = propertyName,
                IsPrimaryKey = isPrimaryKey
            };
            if (order.HasValue) SetColumnOrder(columnInfo, order.Value);
            return columnInfo;
        }

        /// <summary>
        /// 通过反射写入 <c>ColumnInfo.Order</c>：Phase 0 阶段该属性尚未实现，待 3a/3b 落地后挂起的用例可直接启用。
        /// </summary>
        private static void SetColumnOrder(ColumnInfo columnInfo, int order)
        {
            PropertyInfo? orderProperty = typeof(ColumnInfo).GetProperty("Order", BindingFlags.Public | BindingFlags.Instance);
            if (orderProperty is null)
                throw new InvalidOperationException("ColumnInfo.Order 尚未实现（Phase 3a/3b 落地后本用例方可启用）。");
            orderProperty.SetValue(columnInfo, order);
        }

        [Table("MetadataPropertyOrderViews", SyncTable = SyncTableMode.Never)]
        private class PropertyOrderView
        {
            [PropertyOrder(2)]
            [Column("Alpha")]
            public string? Alpha { get; set; }

            [PropertyOrder(1)]
            [Column("Beta")]
            public string? Beta { get; set; }

            [PropertyOrder(10, After = nameof(Beta))]
            [Column("Gamma")]
            public string? Gamma { get; set; }

            [PropertyOrder(100, Before = nameof(Epsilon))]
            [Column("Delta")]
            public string? Delta { get; set; }

            [PropertyOrder(0)]
            [Column("Epsilon")]
            public string? Epsilon { get; set; }

            [Column("Zeta")]
            public string? Zeta { get; set; }
        }

        [Table("MetadataPlainOrderViews", SyncTable = SyncTableMode.Never)]
        private class PlainOrderView
        {
            [Column("First")]
            public string? First { get; set; }

            [Column("Second")]
            public string? Second { get; set; }

            [Column("Third")]
            public string? Third { get; set; }

            [Column("Fourth")]
            public string? Fourth { get; set; }
        }

        [Table("MetadataForeignProjectionViews", SyncTable = SyncTableMode.Never)]
        [TableJoin(typeof(ForeignProjectionDept), nameof(ForeignProjectionView.DeptCode), Alias = "Dept", PrimeKeys = nameof(ForeignProjectionDept.Code))]
        private class ForeignProjectionView
        {
            [Column("Id", IsPrimaryKey = true)]
            public int Id { get; set; }

            [Column("DeptCode")]
            public string DeptCode { get; set; } = string.Empty;

            [ForeignColumn("Dept", Property = nameof(ForeignProjectionDept.Name))]
            public string? DeptName { get; set; }

            [Column("Note")]
            public string? Note { get; set; }
        }

        [Table("MetadataForeignProjectionDepts", SyncTable = SyncTableMode.Never)]
        private class ForeignProjectionDept
        {
            [Column("Id", IsPrimaryKey = true)]
            public int Id { get; set; }

            [Column("Code")]
            public string Code { get; set; } = string.Empty;

            [Column("Name")]
            public string Name { get; set; } = string.Empty;
        }

        [Table("MetadataInheritedOrderViews", SyncTable = SyncTableMode.Never)]
        private class InheritedOrderBase
        {
            [Column("BaseAlpha")]
            public string? BaseAlpha { get; set; }

            [Column("BaseBeta")]
            public int BaseBeta { get; set; }
        }

        private class InheritedOrderView : InheritedOrderBase
        {
            [Column("DerivedAlpha")]
            public string? DerivedAlpha { get; set; }

            [Column("DerivedBeta")]
            public int DerivedBeta { get; set; }
        }

        [Table("MetadataPropertyOrderWritableEntities", SyncTable = SyncTableMode.Never)]
        private class PropertyOrderWritableEntity
        {
            [PropertyOrder(40)]
            [Column("Id", IsPrimaryKey = true)]
            public int Id { get; set; }

            [PropertyOrder(30)]
            [Column("Name")]
            public string? Name { get; set; }

            [PropertyOrder(10)]
            [Column("Code")]
            public string? Code { get; set; }

            [PropertyOrder(20)]
            [Column("Amount")]
            public int Amount { get; set; }
        }

        private class ManualOrderEntity
        {
            public string? Alpha { get; set; }

            public string? Beta { get; set; }

            public string? Gamma { get; set; }

            public string? Delta { get; set; }
        }

        private class ManualOrderWritableEntity
        {
            public int Id { get; set; }

            public string? Name { get; set; }

            public string? Code { get; set; }

            public int Amount { get; set; }
        }
    }
}
