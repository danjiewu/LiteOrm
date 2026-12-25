using LiteOrm.Common;
using LiteOrm.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    [Service(Name = "McpSampleService")]
    [Description("MCP 示例服务")]
    public interface IMcpSampleService
    {
        [ServiceMethod(MethodName = "add")]
        [Description("两数相加")]
        [DisplayName("加法显示名")]
        int Add([Description("第一个加数")] int a, [Description("第二个加数")] int b);

        [ServiceMethod(IsService = false)]
        void Hidden();
    }

    [Table("McpIndexedEntities")]
    [TableIndex("Name", "Age", Name = "IX_McpIndexedEntities_Name_Age", IsUnique = true)]
    [TableIndex("Age")]
    public class McpIndexedEntity
    {
        [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
        public int Id { get; set; }

        [Column("Name")]
        public string? Name { get; set; }

        [Column("Age")]
        public int Age { get; set; }
    }

    public class McpToolTests
    {
        private const string SqliteTestUser = "SqliteTestUser";

        [Fact]
        public async Task ListEntities_ShouldFilterByKeyword()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var result = await host.CallToolSuccessAsync("liteorm_list_entities", Args(("keyword", SqliteTestUser)));
            var entities = result["entities"]!.AsArray();

            var entity = Assert.Single(entities, e => e!["entityType"]!.GetValue<string>() == SqliteTestUser);
            Assert.Equal("SqliteTestUsers", entity!["tableName"]!.GetValue<string>());
            Assert.Equal("SQLite 测试用户", entity["description"]!.GetValue<string>());
            Assert.Equal("SQLite 测试用户显示名", entity["displayName"]!.GetValue<string>());
            Assert.Equal(4, entity["columnCount"]!.GetValue<int>());
            Assert.Contains("Id", entity["primaryKeyColumns"]!.AsArray().Select(n => n!.GetValue<string>()));
        }

        [Fact]
        public async Task DescribeEntity_ShouldReturnColumnsKeysAndWritableColumns()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var schema = await host.CallToolSuccessAsync("liteorm_describe_entity", Args(("entity", SqliteTestUser)));

            Assert.Equal(SqliteTestUser, schema["entityType"]!.GetValue<string>());
            Assert.Equal("SQLite 测试用户", schema["description"]!.GetValue<string>());
            Assert.Equal("SQLite 测试用户显示名", schema["displayName"]!.GetValue<string>());
            Assert.Equal("SqliteTestUsers", schema["tableName"]!.GetValue<string>());
            Assert.Contains("Id", schema["primaryKeyColumns"]!.AsArray().Select(n => n!.GetValue<string>()));
            Assert.Equal("Id", schema["identityColumn"]!.GetValue<string>());
            Assert.Contains("Name", schema["insertableColumns"]!.AsArray().Select(n => n!.GetValue<string>()));

            var columns = schema["columns"]!.AsArray();
            var idColumn = Assert.Single(columns, c => c!["propertyName"]!.GetValue<string>() == "Id")!;
            Assert.True(idColumn["isPrimaryKey"]!.GetValue<bool>());
            Assert.True(idColumn["isIdentity"]!.GetValue<bool>());
            Assert.Equal("主键", idColumn["description"]!.GetValue<string>());
            Assert.Equal("主键显示名", idColumn["displayName"]!.GetValue<string>());
            Assert.Equal("SqliteTestUsers", schema["tableName"]!.GetValue<string>());

            var nameColumn = Assert.Single(columns, c => c!["propertyName"]!.GetValue<string>() == "Name")!;
            Assert.Equal("Name", nameColumn["columnName"]!.GetValue<string>());
            Assert.Equal("String", nameColumn["propertyType"]!.GetValue<string>());
            Assert.Equal("用户名称", nameColumn["description"]!.GetValue<string>());
            Assert.Equal("用户名称显示名", nameColumn["displayName"]!.GetValue<string>());
            Assert.Empty(schema["indexes"]!.AsArray());
        }

        [Fact]
        public async Task DescribeEntity_ShouldReturnTableIndexes()
        {
            await using var host = await McpTestHost.CreateAsync(
                configure: options => options.EntityTypes = new[] { typeof(Models.SqliteTestUser), typeof(McpIndexedEntity) },
                cancellationToken: TestContext.Current.CancellationToken);

            var schema = await host.CallToolSuccessAsync("liteorm_describe_entity", Args(("entity", nameof(McpIndexedEntity))));
            Assert.Null(schema["displayName"]);
            var indexes = schema["indexes"]!.AsArray();

            Assert.Equal(2, indexes.Count);
            var composite = Assert.Single(indexes, i => i!["name"]?.GetValue<string>() == "IX_McpIndexedEntities_Name_Age");
            Assert.True(composite!["isUnique"]!.GetValue<bool>());
            Assert.Equal(new[] { "Name", "Age" }, composite["columns"]!.AsArray().Select(c => c!.GetValue<string>()));

            var single = Assert.Single(indexes, i => i!["name"] is null);
            Assert.False(single!["isUnique"]!.GetValue<bool>());
            Assert.Equal(new[] { "Age" }, single["columns"]!.AsArray().Select(c => c!.GetValue<string>()));
        }

        [Fact]
        public async Task DescribeEntity_UnknownEntity_ShouldReturnToolError()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var (isError, _, text) = await host.CallToolAsync("liteorm_describe_entity", Args(("entity", "NoSuchEntity")));

            Assert.True(isError);
            Assert.Contains("NoSuchEntity", text);
        }

        [Fact]
        public async Task ListServices_And_DescribeService_ShouldExposeServiceMetadata()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var list = await host.CallToolSuccessAsync("liteorm_list_services", Args(("keyword", "McpSampleService")));
            var service = Assert.Single(list["services"]!.AsArray(), s => s!["name"]!.GetValue<string>() == "McpSampleService");
            Assert.Equal("MCP 示例服务", service!["description"]!.GetValue<string>());
            Assert.Null(service!["displayName"]);
            Assert.Equal(1, service!["methodCount"]!.GetValue<int>());

            var schema = await host.CallToolSuccessAsync("liteorm_describe_service", Args(("service", "McpSampleService")));
            Assert.Equal("MCP 示例服务", schema["description"]!.GetValue<string>());
            Assert.Null(schema["displayName"]);
            var methods = schema["methods"]!.AsArray();
            var add = Assert.Single(methods, m => m!["name"]!.GetValue<string>() == "add")!;
            Assert.Equal("Add", add["declaredName"]!.GetValue<string>());
            Assert.Equal("两数相加", add["description"]!.GetValue<string>());
            Assert.Equal("加法显示名", add["displayName"]!.GetValue<string>());
            Assert.Equal(2, add["parameters"]!.AsArray().Count);
            Assert.Equal("第一个加数", add["parameters"]![0]!["description"]!.GetValue<string>());
            Assert.Null(add["parameters"]![0]!["displayName"]);
            Assert.Equal("第二个加数", add["parameters"]![1]!["description"]!.GetValue<string>());
            Assert.Null(add["parameters"]![1]!["displayName"]);
            Assert.False(schema["allowAnonymous"]!.GetValue<bool>());
            // [ServiceMethod(IsService = false)] 的方法不暴露
            Assert.DoesNotContain(methods, m => m!["name"]!.GetValue<string>() == "Hidden");
        }

        [Fact]
        public async Task DescribeService_GenericServiceName_ShouldResolve()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var schema = await host.CallToolSuccessAsync("liteorm_describe_service", Args(("service", $"IEntityViewService<{SqliteTestUser}>")));

            Assert.True(schema["isGeneric"]!.GetValue<bool>());
            Assert.Contains("IEntityViewService", schema["name"]!.GetValue<string>());
            Assert.Equal("Generic read-only entity query service interface providing operations to query entities by primary key or condition, iterate entities, and project query results.", schema["description"]!.GetValue<string>());
            var methods = schema["methods"]!.AsArray();
            Assert.NotEmpty(methods);
            Assert.All(methods, m => Assert.False(string.IsNullOrWhiteSpace(m!["description"]!.GetValue<string>())));
        }

        [Fact]
        public void McpAssembly_ShouldHaveMinimalDependencies()
        {
            var referenced = typeof(LiteOrmMcpOptions).Assembly.GetReferencedAssemblies()
                .Select(a => a.Name!)
                .ToList();

            Assert.Contains("LiteOrm.Common", referenced);
            Assert.Contains("ModelContextProtocol.Core", referenced);
            Assert.DoesNotContain("LiteOrm", referenced);
            Assert.DoesNotContain(referenced, name => name.StartsWith("LiteOrm.Remote", StringComparison.Ordinal));
            Assert.DoesNotContain(referenced, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ValidateExpr_ShouldParseAndValidate()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var valid = await host.CallToolSuccessAsync("liteorm_validate_expr", new JsonObject
            {
                ["expr"] = JsonNode.Parse("{\"$and\":[{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}},{\"$\":\">=\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":18}}]}"),
                ["entity"] = SqliteTestUser,
            });
            Assert.True(valid["valid"]!.GetValue<bool>());
            Assert.Equal("And", valid["exprType"]!.GetValue<string>());

            var invalidJson = await host.CallToolSuccessAsync("liteorm_validate_expr", Args(("expr", "{not-json")));
            Assert.False(invalidJson["valid"]!.GetValue<bool>());
            Assert.NotNull(invalidJson["error"]);

            var any = await host.CallToolSuccessAsync("liteorm_validate_expr", Args(("expr", "{\"#\":\"Name\"}"), ("mode", "any")));
            Assert.True(any["valid"]!.GetValue<bool>());
            Assert.Equal("Property", any["exprType"]!.GetValue<string>());
        }

        [Fact]
        public async Task DataPipeline_InsertQueryUpdateDelete_ShouldWork()
        {
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: TestContext.Current.CancellationToken);

            // 1. insert
            var aliceResult = await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject
                {
                    ["name"] = "alice",
                    ["age"] = 18,
                    ["createTime"] = "2024-01-02T03:04:05",
                },
            });
            Assert.True(aliceResult["success"]!.GetValue<bool>());
            var aliceId = aliceResult["entity"]!["id"]!.GetValue<int>();
            Assert.True(aliceId > 0);
            Assert.Equal("alice", aliceResult["entity"]!["name"]!.GetValue<string>());

            var bobResult = await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject
                {
                    ["name"] = "bob",
                    ["age"] = 30,
                    ["createTime"] = "2024-02-03T04:05:06",
                },
            });
            var bobId = bobResult["entity"]!["id"]!.GetValue<int>();

            // 2. query with filter / order / paging / total
            var query = await host.CallToolSuccessAsync("liteorm_query", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["filter"] = JsonNode.Parse("{\"$\":\">=\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":18}}"),
                ["orderBy"] = new JsonArray(new JsonObject { ["field"] = "Age", ["descending"] = true }),
                ["skip"] = 0,
                ["take"] = 1,
                ["includeTotal"] = true,
            });
            Assert.Equal(1, query["count"]!.GetValue<int>());
            Assert.Equal(2, query["total"]!.GetValue<int>());
            Assert.Equal("bob", query["items"]![0]!["name"]!.GetValue<string>());

            // 3. count
            var count = await host.CallToolSuccessAsync("liteorm_count", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["filter"] = JsonNode.Parse("{\"$\":\">=\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":25}}"),
            });
            Assert.Equal(1, count["count"]!.GetValue<int>());

            // 4. get
            var get = await host.CallToolSuccessAsync("liteorm_get", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["id"] = aliceId,
            });
            Assert.True(get["found"]!.GetValue<bool>());
            Assert.Equal("alice", get["entity"]!["name"]!.GetValue<string>());

            // 5. update
            var update = await host.CallToolSuccessAsync("liteorm_update", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject
                {
                    ["id"] = aliceId,
                    ["name"] = "alice2",
                    ["age"] = 19,
                    ["createTime"] = "2024-01-02T03:04:05",
                },
            });
            Assert.True(update["success"]!.GetValue<bool>());
            var getUpdated = await host.CallToolSuccessAsync("liteorm_get", Args(("entity", SqliteTestUser), ("id", aliceId)));
            Assert.Equal("alice2", getUpdated["entity"]!["name"]!.GetValue<string>());

            // 6. update-where (UpdateExpr 由 LiteOrm API 构造后序列化为 JSON)
            var updateExpr = Expr.Update<Models.SqliteTestUser>()
                .Where(Expr.Prop("Age") >= 18)
                .Set("Name", Expr.Value("adult"));
            var updateWhere = await host.CallToolSuccessAsync("liteorm_update_where", Args(
                ("entity", SqliteTestUser),
                ("updateExpr", JsonSerializer.Serialize(updateExpr))));
            Assert.Equal(2, updateWhere["affected"]!.GetValue<int>());

            var afterUpdateWhere = await host.CallToolSuccessAsync("liteorm_query", Args(("entity", SqliteTestUser), ("take", 10)));
            Assert.Equal(2, afterUpdateWhere["count"]!.GetValue<int>());
            Assert.All(afterUpdateWhere["items"]!.AsArray(), item => Assert.Equal("adult", item!["name"]!.GetValue<string>()));

            // 7. delete by id
            var deleteBob = await host.CallToolSuccessAsync("liteorm_delete", Args(("entity", SqliteTestUser), ("id", bobId)));
            Assert.True(deleteBob["success"]!.GetValue<bool>());
            Assert.Equal(1, deleteBob["affected"]!.GetValue<int>());
            var getBob = await host.CallToolSuccessAsync("liteorm_get", Args(("entity", SqliteTestUser), ("id", bobId)));
            Assert.False(getBob["found"]!.GetValue<bool>());

            // 8. delete by filter
            var deleteByFilter = await host.CallToolSuccessAsync("liteorm_delete", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["filter"] = JsonNode.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"adult\"}}"),
            });
            Assert.Equal(1, deleteByFilter["affected"]!.GetValue<int>());

            // 9. empty table
            var finalCount = await host.CallToolSuccessAsync("liteorm_count", Args(("entity", SqliteTestUser)));
            Assert.Equal(0, finalCount["count"]!.GetValue<int>());
        }

        [Fact]
        public async Task QueryDynamic_SearchAsDict_Default_And_SearchAs_WithResultType()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: ct);
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "alice", ["age"] = 18, ["createTime"] = "2024-01-02T03:04:05" },
            });
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-02-03T04:05:06" },
            });

            // 动态查询默认（未指定 resultType）：按字典读取（SearchAsDict）
            var dictSelect = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Age") >= 18, Take = 10 },
                Expr.Prop("Name").As("UserName"),
                Expr.Prop("Age").As("UserAge"));
            var dictResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(dictSelect),
                ["includeTotal"] = true,
            });
            Assert.Equal(2, dictResult["count"]!.GetValue<int>());
            Assert.Equal(2, dictResult["total"]!.GetValue<int>());
            Assert.Equal(0, dictResult["skip"]!.GetValue<int>());
            Assert.Equal(10, dictResult["take"]!.GetValue<int>());
            var dictItems = dictResult["items"]!.AsArray();
            var bobDict = Assert.Single(dictItems, i => i!["UserName"]!.GetValue<string>() == "bob")!;
            Assert.Equal(30, bobDict["UserAge"]!.GetValue<int>());
            var aliceDict = Assert.Single(dictItems, i => i!["UserName"]!.GetValue<string>() == "alice")!;
            Assert.Equal(18, aliceDict["UserAge"]!.GetValue<int>());

            // resultType 支持 C# 基础类型别名与 System.* 简单名（标量按单列投影读取）
            var typedSelect = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Name") == "bob" },
                Expr.Prop("Name").As("Name"),
                Expr.Prop("Age").As("Age"));
            var scalarNameSelect = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Name") == "bob" },
                Expr.Prop("Name").As("Name"));
            var aliasResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(scalarNameSelect),
                ["resultType"] = "string",
            });
            Assert.Equal(1, aliasResult["count"]!.GetValue<int>());
            Assert.Equal("bob", aliasResult["items"]![0]!.GetValue<string>());

            var scalarAgeSelect = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Name") == "bob" },
                Expr.Prop("Age").As("Age"));
            var simpleNameResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(scalarAgeSelect),
                ["resultType"] = "Int32",
            });
            Assert.Equal(1, simpleNameResult["count"]!.GetValue<int>());
            Assert.Equal(30, simpleNameResult["items"]![0]!.GetValue<int>());

            // 同一 QueryExpr 不指定 resultType 时返回字典行
            var defaultDictResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(typedSelect),
            });
            Assert.Equal(1, defaultDictResult["count"]!.GetValue<int>());
            Assert.Equal("bob", defaultDictResult["items"]![0]!["Name"]!.GetValue<string>());
            Assert.Equal(30, defaultDictResult["items"]![0]!["Age"]!.GetValue<int>());

            // 非 QueryExpr JSON 应返回明确错误
            var (isError, _, text) = await host.CallToolAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonNode.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"bob\"}}"),
            });
            Assert.True(isError);
            Assert.Contains("QueryExpr", text);
        }

        [Fact]
        public async Task QueryDynamic_WithSetBranches_ShouldExecuteSetOperations()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: ct);
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "alice", ["age"] = 18, ["createTime"] = "2024-01-02T03:04:05" },
            });
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-02-03T04:05:06" },
            });

            var root = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Age") < 25 },
                Expr.Prop("Name").As("Name"));
            root.SetBranches.Add(new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Age") >= 25 },
                Expr.Prop("Name").As("Name"))
            {
                SetOperator = SetOperator.UnionAll
            });

            var result = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(root),
            });
            Assert.Equal(2, result["count"]!.GetValue<int>());
            var items = result["items"]!.AsArray();
            Assert.Contains(items, i => i!["Name"]!.GetValue<string>() == "alice");
            Assert.Contains(items, i => i!["Name"]!.GetValue<string>() == "bob");

            // 根 Section 分页在集合查询中按结果截断，不生成位于 UNION 之前的 LIMIT
            var pagedRoot = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Age") < 25, Take = 1 },
                Expr.Prop("Name").As("Name"));
            pagedRoot.SetBranches.Add(new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Age") >= 25 },
                Expr.Prop("Name").As("Name"))
            {
                SetOperator = SetOperator.UnionAll
            });

            var paged = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(pagedRoot),
            });
            Assert.Equal(1, paged["count"]!.GetValue<int>());
            Assert.Equal(1, paged["take"]!.GetValue<int>());
            Assert.Equal("alice", paged["items"]![0]!["Name"]!.GetValue<string>());
        }

        [Fact]
        public async Task QueryDynamic_ResultType_ShouldOnlySupportScalarTypesAndFallbackToDictionary()
        {
            var ct = TestContext.Current.CancellationToken;
            var typedSelect = new QueryExpr(
                new QueryExpr(typeof(Models.SqliteTestUser)) { Where = Expr.Prop("Name") == "bob" },
                Expr.Prop("Name").As("Name"),
                Expr.Prop("Age").As("Age"));

            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: ct);
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-01-02T03:04:05" },
            });

            // 标量 resultType 要求仅投影一列
            var (scalarError, _, scalarText) = await host.CallToolAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(typedSelect),
                ["resultType"] = "string",
            });
            Assert.True(scalarError);
            Assert.Contains("exactly one select item", scalarText, StringComparison.OrdinalIgnoreCase);

            // 自定义类型/实体/object/Stream/委托/字典/未知类型都不作为 resultType 解析，统一回退字典方式返回
            foreach (var resultType in new[]
            {
                typeof(McpToolTests).FullName!,
                typeof(Models.TestUser).FullName!,
                "Custom.UnknownDto",
                "System.Object",
                "System.IO.Stream",
                typeof(Action).FullName!,
                typeof(Dictionary<string, object>).AssemblyQualifiedName!,
            })
            {
                var fallback = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["selectExpr"] = JsonSerializer.Serialize<Expr>(typedSelect),
                    ["resultType"] = resultType,
                });
                Assert.Equal(1, fallback["count"]!.GetValue<int>());
                Assert.Equal("bob", fallback["items"]![0]!["Name"]!.GetValue<string>());
                Assert.Equal(30, fallback["items"]![0]!["Age"]!.GetValue<int>());
            }
        }

        [Fact]
        public async Task QueryDynamic_ShouldEnforceRowSelectItemAndOutputLimits()
        {
            var ct = TestContext.Current.CancellationToken;
            await using (var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configure: options =>
                {
                    options.MaxRows = 1;
                    options.MaxSelectItems = 2;
                },
                cancellationToken: ct))
            {
                await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["data"] = new JsonObject { ["name"] = "alice", ["age"] = 18, ["createTime"] = "2024-01-02T03:04:05" },
                });
                await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-01-02T03:04:05" },
                });

                // 动态查询同样应用 MaxRows：显式 Section Take 超过上限时截断
                var sectionSelect = new QueryExpr(
                    new QueryExpr(typeof(Models.SqliteTestUser)) { Take = 10 },
                    Expr.Prop("Name").As("Name"));
                var cappedResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["selectExpr"] = JsonSerializer.Serialize<Expr>(sectionSelect),
                });
                Assert.Equal(1, cappedResult["count"]!.GetValue<int>());
                Assert.Equal(1, cappedResult["take"]!.GetValue<int>());

                // 未提供 Section 时也限制在 MaxRows 内
                var noSectionSelect = new QueryExpr(
                    new QueryExpr(typeof(Models.SqliteTestUser)),
                    Expr.Prop("Name").As("Name"));
                var defaultResult = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["selectExpr"] = JsonSerializer.Serialize<Expr>(noSectionSelect),
                });
                Assert.Equal(1, defaultResult["count"]!.GetValue<int>());
                Assert.Equal(1, defaultResult["take"]!.GetValue<int>());

                // 投影项数量超过 MaxSelectItems 时拒绝
                var tooManySelects = new QueryExpr(
                    new QueryExpr(typeof(Models.SqliteTestUser)),
                    Expr.Prop("Id").As("Id"),
                    Expr.Prop("Name").As("Name"),
                    Expr.Prop("Age").As("Age"));
                var (selectError, _, selectText) = await host.CallToolAsync("liteorm_query_dynamic", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["selectExpr"] = JsonSerializer.Serialize<Expr>(tooManySelects),
                });
                Assert.True(selectError);
                Assert.Contains("MaxSelectItems", selectText);
            }

            // 输出体积超过 MaxOutputCharacters 时拒绝
            await using (var smallOutputHost = await McpTestHost.CreateAsync(
                enableWrite: true,
                configure: options => options.MaxOutputCharacters = 20,
                cancellationToken: ct))
            {
                await smallOutputHost.CallToolSuccessAsync("liteorm_insert", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-01-02T03:04:05" },
                });
                var outputSelect = new QueryExpr(
                    new QueryExpr(typeof(Models.SqliteTestUser)),
                    Expr.Prop("Name").As("Name"),
                    Expr.Prop("Age").As("Age"));
                var (outputError, outputStructured, outputText) = await smallOutputHost.CallToolAsync("liteorm_query_dynamic", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["selectExpr"] = JsonSerializer.Serialize<Expr>(outputSelect),
                });
                Assert.True(outputError);
                Assert.Contains("MaxOutputCharacters", outputText);
                Assert.Equal("output_too_large", outputStructured!["errorCode"]!.GetValue<string>());

                // 普通查询同样受 MaxOutputCharacters 限制
                var (queryError, queryStructured, queryText) = await smallOutputHost.CallToolAsync("liteorm_query", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                });
                Assert.True(queryError);
                Assert.Contains("MaxOutputCharacters", queryText);
                Assert.Equal("output_too_large", queryStructured!["errorCode"]!.GetValue<string>());

                // 单条读取同样受 MaxOutputCharacters 限制
                var (getError, getStructured, getText) = await smallOutputHost.CallToolAsync("liteorm_get", Args(("entity", SqliteTestUser), ("id", 1)));
                Assert.True(getError);
                Assert.Contains("MaxOutputCharacters", getText);
                Assert.Equal("output_too_large", getStructured!["errorCode"]!.GetValue<string>());
            }

            // 计数结果同样受 MaxOutputCharacters 限制
            await using (var tinyOutputHost = await McpTestHost.CreateAsync(
                enableWrite: true,
                configure: options => options.MaxOutputCharacters = 8,
                cancellationToken: ct))
            {
                await tinyOutputHost.CallToolSuccessAsync("liteorm_insert", new JsonObject
                {
                    ["entity"] = SqliteTestUser,
                    ["data"] = new JsonObject { ["name"] = "bob", ["age"] = 30, ["createTime"] = "2024-01-02T03:04:05" },
                });
                var (countError, countStructured, countText) = await tinyOutputHost.CallToolAsync("liteorm_count", Args(("entity", SqliteTestUser)));
                Assert.True(countError);
                Assert.Contains("MaxOutputCharacters", countText);
                Assert.Equal("output_too_large", countStructured!["errorCode"]!.GetValue<string>());
            }
        }

        [Fact]
        public async Task Delete_WithoutIdOrFilter_ShouldReturnToolError()
        {
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: TestContext.Current.CancellationToken);

            var (isError, _, text) = await host.CallToolAsync("liteorm_delete", Args(("entity", SqliteTestUser)));

            Assert.True(isError);
            Assert.Contains("id", text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task WriteOperationsDisabled_ShouldRejectInGatewayAndHideTools()
        {
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: TestContext.Current.CancellationToken);

            var disabled = await Assert.ThrowsAsync<McpToolException>(async () =>
                await host.Gateway.InsertEntityAsync(new InsertRequest
                {
                    Entity = SqliteTestUser,
                    Data = JsonDocument.Parse("{\"name\":\"x\",\"age\":1,\"createTime\":\"2024-01-01T00:00:00\"}").RootElement.Clone(),
                }, TestContext.Current.CancellationToken));
            Assert.Equal("tool_disabled", disabled.ErrorCode);

            var ex = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.CallToolRawAsync("liteorm_insert", Args(("entity", SqliteTestUser), ("data", new JsonObject { ["name"] = "x" }))));
            Assert.Contains("liteorm_insert", ex.Message);
        }

        [Fact]
        public async Task InvalidFilterJson_ShouldReturnToolError()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var (isError, _, text) = await host.CallToolAsync("liteorm_query", Args(("entity", SqliteTestUser), ("filter", "{bad-json")));
            Assert.True(isError);
            Assert.Contains("Invalid 'filter' Expr JSON", text);

            var (isNotLogicError, _, notLogicText) = await host.CallToolAsync("liteorm_query", Args(("entity", SqliteTestUser), ("filter", JsonNode.Parse("{\"#\":\"Name\"}"))));
            Assert.True(isNotLogicError);
            Assert.Contains("LogicExpr", notLogicText);

            var (isScalarError, _, scalarText) = await host.CallToolAsync("liteorm_query", Args(("entity", SqliteTestUser), ("filter", 18)));
            Assert.True(isScalarError);
            Assert.Contains("LogicExpr", scalarText);
        }

        [Fact]
        public async Task FilterOptions_ShouldRestrictEntitiesServicesAndMethods()
        {
            await using (var entityHost = await McpTestHost.CreateAsync(configure: options =>
                options.EntityFilter = type => type != typeof(Models.SqliteTestUser), cancellationToken: TestContext.Current.CancellationToken))
            {
                var list = await entityHost.CallToolSuccessAsync("liteorm_list_entities", Args(("keyword", SqliteTestUser)));
                Assert.Empty(list["entities"]!.AsArray());

                var (isError, _, text) = await entityHost.CallToolAsync("liteorm_describe_entity", Args(("entity", SqliteTestUser)));
                Assert.True(isError);
                Assert.Contains(SqliteTestUser, text);
            }

            await using (var serviceHost = await McpTestHost.CreateAsync(configure: options =>
                options.ServiceFilter = type => type.Name != "IMcpSampleService", cancellationToken: TestContext.Current.CancellationToken))
            {
                var list = await serviceHost.CallToolSuccessAsync("liteorm_list_services", Args(("keyword", "McpSampleService")));
                Assert.Empty(list["services"]!.AsArray());

                var (isError, _, _) = await serviceHost.CallToolAsync("liteorm_describe_service", Args(("service", "McpSampleService")));
                Assert.True(isError);
            }

            await using (var methodHost = await McpTestHost.CreateAsync(configure: options =>
                options.MethodFilter = method => method.Name == "ExistsID", cancellationToken: TestContext.Current.CancellationToken))
            {
                var schema = await methodHost.CallToolSuccessAsync("liteorm_describe_service", Args(("service", $"IEntityViewService<{SqliteTestUser}>")));
                var method = Assert.Single(schema["methods"]!.AsArray());
                Assert.Equal("ExistsID", method!["declaredName"]!.GetValue<string>());

                var list = await methodHost.CallToolSuccessAsync("liteorm_list_services", Args(("keyword", "McpSampleService")));
                var summary = Assert.Single(list["services"]!.AsArray(), s => s!["name"]!.GetValue<string>() == "McpSampleService");
                Assert.Equal(0, summary!["methodCount"]!.GetValue<int>());
            }
        }

        [Fact]
        public async Task Metadata_ShouldExposeEntityTypeAndViewType_AndQueriesPreferViewType()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: ct);

            var sqliteList = await host.CallToolSuccessAsync("liteorm_list_entities", Args(("keyword", SqliteTestUser)));
            var sqlite = Assert.Single(sqliteList["entities"]!.AsArray());
            Assert.Equal(SqliteTestUser, sqlite!["entityType"]!.GetValue<string>());
            Assert.Null(sqlite["viewType"]);

            // 基础实体与名称以 View 结尾的视图聚合成一行，视图通过 viewType 表达
            var userList = await host.CallToolSuccessAsync("liteorm_list_entities", Args(("keyword", "TestUser")));
            var userEntities = userList["entities"]!.AsArray();
            var userSummary = Assert.Single(userEntities, e => e!["entityType"]!.GetValue<string>() == "TestUser");
            Assert.Equal("TestUserView", userSummary!["viewType"]!.GetValue<string>());
            Assert.Equal(typeof(LiteOrm.Tests.Models.TestUser).FullName, userSummary["fullName"]!.GetValue<string>());
            Assert.Null(userSummary["name"]);
            Assert.Null(userSummary["typeName"]);
            Assert.DoesNotContain(userEntities, e => e!["entityType"]!.GetValue<string>() == "TestUserView");

            // 关键字匹配视图名时也能返回对应的聚合行
            var viewList = await host.CallToolSuccessAsync("liteorm_list_entities", Args(("keyword", "TestUserView")));
            var viewMatched = Assert.Single(viewList["entities"]!.AsArray());
            Assert.Equal("TestUser", viewMatched!["entityType"]!.GetValue<string>());
            Assert.Equal("TestUserView", viewMatched["viewType"]!.GetValue<string>());

            var schema = await host.CallToolSuccessAsync("liteorm_describe_entity", Args(("entity", "TestUser")));
            Assert.Null(schema["name"]);
            Assert.Equal("TestUser", schema["entityType"]!.GetValue<string>());
            Assert.Equal("TestUserView", schema["viewType"]!.GetValue<string>());
            Assert.Contains(schema["joins"]!.AsArray(), j =>
                j!["entity"]!.GetValue<string>() == "TestDepartment" &&
                j["displayName"]!.GetValue<string>() == "测试部门");

            var relations = await host.CallToolSuccessAsync("liteorm_describe_entity_relations", Args(("entity", "TestUser")));
            Assert.Equal("TestUser", relations["entityType"]!.GetValue<string>());
            Assert.Equal("TestUserView", relations["viewType"]!.GetValue<string>());

            var dept = await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = "TestDepartment",
                ["data"] = new JsonObject { ["name"] = "Dept A" },
            });
            var deptId = dept["entity"]!["id"]!.GetValue<int>();
            var user = await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = "TestUser",
                ["data"] = new JsonObject
                {
                    ["name"] = "view-user",
                    ["age"] = 20,
                    ["createTime"] = "2024-01-02T03:04:05",
                    ["deptId"] = deptId,
                },
            });
            var userId = user["entity"]!["id"]!.GetValue<int>();

            var query = await host.CallToolSuccessAsync("liteorm_query", new JsonObject
            {
                ["entity"] = "TestUser",
                ["filter"] = JsonNode.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"view-user\"}}"),
            });
            var row = Assert.Single(query["items"]!.AsArray());
            Assert.Equal("view-user", row!["name"]!.GetValue<string>());
            Assert.Equal("Dept A", row["deptName"]!.GetValue<string>());

            var get = await host.CallToolSuccessAsync("liteorm_get", Args(("entity", "TestUser"), ("id", userId)));
            Assert.True(get["found"]!.GetValue<bool>());
            Assert.Equal("Dept A", get["entity"]!["deptName"]!.GetValue<string>());

            var count = await host.CallToolSuccessAsync("liteorm_count", new JsonObject
            {
                ["entity"] = "TestUser",
                ["filter"] = JsonNode.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"DeptName\"},\"Right\":{\"@\":\"Dept A\"}}"),
            });
            Assert.Equal(1, count["count"]!.GetValue<int>());

            var selectExpr = new QueryExpr(
                new QueryExpr(typeof(Models.TestUser)) { Where = Expr.Prop("Name") == "view-user" },
                Expr.Prop("Name").As("UserName"),
                Expr.Prop("DeptName").As("DeptName"));
            var dynamic = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = "TestUser",
                ["selectExpr"] = JsonSerializer.Serialize<Expr>(selectExpr),
            });
            var dynRow = Assert.Single(dynamic["items"]!.AsArray());
            Assert.Equal("view-user", dynRow!["UserName"]!.GetValue<string>());
            Assert.Equal("Dept A", dynRow["DeptName"]!.GetValue<string>());

            // 省略 $table 时默认使用 entity 解析出的查询类型（优先 viewType）
            var dynamicWithoutTable = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = "TestUser",
                ["selectExpr"] = JsonNode.Parse(
                    "{\"$query\":null,\"Where\":{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"view-user\"}},\"Selects\":[{\"Alias\":\"DeptName\",\"Value\":{\"#\":\"DeptName\"}}]}"),
            });
            Assert.Equal("Dept A", Assert.Single(dynamicWithoutTable["items"]!.AsArray())!["DeptName"]!.GetValue<string>());
        }

        [Fact]
        public async Task QueryDynamicAndUpdateWhere_WithoutTable_ShouldDefaultToEntityType()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: true, cancellationToken: ct);
            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "alice", ["age"] = 18, ["createTime"] = "2024-01-02T03:04:05" },
            });

            // 动态查询：省略来源（$query 为 null），默认使用 entity 对应类型
            var dynamic = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonNode.Parse(
                    "{\"$query\":null,\"Where\":{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}},\"Selects\":[{\"Alias\":\"UserName\",\"Value\":{\"#\":\"Name\"}},{\"Alias\":\"UserAge\",\"Value\":{\"#\":\"Age\"}}]}"),
            });
            var row = Assert.Single(dynamic["items"]!.AsArray());
            Assert.Equal("alice", row!["UserName"]!.GetValue<string>());
            Assert.Equal(18, row["UserAge"]!.GetValue<int>());

            // 动态查询：完全省略来源（$query 为 null）也可默认实体类型
            var dynamicNoSource = await host.CallToolSuccessAsync("liteorm_query_dynamic", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["selectExpr"] = JsonNode.Parse(
                    "{\"$query\":null,\"Selects\":[{\"Alias\":\"UserName\",\"Value\":{\"#\":\"Name\"}}]}"),
            });
            Assert.Equal("alice", Assert.Single(dynamicNoSource["items"]!.AsArray())!["UserName"]!.GetValue<string>());

            // update_where：省略 $table（$update 为空对象），默认使用 entity 对应实体
            var update = await host.CallToolSuccessAsync("liteorm_update_where", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["updateExpr"] = JsonNode.Parse(
                    "{\"$update\":{},\"Sets\":[{\"Age\":{\"@\":19}}],\"Where\":{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}}"),
            });
            Assert.Equal(1, update["affected"]!.GetValue<int>());
            var updated = await host.CallToolSuccessAsync("liteorm_query", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["filter"] = JsonNode.Parse("{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}"),
            });
            Assert.Equal(19, Assert.Single(updated["items"]!.AsArray())!["age"]!.GetValue<int>());
        }

        [Fact]
        public async Task DescribeEntityRelations_ShouldReturnForwardAndReverseRelations()
        {
            await using var host = await McpTestHost.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);

            var userRelations = await host.CallToolSuccessAsync("liteorm_describe_entity_relations", Args(("entity", "TestUser")));
            Assert.Equal("TestUser", userRelations["entityType"]!.GetValue<string>());
            Assert.Equal("TestUserView", userRelations["viewType"]!.GetValue<string>());
            Assert.Null(userRelations["entity"]);
            var userDept = Assert.Single(userRelations["forward"]!.AsArray(), r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestUser" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment")!;
            Assert.Equal(3, userDept.AsObject().Count);
            var userDeptKey = Assert.Single(userDept["keyPairs"]!.AsArray())!;
            Assert.Equal("DeptId", userDeptKey["sourcePropertyName"]!.GetValue<string>());
            Assert.Equal("Id", userDeptKey["targetPropertyName"]!.GetValue<string>());
            Assert.Null(userDept["joinType"]);
            Assert.Null(userDept["autoExpand"]);

            var viewRelations = await host.CallToolSuccessAsync("liteorm_describe_entity_relations", Args(("entity", "TestUserView")));
            var viewForward = viewRelations["forward"]!.AsArray();
            Assert.Contains(viewForward, r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestUserView" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment" &&
                AssertKeyPair(r, "DeptId", "Id"));
            Assert.Contains(viewForward, r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestDepartment" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment" &&
                AssertKeyPair(r, "ParentId", "Id"));

            var deptRelations = await host.CallToolSuccessAsync("liteorm_describe_entity_relations", Args(("entity", "TestDepartment")));
            var deptReverse = deptRelations["reverse"]!.AsArray();
            Assert.Contains(deptReverse, r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestUser" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment" &&
                AssertKeyPair(r, "DeptId", "Id"));
            Assert.Contains(deptReverse, r =>
                r!["sourceEntity"]!.GetValue<string>() == "TestUserView" &&
                r["targetEntity"]!.GetValue<string>() == "TestDepartment" &&
                AssertKeyPair(r, "DeptId", "Id"));

            var emptyRelations = await host.CallToolSuccessAsync("liteorm_describe_entity_relations", Args(("entity", SqliteTestUser)));
            Assert.Empty(emptyRelations["forward"]!.AsArray());
            Assert.Empty(emptyRelations["reverse"]!.AsArray());

            var (isError, _, text) = await host.CallToolAsync("liteorm_describe_entity_relations", Args(("entity", "NoSuchEntity")));
            Assert.True(isError);
            Assert.Contains("NoSuchEntity", text);
        }

        private static bool AssertKeyPair(JsonNode? relation, string sourceProperty, string targetProperty)
        {
            var key = Assert.Single(relation!["keyPairs"]!.AsArray())!;
            return key["sourcePropertyName"]!.GetValue<string>() == sourceProperty
                && key["targetPropertyName"]!.GetValue<string>() == targetProperty;
        }

        private static JsonObject Args(params (string Name, object? Value)[] pairs)
        {
            var obj = new JsonObject();
            foreach (var (name, value) in pairs)
                obj[name] = value is null ? null : JsonSerializer.SerializeToNode(value);
            return obj;
        }
    }
}
