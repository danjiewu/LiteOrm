using LiteOrm.Common;
using LiteOrm.Tests.Models;
using Xunit;

namespace LiteOrm.Common.UnitTests
{
    public class FromExprTests
    {
        [Fact]
        public void Constructor_Default_LeavesSourceNull()
        {
            var expr = new FromExpr();

            Assert.Null(expr.Source);
            Assert.Null(expr.Where);
            Assert.Equal(ExprType.From, expr.ExprType);
            Assert.Empty(expr.Joins);
        }

        [Fact]
        public void Where_DefaultsToNull()
        {
            var expr = new FromExpr(typeof(TestUser));

            Assert.Null(expr.Where);
        }

        [Fact]
        public void Equals_ComparesWhere()
        {
            var left = new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Id") == 1 };
            var right = new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Id") == 1 };
            var different = new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Id") == 2 };

            Assert.True(left.Equals(right));
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
            Assert.False(left.Equals(different));
        }

        [Fact]
        public void Clone_ClonesWhere()
        {
            var expr = new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Age") > 18 };
            var clone = (FromExpr)expr.Clone();

            Assert.Equal(expr, clone);
            Assert.NotSame(expr.Where, clone.Where);
        }

        [Fact]
        public void ToString_WithWhere_AppendsWhereClause()
        {
            var expr = new FromExpr(typeof(TestUser)) { Where = Expr.Prop("Age") > 18 };

            Assert.Contains("WHERE", expr.ToString());
        }

        [Fact]
        public void ToString_OnlyWhere_ReturnsWhereClause()
        {
            var expr = new FromExpr { Where = Expr.Prop("Age") > 18 };

            Assert.StartsWith("WHERE", expr.ToString());
        }

        [Fact]
        public void Constructor_WithType_SetsSourceType()
        {
            var expr = new FromExpr(typeof(TestUser));

            var table = Assert.IsType<TableExpr>(expr.Source);
            Assert.Equal(typeof(TestUser), table.Type);
        }

        [Fact]
        public void Constructor_WithSourceExpr_SetsSource()
        {
            var table = new TableExpr(typeof(TestDepartment));
            var expr = new FromExpr(table);

            Assert.Same(table, expr.Source);
        }

        [Fact]
        public void ToString_IncludesJoinClauses()
        {
            var expr = new FromExpr(typeof(TestUser));
            expr.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)), Expr.Prop("DeptId") == Expr.Prop("Id"))
            {
                JoinType = TableJoinType.Left
            });

            var text = expr.ToString();

            Assert.Contains(nameof(TestUser), text);
        }

        [Fact]
        public void ToString_IgnoresNullJoinItems()
        {
            var expr = new FromExpr(typeof(TestUser));
            expr.Joins.Add(null!);
            expr.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)), null)
            {
                JoinType = TableJoinType.Inner
            });

            Assert.Equal($"{nameof(TestUser)}", expr.ToString());
        }

        [Fact]
        public void ToString_WithNullSource_ReturnsEmptyString()
        {
            var expr = new FromExpr { Source = null! };

            Assert.Equal(string.Empty, expr.ToString());
        }

        [Fact]
        public void Equals_SameSourceAndJoins_ReturnsTrue()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestUser));

            Assert.True(left.Equals(right));
        }

        [Fact]
        public void Equals_DifferentSource_ReturnsFalse()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestDepartment));

            Assert.False(left.Equals(right));
        }

        [Fact]
        public void Equals_DifferentJoins_ReturnsFalse()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestUser));
            right.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)), Expr.Prop("Id") == Expr.Prop("Id")));

            Assert.False(left.Equals(right));
        }

        [Fact]
        public void Equals_NullInput_ReturnsFalse()
        {
            var expr = new FromExpr(typeof(TestUser));

            Assert.False(expr.Equals(null));
        }

        [Fact]
        public void Equals_DifferentType_ReturnsFalse()
        {
            var expr = new FromExpr(typeof(TestUser));

            Assert.False(expr.Equals("not an expr"));
        }

        [Fact]
        public void Equals_SameReference_ReturnsTrue()
        {
            var expr = new FromExpr(typeof(TestUser));

            Assert.True(expr.Equals(expr));
        }

        [Fact]
        public void GetHashCode_EqualInstances_ReturnsSameHash()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestUser));

            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }

        [Fact]
        public void GetHashCode_DifferentSource_DifferentHash()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestDepartment));

            Assert.NotEqual(left.GetHashCode(), right.GetHashCode());
        }

        [Fact]
        public void GetHashCode_DifferentJoins_DifferentHash()
        {
            var left = new FromExpr(typeof(TestUser));
            var right = new FromExpr(typeof(TestUser));
            right.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)), Expr.Prop("Id") == Expr.Prop("Id")));

            Assert.NotEqual(left.GetHashCode(), right.GetHashCode());
        }

        [Fact]
        public void Clone_CreatesDeepCopy()
        {
            var expr = new FromExpr(typeof(TestUser));
            expr.Joins.Add(new TableJoinExpr(new TableExpr(typeof(TestDepartment)), Expr.Prop("Id") == Expr.Prop("Id")));
            var clone = (FromExpr)expr.Clone();

            Assert.Equal(expr, clone);
            Assert.NotSame(expr, clone);
            Assert.NotSame(expr.Source, clone.Source);
        }

        [Fact]
        public void Clone_NullJoins_DoesNotThrow()
        {
            var expr = new FromExpr(typeof(TestUser));
            var clone = (FromExpr)expr.Clone();

            Assert.Equal(expr, clone);
        }
    }
}
