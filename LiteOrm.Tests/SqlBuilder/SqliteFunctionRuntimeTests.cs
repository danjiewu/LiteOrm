using LiteOrm.Common;
using LiteOrm.Service;
using LiteOrm.Tests.Infrastructure;
using LiteOrm.Tests.Models;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// SQLite 方言函数与批量 SQL 的运行时回归测试（在 SQLite 测试库上执行）。
    /// </summary>
    [Collection("Database")]
    public class SqliteFunctionRuntimeTests : TestBase
    {
        public SqliteFunctionRuntimeTests(DatabaseFixture fixture) : base(fixture) { }

        [Fact]
        public async Task AddDays_PreservesTimeAndMilliseconds()
        {
            var ct = TestContext.Current.CancellationToken;
            var userService = ServiceProvider.GetRequiredService<IEntityServiceAsync<TestUser>>();
            var dataViewDao = ServiceProvider.GetRequiredService<DataViewDAO<TestUser>>();

            var user = new TestUser { Name = "AddDaysTest", Age = 20, CreateTime = new DateTime(2026, 12, 27, 15, 30, 0, 123) };
            await userService.InsertAsync(user, ct);

            var query = Expr.From(typeof(TestUser))
                .Where(Expr.Prop("Id") == user.Id)
                .Select(Expr.Func("AddDays", Expr.Prop("CreateTime"), Expr.Const(3)).As("NewTime"));
            var dt = await dataViewDao.Search(query).GetResultAsync(ct);

            Assert.NotNull(dt);
            Assert.Single(dt.Rows.Cast<DataRow>());
            Assert.Equal("2026-12-30 15:30:00.123", dt.Rows[0]["NewTime"]?.ToString());
        }

        [Fact]
        public async Task Format_WithMillisecondsAndNonPaddedTokens_ReturnsExpectedText()
        {
            var ct = TestContext.Current.CancellationToken;
            var userService = ServiceProvider.GetRequiredService<IEntityServiceAsync<TestUser>>();
            var dataViewDao = ServiceProvider.GetRequiredService<DataViewDAO<TestUser>>();

            var user = new TestUser { Name = "FormatMillisecondTest", Age = 21, CreateTime = new DateTime(2024, 6, 5, 8, 7, 6, 123) };
            await userService.InsertAsync(user, ct);

            var query = Expr.From(typeof(TestUser))
                .Where(Expr.Prop("Id") == user.Id)
                .Select(
                    Expr.Func("Format", Expr.Prop("CreateTime"), Expr.Const("yyyy-MM-dd HH:mm:ss.fff")).As("FullTime"),
                    Expr.Func("Format", Expr.Prop("CreateTime"), Expr.Const("yyyy-M-d H:m:s")).As("ShortTime"));
            var dt = await dataViewDao.Search(query).GetResultAsync(ct);

            Assert.NotNull(dt);
            Assert.Single(dt.Rows.Cast<DataRow>());
            Assert.Equal("2024-06-05 08:07:06.123", dt.Rows[0]["FullTime"]?.ToString());
            Assert.Equal("2024-6-5 8:7:6", dt.Rows[0]["ShortTime"]?.ToString());
        }

        [Fact]
        public async Task TotalHours_HandlesMultiDayAndNegativeTimeSpan()
        {
            var ct = TestContext.Current.CancellationToken;
            var userService = ServiceProvider.GetRequiredService<IEntityServiceAsync<TestUser>>();
            var logService = ServiceProvider.GetRequiredService<IEntityServiceAsync<TestLog>>();
            var dataViewDao = ServiceProvider.GetRequiredService<DataViewDAO<TestLog>>();

            var user = new TestUser { Name = "TotalTimeSpanTest", Age = 22, CreateTime = DateTime.Now };
            await userService.InsertAsync(user, ct);

            var multiDay = new TestLog
            {
                Event = "TotalMultiDay",
                Amount = 1,
                CreateTime = new DateTime(2024, 6, 1),
                Duration = TimeSpan.FromHours(25),
                UserID = user.Id
            };
            var negative = new TestLog
            {
                Event = "TotalNegative",
                Amount = 2,
                CreateTime = new DateTime(2024, 6, 1),
                Duration = TimeSpan.FromMinutes(-90),
                UserID = user.Id
            };
            await logService.InsertAsync(multiDay, ct);
            await logService.InsertAsync(negative, ct);

            var multiDayQuery = Expr.From(typeof(TestLog), "202406")
                .Where(Expr.Prop("Event") == "TotalMultiDay")
                .Select(Expr.Func("TotalHours", Expr.Prop("Duration")).As("Hours"));
            var multiDayDt = await dataViewDao.Search(multiDayQuery).GetResultAsync(ct);
            Assert.Single(multiDayDt.Rows.Cast<DataRow>());
            Assert.InRange(Convert.ToDouble(multiDayDt.Rows[0]["Hours"]), 24.99, 25.01);

            var negativeQuery = Expr.From(typeof(TestLog), "202406")
                .Where(Expr.Prop("Event") == "TotalNegative")
                .Select(Expr.Func("TotalHours", Expr.Prop("Duration")).As("Hours"));
            var negativeDt = await dataViewDao.Search(negativeQuery).GetResultAsync(ct);
            Assert.Single(negativeDt.Rows.Cast<DataRow>());
            Assert.InRange(Convert.ToDouble(negativeDt.Rows[0]["Hours"]), -1.51, -1.49);
        }

        [Fact]
        public async Task CompositeKey_BatchUpdateOrInsert_UpdatesExistingAndInsertsNew()
        {
            var ct = TestContext.Current.CancellationToken;
            var dao = ServiceProvider.GetRequiredService<ObjectDAO<TestCompositeKeyEntity>>();
            var viewDao = ServiceProvider.GetRequiredService<ObjectViewDAO<TestCompositeKeyEntity>>();

            var existing = new TestCompositeKeyEntity { Id = 900, Code = "U1", Name = "Before", Quantity = 1 };
            Assert.True(dao.Insert(existing));
            var added = new TestCompositeKeyEntity { Id = 901, Code = "U2", Name = "New", Quantity = 2 };
            existing.Name = "After";
            existing.Quantity = 10;

            await dao.BatchUpdateOrInsertAsync(new[] { existing, added }, ct);

            var loadedExisting = await viewDao.GetObject(existing.Code, existing.Id).FirstOrDefaultAsync(ct);
            Assert.NotNull(loadedExisting);
            Assert.Equal("After", loadedExisting!.Name);
            Assert.Equal(10, loadedExisting.Quantity);

            var loadedAdded = await viewDao.GetObject(added.Code, added.Id).FirstOrDefaultAsync(ct);
            Assert.NotNull(loadedAdded);
            Assert.Equal("New", loadedAdded!.Name);
            Assert.Equal(2, loadedAdded.Quantity);
        }
    }
}
