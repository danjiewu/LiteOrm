using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

using LiteOrm.Common;
using Xunit;

namespace LiteOrm.Common.UnitTests
{
    public class ExprJsonConverterTests
    {
        private static readonly JsonSerializerOptions s_jsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_RoundTrips()
        {
            var expr = new ValueExpr(42) { IsConst = true };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Equal(42, valueExpr.Value);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_Null_RoundTrips()
        {
            var expr = new ValueExpr(null);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Null(valueExpr.Value);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_NonConst_RoundTrips()
        {
            var expr = new ValueExpr("hello") { IsConst = false };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_DateTime_RoundTripsWithTypeMarker()
        {
            var value = new DateTime(2024, 1, 15, 10, 30, 45, DateTimeKind.Utc);
            Expr expr = new ValueExpr(value) { IsConst = true };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Contains("\"$datetime\"", json);
            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Equal(value, valueExpr.Value);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_DateTimeOffset_RoundTripsWithTypeMarker()
        {
            var value = new DateTimeOffset(2024, 1, 15, 10, 30, 45, TimeSpan.FromHours(8));
            Expr expr = new ValueExpr(value) { IsConst = false };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Contains("\"$datetimeoffset\"", json);
            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Equal(value, valueExpr.Value);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_TimeSpanArray_RoundTripsWithTypeMarkers()
        {
            var value = new[] { TimeSpan.FromMinutes(5), TimeSpan.FromHours(1) };
            Expr expr = new ValueExpr(value) { IsConst = true };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Contains("\"$timespan\"", json);
            var valueExpr = Assert.IsType<ValueExpr>(result);
            var actual = Assert.IsType<List<object>>(valueExpr.Value);
            Assert.Equal(value.Length, actual.Count);
            Assert.Equal(value[0], Assert.IsType<TimeSpan>(actual[0]));
            Assert.Equal(value[1], Assert.IsType<TimeSpan>(actual[1]));
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_Guid_RoundTripsWithTypeMarker()
        {
            var value = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
            Expr expr = new ValueExpr(value) { IsConst = true };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Contains("\"$guid\"", json);
            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Equal(value, valueExpr.Value);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueExpr_ByteArray_RoundTripsWithTypeMarker()
        {
            var value = new byte[] { 1, 2, 3, 255 };
            Expr expr = new ValueExpr(value) { IsConst = false };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Contains("\"$bytes\"", json);
            var valueExpr = Assert.IsType<ValueExpr>(result);
            Assert.Equal(value, Assert.IsType<byte[]>(valueExpr.Value));
        }

        [Fact]
        public void SerializeAndDeserialize_PropertyExpr_RoundTrips()
        {
            var expr = Expr.Prop("t", "Name");

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var propertyExpr = Assert.IsType<PropertyExpr>(result);
            Assert.Equal("t", propertyExpr.TableAlias);
            Assert.Equal("Name", propertyExpr.PropertyName);
        }

        [Fact]
        public void SerializeAndDeserialize_PropertyExpr_NoAlias_RoundTrips()
        {
            var expr = Expr.Prop("Name");

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_LogicBinaryExpr_RoundTrips()
        {
            Expr expr = Expr.Prop("Age") > 18;

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.IsType<LogicBinaryExpr>(result);
            Assert.Equal(expr, result);
        }

        [Theory]
        [InlineData(LogicOperator.Equal)]
        [InlineData(LogicOperator.NotEqual)]
        [InlineData(LogicOperator.GreaterThan)]
        [InlineData(LogicOperator.LessThan)]
        [InlineData(LogicOperator.GreaterThanOrEqual)]
        [InlineData(LogicOperator.LessThanOrEqual)]
        [InlineData(LogicOperator.Like)]
        [InlineData(LogicOperator.In)]
        public void SerializeAndDeserialize_LogicBinaryExpr_AllOperators_RoundTrips(LogicOperator op)
        {
            Expr expr = new LogicBinaryExpr(Expr.Prop("Field"), op, new ValueExpr(1));

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_TableExpr_RoundTrips()
        {
            Expr expr = new TableExpr(typeof(string)) { Alias = "t", TableArgs = new[] { "A" } };

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.IsType<TableExpr>(result);
            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_AndExpr_RoundTrips()
        {
            var expr = new AndExpr(Expr.Prop("A") == 1, Expr.Prop("B") == 2, Expr.Prop("C") == 3);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_AndExpr_Empty_RoundTrips()
        {
            var expr = new AndExpr();

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_OrExpr_RoundTrips()
        {
            var expr = new OrExpr(Expr.Prop("A") == 1, Expr.Prop("B") == 2);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_NotExpr_RoundTrips()
        {
            var expr = new NotExpr(Expr.Prop("Id") == 1);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Theory]
        [InlineData(ValueOperator.Add)]
        [InlineData(ValueOperator.Subtract)]
        [InlineData(ValueOperator.Multiply)]
        [InlineData(ValueOperator.Divide)]
        [InlineData(ValueOperator.Concat)]
        public void SerializeAndDeserialize_ValueBinaryExpr_AllOperators_RoundTrips(ValueOperator op)
        {
            Expr expr = new ValueBinaryExpr(Expr.Prop("X"), op, new ValueExpr(1));

            var json = JsonSerializer.Serialize(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_FunctionExpr_RoundTrips()
        {
            var expr = new FunctionExpr("SUM", Expr.Prop("Price"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_FunctionExpr_IsAggregate_RoundTrips()
        {
            var expr = new FunctionExpr("COUNT") { IsAggregate = true };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var func = Assert.IsType<FunctionExpr>(result);
            Assert.True(func.IsAggregate);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueSet_RoundTrips()
        {
            var expr = new ValueSet(Expr.Prop("A"), new ValueExpr(1), new ValueExpr("x"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_ValueSet_WithJoinType_RoundTrips()
        {
            var expr = new ValueSet(ValueJoinType.Concat, Expr.Prop("A"), Expr.Prop("B"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_UnaryExpr_RoundTrips()
        {
            var expr = new UnaryExpr(UnaryOperator.Nagive, new ValueExpr(42));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_UnaryExpr_Distinct_RoundTrips()
        {
            var expr = new UnaryExpr(UnaryOperator.Distinct, Expr.Prop("Id"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_GenericSqlExpr_RoundTrips()
        {
            var expr = new GenericSqlExpr("myKey") { Arg = Expr.Value("myArg") };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var sqlExpr = Assert.IsType<GenericSqlExpr>(result);
            Assert.Equal("myKey", sqlExpr.Key);
            Assert.Equal("myArg", sqlExpr.Arg?.ToString());
        }

        [Fact]
        public void SerializeAndDeserialize_ForeignExpr_RoundTrips()
        {
            var expr = new ForeignExpr(typeof(string), Expr.Prop("Id") == 1, "Shard1");

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var foreign = Assert.IsType<ForeignExpr>(result);
            Assert.Equal(typeof(string), foreign.Foreign);
            Assert.Equal("Shard1", foreign.TableArgs![0]);
        }

        [Fact]
        public void SerializeAndDeserialize_ForeignExpr_WithAutoRelated_RoundTrips()
        {
            var expr = new ForeignExpr(typeof(int)) { AutoRelated = true };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var foreign = Assert.IsType<ForeignExpr>(result);
            Assert.True(foreign.AutoRelated);
        }

        [Fact]
        public void Serialize_DefaultPropertyNames_AreCamelCase()
        {
            Expr expr = new SelectExpr(
                new SectionExpr(
                    new OrderByExpr(
                        new FromExpr(typeof(string)) { Where = Expr.Prop("Id") == 1 },
                        new OrderByItemExpr(Expr.Prop("Age"), false)),
                    5, 10),
                Expr.Prop("Id").As("Id"));

            var json = JsonSerializer.Serialize<Expr>(expr);

            Assert.Contains("\"$select\"", json);
            Assert.Contains("\"$section\"", json);
            Assert.Contains("\"$orderBy\"", json);
            Assert.Contains("\"selects\"", json);
            Assert.Contains("\"alias\"", json);
            Assert.Contains("\"value\"", json);
            Assert.Contains("\"orderBys\"", json);
            Assert.Contains("\"field\"", json);
            Assert.Contains("\"asc\"", json);
            Assert.Contains("\"skip\"", json);
            Assert.Contains("\"take\"", json);
            Assert.Contains("\"where\"", json);
            Assert.DoesNotContain("\"Selects\"", json);
            Assert.DoesNotContain("\"OrderBys\"", json);
            Assert.DoesNotContain("\"$orderby\"", json);
        }

        [Fact]
        public void Deserialize_PropertyNamesAndMarkers_AreCaseInsensitive()
        {
            const string json = """
                {
                  "$SELECT": {
                    "$FROM": { "$TABLE": "System.String" },
                    "WHERE": { "==": [{ "#": "Id" }, 1] }
                  },
                  "SELECTS": [{ "ALIAS": "Id", "VALUE": { "#": "Id" } }]
                }
                """;

            var select = Assert.IsType<SelectExpr>(JsonSerializer.Deserialize<Expr>(json));
            var from = Assert.IsType<FromExpr>(select.Source);
            Assert.Equal(typeof(string), Assert.IsType<TableExpr>(from.Source).Type);
            Assert.NotNull(from.Where);
            Assert.Equal("Id", Assert.Single(select.Selects).Alias);
        }

        [Fact]
        public void SerializeAndDeserialize_FromExprWithWhere_RoundTrips()
        {
            var expr = new FromExpr(typeof(string)) { Where = Expr.Prop("Id") == 1 };

            var json = JsonSerializer.Serialize<Expr>(expr);
            Assert.Contains("\"where\"", json);
            Assert.DoesNotContain("$where", json);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_GroupByExpr_RoundTrips()
        {
            var expr = new GroupByExpr(new FromExpr(typeof(string)), Expr.Prop("DeptId"), Expr.Prop("Status"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_HavingExpr_RoundTrips()
        {
            var expr = new HavingExpr(new GroupByExpr(), Expr.Prop("Count") > 1);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_OrderByExpr_RoundTrips()
        {
            var expr = new OrderByExpr(new FromExpr(typeof(string)), new OrderByItemExpr(Expr.Prop("Name"), true));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_OrderByExpr_Descending_RoundTrips()
        {
            var expr = new OrderByExpr(new FromExpr(typeof(string)), new OrderByItemExpr(Expr.Prop("Age"), false));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_OrderByItemExpr_RoundTrips()
        {
            var expr = new OrderByItemExpr(Expr.Prop("Name"), false);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_SectionExpr_RoundTrips()
        {
            var expr = new SectionExpr(new FromExpr(typeof(string)), 10, 20);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_SelectExpr_RoundTrips()
        {
            var expr = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Name").As("UserName"), Expr.Prop("Age").As("UserAge"));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_SelectExpr_WithNextSelects_RoundTrips()
        {
            var expr = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Name").As("Code"));
            expr.NextSelects.Add(new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Age").As("Code"))
            {
                SetType = SelectSetType.UnionAll
            });
            expr.NextSelects.Add(new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Id").As("Code"))
            {
                SetType = SelectSetType.Except
            });

            var json = JsonSerializer.Serialize<Expr>(expr);
            Assert.Contains("\"nextSelects\"", json);
            Assert.Contains("\"setType\":\"Except\"", json);

            var result = Assert.IsType<SelectExpr>(JsonSerializer.Deserialize<Expr>(json));
            Assert.Equal(2, result.NextSelects.Count);
            Assert.Equal(SelectSetType.UnionAll, result.NextSelects[0].SetType);
            Assert.Equal(SelectSetType.Except, result.NextSelects[1].SetType);
            Assert.Equal(expr, result);
        }

        [Fact]
        public void Deserialize_SelectExpr_WithNextSelects_FromJson()
        {
            const string json = """
                {
                  "$select": {"$from": {"$table": "System.String"}},
                  "Selects": [{"Alias":"Code","Value":{"#":"Name"}}],
                  "NextSelects": [
                    {"$select":{"$from":{"$table":"System.String"}},"Selects":[{"Alias":"Code","Value":{"#":"Age"}}],"SetType":"Union"},
                    {"$select":{"$from":{"$table":"System.String"}},"Selects":[{"Alias":"Code","Value":{"#":"Id"}}],"SetType":"Intersect"}
                  ]
                }
                """;

            var result = Assert.IsType<SelectExpr>(JsonSerializer.Deserialize<Expr>(json));
            Assert.Equal(2, result.NextSelects.Count);
            Assert.Equal(SelectSetType.Union, result.NextSelects[0].SetType);
            Assert.Equal(SelectSetType.Intersect, result.NextSelects[1].SetType);
        }

        [Fact]
        public void SerializeAndDeserialize_SelectItemExpr_RoundTrips()
        {
            var expr = new SelectItemExpr(Expr.Prop("Name"), "UserName");

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_UpdateExpr_RoundTrips()
        {
            var expr = new UpdateExpr(new TableExpr(typeof(string)), Expr.Prop("Id") == 1);
            expr.Sets.Add(new SetItem(Expr.Prop("Name"), new ValueExpr("newName")));

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_DeleteExpr_RoundTrips()
        {
            var expr = new DeleteExpr(new TableExpr(typeof(string)), Expr.Prop("Id") == 1);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_TableJoinExpr_RoundTrips()
        {
            var expr = new TableJoinExpr(new TableExpr(typeof(int)), Expr.Prop("Id") == Expr.Prop("ForeignId"))
            {
                JoinType = TableJoinType.Inner
            };

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var join = Assert.IsType<TableJoinExpr>(result);
            Assert.Equal(TableJoinType.Inner, join.JoinType);
        }

        [Fact]
        public void SerializeAndDeserialize_FromExpr_WithJoins_RoundTrips()
        {
            var expr = new FromExpr(typeof(string));
            expr.Joins.Add(new TableJoinExpr(new TableExpr(typeof(int)), Expr.Prop("Id") == Expr.Prop("ForeignId"))
            {
                JoinType = TableJoinType.Left
            });

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_ComplexChainedQuery_RoundTrips()
        {
            var expr = Expr.From(typeof(string))
                .Where(Expr.Prop("Age") > 18)
                .OrderBy(Expr.Prop("Name").Asc())
                .Section(0, 10);

            var json = JsonSerializer.Serialize<Expr>(expr);
            Assert.Contains("\"where\"", json);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var section = Assert.IsType<SectionExpr>(result);
            var orderBy = Assert.IsType<OrderByExpr>(section.Source);
            var from = Assert.IsType<FromExpr>(orderBy.Source);
            Assert.NotNull(from.Where);
            Assert.Equal(expr, result);
        }

        [Fact]
        public void SerializeAndDeserialize_CommonTableExpr_RoundTrips()
        {
            var cteSelect = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Id").As("Id")) { Alias = "MyCTE" };
            var expr = new CommonTableExpr(cteSelect);

            var json = JsonSerializer.Serialize<Expr>(expr);
            var result = JsonSerializer.Deserialize<Expr>(json);

            var cte = Assert.IsType<CommonTableExpr>(result);
            Assert.Equal("MyCTE", cte.Alias);
        }

        [Fact]
        public void SerializeAndDeserialize_DuplicateCommonTableAlias_UsesAliasOnlyAfterFirst()
        {
            var first = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Id").As("Id")).With("MyCTE");
            var second = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Id").As("Id")).With("MyCTE");
            var expr = first
                .Where(Expr.Prop("Id").In(second.Select(Expr.Prop("Id"))))
                .Select(Expr.Prop("Id"));

            var json = JsonSerializer.Serialize<Expr>(expr);

            Assert.Single(Regex.Matches(json, "\"alias\":\"MyCTE\""));
            Assert.Contains("\"$cte\":\"MyCTE\"", json);

            var result = JsonSerializer.Deserialize<Expr>(json);
            Assert.Equal(expr, result);
        }

        [Fact]
        public void Serialize_DifferentCommonTableAliasDefinitions_ThrowsInvalidOperationException()
        {
            var first = new SelectExpr(new FromExpr(typeof(string)), Expr.Prop("Id").As("Id")).With("MyCTE");
            var second = new SelectExpr(
                new FromExpr(typeof(string)).Where(Expr.Prop("Age") > 18),
                Expr.Prop("Id").As("Id")).With("MyCTE");
            var expr = first
                .Where(Expr.Prop("Id").In(second.Select(Expr.Prop("Id"))))
                .Select(Expr.Prop("Id"));

            var ex = Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize<Expr>(expr));
            Assert.Contains("MyCTE", ex.Message);
        }

        [Fact]
        public void Serialize_LogicBinary_CompactFormat()
        {
            Expr varExpr = Expr.Prop("Age") > 18;
            Assert.Equal("{\">\":[{\"#\":\"Age\"},{\"@\":18}]}", JsonSerializer.Serialize(varExpr, s_jsonOptions));
            Assert.Equal(varExpr, JsonSerializer.Deserialize<Expr>("{\">\":[{\"#\":\"Age\"},{\"@\":18}]}"));

            Expr constExpr = Expr.Prop("Age") == Expr.Const(18);
            Assert.Equal("{\"==\":[{\"#\":\"Age\"},18]}", JsonSerializer.Serialize(constExpr, s_jsonOptions));
            Assert.Equal(constExpr, JsonSerializer.Deserialize<Expr>("{\"==\":[{\"#\":\"Age\"},18]}"));
        }

        [Fact]
        public void SerializeAndDeserialize_AllBinaryOperators_RoundTripInCompactFormat()
        {
            foreach (LogicOperator op in Enum.GetValues<LogicOperator>())
            {
                Expr expr = new LogicBinaryExpr(Expr.Prop("Field"), op, Expr.Value(1));
                string json = JsonSerializer.Serialize(expr);
                Assert.DoesNotContain("\"Left\"", json);
                Assert.Equal(expr, JsonSerializer.Deserialize<Expr>(json));
            }

            foreach (ValueOperator op in Enum.GetValues<ValueOperator>())
            {
                Expr expr = new ValueBinaryExpr(Expr.Prop("Field"), op, Expr.Value(1));
                string json = JsonSerializer.Serialize(expr);
                Assert.DoesNotContain("\"Left\"", json);
                Assert.Equal(expr, JsonSerializer.Deserialize<Expr>(json));
            }

            Assert.Equal("{\"%\":[{\"#\":\"X\"},{\"@\":1}]}", JsonSerializer.Serialize<Expr>(new ValueBinaryExpr(Expr.Prop("X"), ValueOperator.Modulo, Expr.Value(1))));
        }

        [Fact]
        public void Serialize_AndOr_CompactFormatAndPreserveOrder()
        {
            var andExpr = new AndExpr(Expr.Prop("A") == 1, Expr.Prop("B") == 2, Expr.Prop("C") == 3);
            Assert.Equal("{\"&\":[{\"==\":[{\"#\":\"A\"},{\"@\":1}]},{\"==\":[{\"#\":\"B\"},{\"@\":2}]},{\"==\":[{\"#\":\"C\"},{\"@\":3}]}]}", JsonSerializer.Serialize<Expr>(andExpr, s_jsonOptions));
            Assert.Equal(andExpr, JsonSerializer.Deserialize<Expr>(JsonSerializer.Serialize<Expr>(andExpr, s_jsonOptions)));

            var orExpr = new OrExpr(Expr.Prop("A") == 1, Expr.Prop("B") == 2);
            Assert.Equal("{\"|\":[{\"==\":[{\"#\":\"A\"},{\"@\":1}]},{\"==\":[{\"#\":\"B\"},{\"@\":2}]}]}", JsonSerializer.Serialize<Expr>(orExpr, s_jsonOptions));
            Assert.Equal(orExpr, JsonSerializer.Deserialize<Expr>(JsonSerializer.Serialize<Expr>(orExpr, s_jsonOptions)));

            Assert.Equal("{\"&\":[]}", JsonSerializer.Serialize<Expr>(new AndExpr(), s_jsonOptions));
            Assert.Equal("{\"|\":[]}", JsonSerializer.Serialize<Expr>(new OrExpr(), s_jsonOptions));
            Assert.Equal(new AndExpr(), JsonSerializer.Deserialize<Expr>("{\"&\":[]}"));
            Assert.Equal(new OrExpr(), JsonSerializer.Deserialize<Expr>("{\"|\":[]}"));

            var single = new AndExpr(Expr.Prop("A") == 1);
            Assert.Equal(single, JsonSerializer.Deserialize<Expr>("{\"&\":[{\"==\":[{\"#\":\"A\"},{\"@\":1}]}]}"));
        }

        [Fact]
        public void Serialize_NotAndNestedLogic_CompactFormat()
        {
            Expr notExpr = new NotExpr(Expr.Prop("Id") == 1);
            string notJson = JsonSerializer.Serialize(notExpr);
            Assert.Equal("{\"!\":{\"==\":[{\"#\":\"Id\"},{\"@\":1}]}}", notJson);
            Assert.Equal(notExpr, JsonSerializer.Deserialize<Expr>(notJson));

            var valueBinary = new ValueBinaryExpr(Expr.Prop("X"), ValueOperator.Add, Expr.Value(1));
            var nested = new LogicBinaryExpr(valueBinary, LogicOperator.GreaterThan, Expr.Const(10));
            string nestedJson = JsonSerializer.Serialize<Expr>(nested, s_jsonOptions);
            Assert.Equal("{\">\":[{\"+\":[{\"#\":\"X\"},{\"@\":1}]},10]}", nestedJson);
            Assert.Equal(nested, JsonSerializer.Deserialize<Expr>(nestedJson));
        }

        [Theory]
        [InlineData("{\"==\":[{\"#\":\"Age\"}]}")]
        [InlineData("{\"==\":[{\"#\":\"Age\"},1,2]}")]
        [InlineData("{\"==\":{\"#\":\"Age\"}}")]
        [InlineData("{\"&\":{}}")]
        [InlineData("{\"$const\":42}")]
        public void Deserialize_InvalidCompactFormats_ThrowJsonException(string json)
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Expr>(json));
        }

        [Fact]
        public void SerializeAndDeserialize_Function_CompactFormat()
        {
            Expr sum = new FunctionExpr("SUM", Expr.Prop("Price"));
            string sumJson = JsonSerializer.Serialize(sum);
            Assert.Equal("{\"$fn\":[\"SUM\",{\"#\":\"Price\"}]}", sumJson);
            Assert.Equal(sum, JsonSerializer.Deserialize<Expr>(sumJson));

            Expr count = new FunctionExpr("COUNT", Expr.Prop("Id")) { IsAggregate = true };
            string countJson = JsonSerializer.Serialize(count);
            Assert.Equal("{\"$agg\":[\"COUNT\",{\"#\":\"Id\"}]}", countJson);
            var countResult = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>(countJson));
            Assert.True(countResult.IsAggregate);
            Assert.Equal(count, countResult);

            Expr coalesce = new FunctionExpr("COALESCE", Expr.Prop("Name"), Expr.Const("N/A"));
            string coalesceJson = JsonSerializer.Serialize(coalesce);
            Assert.Equal("{\"$fn\":[\"COALESCE\",{\"#\":\"Name\"},\"N/A\"]}", coalesceJson);
            Assert.Equal(coalesce, JsonSerializer.Deserialize<Expr>(coalesceJson));

            Expr now = Expr.Now();
            string nowJson = JsonSerializer.Serialize(now);
            Assert.Equal("{\"$fn\":[\"Now\"]}", nowJson);
            Assert.Equal(now, JsonSerializer.Deserialize<Expr>(nowJson));

            var unnamed = new FunctionExpr();
            string unnamedJson = JsonSerializer.Serialize(unnamed);
            Assert.Equal("{\"$fn\":[null]}", unnamedJson);
            var unnamedResult = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>(unnamedJson));
            Assert.Null(unnamedResult.FunctionName);
            Assert.Equal(unnamed, unnamedResult);

            var emptyName = new FunctionExpr("");
            string emptyNameJson = JsonSerializer.Serialize(emptyName);
            Assert.Equal("{\"$fn\":[\"\"]}", emptyNameJson);
            var emptyNameResult = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>(emptyNameJson));
            Assert.Equal("", emptyNameResult.FunctionName);
            Assert.Equal(emptyName, emptyNameResult);

            Expr ifExpr = Expr.If(Expr.Prop("A") == 1, Expr.Const("x"), Expr.Const("y"));
            string ifJson = JsonSerializer.Serialize(ifExpr);
            Assert.StartsWith("{\"$fn\":[\"CASE\",", ifJson);
            Assert.Equal(ifExpr, JsonSerializer.Deserialize<Expr>(ifJson));
        }

        [Fact]
        public void Deserialize_LegacyFunctionFormats_AreSupported()
        {
            var compact = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"func\",\"SUM\":[{\"#\":\"Price\"}]}"));
            Assert.Equal("SUM", compact.FunctionName);
            Assert.Single(compact.Args);
            Assert.False(compact.IsAggregate);

            var aggregate = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"func\",\"COUNT\":[{\"#\":\"Id\"}],\"IsAggregate\":true}"));
            Assert.Equal("COUNT", aggregate.FunctionName);
            Assert.True(aggregate.IsAggregate);

            var full = Assert.IsType<FunctionExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"func\",\"FunctionName\":\"SUM\",\"Args\":[{\"#\":\"Price\"}]}"));
            Assert.Equal("SUM", full.FunctionName);
            Assert.Single(full.Args);
        }

        [Theory]
        [InlineData("{\"$fn\":[]}")]
        [InlineData("{\"$fn\":[123,{\"#\":\"A\"}]}")]
        [InlineData("{\"$agg\":{\"SUM\":[]}}")]
        public void Deserialize_InvalidCompactFunction_ThrowsJsonException(string json)
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Expr>(json));
        }

        [Fact]
        public void Serialize_ValueExpr_KeepsMinimalForms()
        {
            Assert.Equal("42", JsonSerializer.Serialize<Expr>(new ValueExpr(42) { IsConst = true }));
            Assert.Equal("\"a\"", JsonSerializer.Serialize<Expr>(new ValueExpr("a") { IsConst = true }));
            Assert.Equal("{\"@\":42}", JsonSerializer.Serialize<Expr>(new ValueExpr(42)));
            Assert.Equal("[1,2,3]", JsonSerializer.Serialize<Expr>(new ValueExpr(new[] { 1, 2, 3 }) { IsConst = true }));
            Assert.Equal("{\"#\":\"Id\"}", JsonSerializer.Serialize<Expr>(new ValueExpr(Expr.Prop("Id"))));
        }

        [Fact]
        public void SerializeAndDeserialize_ConstDictionary_UsesConstKeyword()
        {
            var value = new Dictionary<string, object> { ["a"] = 1 };
            var expr = new ValueExpr(value) { IsConst = true };
            string json = JsonSerializer.Serialize<Expr>(expr);
            Assert.Equal("{\"$const\":{\"a\":1}}", json);
            var result = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>(json));
            Assert.True(result.IsConst);
            var dict = Assert.IsType<Dictionary<string, object>>(result.Value);
            Assert.Equal(1, dict["a"]);

            string emptyJson = JsonSerializer.Serialize<Expr>(new ValueExpr(new Dictionary<string, object>()) { IsConst = true });
            Assert.Equal("{\"$const\":{}}", emptyJson);
            var emptyResult = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>(emptyJson));
            Assert.True(emptyResult.IsConst);
            Assert.Empty(Assert.IsType<Dictionary<string, object>>(emptyResult.Value));
        }

        [Theory]
        [InlineData("{\"$const\":{\"#\":\"Age\"}}", "#")]
        [InlineData("{\"$const\":{\"$\":\"x\"}}", "$")]
        [InlineData("{\"$const\":{\"!\":true}}", "!")]
        [InlineData("{\"$const\":{\"&\":1}}", "&")]
        [InlineData("{\"$const\":{\"==\":2}}", "==")]
        [InlineData("{\"$const\":{\"$fn\":\"x\"}}", "$fn")]
        public void Deserialize_ConstDictionary_DoesNotParsePayloadAsExpr(string json, string key)
        {
            var result = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>(json));
            Assert.True(result.IsConst);
            var dict = Assert.IsType<Dictionary<string, object>>(result.Value);
            Assert.True(dict.ContainsKey(key));
        }

        [Fact]
        public void Deserialize_ValueExpr_RestoresIsConst()
        {
            var constScalar = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("42"));
            Assert.Equal(42, constScalar.Value);
            Assert.True(constScalar.IsConst);

            var constArray = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("[1,2,3]"));
            Assert.True(constArray.IsConst);
            Assert.Equal(3, Assert.IsType<List<object>>(constArray.Value).Count);

            var variable = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("{\"@\":42}"));
            Assert.Equal(42, variable.Value);
            Assert.False(variable.IsConst);

            var constDate = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("{\"$datetime\":\"2024-01-15T10:30:45Z\"}"));
            Assert.True(constDate.IsConst);
            Assert.IsType<DateTime>(constDate.Value);

            var fullConst = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"value\",\"Value\":42,\"IsConst\":true}"));
            Assert.True(fullConst.IsConst);
            Assert.Equal(42, fullConst.Value);

            var fullVar = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"value\",\"Value\":42,\"IsConst\":false}"));
            Assert.False(fullVar.IsConst);

            var oldConst = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"const\",\"Value\":42}"));
            Assert.True(oldConst.IsConst);
            Assert.Equal(42, oldConst.Value);

            Assert.Null(JsonSerializer.Deserialize<Expr>("null"));
        }

        [Fact]
        public void SerializeAndDeserialize_NativeTypesKeepForms()
        {
            var date = new DateTime(2024, 1, 15, 10, 30, 45, DateTimeKind.Utc);
            Expr constDate = new ValueExpr(date) { IsConst = true };
            string json = JsonSerializer.Serialize(constDate);
            Assert.StartsWith("{\"$datetime\":", json);
            var result = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>(json));
            Assert.True(result.IsConst);
            Assert.Equal(date, result.Value);

            var guid = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
            Expr varGuid = new ValueExpr(guid);
            string guidJson = JsonSerializer.Serialize(varGuid);
            Assert.Equal("{\"@\":{\"$guid\":\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"}}", guidJson);
            var guidResult = Assert.IsType<ValueExpr>(JsonSerializer.Deserialize<Expr>(guidJson));
            Assert.False(guidResult.IsConst);
            Assert.Equal(guid, guidResult.Value);
        }

        [Fact]
        public void Deserialize_LegacyBinaryAndLogicFormats_AreSupported()
        {
            var legacy = Assert.IsType<LogicBinaryExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}"));
            Assert.Equal(LogicOperator.Equal, legacy.Operator);
            Assert.Equal("Name", Assert.IsType<PropertyExpr>(legacy.Left).PropertyName);
            Assert.False(Assert.IsType<ValueExpr>(legacy.Right).IsConst);

            var legacyAnd = Assert.IsType<AndExpr>(JsonSerializer.Deserialize<Expr>("{\"$and\":[{\"$\":\">=\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":18}},{\"$\":\"contains\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"a\"}}]}"));
            Assert.Equal(2, legacyAnd.Count);
            Assert.All(legacyAnd, item => Assert.IsType<LogicBinaryExpr>(item));

            var legacyOr = Assert.IsType<OrExpr>(JsonSerializer.Deserialize<Expr>("{\"$or\":[{\"$\":\"==\",\"Left\":{\"#\":\"A\"},\"Right\":{\"@\":1}},{\"$\":\"==\",\"Left\":{\"#\":\"B\"},\"Right\":{\"@\":2}}]}"));
            Assert.Equal(2, legacyOr.Count);

            var legacyFull = Assert.IsType<LogicBinaryExpr>(JsonSerializer.Deserialize<Expr>("{\"$\":\"logic\",\"Operator\":\"GreaterThan\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":18}}"));
            Assert.Equal(LogicOperator.GreaterThan, legacyFull.Operator);

            var mixed = Assert.IsType<AndExpr>(JsonSerializer.Deserialize<Expr>("{\"&\":[{\"$\":\"==\",\"Left\":{\"#\":\"A\"},\"Right\":{\"@\":1}},{\">\":[{\"#\":\"B\"},{\"@\":2}]}]}"));
            Assert.Equal(2, mixed.Count);
            Assert.All(mixed, item => Assert.IsType<LogicBinaryExpr>(item));
        }
    }
}
