using LiteOrm.Common;
using LiteOrm.Tests.Models;
using System.Linq.Expressions;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// Expr 转换器覆盖矩阵：反射枚举 <see cref="ExprType"/> 对应节点，验证节点类型标识、
    /// SQL 输出与 JSON 往返。已知不直接支持独立 SQL/JSON 的节点在集合中显式列出。
    /// </summary>
    public class ExprCoverageTests
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>
        /// 不直接生成独立 SQL 的节点：Lambda 仅用于解析包装，需要在查询表达式中展开为 InnerExpr。
        /// </summary>
        private static readonly HashSet<ExprType> SqlUnsupported = new HashSet<ExprType>
        {
            ExprType.Lambda,
            ExprType.CommonTable,
            ExprType.TableJoin,
            ExprType.From,
            ExprType.Where,
            ExprType.GroupBy,
            ExprType.OrderBy,
            ExprType.Having,
            ExprType.Section,
        };

        /// <summary>
        /// JSON 序列化时会展开为内部表达式的节点（不保持原节点类型）。
        /// </summary>
        private static readonly HashSet<ExprType> JsonTypePreservingUnsupported = new HashSet<ExprType>
        {
            ExprType.Lambda,
        };

        private static readonly string GenericSqlKey = "ExprCoverage_" + Guid.NewGuid().ToString("N");

        static ExprCoverageTests()
        {
            GenericSqlExpr.Register(GenericSqlKey, (_, _) => "1 = 1");
        }

        /// <summary>
        /// 覆盖所有 <see cref="ExprType"/> 枚举值的测试数据。
        /// </summary>
        public static IEnumerable<object[]> AllExprTypes()
        {
            foreach (ExprType type in Enum.GetValues(typeof(ExprType)))
                yield return new object[] { type };
        }

        private static UpdateExpr CreateUpdate()
        {
            var update = new UpdateExpr(new TableExpr(typeof(TestUser)), Expr.Prop("Id") == 1);
            update.Set(("Name", Expr.Const("Updated")));
            return update;
        }

        private static Expr CreateMinimal(ExprType type)
        {
            return type switch
            {
                ExprType.Table => new TableExpr(typeof(TestUser)),
                ExprType.CommonTable => new CommonTableExpr(
                    new SelectExpr(new FromExpr(typeof(TestUser)), Expr.Prop("Id").As("Id"))),
                ExprType.TableJoin => new TableJoinExpr(
                    new TableExpr(typeof(TestDepartment)) { Alias = "d" },
                    Expr.Prop("DeptId") == Expr.Prop("d", "Id")),
                ExprType.From => new FromExpr(typeof(TestUser)),
                ExprType.Select => new SelectExpr(new FromExpr(typeof(TestUser)), Expr.Prop("Id")),
                ExprType.SelectItem => new SelectItemExpr(Expr.Prop("Id")),
                ExprType.OrderByItem => new OrderByItemExpr(Expr.Prop("Age"), true),
                ExprType.Function => new FunctionExpr("COUNT", Expr.Prop("Id")),
                ExprType.Foreign => new ForeignExpr(typeof(TestDepartment), Expr.Prop("Id") > 0),
                ExprType.Lambda => new LambdaExpr((Expression<Func<TestUser, bool>>)(u => u.Age > 18)),
                ExprType.LogicBinary => Expr.Prop("Age") > 18,
                ExprType.And => new AndExpr(Expr.Prop("Age") > 1, Expr.Prop("Age") < 100),
                ExprType.Or => new OrExpr(Expr.Prop("Age") > 1, Expr.Prop("Age") < 100),
                ExprType.Not => new NotExpr(Expr.Prop("Age") > 18),
                ExprType.ValueBinary => new ValueBinaryExpr(Expr.Prop("Age"), ValueOperator.Add, Expr.Const(1)),
                ExprType.ValueSet => new ValueSet(ValueJoinType.List, Expr.Const(1), Expr.Const(2)),
                ExprType.Unary => new UnaryExpr(UnaryOperator.Nagive, Expr.Prop("Age")),
                ExprType.Property => Expr.Prop("Name"),
                ExprType.Value => Expr.Const(1),
                ExprType.GenericSql => new GenericSqlExpr(GenericSqlKey),
                ExprType.Update => CreateUpdate(),
                ExprType.Delete => new DeleteExpr(new TableExpr(typeof(TestUser)), Expr.Prop("Age") > 100),
                ExprType.Where => new WhereExpr(new FromExpr(typeof(TestUser)), Expr.Prop("Age") > 18),
                ExprType.GroupBy => new GroupByExpr(new FromExpr(typeof(TestUser)), Expr.Prop("DeptId")),
                ExprType.OrderBy => new OrderByExpr(new FromExpr(typeof(TestUser)), (Expr.Prop("Age"), true)),
                ExprType.Having => new HavingExpr(
                    new GroupByExpr(new FromExpr(typeof(TestUser)), Expr.Prop("DeptId")),
                    new FunctionExpr("COUNT", Expr.Prop("Id")) > 1),
                ExprType.Section => new SectionExpr(new FromExpr(typeof(TestUser)), 0, 10),
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, "未覆盖的 ExprType 节点类型，请补充最小构造示例。")
            };
        }

        [Theory]
        [MemberData(nameof(AllExprTypes))]
        public void EveryExprType_HasMinimalFactoryAndTypeIdentity(ExprType type)
        {
            var node = CreateMinimal(type);

            Assert.Equal(type, node.ExprType);
            Assert.True(new ExprTypeValidator(type).Validate(node));
            Assert.False(new ExprTypeValidator(type == ExprType.Value ? ExprType.Property : ExprType.Value).Validate(node));
        }

        [Theory]
        [MemberData(nameof(AllExprTypes))]
        public void EveryExprType_ProducesSqlOrIsExplicitlyUnsupported(ExprType type)
        {
            var node = CreateMinimal(type);
            if (SqlUnsupported.Contains(type))
            {
                Assert.NotNull(node);
                return;
            }

            var context = new SqlBuildContext(SQLiteBuilder.Instance);
            var sql = node.ToSql(context);

            Assert.False(string.IsNullOrWhiteSpace(sql), $"{type} 生成的 SQL 为空。");
        }

        [Theory]
        [MemberData(nameof(AllExprTypes))]
        public void EveryExprType_RoundTripsJsonOrIsExplicitlyUnsupported(ExprType type)
        {
            var node = CreateMinimal(type);
            var json = JsonSerializer.Serialize<Expr>(node, JsonOptions);
            var deserialized = JsonSerializer.Deserialize<Expr>(json, JsonOptions);

            Assert.NotNull(deserialized);
            if (JsonTypePreservingUnsupported.Contains(type))
                return;

            Assert.Equal(type, deserialized!.ExprType);
            Assert.True(node.Equals(deserialized), $"{type} JSON 往返后不相等，JSON: {json}");
        }
    }
}
