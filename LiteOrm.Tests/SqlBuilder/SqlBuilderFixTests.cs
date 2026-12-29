using LiteOrm.Common;
using LiteOrm.Tests.Models;
using System;
using System.Linq;
using System.Linq.Expressions;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 针对 SqlBuilder 与方言函数处理器缺陷修复的回归测试（纯 SQL 生成，不依赖数据库）。
    /// </summary>
    public class SqlBuilderFixTests
    {
        private static string RenderCast(SqlBuilder builder, DbValueType dbValueType)
        {
            return Expr.Prop("V").Cast(dbValueType).ToPreparedSql(new SqlBuildContext(builder)).Sql;
        }

        private static string RenderLambda(LambdaExpression lambda, SqlBuilder builder, bool logic)
        {
            Expr expr = logic
                ? LambdaExprConverter.ToLogicExpr(lambda)!
                : LambdaExprConverter.ToValueExpr(lambda);
            return expr.ToPreparedSql(new SqlBuildContext(builder)).Sql;
        }

        #region SQLite 日期加减

        [Fact]
        public void Sqlite_AddDays_PreservesTimeWithStrftime()
        {
            string sql = Expr.Func("AddDays", Expr.Prop("CreateTime"), Expr.Const(3))
                .ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance)).Sql;

            Assert.Contains("strftime('%Y-%m-%d %H:%M:%f'", sql);
            Assert.Contains("CAST(3 AS TEXT)||' days'", sql);
            Assert.DoesNotContain("DATE(", sql);
        }

        #endregion

        #region PostgreSQL DDL 类型

        [Fact]
        public void PostgreSql_BuildCreateTableSql_DateTimeColumn_UsesTimestamp()
        {
            var table = new AttributeTableInfoProvider().GetTableDefinition(typeof(TestUser))!;

            string sql = PostgreSqlBuilder.Instance.BuildCreateTableSql(table.Name!, table.Columns);

            Assert.Contains("\"createtime\" TIMESTAMP NOT NULL", sql);
            Assert.DoesNotContain("DATETIME", sql);
        }

        #endregion

        #region CAST 类型名

        [Theory]
        [InlineData(DbValueType.String, "CAST(\"V\" AS TEXT)")]
        [InlineData(DbValueType.DateTime, "CAST(\"V\" AS TEXT)")]
        [InlineData(DbValueType.Date, "CAST(\"V\" AS TEXT)")]
        [InlineData(DbValueType.Guid, "CAST(\"V\" AS TEXT)")]
        [InlineData(DbValueType.Int64, "CAST(\"V\" AS INTEGER)")]
        [InlineData(DbValueType.Boolean, "CAST(\"V\" AS INTEGER)")]
        [InlineData(DbValueType.Double, "CAST(\"V\" AS REAL)")]
        [InlineData(DbValueType.Decimal, "CAST(\"V\" AS NUMERIC)")]
        [InlineData(DbValueType.Binary, "CAST(\"V\" AS BLOB)")]
        public void Sqlite_Cast_UsesSqliteAffinityTypeNames(DbValueType dbValueType, string expected)
        {
            Assert.Equal(expected, RenderCast(SQLiteBuilder.Instance, dbValueType));
        }

        [Theory]
        [InlineData(DbValueType.String, "TEXT")]
        [InlineData(DbValueType.DateTime, "TIMESTAMP")]
        [InlineData(DbValueType.DateTimeOffset, "TIMESTAMPTZ")]
        [InlineData(DbValueType.Guid, "UUID")]
        [InlineData(DbValueType.Binary, "BYTEA")]
        [InlineData(DbValueType.Double, "DOUBLE PRECISION")]
        [InlineData(DbValueType.Byte, "SMALLINT")]
        [InlineData(DbValueType.Boolean, "BOOLEAN")]
        [InlineData(DbValueType.Int64, "BIGINT")]
        public void PostgreSql_Cast_UsesPostgresTypeNames(DbValueType dbValueType, string expectedType)
        {
            Assert.Equal($"CAST(\"v\" AS {expectedType})", RenderCast(PostgreSqlBuilder.Instance, dbValueType));
        }

        [Theory]
        [InlineData(DbValueType.Int32, "INT")]
        [InlineData(DbValueType.Int64, "NUMBER")]
        [InlineData(DbValueType.DateTime, "DATE")]
        [InlineData(DbValueType.DateTime2, "TIMESTAMP")]
        [InlineData(DbValueType.DateTimeOffset, "TIMESTAMP WITH TIME ZONE")]
        [InlineData(DbValueType.Time, "INTERVAL DAY TO SECOND")]
        [InlineData(DbValueType.Guid, "RAW(16)")]
        [InlineData(DbValueType.Boolean, "NUMBER")]
        [InlineData(DbValueType.Double, "BINARY_DOUBLE")]
        [InlineData(DbValueType.String, "VARCHAR2(4000)")]
        public void Oracle_Cast_UsesOracleTypeNames(DbValueType dbValueType, string expectedType)
        {
            Assert.Equal($"CAST(\"V\" AS {expectedType})", RenderCast(OracleBuilder.Instance, dbValueType));
        }

        [Theory]
        [InlineData(DbValueType.String, "NVARCHAR(MAX)")]
        [InlineData(DbValueType.Guid, "UNIQUEIDENTIFIER")]
        [InlineData(DbValueType.Binary, "VARBINARY(MAX)")]
        [InlineData(DbValueType.DateTime2, "DATETIME2")]
        [InlineData(DbValueType.Double, "FLOAT")]
        [InlineData(DbValueType.Single, "REAL")]
        [InlineData(DbValueType.Boolean, "BIT")]
        [InlineData(DbValueType.SByte, "SMALLINT")]
        [InlineData(DbValueType.UInt16, "INT")]
        [InlineData(DbValueType.UInt64, "DECIMAL(20,0)")]
        public void SqlServer_Cast_UsesSqlServerTypeNames(DbValueType dbValueType, string expectedType)
        {
            Assert.Equal($"CAST(\"V\" AS {expectedType})", RenderCast(SqlServerBuilder.Instance, dbValueType));
        }

        #endregion

        #region 仅 Skip 的分页

        [Theory]
        [InlineData("SQLite", "LIMIT -1 OFFSET 10")]
        [InlineData("MySql", "LIMIT 10,18446744073709551615")]
        [InlineData("PostgreSql", "OFFSET 10 ROWS")]
        [InlineData("SqlServer", "OFFSET 10 ROWS")]
        [InlineData("Oracle", "OFFSET 10 ROWS")]
        public void BuildQuerySql_SkipWithoutTake_EmitsOffset(string builderName, string expected)
        {
            SqlBuilder builder = builderName switch
            {
                "SQLite" => SQLiteBuilder.Instance,
                "MySql" => MySqlBuilder.Instance,
                "PostgreSql" => PostgreSqlBuilder.Instance,
                "SqlServer" => SqlServerBuilder.Instance,
                _ => OracleBuilder.Instance
            };
            var query = new QueryExpr(typeof(TestUser)) { Skip = 10 };

            string sql = query.ToPreparedSql(new SqlBuildContext(builder) { SingleTable = false }).Sql;

            Assert.Contains(expected, sql);
        }

        [Fact]
        public void BuildQuerySql_SkipWithoutTake_BaseAddsOrderByAndOmitsFetch()
        {
            var query = new QueryExpr(typeof(TestUser)) { Skip = 10 };

            string sql = query.ToPreparedSql(new SqlBuildContext(SqlBuilder.Instance) { SingleTable = false }).Sql;

            Assert.Contains("ORDER BY 1", sql);
            Assert.Contains("OFFSET 10 ROWS", sql);
            Assert.DoesNotContain("FETCH NEXT", sql);
        }

        #endregion

        #region 复合主键批量 SQL

        [Fact]
        public void BuildBatchIDExistsSql_CompositeKey_ParenthesizesKeyColumns()
        {
            var table = new AttributeTableInfoProvider().GetTableDefinition(typeof(TestCompositeKeyEntity))!;
            string keys = string.Join(",", table.Keys.Select(k => $"\"{k.Name}\""));

            string sql = SqlBuilder.Instance.BuildBatchIDExistsSql(table.Name!, table.Keys, 2);

            Assert.Contains($"SELECT {keys} FROM \"TestCompositeKeyEntities\" WHERE ({keys}) IN ((@0, @1),(@2, @3))", sql);
        }

        [Fact]
        public void BuildBatchDeleteSql_CompositeKeyWithConstFilter_GroupsOrConditions()
        {
            var table = new AttributeTableInfoProvider().GetTableDefinition(typeof(TestCompositeKeyEntity))!;
            string[] keys = table.Keys.Select(k => $"\"{k.Name}\"").ToArray();

            string sql = SqlBuilder.Instance.BuildBatchDeleteSql(table.Name!, table.Keys.ToArray(), 2, "<F>");

            Assert.Contains($"WHERE (({keys[0]} = @0 AND {keys[1]} = @1) OR ({keys[0]} = @2 AND {keys[1]} = @3)) AND <F>", sql);
        }

        #endregion

        #region 动态值 Contains / StartsWith

        [Fact]
        public void Lambda_ContainsWithDynamicValue_UsesIndexOf()
        {
            Expression<Func<TestUser, bool>> expr = u => u.Name!.Contains(u.Name!);

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: true);

            Assert.Contains("INSTR(\"Name\", \"Name\")-1 >= 0", sql);
            Assert.DoesNotContain("SUBSTR", sql);
        }

        [Fact]
        public void Lambda_StartsWithWithDynamicValue_UsesIndexOf()
        {
            Expression<Func<TestUser, bool>> expr = u => u.Name!.StartsWith(u.Name!);

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: true);

            Assert.Contains("INSTR(\"Name\", \"Name\")-1 = 0", sql);
            Assert.DoesNotContain("SUBSTR", sql);
        }

        #endregion

        #region char 常量

        [Fact]
        public void Lambda_IndexOfCharConstant_RendersAsStringLiteral()
        {
            Expression<Func<TestUser, bool>> expr = u => u.Name!.IndexOf('a') >= 0;

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: true);

            Assert.Contains("INSTR(\"Name\", 'a')-1 >= 0", sql);
        }

        [Fact]
        public void Lambda_TrimStartCharConstant_RendersAsStringLiteral()
        {
            Expression<Func<TestUser, bool>> expr = u => u.Name!.TrimStart('x') == "y";

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: true);

            Assert.Contains("LTRIM(\"Name\", 'x') = 'y'", sql);
        }

        #endregion

        #region 一元表达式括号

        [Fact]
        public void Unary_NegateComplexOperand_Parenthesizes()
        {
            Expression<Func<TestUser, int>> expr = u => -(u.Age + 1);

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: false);

            Assert.Equal("-(\"Age\" + 1)", sql);
        }

        [Fact]
        public void Unary_DoubleNegate_ParenthesizesOperand()
        {
            Expression<Func<TestUser, int>> expr = u => -(-u.Age);

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: false);

            Assert.Equal("-(-\"Age\")", sql);
        }

        [Fact]
        public void Unary_BitwiseNotComplexOperand_Parenthesizes()
        {
            Expression<Func<TestUser, int>> expr = u => ~(u.Age + 1);

            string sql = RenderLambda(expr, SQLiteBuilder.Instance, logic: false);

            Assert.Equal("~(\"Age\" + 1)", sql);
        }

        #endregion

        #region SqlBuildContext 复用与延迟初始化

        [Fact]
        public void SqlBuildContext_Init_ReusesRootScope_AndResetsState()
        {
            var context = new SqlBuildContext(SQLiteBuilder.Instance);
            var scope = context.CurrentScope;
            Assert.NotNull(scope);
            Assert.Empty(context.CommonTableExprs);

            scope!.AddTableAlias("T", null);
            context.Sequence = 5;
            context.Priority = -1;
            context.OutputParams.Add(new Param("p", 1));

            context.Init();

            Assert.Same(scope, context.CurrentScope);
            Assert.Null(scope.DefaultTableAliasName);
            Assert.Null(scope.GetTable("T"));
            Assert.Equal(1, context.Sequence);
            Assert.Equal(ExprSqlConverter.RootPriority, context.Priority);
            Assert.Single(context.OutputParams);
            Assert.Empty(context.CommonTableExprs);
        }

        #endregion

        #region PostgreSQL JSON 路径

        [Fact]
        public void PostgreSql_JsonValue_ConstantPath_UsesTextArrayPathOperator()
        {
            string sql = Expr.Func("JsonValue", Expr.Prop("Data"), Expr.Const("$.a.b"))
                .ToPreparedSql(new SqlBuildContext(PostgreSqlBuilder.Instance)).Sql;

            Assert.Equal("\"data\" #>> '{\"a\",\"b\"}'", sql);
        }

        [Fact]
        public void PostgreSql_JsonExtract_ConstantPathWithIndex_UsesJsonPathOperator()
        {
            string sql = Expr.Func("JsonExtract", Expr.Prop("Data"), Expr.Const("$.items[0].name"))
                .ToPreparedSql(new SqlBuildContext(PostgreSqlBuilder.Instance)).Sql;

            Assert.Equal("\"data\" #> '{\"items\",\"0\",\"name\"}'", sql);
        }

        [Fact]
        public void PostgreSql_JsonValue_RootPath_UsesEmptyPathOperator()
        {
            string sql = Expr.Func("JsonValue", Expr.Prop("Data"), Expr.Const("$"))
                .ToPreparedSql(new SqlBuildContext(PostgreSqlBuilder.Instance)).Sql;

            Assert.Equal("\"data\" #>> '{}'", sql);
        }

        [Fact]
        public void PostgreSql_JsonValue_DynamicPath_FallsBackToJsonbPathQueryFirst()
        {
            var path = new ValueSet(ValueJoinType.Concat, Expr.Const("$."), Expr.Prop("Key"));

            string sql = Expr.Func("JsonValue", Expr.Prop("Data"), path)
                .ToPreparedSql(new SqlBuildContext(PostgreSqlBuilder.Instance)).Sql;

            Assert.Contains("jsonb_path_query_first((\"data\")::jsonb", sql);
            Assert.Contains("#>> '{}'", sql);
        }

        #endregion

        #region PostgreSQL 参数名

        [Fact]
        public void PostgreSql_ParamNameRoundTrip_StripsAtPrefix()
        {
            Assert.Equal("0", PostgreSqlBuilder.Instance.ToNativeName("@0"));
            Assert.Equal("@0", PostgreSqlBuilder.Instance.ToParamName(PostgreSqlBuilder.Instance.ToNativeName("@0")));
        }

        #endregion

        #region SQLite Format

        [Fact]
        public void Sqlite_FormatWithMilliseconds_UsesFractionalSecondsExpression()
        {
            string sql = Expr.Func("Format", Expr.Prop("CreateTime"), Expr.Const("yyyy-MM-dd HH:mm:ss.fff"))
                .ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance)).Sql;

            Assert.Contains("substr(strftime('%f', \"CreateTime\"), 4, 3)", sql);
            Assert.Contains("strftime('%S', \"CreateTime\")", sql);
            Assert.DoesNotContain("%S.%f", sql);
        }

        [Fact]
        public void Sqlite_FormatSingleDigitTokens_DoesNotZeroPad()
        {
            string sql = Expr.Func("Format", Expr.Prop("CreateTime"), Expr.Const("yyyy-M-d H:m:s"))
                .ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance)).Sql;

            Assert.Contains("CAST(CAST(strftime('%m', \"CreateTime\") AS INTEGER) AS TEXT)", sql);
            Assert.Contains("CAST(CAST(strftime('%d', \"CreateTime\") AS INTEGER) AS TEXT)", sql);
            Assert.Contains("CAST(CAST(strftime('%H', \"CreateTime\") AS INTEGER) AS TEXT)", sql);
        }

        [Fact]
        public void Sqlite_FormatPaddedTokens_StillUsesSingleStrftime()
        {
            string sql = Expr.Func("Format", Expr.Prop("CreateTime"), Expr.Const("yyyy-MM-dd"))
                .ToPreparedSql(new SqlBuildContext(SQLiteBuilder.Instance)).Sql;

            Assert.Equal("strftime('%Y-%m-%d', \"CreateTime\")", sql);
        }

        #endregion
    }
}
