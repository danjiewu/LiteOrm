using LiteOrm.Common;
using LiteOrm.Mcp;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpJsonContextTests
    {
        [Fact]
        public void ExprTypes_ShouldBeRegistered_AndHavePrecreatedConverters()
        {
            var exprTypes = new[]
            {
                typeof(Expr), typeof(LogicExpr), typeof(ValueTypeExpr), typeof(SqlSegment), typeof(SourceExpr),
                typeof(SelectExpr), typeof(SelectItemExpr), typeof(UpdateExpr), typeof(DeleteExpr), typeof(TableExpr),
                typeof(TableJoinExpr), typeof(FromExpr), typeof(WhereExpr), typeof(OrderByExpr), typeof(OrderByItemExpr),
                typeof(SectionExpr), typeof(GroupByExpr), typeof(HavingExpr), typeof(CommonTableExpr), typeof(AndExpr),
                typeof(OrExpr), typeof(NotExpr), typeof(LogicBinaryExpr), typeof(GenericSqlExpr), typeof(ForeignExpr),
                typeof(LambdaExpr), typeof(ValueExpr), typeof(ValueBinaryExpr), typeof(UnaryExpr), typeof(PropertyExpr),
                typeof(FunctionExpr), typeof(List<LogicExpr>), typeof(HashSet<LogicExpr>), typeof(List<Expr>),
                typeof(List<ValueTypeExpr>), typeof(List<SelectItemExpr>), typeof(List<SelectExpr>), typeof(List<TableJoinExpr>),
            };

            var factory = new ExprJsonConverterFactory();
            var options = new JsonSerializerOptions();
            foreach (var type in exprTypes)
            {
                Assert.NotNull(LiteOrmMcpJsonContext.Default.GetTypeInfo(type));
                if (typeof(Expr).IsAssignableFrom(type))
                    Assert.NotNull(factory.CreateConverter(type, options));
            }
        }

        [Fact]
        public void TypedExprDeserialization_WithMismatchedJson_ShouldThrowJsonException()
        {
            var logicTypeInfo = (JsonTypeInfo<LogicExpr>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(LogicExpr))!;
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{\"#\":\"Name\"}", logicTypeInfo));
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("18", logicTypeInfo));
        }

        [Fact]
        public void QueryRequest_WithTypedFilter_ShouldRoundTripThroughMcpJsonContext()
        {
            var request = new QueryRequest
            {
                Entity = "SqliteTestUser",
                Filter = Expr.Prop("Name") == "alice",
                IncludeTotal = true,
            };
            var typeInfo = (JsonTypeInfo<QueryRequest>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(QueryRequest))!;

            var json = JsonSerializer.Serialize(request, typeInfo);
            var roundTripped = JsonSerializer.Deserialize(json, typeInfo);

            Assert.NotNull(roundTripped);
            Assert.Equal("SqliteTestUser", roundTripped!.Entity);
            Assert.NotNull(roundTripped.Filter);
            Assert.Equal(request.Filter, roundTripped.Filter);
            Assert.True(roundTripped.IncludeTotal);
        }

        [Fact]
        public void DynamicQueryRequest_WithTypedSelectExpr_ShouldRoundTripThroughMcpJsonContext()
        {
            var selectExpr = new SelectExpr(
                new SectionExpr(
                    new OrderByExpr(
                        new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), Expr.Prop("Age") >= 18),
                        new OrderByItemExpr(Expr.Prop("Age"), false)),
                    0, 10),
                Expr.Prop("Name").As("UserName"),
                Expr.Prop("Age").As("UserAge"));
            var request = new DynamicQueryRequest
            {
                Entity = "SqliteTestUser",
                SelectExpr = selectExpr,
                ResultType = typeof(Models.TestUser).FullName,
                IncludeTotal = true,
            };
            var typeInfo = (JsonTypeInfo<DynamicQueryRequest>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(DynamicQueryRequest))!;

            var json = JsonSerializer.Serialize(request, typeInfo);
            var roundTripped = JsonSerializer.Deserialize(json, typeInfo);

            Assert.NotNull(roundTripped);
            Assert.Equal("SqliteTestUser", roundTripped!.Entity);
            Assert.Equal(request.ResultType, roundTripped.ResultType);
            Assert.NotNull(roundTripped.SelectExpr);
            Assert.Equal(2, roundTripped.SelectExpr!.Selects.Count);
            Assert.Equal("UserName", roundTripped.SelectExpr.Selects[0].Alias);
            Assert.Equal("UserAge", roundTripped.SelectExpr.Selects[1].Alias);
            Assert.IsType<SectionExpr>(roundTripped.SelectExpr.Source);
        }
    }
}
