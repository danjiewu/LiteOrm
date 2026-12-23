using System.Collections.Generic;
using System.Linq;
using LiteOrm;
using LiteOrm.Common;
using LiteOrm.Tests.Models;
using Xunit;

namespace LiteOrm.Common.UnitTests
{
    public class QueryExprTests
    {
        [Fact]
        public void Clone_CopiesAllClausesDeeply()
        {
            var query = new QueryExpr(typeof(TestUser))
            {
                Alias = "q",
                Where = Expr.Prop("Age") > 18,
                GroupBys = { Expr.Prop("DeptId") },
                Having = Expr.Prop("Id").Count() > 1,
                OrderBys = { Expr.Prop("Name").Asc() },
                Skip = 5,
                Take = 10,
                Selects = { Expr.Prop("Name").As("UserName") }
            };
            query.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)) { Alias = "d" }, Expr.Prop("DeptId") == Expr.Prop("d", "Id")));
            query.SetBranches.Add(new QueryExpr(typeof(TestUser)) { Selects = { Expr.Prop("Name").As("Name") }, SetOperator = SetOperator.Union });

            var clone = Assert.IsType<QueryExpr>(query.Clone());

            Assert.Equal(query, clone);
            Assert.NotSame(query, clone);
            Assert.NotSame(query.Source, clone.Source);
            Assert.NotSame(query.Where, clone.Where);
            Assert.NotSame(query.Having, clone.Having);
            Assert.NotSame(query.GroupBys[0], clone.GroupBys[0]);
            Assert.NotSame(query.OrderBys[0], clone.OrderBys[0]);
            Assert.NotSame(query.Selects[0], clone.Selects[0]);
            Assert.NotSame(query.Joins[0], clone.Joins[0]);
            Assert.NotSame(query.SetBranches[0], clone.SetBranches[0]);
            Assert.Equal(5, clone.Skip);
            Assert.Equal(10, clone.Take);
            Assert.Equal(SetOperator.Union, clone.SetBranches[0].SetOperator);
        }

        [Fact]
        public void Having_WithoutGroupBy_RendersHaving()
        {
            var query = new QueryExpr(typeof(TestUser))
            {
                Having = Expr.Prop("Id").Count() > 1,
                Selects = { Expr.Prop("Id").Count().As("Total") }
            };

            var sql = query.ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance) { SingleTable = false }).Sql;

            Assert.Contains("HAVING", sql);
            Assert.DoesNotContain("GROUP BY", sql);
        }

        [Fact]
        public void Where_AfterSelect_WrapsOuterQuery()
        {
            var query = new QueryExpr(typeof(TestUser))
            {
                Selects = { Expr.Prop("Name").As("UserName") }
            };

            var result = query.Where(Expr.Prop("UserName") == "a");

            Assert.NotSame(query, result);
            Assert.Same(query, result.Source);
            Assert.NotNull(result.Where);
        }

        [Fact]
        public void OrderBy_AfterSelect_WrapsOuterQuery()
        {
            var query = new QueryExpr(typeof(TestUser))
            {
                Selects = { Expr.Prop("Name").As("UserName") }
            };

            var result = query.OrderBy(Expr.Prop("UserName").Asc());

            Assert.NotSame(query, result);
            Assert.Same(query, result.Source);
            Assert.Single(result.OrderBys);
        }

        [Fact]
        public void Section_AfterSetBranches_WrapsOuterQuery()
        {
            var query = new QueryExpr(typeof(TestUser)) { Selects = { Expr.Prop("Name").As("Name") } };
            query.UnionAll(new QueryExpr(typeof(TestUser)) { Selects = { Expr.Prop("Name").As("Name") } });

            var result = query.Section(0, 5);

            Assert.NotSame(query, result);
            Assert.Same(query, result.Source);
            Assert.Equal(5, result.Take);
        }

        [Fact]
        public void SetBranches_RendersNativeCompoundQuery()
        {
            var query = new QueryExpr(typeof(TestUser))
            {
                Where = Expr.Prop("Age") < 20,
                Selects = { Expr.Prop("Name").As("Code") }
            };
            query.Union(new QueryExpr(typeof(TestUser))
            {
                Where = Expr.Prop("Age") >= 20,
                Selects = { Expr.Prop("Name").As("Code") }
            });
            query.Intersect(new QueryExpr(typeof(TestUser))
            {
                Selects = { Expr.Prop("Name").As("Code") }
            });

            var sql = query.ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance) { SingleTable = false }).Sql;

            Assert.Contains("UNION", sql);
            Assert.Contains("INTERSECT", sql);
            Assert.DoesNotContain("FROM (SELECT", sql);
        }

        [Fact]
        public void Constructor_WithUnprojectedQuery_FlattensSource()
        {
            var inner = new QueryExpr(typeof(TestUser)) { Where = Expr.Prop("Age") > 18 };
            var outer = new QueryExpr(inner, Expr.Prop("Name").As("Name"));

            Assert.Same(inner.Source, outer.Source);
            Assert.Same(inner.Where, outer.Where);
            Assert.Single(outer.Selects);
            Assert.Equal("Name", outer.Selects[0].Alias);
        }
    }
}
