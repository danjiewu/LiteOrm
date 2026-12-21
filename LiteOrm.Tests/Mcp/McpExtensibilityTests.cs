using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    [Service(Name = "McpAmbiguousService")]
    [Description("MCP ambiguous service")]
    public interface IMcpAmbiguousService
    {
        [ServiceMethod(MethodName = "same")]
        string First();

        [ServiceMethod(MethodName = "same")]
        string Second();
    }

    public sealed class McpAmbiguousService : IMcpAmbiguousService
    {
        public string First() => "first";
        public string Second() => "second";
    }

    public sealed class McpScopeTracker
    {
        public ConcurrentBag<Guid> Created { get; } = new();
        public int Disposed;
    }

    public sealed class McpScopedProbe : IDisposable
    {
        private readonly McpScopeTracker _tracker;

        public McpScopedProbe(McpScopeTracker tracker)
        {
            _tracker = tracker;
            Id = Guid.NewGuid();
            tracker.Created.Add(Id);
        }

        public Guid Id { get; }

        public void Dispose() => Interlocked.Increment(ref _tracker.Disposed);
    }

    public class McpExtensibilityTests
    {
        private const string SqliteTestUser = "SqliteTestUser";

        [Fact]
        public async Task CustomToolsAndResources_ShouldBeExposedAndAccessHostServices()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.AddTool(new LiteOrmMcpToolDefinition
                    {
                        Name = "custom_echo",
                        Description = "Echo through host service",
                        InputSchema = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["name"] = new JsonObject { ["type"] = "string" },
                            },
                            ["required"] = new JsonArray("name"),
                        },
                        Handler = (ctx, cancellationToken) =>
                        {
                            var customService = ctx.Services!.GetRequiredService<IMcpCustomService>();
                            var name = ctx.Arguments.RequireString("name");
                            cancellationToken.ThrowIfCancellationRequested();
                            return ValueTask.FromResult<object?>(new JsonObject
                            {
                                ["greeting"] = customService.Greet(name),
                            });
                        },
                    });
                    options.AddTool(new LiteOrmMcpToolDefinition
                    {
                        Name = "liteorm_list_entities",
                        Description = "Overridden list entities",
                        Handler = (_, _) => ValueTask.FromResult<object?>(new JsonObject
                        {
                            ["entities"] = new JsonArray(),
                            ["overridden"] = true,
                        }),
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "custom://health",
                        Name = "health",
                        MimeType = "text/plain",
                        Handler = (_, _) => ValueTask.FromResult<object?>("ok"),
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "custom://info/{name}",
                        Name = "info",
                        Handler = (ctx, _) => ValueTask.FromResult<object?>(new JsonObject
                        {
                            ["uri"] = ctx.Uri,
                            ["name"] = ctx.Variables["name"],
                        }),
                    });
                },
                configureServices: services => services.AddSingleton<IMcpCustomService>(new McpCustomService()),
                cancellationToken: ct);

            var tools = await host.Client.ListToolsAsync(new ListToolsRequestParams(), ct);
            var names = tools.Tools.Select(t => t.Name).ToList();
            Assert.Contains("custom_echo", names);
            Assert.DoesNotContain("liteorm_insert", names);

            var echo = await host.CallToolSuccessAsync("custom_echo", new JsonObject { ["name"] = "Alice" });
            Assert.Equal("Hello Alice", echo["greeting"]!.GetValue<string>());

            var overridden = await host.CallToolSuccessAsync("liteorm_list_entities");
            Assert.True(overridden["overridden"]!.GetValue<bool>());

            var resources = await host.Client.ListResourcesAsync(new ListResourcesRequestParams(), ct);
            Assert.Contains(resources.Resources, r => r.Uri == "custom://health");
            var templates = await host.Client.ListResourceTemplatesAsync(new ListResourceTemplatesRequestParams(), ct);
            Assert.Contains(templates.ResourceTemplates, r => r.UriTemplate == "custom://info/{name}");

            var health = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "custom://health" }, ct);
            var healthContent = Assert.IsType<TextResourceContents>(health.Contents[0]);
            Assert.Equal("ok", healthContent.Text);
            Assert.Equal("text/plain", healthContent.MimeType);

            var info = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "custom://info/bob" }, ct);
            var infoContent = Assert.IsType<TextResourceContents>(info.Contents[0]);
            var infoJson = JsonNode.Parse(infoContent.Text!)!;
            Assert.Equal("bob", infoJson["name"]!.GetValue<string>());
        }

        [Fact]
        public async Task ToolFilter_ShouldControlExposureAndGatewayGuards()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options => options.ToolFilter = name => name is "liteorm_list_entities" or "liteorm_insert",
                cancellationToken: ct);

            var tools = await host.Client.ListToolsAsync(new ListToolsRequestParams(), ct);
            Assert.Equal(
                new[] { "liteorm_list_entities", "liteorm_insert" }.OrderBy(n => n, StringComparer.Ordinal).ToArray(),
                tools.Tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

            var insert = await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "filtered", ["age"] = 21, ["createTime"] = "2024-01-02T03:04:05" },
            });
            Assert.True(insert["success"]!.GetValue<bool>());

            var list = await host.Gateway.ListEntitiesAsync(new EntityListRequest(), ct);
            Assert.Contains(list.Entities, e => e.EntityType == SqliteTestUser);

            var queryError = await Assert.ThrowsAsync<McpToolException>(() =>
                host.Gateway.QueryEntitiesAsync(new QueryRequest { Entity = SqliteTestUser }, ct));
            Assert.Equal("tool_disabled", queryError.ErrorCode);
            Assert.Contains("liteorm_query", queryError.Message);

            var updateError = await Assert.ThrowsAsync<McpToolException>(() =>
                host.Gateway.UpdateEntityAsync(new UpdateRequest
                {
                    Entity = SqliteTestUser,
                    Data = JsonSerializer.SerializeToElement(new { id = 1, name = "x" }),
                }, ct));
            Assert.Equal("tool_disabled", updateError.ErrorCode);

            var invokeError = await Assert.ThrowsAsync<McpToolException>(() =>
                host.Gateway.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = "McpCustomService",
                    Method = "greet",
                    Arguments = JsonDocument.Parse("{\"name\":\"Alice\"}").RootElement.Clone(),
                }, ct));
            Assert.Equal("tool_disabled", invokeError.ErrorCode);
            Assert.Contains("liteorm_service_invoke", invokeError.Message);
        }

        [Fact]
        public async Task DefaultReadOnlyMode_ShouldAllowAllReadGatewayMethods()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: ct);
            var gateway = host.Gateway;

            // 直接通过业务服务准备数据表，用于验证只读网关方法
            using (var seedScope = host.Provider.CreateScope())
            {
                var writeService = seedScope.ServiceProvider.GetRequiredService<IEntityServiceAsync<Models.SqliteTestUser>>();
                await writeService.InsertAsync(new Models.SqliteTestUser
                {
                    Name = "seed",
                    Age = 18,
                    CreateTime = new DateTime(2024, 1, 2, 3, 4, 5),
                }, ct);
            }

            var entities = await gateway.ListEntitiesAsync(new EntityListRequest(), ct);
            Assert.Contains(entities.Entities, e => e.EntityType == SqliteTestUser);
            var schema = await gateway.DescribeEntityAsync(new EntitySchemaRequest { Entity = SqliteTestUser }, ct);
            Assert.Equal(SqliteTestUser, schema.EntityType);
            var relations = await gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest { Entity = SqliteTestUser }, ct);
            Assert.Equal(SqliteTestUser, relations.EntityType);
            var services = await gateway.ListServicesAsync(new ServiceListRequest(), ct);
            Assert.NotEmpty(services.Services);
            var serviceSchema = await gateway.DescribeServiceAsync(new ServiceSchemaRequest { Service = "McpSampleService" }, ct);
            Assert.Equal("McpSampleService", serviceSchema.Name);
            var validation = await gateway.ValidateExprAsync(new ExprValidateRequest
            {
                Expr = JsonDocument.Parse("{\"#\":\"Name\"}").RootElement.Clone(),
                Mode = "any",
            }, ct);
            Assert.True(validation.Valid);

            var query = await gateway.QueryEntitiesAsync(new QueryRequest { Entity = SqliteTestUser }, ct);
            Assert.Equal(1, query.Count);
            var userId = query.Items[0].GetProperty("id").GetInt32();
            var selectExpr = new SelectExpr(
                new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), null),
                Expr.Prop("Name").As("Name"));
            var dynamicQuery = await gateway.QueryDynamicEntitiesAsync(new DynamicQueryRequest
            {
                Entity = SqliteTestUser,
                SelectExpr = selectExpr,
            }, ct);
            Assert.Equal(JsonValueKind.Array, dynamicQuery.Items.ValueKind);
            Assert.Equal(1, dynamicQuery.Count);
            var count = await gateway.CountEntitiesAsync(new CountRequest { Entity = SqliteTestUser }, ct);
            Assert.Equal(1, count.Count);
            var get = await gateway.GetEntityAsync(new GetRequest
            {
                Entity = SqliteTestUser,
                Key = JsonSerializer.SerializeToElement(userId),
            }, ct);
            Assert.True(get.Found);
        }

        [Fact]
        public async Task ToolFilter_ShouldCoverAllGatewayReadMethods()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options => options.ToolFilter = name => name == "liteorm_list_entities",
                cancellationToken: ct);

            var entities = await host.Gateway.ListEntitiesAsync(new EntityListRequest(), ct);
            Assert.Contains(entities.Entities, e => e.EntityType == SqliteTestUser);

            await AssertDisabledAsync("liteorm_query", () => host.Gateway.QueryEntitiesAsync(new QueryRequest { Entity = SqliteTestUser }, ct));
            await AssertDisabledAsync("liteorm_query_dynamic", () => host.Gateway.QueryDynamicEntitiesAsync(new DynamicQueryRequest
            {
                Entity = SqliteTestUser,
                SelectExpr = new SelectExpr(new WhereExpr(new FromExpr(typeof(Models.SqliteTestUser)), null), Expr.Prop("Name").As("Name")),
            }, ct));
            await AssertDisabledAsync("liteorm_count", () => host.Gateway.CountEntitiesAsync(new CountRequest { Entity = SqliteTestUser }, ct));
            await AssertDisabledAsync("liteorm_get", () => host.Gateway.GetEntityAsync(new GetRequest
            {
                Entity = SqliteTestUser,
                Key = JsonSerializer.SerializeToElement(1),
            }, ct));
            await AssertDisabledAsync("liteorm_describe_entity", () => host.Gateway.DescribeEntityAsync(new EntitySchemaRequest { Entity = SqliteTestUser }, ct));
            await AssertDisabledAsync("liteorm_describe_entity_relations", () => host.Gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest { Entity = SqliteTestUser }, ct));
            await AssertDisabledAsync("liteorm_list_services", () => host.Gateway.ListServicesAsync(new ServiceListRequest(), ct));
            await AssertDisabledAsync("liteorm_describe_service", () => host.Gateway.DescribeServiceAsync(new ServiceSchemaRequest { Service = "McpSampleService" }, ct));
            await AssertDisabledAsync("liteorm_validate_expr", () => host.Gateway.ValidateExprAsync(new ExprValidateRequest
            {
                Expr = JsonDocument.Parse("{\"#\":\"Name\"}").RootElement.Clone(),
                Mode = "any",
            }, ct));
        }

        [Fact]
        public async Task UseGlobalType_ShouldControlGlobalFallbackForEntitiesAndServices()
        {
            var ct = TestContext.Current.CancellationToken;
            var indexedEntityName = typeof(McpIndexedEntity).FullName!;
            var sampleServiceName = typeof(IMcpSampleService).FullName!;

            await using (var limited = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.Assemblies = Array.Empty<Assembly>();
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                    options.UseGlobalType = false;
                },
                cancellationToken: ct))
            {
                var entityError = await limited.CallToolAsync("liteorm_describe_entity", Args(("entity", indexedEntityName)));
                Assert.True(entityError.IsError);
                Assert.Equal("not_found", entityError.Structured!["errorCode"]!.GetValue<string>());

                var serviceError = await limited.CallToolAsync("liteorm_describe_service", Args(("service", sampleServiceName)));
                Assert.True(serviceError.IsError);
                Assert.Equal("not_found", serviceError.Structured!["errorCode"]!.GetValue<string>());

                // 目录内类型与泛型服务名仍可解析
                var schema = await limited.CallToolSuccessAsync("liteorm_describe_entity", Args(("entity", SqliteTestUser)));
                Assert.Equal("SqliteTestUsers", schema["tableName"]!.GetValue<string>());
                var genericService = await limited.CallToolSuccessAsync("liteorm_describe_service", Args(("service", $"IEntityViewService<{SqliteTestUser}>")));
                Assert.True(genericService["isGeneric"]!.GetValue<bool>());
            }

            await using (var global = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.Assemblies = Array.Empty<Assembly>();
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                    options.UseGlobalType = true;
                },
                cancellationToken: ct))
            {
                var schema = await global.CallToolSuccessAsync("liteorm_describe_entity", Args(("entity", indexedEntityName)));
                Assert.Equal("McpIndexedEntities", schema["tableName"]!.GetValue<string>());
                var serviceSchema = await global.CallToolSuccessAsync("liteorm_describe_service", Args(("service", sampleServiceName)));
                Assert.Equal("McpSampleService", serviceSchema["name"]!.GetValue<string>());
            }

            await using (var filtered = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.Assemblies = Array.Empty<Assembly>();
                    options.EntityTypes = new[] { typeof(Models.SqliteTestUser) };
                    options.UseGlobalType = true;
                    options.EntityFilter = type => type != typeof(McpIndexedEntity);
                    options.ServiceFilter = type => type != typeof(IMcpSampleService);
                },
                cancellationToken: ct))
            {
                var entityError = await filtered.CallToolAsync("liteorm_describe_entity", Args(("entity", indexedEntityName)));
                Assert.True(entityError.IsError);
                Assert.Equal("not_found", entityError.Structured!["errorCode"]!.GetValue<string>());

                var serviceError = await filtered.CallToolAsync("liteorm_describe_service", Args(("service", sampleServiceName)));
                Assert.True(serviceError.IsError);
                Assert.Equal("not_found", serviceError.Structured!["errorCode"]!.GetValue<string>());
            }
        }

        [Fact]
        public async Task CustomToolsAndResources_ShouldUsePerCallScopes()
        {
            var ct = TestContext.Current.CancellationToken;
            var tracker = new McpScopeTracker();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.AddTool(new LiteOrmMcpToolDefinition
                    {
                        Name = "scope_probe",
                        Handler = (ctx, _) => ValueTask.FromResult<object?>(new JsonObject
                        {
                            ["id"] = ctx.Services!.GetRequiredService<McpScopedProbe>().Id.ToString(),
                        }),
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "scope://probe",
                        Name = "probe",
                        Handler = (ctx, _) => ValueTask.FromResult<object?>(ctx.Services!.GetRequiredService<McpScopedProbe>().Id.ToString()),
                    });
                },
                configureServices: services =>
                {
                    services.AddSingleton(tracker);
                    services.AddScoped<McpScopedProbe>();
                },
                cancellationToken: ct);

            var first = await host.CallToolSuccessAsync("scope_probe");
            Assert.Single(tracker.Created);
            Assert.Equal(1, tracker.Disposed);
            var second = await host.CallToolSuccessAsync("scope_probe");
            Assert.Equal(2, tracker.Created.Count);
            Assert.Equal(2, tracker.Disposed);
            Assert.NotEqual(first["id"]!.GetValue<string>(), second["id"]!.GetValue<string>());

            var read = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "scope://probe" }, ct);
            var text = Assert.IsType<TextResourceContents>(read.Contents[0]).Text;
            Assert.Equal(3, tracker.Created.Count);
            Assert.Equal(3, tracker.Disposed);
            Assert.Contains(Guid.Parse(text!), tracker.Created);
        }

        [Fact]
        public async Task ToolErrors_ShouldPopulateFieldAndAmbiguousCode()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services => services.AddSingleton<IMcpAmbiguousService>(new McpAmbiguousService()),
                cancellationToken: ct);

            var missing = await host.CallToolAsync("liteorm_describe_entity", new JsonObject());
            Assert.Equal("entity", missing.Structured!["field"]!.GetValue<string>());

            var badInt = await host.CallToolAsync("liteorm_query", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["skip"] = "abc",
            });
            Assert.True(badInt.IsError);
            Assert.Equal("invalid_argument", badInt.Structured!["errorCode"]!.GetValue<string>());
            Assert.Equal("skip", badInt.Structured["field"]!.GetValue<string>());

            var badFilter = await host.CallToolAsync("liteorm_query", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["filter"] = "{bad-json",
            });
            Assert.True(badFilter.IsError);
            Assert.Equal("invalid_argument", badFilter.Structured!["errorCode"]!.GetValue<string>());
            Assert.Equal("filter", badFilter.Structured["field"]!.GetValue<string>());

            var ambiguous = await host.CallToolAsync("liteorm_service_invoke", new JsonObject
            {
                ["service"] = "McpAmbiguousService",
                ["method"] = "same",
            });
            Assert.True(ambiguous.IsError);
            Assert.Equal("ambiguous", ambiguous.Structured!["errorCode"]!.GetValue<string>());
            Assert.Equal("method", ambiguous.Structured["field"]!.GetValue<string>());
        }

        [Fact]
        public async Task Resources_ShouldEnforceMaxOutputCharacters()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.MaxOutputCharacters = 20;
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "custom://large",
                        Name = "large",
                        Handler = (_, _) => ValueTask.FromResult<object?>(new string('x', 100)),
                    });
                },
                cancellationToken: ct);

            var builtIn = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://entities" }, ct));
            Assert.Contains("output_too_large", builtIn.Message);
            Assert.Contains("MaxOutputCharacters", builtIn.Message);

            var custom = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "custom://large" }, ct));
            Assert.Contains("output_too_large", custom.Message);
            Assert.Contains("MaxOutputCharacters", custom.Message);
        }

        [Theory]
        [InlineData("MaxRows")]
        [InlineData("MaxSelectItems")]
        [InlineData("MaxOutputCharacters")]
        public async Task InvalidOptions_ShouldThrowOnRegistration(string optionName)
        {
            var ct = TestContext.Current.CancellationToken;
            var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                McpTestHost.CreateAsync(
                    configure: options =>
                    {
                        if (optionName == "MaxRows") options.MaxRows = 0;
                        else if (optionName == "MaxSelectItems") options.MaxSelectItems = -1;
                        else options.MaxOutputCharacters = 0;
                    },
                    cancellationToken: ct));
            Assert.Equal(optionName, ex.ParamName);
        }

        private static async Task AssertDisabledAsync(string toolName, Func<Task> call)
        {
            var ex = await Assert.ThrowsAsync<McpToolException>(call);
            Assert.Equal("tool_disabled", ex.ErrorCode);
            Assert.Contains(toolName, ex.Message);
        }

        private static JsonObject Args(params (string Name, object? Value)[] pairs)
        {
            var obj = new JsonObject();
            foreach (var (name, value) in pairs)
                obj[name] = value is null ? null : JsonSerializer.SerializeToNode(value);
            return obj;
        }

        [Fact]
        public async Task DefaultInstructions_AndExprFormatResource_ShouldBeAvailable()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: ct);

            Assert.NotNull(host.Client.ServerInstructions);
            Assert.Contains("liteorm_list_entities", host.Client.ServerInstructions);

            var format = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://expr-format" }, ct);
            var formatContent = Assert.IsType<TextResourceContents>(format.Contents[0]);
            Assert.Equal("text/plain", formatContent.MimeType);
            Assert.Contains("$select", formatContent.Text);
            Assert.Contains("$update", formatContent.Text);

            await using var disabled = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options => options.Instructions = null,
                cancellationToken: ct);
            Assert.Null(disabled.Client.ServerInstructions);
        }

        [Fact]
        public async Task Skills_ShouldBeAvailableViaToolsAndResources()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: ct);

            var list = await host.CallToolSuccessAsync("liteorm_list_skills", new JsonObject());
            var skills = list["skills"]!.AsArray();
            var basicSummary = Assert.Single(skills, s => s!["name"]!.GetValue<string>() == "liteorm-basic");
            Assert.NotNull(basicSummary!["title"]!.GetValue<string>());
            Assert.NotNull(basicSummary["description"]!.GetValue<string>());
            Assert.Equal("text/markdown", basicSummary["mimeType"]!.GetValue<string>());

            var skill = await host.CallToolSuccessAsync("liteorm_get_skill", new JsonObject { ["name"] = "liteorm-basic" });
            Assert.Equal("liteorm-basic", skill["name"]!.GetValue<string>());
            var content = skill["content"]!.GetValue<string>();
            Assert.Contains("liteorm_list_entities", content);
            Assert.Contains("liteorm_validate_expr", content);
            Assert.Contains("liteorm_get_skill", content);

            var catalog = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://skills" }, ct);
            var catalogContent = Assert.IsType<TextResourceContents>(catalog.Contents[0]);
            Assert.Equal("application/json", catalogContent.MimeType);
            Assert.Contains("liteorm-basic", catalogContent.Text);

            var resourceSkill = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://skills/liteorm-basic" }, ct);
            var resourceContent = Assert.IsType<TextResourceContents>(resourceSkill.Contents[0]);
            Assert.Equal("text/markdown", resourceContent.MimeType);
            Assert.Contains("liteorm_list_entities", resourceContent.Text);

            var (isError, structured, text) = await host.CallToolAsync("liteorm_get_skill", new JsonObject { ["name"] = "missing-skill" });
            Assert.True(isError);
            Assert.Equal("not_found", structured!["errorCode"]!.GetValue<string>());
            Assert.Contains("missing-skill", text);

            var ex = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://skills/missing-skill" }, ct));
            Assert.Contains("missing-skill", ex.Message);
        }

        [Fact]
        public async Task CustomSkills_ShouldExtendCatalogAndOverrideBuiltIn()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.AddSkill(new LiteOrmMcpSkillDefinition
                    {
                        Name = "custom-guide",
                        Title = "Custom Guide",
                        Description = "Host-provided skill",
                        Content = "# Custom Guide\nUse custom workflow.",
                    });
                    options.AddSkill(new LiteOrmMcpSkillDefinition
                    {
                        Name = "liteorm-basic",
                        Title = "Overridden Basic",
                        Description = "Overridden basic skill",
                        Handler = (ctx, cancellationToken) =>
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var customService = ctx.Services!.GetRequiredService<IMcpCustomService>();
                            return ValueTask.FromResult($"# Overridden\n{customService.Greet(ctx.Name)}");
                        },
                    });
                },
                configureServices: services => services.AddSingleton<IMcpCustomService>(new McpCustomService()),
                cancellationToken: ct);

            var list = await host.CallToolSuccessAsync("liteorm_list_skills", new JsonObject());
            var skills = list["skills"]!.AsArray();
            Assert.Contains(skills, s => s!["name"]!.GetValue<string>() == "custom-guide");
            Assert.Contains(skills, s => s!["name"]!.GetValue<string>() == "liteorm-basic" && s["title"]!.GetValue<string>() == "Overridden Basic");

            var custom = await host.CallToolSuccessAsync("liteorm_get_skill", new JsonObject { ["name"] = "custom-guide" });
            Assert.Equal("# Custom Guide\nUse custom workflow.", custom["content"]!.GetValue<string>());

            var overridden = await host.CallToolSuccessAsync("liteorm_get_skill", new JsonObject { ["name"] = "liteorm-basic" });
            Assert.Equal("Overridden Basic", overridden["title"]!.GetValue<string>());
            Assert.Contains("Hello liteorm-basic", overridden["content"]!.GetValue<string>());

            var resource = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "liteorm://skills/custom-guide" }, ct);
            var resourceContent = Assert.IsType<TextResourceContents>(resource.Contents[0]);
            Assert.Equal("# Custom Guide\nUse custom workflow.", resourceContent.Text);
        }

        [Fact]
        public async Task StructuredErrors_ShouldExposeErrorCodeHintAndMessage()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: ct);

            var missing = await host.CallToolAsync("liteorm_describe_entity", new JsonObject());
            Assert.True(missing.IsError);
            Assert.NotNull(missing.Structured);
            Assert.Equal("invalid_argument", missing.Structured!["errorCode"]!.GetValue<string>());
            Assert.Contains("entity", missing.Structured["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(missing.Structured["hint"]);
            Assert.Equal("entity", missing.Structured["field"]!.GetValue<string>());

            var notFound = await host.CallToolAsync("liteorm_describe_entity", new JsonObject { ["entity"] = "NoSuchEntity" });
            Assert.True(notFound.IsError);
            Assert.Equal("not_found", notFound.Structured!["errorCode"]!.GetValue<string>());
        }

        [Fact]
        public async Task OrderBy_UnknownField_ShouldReturnToolError()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: ct);

            var (isError, _, text) = await host.CallToolAsync("liteorm_query", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["orderBy"] = "NotAColumn:asc",
            });

            Assert.True(isError);
            Assert.Contains("NotAColumn", text);
            Assert.Contains("Available fields", text);
        }

        [Fact]
        public async Task WriteOperations_ShouldEmitAuditLogs()
        {
            var ct = TestContext.Current.CancellationToken;
            var loggerProvider = new CapturingLoggerProvider();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services =>
                {
                    services.AddLogging(builder => builder.AddProvider(loggerProvider));
                    services.AddSingleton<IMcpCustomService>(new McpCustomService());
                },
                cancellationToken: ct);

            await host.CallToolSuccessAsync("liteorm_insert", new JsonObject
            {
                ["entity"] = SqliteTestUser,
                ["data"] = new JsonObject { ["name"] = "audit", ["age"] = 22, ["createTime"] = "2024-01-02T03:04:05" },
            });
            await host.CallToolSuccessAsync("liteorm_service_invoke", new JsonObject
            {
                ["service"] = "McpCustomService",
                ["method"] = "greet",
                ["arguments"] = new JsonObject { ["name"] = "Alice" },
            });

            Assert.Contains(loggerProvider.Messages, m => m.Contains("liteorm_insert", StringComparison.Ordinal));
            Assert.Contains(loggerProvider.Messages, m => m.Contains("MCP service invocation", StringComparison.Ordinal));
        }

        private sealed class CapturingLoggerProvider : ILoggerProvider
        {
            public ConcurrentQueue<string> Messages { get; } = new();
            public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);
            public void Dispose() { }

            private sealed class CapturingLogger : ILogger
            {
                private readonly ConcurrentQueue<string> _messages;
                public CapturingLogger(ConcurrentQueue<string> messages) => _messages = messages;
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
                public bool IsEnabled(LogLevel logLevel) => true;
                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                    => _messages.Enqueue(formatter(state, exception));
            }
        }
    }
}
