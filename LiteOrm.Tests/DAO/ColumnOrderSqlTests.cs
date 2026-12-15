using System;
using System.Linq;
using System.Threading.Tasks;

using LiteOrm.Common;
using LiteOrm.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 列顺序的 SQL 基线（Phase 0）：<c>[PropertyOrder]</c> 生效后，
    /// INSERT 的列顺序、参数顺序，以及 SELECT 的字段顺序都要与 <see cref="SqlTable.SelectColumns"/> 一致。
    /// 使用真实 SQLite 内存库验证读写链路，数据库用例随 <c>Database</c> 集合串行执行。
    /// </summary>
    [Collection("Database")]
    public class ColumnOrderSqlTests : TestBase
    {
        public ColumnOrderSqlTests(DatabaseFixture fixture) : base(fixture) { }

        [Fact]
        public void MakeInsertSql_OrdersColumnsAndParametersByPropertyOrder()
        {
            var dao = new ColumnOrderProbeDAO(ServiceProvider.GetRequiredService<SessionManager>());

            PreparedSql prepared = dao.BuildInsertSql();

            Assert.Equal(
                "INSERT INTO \"ColumnOrderProbes\" (\"Code\",\"Id\",\"Name\",\"Amount\") \nVALUES (@0,@1,@2,@3)",
                prepared.Sql);
            Assert.Equal(["0", "1", "2", "3"], prepared.Params.Select(param => param.Name));
        }

        [Fact]
        public async Task SelectFields_MatchSelectColumnsOrder_AndReadBackValues()
        {
            var ct = TestContext.Current.CancellationToken;
            var sessionManager = ServiceProvider.GetRequiredService<SessionManager>();
            var objectDao = new ColumnOrderProbeDAO(sessionManager);
            var viewDao = new ColumnOrderProbeViewDAO(sessionManager);

            var probe = new ColumnOrderProbe { Id = 7301, Code = "C-7301", Name = "ColumnOrder", Amount = 42 };

            try
            {
                Assert.True(objectDao.Insert(probe));

                Assert.Equal(
                    [nameof(ColumnOrderProbe.Code), nameof(ColumnOrderProbe.Id),
                     nameof(ColumnOrderProbe.Name), nameof(ColumnOrderProbe.Amount)],
                    viewDao.Table.SelectColumns.Select(column => column.PropertyName));

                // SELECT 字段列表按 SelectColumns 顺序生成，视图查询字段带默认表别名 T0
                PreparedSql prepared = viewDao.BuildGetObjectSql();
                string expectedFields = string.Join(",", viewDao.Table.SelectColumns.Select(
                    column => viewDao.SqlBuilder.ToSqlName($"{Constants.DefaultTableAlias}.{column.Name}")));
                Assert.StartsWith($"SELECT {expectedFields} \nFROM ", prepared.Sql);

                var loaded = await viewDao.GetObject(probe.Id).FirstOrDefaultAsync(ct);
                Assert.NotNull(loaded);
                Assert.Equal(probe.Code, loaded!.Code);
                Assert.Equal(probe.Id, loaded.Id);
                Assert.Equal(probe.Name, loaded.Name);
                Assert.Equal(probe.Amount, loaded.Amount);
            }
            finally
            {
                objectDao.DeleteByKeys(probe.Id);
            }
        }

        private sealed class ColumnOrderProbeDAO : ObjectDAO<ColumnOrderProbe>
        {
            public ColumnOrderProbeDAO(SessionManager sessionManager) : base(sessionManager) { }

            public PreparedSql BuildInsertSql() => MakeInsertSql();
        }

        private sealed class ColumnOrderProbeViewDAO : ObjectViewDAO<ColumnOrderProbe>
        {
            public ColumnOrderProbeViewDAO(SessionManager sessionManager) : base(sessionManager) { }

            public PreparedSql BuildGetObjectSql() => MakeGetObjectSql();
        }
    }

    /// <summary>
    /// 列顺序探针模型：属性声明顺序为 Id / Name / Code / Amount，
    /// <c>[PropertyOrder]</c> 指定的顺序为 Code(10) / Id(20) / Name(30) / Amount(40)。
    /// </summary>
    [Table("ColumnOrderProbes")]
    public class ColumnOrderProbe
    {
        [PropertyOrder(20)]
        [Column("Id", IsPrimaryKey = true)]
        public int Id { get; set; }

        [PropertyOrder(30)]
        [Column("Name", AllowNull = true)]
        public string? Name { get; set; }

        [PropertyOrder(10)]
        [Column("Code", AllowNull = true)]
        public string? Code { get; set; }

        [PropertyOrder(40)]
        [Column("Amount")]
        public int Amount { get; set; }
    }
}
