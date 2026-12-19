using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    [Service(Name = "McpCustomService")]
    [Description("MCP custom service")]
    public interface IMcpCustomService
    {
        [ServiceMethod(MethodName = "greet")]
        [Description("Greet someone")]
        string Greet(string name, int times = 1);

        [ServiceMethod(MethodName = "sumAsync")]
        Task<int> SumAsync(int a, int b, CancellationToken cancellationToken = default);

        [ServiceMethod(MethodName = "getGreetingAsync")]
        Task<McpGreetingDto> GetGreetingAsync(string name);

        [ServiceMethod(MethodName = "noop")]
        void Noop();

        [ServiceMethod(MethodName = "echoGeneric")]
        T EchoGeneric<T>(T value);

        [ServiceMethod(MethodName = "mutate")]
        void Mutate([ArgumentOut(typeof(McpStateOutHandler), typeof(McpInvocationState))] McpInvocationState state);
    }

    public sealed class McpCustomService : IMcpCustomService
    {
        public string Greet(string name, int times = 1) => string.Concat(Enumerable.Repeat($"Hello {name}", times));
        public Task<int> SumAsync(int a, int b, CancellationToken cancellationToken = default) => Task.FromResult(a + b);
        public Task<McpGreetingDto> GetGreetingAsync(string name) => Task.FromResult(new McpGreetingDto { Message = $"Hi {name}" });
        public void Noop() { }
        public T EchoGeneric<T>(T value) => value;
        public void Mutate(McpInvocationState state) => state.Value = "mutated";
    }

    public sealed class McpGreetingDto
    {
        public string Message { get; set; } = string.Empty;
    }

    public sealed class McpInvocationState
    {
        public string? Value { get; set; }
    }

    public sealed class McpStateOutHandler : IArgumentOutHandler
    {
        public McpStateOutHandler(Type returnType)
        {
            ReturnType = returnType;
        }

        public Type ReturnType { get; }
        public object? GenerateReturnValue(object? argument) => argument;
        public void WriteBack(object? originalArg, object? returnValue) { }
    }

    [Service(Name = "McpSecureService")]
    [ServicePermission(false, AllowRoles = "Admin")]
    public interface IMcpSecureService
    {
        [ServiceMethod(MethodName = "ping")]
        string Ping();

        [ServiceMethod(MethodName = "publicPing")]
        [ServicePermission(true)]
        string PublicPing();
    }

    public sealed class McpSecureService : IMcpSecureService
    {
        public string Ping() => "pong";
        public string PublicPing() => "public-pong";
    }

    [Service(Name = "McpUnregisteredService")]
    public interface IMcpUnregisteredService
    {
        [ServiceMethod(MethodName = "ping")]
        string Ping();
    }

    internal sealed class TestUserContext : IUserContext
    {
        public IPrincipal? UserPrincipal { get; set; }
    }

    internal sealed class TestIdentity : IIdentity
    {
        public TestIdentity(bool isAuthenticated) => IsAuthenticated = isAuthenticated;
        public string Name => "tester";
        public string? AuthenticationType => "Test";
        public bool IsAuthenticated { get; }
    }

    internal sealed class TestPrincipal : IPrincipal
    {
        private readonly string[] _roles;

        public TestPrincipal(bool isAuthenticated, params string[] roles)
        {
            Identity = new TestIdentity(isAuthenticated);
            _roles = roles;
        }

        public IIdentity Identity { get; }
        public bool IsInRole(string role) => _roles.Contains(role);
    }

    public class McpServiceInvokeTests
    {
        private static JsonObject InvokeArgs(string service, string method, JsonNode? arguments = null)
        {
            var result = new JsonObject
            {
                ["service"] = service,
                ["method"] = method,
            };
            if (arguments is not null)
                result["arguments"] = arguments;
            return result;
        }

        [Fact]
        public async Task ServiceInvoke_ShouldInvokeNamedPositionalAsyncGenericAndOutMethods()
        {
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services => services.AddSingleton<IMcpCustomService>(new McpCustomService()),
                cancellationToken: TestContext.Current.CancellationToken);

            var named = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "greet", new JsonObject
            {
                ["Name"] = "Alice",
            }));
            Assert.Equal("Hello Alice", named["result"]!.GetValue<string>());

            var positional = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "greet", new JsonArray("Bob", 2)));
            Assert.Equal("Hello BobHello Bob", positional["result"]!.GetValue<string>());

            var asyncResult = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "sumAsync", new JsonObject
            {
                ["a"] = 2,
                ["b"] = 3,
            }));
            Assert.Equal(5, asyncResult["result"]!.GetValue<int>());

            var dto = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "getGreetingAsync", new JsonObject
            {
                ["name"] = "Carol",
            }));
            Assert.Equal("Hi Carol", dto["result"]!["message"]!.GetValue<string>());

            var generic = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "echoGeneric<string>", new JsonObject
            {
                ["value"] = "echo",
            }));
            Assert.Equal("echo", generic["result"]!.GetValue<string>());

            var noop = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "noop"));
            Assert.True(noop.AsObject().ContainsKey("result"));
            Assert.Null(noop["result"]);

            var mutated = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "mutate", new JsonObject
            {
                ["state"] = new JsonObject { ["value"] = "initial" },
            }));
            var outArgument = Assert.Single(mutated["outArguments"]!.AsArray())!;
            Assert.Equal("state", outArgument["name"]!.GetValue<string>());
            Assert.Equal("mutated", outArgument["value"]!["value"]!.GetValue<string>());
        }

        [Fact]
        public async Task ServiceInvoke_ShouldValidateArgumentsMethodsAndRegistration()
        {
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services => services.AddSingleton<IMcpCustomService>(new McpCustomService()),
                cancellationToken: TestContext.Current.CancellationToken);

            var missingMethod = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "noSuchMethod"));
            Assert.True(missingMethod.IsError);
            Assert.Contains("noSuchMethod", missingMethod.Text);

            var missingArgument = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "greet", new JsonObject()));
            Assert.True(missingArgument.IsError);
            Assert.Contains("name", missingArgument.Text, StringComparison.OrdinalIgnoreCase);

            var unknownArgument = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "greet", new JsonObject
            {
                ["name"] = "Alice",
                ["unknown"] = 1,
            }));
            Assert.True(unknownArgument.IsError);
            Assert.Contains("unknown", unknownArgument.Text, StringComparison.OrdinalIgnoreCase);

            var cancellationArgument = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpCustomService", "sumAsync", new JsonObject
            {
                ["a"] = 1,
                ["b"] = 2,
                ["cancellationToken"] = "ignored",
            }));
            Assert.True(cancellationArgument.IsError);
            Assert.Contains("CancellationToken", cancellationArgument.Text);

            var unregistered = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpUnregisteredService", "ping"));
            Assert.True(unregistered.IsError);
            Assert.Contains("registered", unregistered.Text, StringComparison.OrdinalIgnoreCase);

            await using var disabledHost = await McpTestHost.CreateAsync(enableWrite: false, cancellationToken: TestContext.Current.CancellationToken);
            var disabled = await Assert.ThrowsAsync<McpToolException>(() =>
                disabledHost.Gateway.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = "McpCustomService",
                    Method = "greet",
                    Arguments = System.Text.Json.JsonDocument.Parse("{\"name\":\"Alice\"}").RootElement.Clone(),
                }, TestContext.Current.CancellationToken));
            Assert.Equal("tool_disabled", disabled.ErrorCode);
            Assert.Contains("disabled", disabled.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task ServiceInvoke_ShouldEnforceServicePermission()
        {
            var userContext = new TestUserContext();
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services =>
                {
                    services.AddSingleton<IMcpSecureService>(new McpSecureService());
                    services.AddSingleton<IUserContext>(userContext);
                },
                cancellationToken: TestContext.Current.CancellationToken);

            var anonymous = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "ping"));
            Assert.True(anonymous.IsError);
            Assert.Contains("authenticated", anonymous.Text, StringComparison.OrdinalIgnoreCase);

            var publicPing = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "publicPing"));
            Assert.Equal("public-pong", publicPing["result"]!.GetValue<string>());

            userContext.UserPrincipal = new TestPrincipal(true, "User");
            var wrongRole = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "ping"));
            Assert.True(wrongRole.IsError);
            Assert.Contains("Admin", wrongRole.Text);

            userContext.UserPrincipal = new TestPrincipal(true, "Admin");
            var allowed = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "ping"));
            Assert.Equal("pong", allowed["result"]!.GetValue<string>());
        }

        [Fact]
        public async Task ServiceInvoke_WithoutUserContext_ShouldFailClosedForProtectedMethods()
        {
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services => services.AddSingleton<IMcpSecureService>(new McpSecureService()),
                cancellationToken: TestContext.Current.CancellationToken);

            var protectedCall = await host.CallToolAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "ping"));
            Assert.True(protectedCall.IsError);
            Assert.Contains("IUserContext", protectedCall.Text);

            var publicCall = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "publicPing"));
            Assert.Equal("public-pong", publicCall["result"]!.GetValue<string>());
        }

        [Fact]
        public async Task ServiceInvoke_ShouldResolveScopedUserContextInSameScopeAsService()
        {
            var userContext = new TestUserContext { UserPrincipal = new TestPrincipal(true, "Admin") };
            await using var host = await McpTestHost.CreateAsync(
                enableWrite: true,
                configureServices: services =>
                {
                    services.AddScoped<IUserContext>(_ => userContext);
                    services.AddScoped<IMcpSecureService, McpSecureService>();
                },
                cancellationToken: TestContext.Current.CancellationToken);

            var allowed = await host.CallToolSuccessAsync("liteorm_service_invoke", InvokeArgs("McpSecureService", "ping"));
            Assert.Equal("pong", allowed["result"]!.GetValue<string>());
        }
    }
}
