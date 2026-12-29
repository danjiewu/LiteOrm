using LiteOrm.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpInterceptorTests
    {
        private const string SqliteTestUser = "SqliteTestUser";

        [Fact]
        public async Task ToolInterceptor_ShouldModifyArgumentsAndShortCircuit()
        {
            var ct = TestContext.Current.CancellationToken;
            var seenToolNames = new List<string>();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options => options.AddInterceptor(new LiteOrmMcpInterceptor
                {
                    OnCallTool = async (context, next) =>
                    {
                        seenToolNames.Add(context.ToolName);
                        if (context.ToolName == "liteorm_list_entities")
                        {
                            // 改写参数：忽略调用方传入的 keyword，固定查询目标实体
                            var original = context.Arguments.GetString("keyword");
                            Assert.Equal("NoSuch", original);
                            context.Arguments.Set("keyword", JsonSerializer.SerializeToElement(SqliteTestUser));
                            return await next();
                        }

                        if (context.ToolName == "liteorm_count")
                        {
                            // 短路：不执行内置处理器，直接返回自定义结果
                            return new CallToolResult
                            {
                                Content = new List<ContentBlock> { new TextContentBlock { Text = """{"count":999}""" } },
                                StructuredContent = JsonDocument.Parse("""{"count":999}""").RootElement.Clone(),
                                IsError = false,
                            };
                        }

                        return await next();
                    },
                }),
                cancellationToken: ct);

            var entities = await host.CallToolSuccessAsync("liteorm_list_entities", new JsonObject { ["keyword"] = "NoSuch" });
            var entity = Assert.Single(entities["entities"]!.AsArray(), e => e!["entityType"]!.GetValue<string>() == SqliteTestUser);
            Assert.Equal("SqliteTestUsers", entity!["tableName"]!.GetValue<string>());

            var counted = await host.CallToolSuccessAsync("liteorm_count", new JsonObject { ["entity"] = SqliteTestUser });
            Assert.Equal(999, counted["count"]!.GetValue<int>());
            Assert.Contains("liteorm_list_entities", seenToolNames);
            Assert.Contains("liteorm_count", seenToolNames);
        }

        [Fact]
        public async Task ToolInterceptor_ShouldMapExceptionsAndAllowCatchingHandlerErrors()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options => options.AddInterceptor(new LiteOrmMcpInterceptor
                {
                    OnCallTool = async (context, next) =>
                    {
                        if (context.ToolName == "liteorm_list_entities")
                            throw new McpToolException("forbidden", "interceptor denied call", "contact the administrator", "tool");

                        if (context.ToolName == "liteorm_describe_entity")
                        {
                            try
                            {
                                return await next();
                            }
                            catch (KeyNotFoundException)
                            {
                                return new CallToolResult
                                {
                                    Content = new List<ContentBlock> { new TextContentBlock { Text = "handled by interceptor" } },
                                    StructuredContent = JsonDocument.Parse("""{"handled":true}""").RootElement.Clone(),
                                    IsError = false,
                                };
                            }
                        }

                        return await next();
                    },
                }),
                cancellationToken: ct);

            var denied = await host.CallToolAsync("liteorm_list_entities");
            Assert.True(denied.IsError);
            Assert.Equal("forbidden", denied.Structured!["errorCode"]!.GetValue<string>());
            Assert.Equal("interceptor denied call", denied.Structured["message"]!.GetValue<string>());
            Assert.Equal("contact the administrator", denied.Structured["hint"]!.GetValue<string>());
            Assert.Equal("tool", denied.Structured["field"]!.GetValue<string>());

            var handled = await host.CallToolSuccessAsync("liteorm_describe_entity", new JsonObject { ["entity"] = "NoSuchEntity" });
            Assert.True(handled["handled"]!.GetValue<bool>());
        }

        [Fact]
        public async Task Interceptors_ShouldRunInOrderAndIncludeDiRegisteredInterceptors()
        {
            var ct = TestContext.Current.CancellationToken;
            var events = new List<string>();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.AddInterceptor(new LiteOrmMcpInterceptor
                    {
                        OnCallTool = async (_, next) =>
                        {
                            events.Add("options-1:before");
                            var result = await next();
                            events.Add("options-1:after");
                            return result;
                        },
                    });
                    options.AddInterceptor(new LiteOrmMcpInterceptor
                    {
                        OnCallTool = async (_, next) =>
                        {
                            events.Add("options-2:before");
                            var result = await next();
                            events.Add("options-2:after");
                            return result;
                        },
                    });
                    options.AddTool(new LiteOrmMcpToolDefinition
                    {
                        Name = "order_probe",
                        Description = "Order probe",
                        Handler = (_, _) =>
                        {
                            events.Add("handler");
                            return ValueTask.FromResult<object?>(new JsonObject { ["ok"] = true });
                        },
                    });
                },
                configureServices: services => services.AddSingleton<ILiteOrmMcpInterceptor>(new LiteOrmMcpInterceptor
                {
                    OnCallTool = async (_, next) =>
                    {
                        events.Add("di:before");
                        var result = await next();
                        events.Add("di:after");
                        return result;
                    },
                }),
                cancellationToken: ct);

            await host.CallToolSuccessAsync("order_probe");

            Assert.Equal(
                new[] { "options-1:before", "options-2:before", "di:before", "handler", "di:after", "options-2:after", "options-1:after" },
                events);
        }

        [Fact]
        public async Task DiInterceptor_ShouldUsePerCallScopeServices()
        {
            var ct = TestContext.Current.CancellationToken;
            var tracker = new McpScopeTracker();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configureServices: services =>
                {
                    services.AddSingleton(tracker);
                    services.AddScoped<McpScopedProbe>();
                    services.AddScoped<ILiteOrmMcpInterceptor, ScopedProbeInterceptor>();
                },
                cancellationToken: ct);

            var first = await host.CallToolSuccessAsync("liteorm_list_entities");
            Assert.True(first["scoped"]!.GetValue<bool>());
            Assert.Single(tracker.Created);
            Assert.Equal(1, tracker.Disposed);

            var second = await host.CallToolSuccessAsync("liteorm_list_entities");
            Assert.True(second["scoped"]!.GetValue<bool>());
            Assert.Equal(2, tracker.Created.Count);
            Assert.Equal(2, tracker.Disposed);
        }

        [Fact]
        public async Task ResourceInterceptor_ShouldRewriteShortCircuitAndEnforceOutputLimit()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.MaxOutputCharacters = 40;
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "interceptor://item/{name}",
                        Name = "interceptor-item",
                        MimeType = "text/plain",
                        Handler = (ctx, _) => ValueTask.FromResult<object?>($"original:{ctx.Variables["name"]}"),
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "interceptor://short",
                        Name = "interceptor-short",
                        MimeType = "text/plain",
                        Handler = (_, _) => ValueTask.FromResult<object?>("unused"),
                    });
                    options.AddInterceptor(new LiteOrmMcpInterceptor
                    {
                        OnReadResource = async (context, next) =>
                        {
                            if (context.Uri == "interceptor://short")
                            {
                                return new ReadResourceResult
                                {
                                    Contents = new List<ResourceContents>
                                    {
                                        new TextResourceContents { Uri = context.Uri, MimeType = context.MimeType, Text = "short-circuit" },
                                    },
                                };
                            }

                            if (context.Uri == "interceptor://large")
                            {
                                return new ReadResourceResult
                                {
                                    Contents = new List<ResourceContents>
                                    {
                                        new TextResourceContents { Uri = context.Uri, MimeType = context.MimeType, Text = new string('x', 100) },
                                    },
                                };
                            }

                            var result = await next();
                            if (context.Uri.StartsWith("interceptor://item/", StringComparison.Ordinal))
                            {
                                var original = Assert.IsType<TextResourceContents>(result.Contents![0]);
                                result.Contents = new List<ResourceContents>
                                {
                                    new TextResourceContents
                                    {
                                        Uri = original.Uri,
                                        MimeType = original.MimeType,
                                        Text = $"intercepted:{context.Variables["name"]}:{original.Text}",
                                    },
                                };
                            }

                            return result;
                        },
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "interceptor://large",
                        Name = "interceptor-large",
                        MimeType = "text/plain",
                        Handler = (_, _) => ValueTask.FromResult<object?>("ok"),
                    });
                },
                cancellationToken: ct);

            var rewritten = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "interceptor://item/bob" }, ct);
            var rewrittenContent = Assert.IsType<TextResourceContents>(rewritten.Contents[0]);
            Assert.Equal("intercepted:bob:original:bob", rewrittenContent.Text);

            var shortCircuited = await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "interceptor://short" }, ct);
            var shortContent = Assert.IsType<TextResourceContents>(shortCircuited.Contents[0]);
            Assert.Equal("short-circuit", shortContent.Text);

            var interceptorAddedLarge = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await host.Client.ReadResourceAsync(new ReadResourceRequestParams { Uri = "interceptor://large" }, ct));
            Assert.Contains("output_too_large", interceptorAddedLarge.Message);
        }

        [Fact]
        public async Task ListInterceptors_ShouldFilterToolsResourcesAndTemplates()
        {
            var ct = TestContext.Current.CancellationToken;
            var kinds = new List<LiteOrmMcpListKind>();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: false,
                configure: options =>
                {
                    options.AddTool(new LiteOrmMcpToolDefinition
                    {
                        Name = "hidden_tool",
                        Description = "Hidden by interceptor",
                        Handler = (_, _) => ValueTask.FromResult<object?>(new JsonObject()),
                    });
                    options.AddResource(new LiteOrmMcpResourceDefinition
                    {
                        Uri = "interceptor://hidden",
                        Name = "hidden",
                        Handler = (_, _) => ValueTask.FromResult<object?>("hidden"),
                    });
                    options.AddInterceptor(new LiteOrmMcpInterceptor
                    {
                        OnListTools = async (context, next) =>
                        {
                            kinds.Add(context.Kind);
                            var result = await next();
                            if (result.Tools is not null && context.Services is not null)
                                result.Tools = result.Tools.Where(t => t.Name != "hidden_tool").ToList();
                            return result;
                        },
                        OnListResources = async (context, next) =>
                        {
                            kinds.Add(context.Kind);
                            var result = await next();
                            if (result.Resources is not null)
                                result.Resources = result.Resources.Where(r => r.Uri != "interceptor://hidden").ToList();
                            return result;
                        },
                        OnListResourceTemplates = async (context, next) =>
                        {
                            kinds.Add(context.Kind);
                            var result = await next();
                            if (result.ResourceTemplates is not null)
                                result.ResourceTemplates = result.ResourceTemplates.Where(t => !t.UriTemplate.StartsWith("liteorm://skills/", StringComparison.Ordinal)).ToList();
                            return result;
                        },
                    });
                },
                cancellationToken: ct);

            var tools = await host.Client.ListToolsAsync(new ListToolsRequestParams(), ct);
            Assert.DoesNotContain(tools.Tools, t => t.Name == "hidden_tool");
            Assert.Contains(tools.Tools, t => t.Name == "liteorm_list_entities");

            var resources = await host.Client.ListResourcesAsync(new ListResourcesRequestParams(), ct);
            Assert.DoesNotContain(resources.Resources, r => r.Uri == "interceptor://hidden");
            Assert.Contains(resources.Resources, r => r.Uri == "liteorm://entities");

            var templates = await host.Client.ListResourceTemplatesAsync(new ListResourceTemplatesRequestParams(), ct);
            Assert.DoesNotContain(templates.ResourceTemplates, t => t.UriTemplate == "liteorm://skills/{name}");
            Assert.Contains(templates.ResourceTemplates, t => t.UriTemplate == "liteorm://entities/{entity}");

            Assert.Equal(new[] { LiteOrmMcpListKind.Tools, LiteOrmMcpListKind.Resources, LiteOrmMcpListKind.ResourceTemplates }, kinds);
        }

        private sealed class ScopedProbeInterceptor : ILiteOrmMcpInterceptor
        {
            private readonly McpScopedProbe _probe;

            public ScopedProbeInterceptor(McpScopedProbe probe)
            {
                _probe = probe;
            }

            public ValueTask<CallToolResult> OnCallToolAsync(LiteOrmMcpToolInterceptorContext context, Func<ValueTask<CallToolResult>> next)
            {
                if (context.ToolName != "liteorm_list_entities")
                    return next();

                var probeId = _probe.Id.ToString();
                return ValueTask.FromResult(new CallToolResult
                {
                    Content = new List<ContentBlock>
                    {
                        new TextContentBlock { Text = JsonSerializer.Serialize(new { scoped = Guid.TryParse(probeId, out _), probeId }) },
                    },
                    StructuredContent = JsonDocument.Parse(
                        JsonSerializer.Serialize(new { scoped = Guid.TryParse(probeId, out _), probeId })).RootElement.Clone(),
                    IsError = false,
                });
            }
        }
    }
}
