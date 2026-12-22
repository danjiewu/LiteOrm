using LiteOrm.Common;
using LiteOrm.Tests.Infrastructure;
using LiteOrm.Tests.Models;
using LiteOrm.CodeGen;
using System.Collections.Generic;
using Xunit;

namespace LiteOrm.Tests
{
    [Collection("Database")]
    public class SqlGenTests : TestBase
    {
        public SqlGenTests(DatabaseFixture fixture) : base(fixture) { }

        [Fact]
        public void ToSelectSql_Basic_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var result = sqlGen.ToSql(new SelectExpr { Source = new FromExpr(typeof(TestUser)) });

            Assert.Contains("SELECT", result.Sql);
            Assert.Contains("FROM", result.Sql);
            Assert.Empty(result.Params);
        }

        [Fact]
        public void ToSelectSql_WithCondition_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Age") > 18;
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("SELECT", result.Sql);
            Assert.Contains("WHERE", result.Sql);
            Assert.Single(result.Params);
            Assert.Equal(18, result.Params[0].Value);
        }

        [Fact]
        public void ToCountSql_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var select = new SelectExpr
            {
                Source = new FromExpr(typeof(TestUser)),
                Selects = new List<SelectItemExpr> { new SelectItemExpr(new FunctionExpr("COUNT", new ValueExpr(1) { IsConst = true }) { IsAggregate = true }) }
            };
            var result = sqlGen.ToSql(select);

            Assert.Contains("COUNT(", result.Sql);
            Assert.Contains("FROM", result.Sql);
        }

        [Fact]
        public void ToUpdateSql_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var update = new UpdateExpr
            {
                Table = new TableExpr(typeof(TestUser)),
                Sets = new ()
                {
                    new(Expr.Prop("Name"), Expr.Value("NewName")),
                    new(Expr.Prop("Age"), Expr.Value(30))
                },
                Where = Expr.Prop("Id") == 1
            };
            var result = sqlGen.ToSql(update);

            Assert.StartsWith("UPDATE", result.Sql);
            Assert.Contains("SET", result.Sql);
            Assert.Contains("WHERE", result.Sql);
            Assert.Equal(3, result.Params.Count);
        }

        [Fact]
        public void ToDeleteSql_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var delete = new DeleteExpr
            {
                Table = new TableExpr(typeof(TestUser)),
                Where = Expr.Prop("Id") == 1
            };
            var result = sqlGen.ToSql(delete);

            Assert.StartsWith("DELETE FROM", result.Sql);
            Assert.Contains("WHERE", result.Sql);
            Assert.Single(result.Params);
        }

        [Fact]
        public void ToSelectSql_OrderBy_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var orderBy = new OrderByExpr(new FromExpr(typeof(TestUser)), (Expr.Prop("Age"), false));
            var select = new SelectExpr { Source = orderBy };
            var result = sqlGen.ToSql(select);

            Assert.Contains("ORDER BY", result.Sql);
            Assert.Contains("DESC", result.Sql);
        }

        [Fact]
        public void ToSelectSql_GroupBy_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var table = new FromExpr(typeof(TestUser));    
            var groupBy = new GroupByExpr(table, Expr.Prop("DeptId"));
            var select = new SelectExpr
            {
                Source = groupBy,
                Selects = new List<SelectItemExpr> { new SelectItemExpr(Expr.Prop("DeptId")), new SelectItemExpr(new FunctionExpr("COUNT", Expr.Const(1)) { IsAggregate = true }) }
            };
            
            var result = sqlGen.ToSql(select);

            Assert.Contains("GROUP BY", result.Sql);
            Assert.Contains("COUNT(", result.Sql);
        }

        [Fact]
        public void ToSelectSql_Section_Test()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var section = new SectionExpr(new FromExpr(typeof(TestUser)), 10, 5);
            var select = new SelectExpr { Source = section };
            var result = sqlGen.ToSql(select);

            Assert.NotEmpty(result.Sql);
        }

        [Fact]
        public void Contains_NoSpecialChars_NoEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").Contains("hello");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.DoesNotContain("ESCAPE", result.Sql);
        }

        [Fact]
        public void Contains_WithSpecialChars_HasEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").Contains("test_value");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.Contains("ESCAPE", result.Sql);
        }

        [Fact]
        public void StartsWith_NoSpecialChars_NoEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").StartsWith("abc");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.DoesNotContain("ESCAPE", result.Sql);
        }

        [Fact]
        public void StartsWith_WithSpecialChars_HasEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").StartsWith("100%");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.Contains("ESCAPE", result.Sql);
        }

        [Fact]
        public void EndsWith_NoSpecialChars_NoEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").EndsWith("xyz");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.DoesNotContain("ESCAPE", result.Sql);
        }

        [Fact]
        public void EndsWith_WithSpecialChars_HasEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").EndsWith("test_");
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("LIKE", result.Sql);
            Assert.Contains("ESCAPE", result.Sql);
        }

        [Fact]
        public void NotContains_NoSpecialChars_NoEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").Contains("hello").Not();
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("NOT LIKE", result.Sql);
            Assert.DoesNotContain("ESCAPE", result.Sql);
        }

        [Fact]
        public void NotContains_WithSpecialChars_HasEscapeClause()
        {
            var sqlGen = new SqlGen(typeof(TestUser));
            var condition = Expr.Prop("Name").Contains("test_value").Not();
            var select = new SelectExpr { Source = new FromExpr(typeof(TestUser)) { Where = condition } };
            var result = sqlGen.ToSql(select);

            Assert.Contains("NOT LIKE", result.Sql);
            Assert.Contains("ESCAPE", result.Sql);
        }

        [Fact]
        public void FromExpr_WithDerivedSelectSource_RendersSubqueryAndOuterWhere()
        {
            var inner = new SelectExpr(
                new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Age") > 18 },
                Expr.Prop("Id").As("Id"))
            {
                Alias = "q"
            };
            var outer = new SelectExpr(
                new FromExpr(inner) { Where = Expr.Prop("Id") > 0 },
                Expr.Prop("Id"));

            var sql = outer.ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance) { SingleTable = false });

            Assert.Contains("FROM (SELECT", sql.Sql);
            Assert.Contains("WHERE", sql.Sql);
            Assert.Equal(2, sql.Params.Count);
        }

        [Fact]
        public void FromExpr_WithNullSource_ThrowsWhenRendering()
        {
            var expr = new SelectExpr(new FromExpr(), Expr.Prop("Id"));

            Assert.Throws<InvalidOperationException>(() =>
                expr.ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance) { SingleTable = false }));
        }
    }
}
