using System;
using System.Collections.Generic;
using System.Linq;
using LiteOrm.Common;
using LiteOrm.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 联合索引（<see cref="TableIndexAttribute"/> / <see cref="IndexDefinition"/>）元数据与 SQL 生成测试。
    /// </summary>
    public class CompositeIndexTests
    {
        [Fact]
        public void TableIndexAttribute_WithPropertyNames_ShouldStoreOrderAndDefaults()
        {
            var attribute = new TableIndexAttribute("TenantId", "OrderDate", "Code");

            Assert.Equal(new[] { "TenantId", "OrderDate", "Code" }, attribute.PropertyNames);
            Assert.Null(attribute.Name);
            Assert.False(attribute.IsUnique);
        }

        [Fact]
        public void TableIndexAttribute_WithNullPropertyNames_ShouldBeEmpty()
        {
            var attribute = new TableIndexAttribute((string[])null!);

            Assert.Empty(attribute.PropertyNames);
        }

        [Fact]
        public void AttributeProvider_BuildsCompositeIndexDefinitions_ResolvingColumnNames()
        {
            var table = new AttributeTableInfoProvider().GetTableDefinition(typeof(CompositeIndexModel))!;

            Assert.Equal(3, table.Indexes.Count);

            var first = table.Indexes[0];
            Assert.Null(first.Name);
            Assert.False(first.IsUnique);
            Assert.Equal(new[] { "db_tenant_id", "db_order_date" }, first.Columns);

            var second = table.Indexes[1];
            Assert.Equal("UX_CompositeIndexModel_Code", second.Name);
            Assert.True(second.IsUnique);
            Assert.Equal(new[] { "db_code" }, second.Columns);

            var third = table.Indexes[2];
            Assert.Null(third.Name);
            Assert.False(third.IsUnique);
            Assert.Equal(new[] { "Region", "Status" }, third.Columns);
        }

        [Fact]
        public void AttributeProvider_WithUnknownIndexColumn_ThrowsArgumentException()
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                new AttributeTableInfoProvider().GetTableDefinition(typeof(CompositeIndexMissingColumnModel)));

            Assert.Contains("MissingColumn", ex.Message);
        }

        [Fact]
        public void AttributeProvider_WithComputedIndexColumn_ThrowsArgumentException()
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                new AttributeTableInfoProvider().GetTableDefinition(typeof(CompositeIndexComputedColumnModel)));

            Assert.Contains("computed column", ex.Message);
        }

        [Fact]
        public void AttributeProvider_WithEmptyTableIndex_ThrowsArgumentException()
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                new AttributeTableInfoProvider().GetTableDefinition(typeof(CompositeIndexEmptyModel)));

            Assert.Contains("at least one column", ex.Message);
        }

        [Fact]
        public void CommonTableInfoProvider_WithIndexInfo_ResolvesColumnNames()
        {
            var provider = new CommonTableInfoProvider();
            provider.Register(new TableInfo(
                typeof(CompositeIndexModel),
                "CompositeIndexModel",
                null,
                SyncTableMode.Never,
                new List<ColumnInfo>
                {
                    new ColumnInfo { PropertyName = nameof(CompositeIndexModel.Id), ColumnName = "Id", IsPrimaryKey = true },
                    new ColumnInfo { PropertyName = nameof(CompositeIndexModel.TenantId), ColumnName = "db_tenant_id" },
                    new ColumnInfo { PropertyName = nameof(CompositeIndexModel.OrderDate), ColumnName = "db_order_date" }
                })
            {
                Indexes = new[]
                {
                    new IndexInfo
                    {
                        Name = "IX_Aot_Tenant_Date",
                        PropertyNames = new[] { nameof(CompositeIndexModel.TenantId), nameof(CompositeIndexModel.OrderDate) },
                        IsUnique = true
                    }
                }
            });

            var table = provider.GetTableDefinition(typeof(CompositeIndexModel))!;

            var index = Assert.Single(table.Indexes);
            Assert.Equal("IX_Aot_Tenant_Date", index.Name);
            Assert.True(index.IsUnique);
            Assert.Equal(new[] { "db_tenant_id", "db_order_date" }, index.Columns);
        }

        [Fact]
        public void SqlBuilder_BuildCreateIndexSql_WithCompositeIndex_UsesDefaultName()
        {
            var index = new IndexDefinition(null, new[] { "TenantId", "OrderDate" });

            var sql = SQLiteBuilder.Instance.BuildCreateIndexSql("Orders", index);

            Assert.Equal(
                "CREATE INDEX \"IX_Orders_TenantId_OrderDate\" ON \"Orders\" (\"TenantId\", \"OrderDate\")",
                sql);
        }

        [Fact]
        public void SqlBuilder_BuildCreateIndexSql_WithNamedUniqueIndex_UsesProvidedName()
        {
            var index = new IndexDefinition("UX_Orders_Tenant_Code", new[] { "TenantId", "Code" }, isUnique: true);

            var sql = SQLiteBuilder.Instance.BuildCreateIndexSql("Orders", index);

            Assert.Equal(
                "CREATE UNIQUE INDEX \"UX_Orders_Tenant_Code\" ON \"Orders\" (\"TenantId\", \"Code\")",
                sql);
        }

        [Fact]
        public void SqlBuilder_BuildCreateIndexSql_WithColumnDefinition_RemainsCompatible()
        {
            var table = new AttributeTableInfoProvider().GetTableDefinition(typeof(CompositeIndexModel))!;
            var idColumn = table.GetColumn(nameof(CompositeIndexModel.Id))!;

            var sql = SQLiteBuilder.Instance.BuildCreateIndexSql("CompositeIndexModel", idColumn);

            Assert.Equal(
                "CREATE INDEX \"IX_CompositeIndexModel_Id\" ON \"CompositeIndexModel\" (\"Id\")",
                sql);
        }

        [Fact]
        public void SqlBuilder_BuildCreateIndexSql_WithEmptyColumns_ThrowsArgumentException()
        {
            var index = new IndexDefinition("IX_Empty", Array.Empty<string>());

            Assert.Throws<ArgumentException>(() => SQLiteBuilder.Instance.BuildCreateIndexSql("Orders", index));
        }
    }

    /// <summary>
    /// SQLite 下联合索引建表/同步的端到端测试。
    /// </summary>
    [Collection("Database")]
    public class CompositeIndexDatabaseTests : TestBase
    {
        private readonly DAOContextPool _pool;

        public CompositeIndexDatabaseTests(DatabaseFixture fixture) : base(fixture)
        {
            _pool = ServiceProvider.GetRequiredService<DAOContextPoolFactory>().GetPool("SQLite")!;
        }

        [Fact]
        public void EnsureTable_CreatesCompositeIndexes_InDeclaredColumnOrder()
        {
            _pool.DatabaseSync.ClearTableCache();
            var context = _pool.PeekContext();
            try
            {
                DropTable(context, CompositeIndexSyncModel.TableName);
                _pool.DatabaseSync.EnsureTable(context, typeof(CompositeIndexSyncModel));

                var indexes = GetIndexes(context, CompositeIndexSyncModel.TableName);

                var composite = indexes.Single(i => i.Name == "IX_CompositeIndexSyncModel_Tenant_Date");
                Assert.False(composite.IsUnique);
                Assert.Equal(new[] { "TenantId", "OrderDate" }, composite.Columns);

                var unique = indexes.Single(i => i.Name == "UX_CompositeIndexSyncModel_Tenant_Code");
                Assert.True(unique.IsUnique);
                Assert.Equal(new[] { "TenantId", "Code" }, unique.Columns);

                var defaultNamed = indexes.Single(i => i.Name == "IX_CompositeIndexSyncModel_Region_Status");
                Assert.False(defaultNamed.IsUnique);
                Assert.Equal(new[] { "Region", "Status" }, defaultNamed.Columns);
            }
            finally
            {
                DropTable(context, CompositeIndexSyncModel.TableName);
                _pool.ReturnContext(context);
            }
        }

        [Fact]
        public void EnsureTable_ExistingTableWithoutIndexes_CreatesCompositeIndexes()
        {
            const string tableName = CompositeIndexExistingSyncModel.TableName;
            _pool.DatabaseSync.ClearTableCache();
            var context = _pool.PeekContext();
            try
            {
                DropTable(context, tableName);
                using (var create = context.CreateCommand())
                {
                    create.CommandText = $"CREATE TABLE \"{tableName}\" (\"Id\" INTEGER PRIMARY KEY, \"TenantId\" INTEGER, \"OrderDate\" TEXT, \"Code\" TEXT)";
                    create.ExecuteNonQuery();
                }

                _pool.DatabaseSync.EnsureTable(context, typeof(CompositeIndexExistingSyncModel));

                var indexes = GetIndexes(context, tableName);
                var composite = indexes.Single(i => i.Name == "UX_CompositeIndexExistingSyncModel_Tenant_Code");
                Assert.True(composite.IsUnique);
                Assert.Equal(new[] { "TenantId", "Code" }, composite.Columns);
            }
            finally
            {
                DropTable(context, tableName);
                _pool.ReturnContext(context);
            }
        }

        private static void DropTable(DAOContext context, string tableName)
        {
            using var cmd = context.CreateCommand();
            cmd.CommandText = $"DROP TABLE IF EXISTS \"{tableName}\"";
            cmd.ExecuteNonQuery();
        }

        private static List<(string Name, bool IsUnique, string[] Columns)> GetIndexes(DAOContext context, string tableName)
        {
            var result = new List<(string Name, bool IsUnique, string[] Columns)>();
            var indexNames = new List<(string Name, bool IsUnique)>();
            using (var cmd = context.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA index_list('{tableName}')";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string name = reader.GetString(1);
                    bool isUnique = reader.GetInt32(2) != 0;
                    indexNames.Add((name, isUnique));
                }
            }

            foreach (var (name, isUnique) in indexNames)
            {
                var columns = new List<string>();
                using (var cmd = context.CreateCommand())
                {
                    cmd.CommandText = $"PRAGMA index_info('{name}')";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        if (!reader.IsDBNull(2))
                            columns.Add(reader.GetString(2));
                    }
                }
                result.Add((name, isUnique, columns.ToArray()));
            }
            return result;
        }
    }

    [Table("CompositeIndexModel", SyncTable = SyncTableMode.Never)]
    [TableIndex("TenantId", "OrderDate")]
    [TableIndex("Code", Name = "UX_CompositeIndexModel_Code", IsUnique = true)]
    [TableIndex("Region,Status")]
    public class CompositeIndexModel
    {
        [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
        public int Id { get; set; }

        [Column("db_tenant_id")]
        public int TenantId { get; set; }

        [Column("db_order_date")]
        public DateTime OrderDate { get; set; }

        [Column("db_code")]
        public string? Code { get; set; }

        [Column("Region")]
        public string? Region { get; set; }

        [Column("Status")]
        public int Status { get; set; }
    }

    [Table("CompositeIndexMissingColumnModel", SyncTable = SyncTableMode.Never)]
    [TableIndex("MissingColumn")]
    public class CompositeIndexMissingColumnModel
    {
        [Column("Id", IsPrimaryKey = true)]
        public int Id { get; set; }
    }

    [Table("CompositeIndexComputedColumnModel", SyncTable = SyncTableMode.Never)]
    [TableIndex("Computed")]
    public class CompositeIndexComputedColumnModel
    {
        [Column("Id", IsPrimaryKey = true)]
        public int Id { get; set; }

        [Column("Computed", Expression = "{Id} * 2")]
        public int Computed { get; set; }
    }

    [Table("CompositeIndexEmptyModel", SyncTable = SyncTableMode.Never)]
    [TableIndex]
    public class CompositeIndexEmptyModel
    {
        [Column("Id", IsPrimaryKey = true)]
        public int Id { get; set; }
    }

    [Table("CompositeIndexSyncModel")]
    [TableIndex("TenantId", "OrderDate", Name = "IX_CompositeIndexSyncModel_Tenant_Date")]
    [TableIndex("TenantId", "Code", Name = "UX_CompositeIndexSyncModel_Tenant_Code", IsUnique = true)]
    [TableIndex("Region", "Status")]
    public class CompositeIndexSyncModel
    {
        public const string TableName = "CompositeIndexSyncModel";

        [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
        public int Id { get; set; }

        [Column("TenantId")]
        public int TenantId { get; set; }

        [Column("OrderDate")]
        public DateTime OrderDate { get; set; }

        [Column("Code")]
        public string? Code { get; set; }

        [Column("Region")]
        public string? Region { get; set; }

        [Column("Status")]
        public int Status { get; set; }
    }

    [Table("CompositeIndexExistingSyncModel")]
    [TableIndex("TenantId", "Code", Name = "UX_CompositeIndexExistingSyncModel_Tenant_Code", IsUnique = true)]
    public class CompositeIndexExistingSyncModel
    {
        public const string TableName = "CompositeIndexExistingSyncModel";

        [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
        public int Id { get; set; }

        [Column("TenantId")]
        public int TenantId { get; set; }

        [Column("OrderDate")]
        public DateTime OrderDate { get; set; }

        [Column("Code")]
        public string? Code { get; set; }
    }
}
