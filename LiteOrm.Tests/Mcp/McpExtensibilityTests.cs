using LiteOrm.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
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

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                host.Gateway.UpdateEntityAsync(new UpdateRequest
                {
                    Entity = SqliteTestUser,
                    Data = JsonSerializer.SerializeToElement(new { id = 1, name = "x" }),
                }, ct));

            var invokeError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                host.Gateway.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = "McpCustomService",
                    Method = "greet",
                    Arguments = JsonDocument.Parse("{\"name\":\"Alice\"}").RootElement.Clone(),
                }, ct));
            Assert.Contains("liteorm_service_invoke", invokeError.Message);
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
