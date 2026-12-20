using LiteOrm.Common;
using LiteOrm.Remote;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Security.Claims;
using System.Security.Principal;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// Remote 分发器默认执行 <see cref="ServicePermissionAttribute"/>（fail-closed）、
    /// 按角色授权矩阵与错误堆栈开关测试。
    /// </summary>
    public class RemoteServiceAuthorizationTests
    {
        [Service]
        [ServicePermission(false, AllowRoles = "Admin")]
        public interface IRemoteProtectedService
        {
            string Ping();

            [ServicePermission(true)]
            string PublicPing();

            [ServicePermission(true)]
            string Boom();
        }

        private sealed class RemoteProtectedServiceImpl : IRemoteProtectedService
        {
            public string Ping() => "pong";

            public string PublicPing() => "public-pong";

            public string Boom() => throw new InvalidOperationException("deliberate remote failure");
        }

        private sealed class TestUserContext : IUserContext
        {
            public IPrincipal? UserPrincipal { get; set; }
        }

        private static IPrincipal CreatePrincipal(bool authenticated, params string[] roles)
        {
            var claims = roles.Select(r => new Claim(ClaimTypes.Role, r));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "TestAuth" : null));
        }

        private static (RemoteServiceDispatcher dispatcher, ServiceProvider provider) CreateDispatcher(
            IUserContext? userContext = null,
            bool includeErrorStackTrace = false)
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.None));
            services.AddScoped<IRemoteProtectedService, RemoteProtectedServiceImpl>();
            if (userContext is not null)
                services.AddSingleton(userContext);
            var provider = services.BuildServiceProvider();

            var serviceName = TypeResolverHelper.GetName(typeof(IRemoteProtectedService));
            var resolver = new DelegateTypeNameResolver(
                TypeResolverHelper.GetName,
                name => name == serviceName ? typeof(IRemoteProtectedService) : null);
            var options = new RemoteServerOptions { IncludeErrorStackTrace = includeErrorStackTrace };
            var dispatcher = new RemoteServiceDispatcher(provider, resolver, null, options);
            return (dispatcher, provider);
        }

        private static RemoteInvocationRequest Request(string methodName, params object[] args)
        {
            var method = typeof(IRemoteProtectedService).GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)!;
            return new RemoteInvocationRequest
            {
                ServiceName = TypeResolverHelper.GetName(typeof(IRemoteProtectedService)),
                Method = method,
                Arguments = args,
            };
        }

        [Fact]
        public async Task DeniesProtectedMethod_WhenNoUserContextRegistered()
        {
            var (dispatcher, provider) = CreateDispatcher();
            using (provider)
            {
                var response = await dispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Ping)), TestContext.Current.CancellationToken);

                Assert.False(response.Success);
                Assert.Contains("IUserContext", response.Error?.Message);
                Assert.Equal(nameof(ServicePermissionException), response.Error?.Type?.Split('.').Last());
            }
        }

        [Fact]
        public async Task DeniesProtectedMethod_WhenUnauthenticated()
        {
            var user = new TestUserContext { UserPrincipal = CreatePrincipal(false) };
            var (dispatcher, provider) = CreateDispatcher(user);
            using (provider)
            {
                var response = await dispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Ping)), TestContext.Current.CancellationToken);

                Assert.False(response.Success);
                Assert.Contains("authenticated", response.Error?.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public async Task DeniesProtectedMethod_WhenRoleMissing_AllowsWhenRoleMatches()
        {
            var user = new TestUserContext { UserPrincipal = CreatePrincipal(true, "User") };
            var (dispatcher, provider) = CreateDispatcher(user);
            using (provider)
            {
                var denied = await dispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Ping)), TestContext.Current.CancellationToken);
                Assert.False(denied.Success);
                Assert.Contains("Admin", denied.Error?.Message);

                user.UserPrincipal = CreatePrincipal(true, "Admin");
                var allowed = await dispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Ping)), TestContext.Current.CancellationToken);
                Assert.True(allowed.Success, allowed.Error?.Message);
                Assert.Equal("pong", allowed.Result);
            }
        }

        [Fact]
        public async Task AllowsAnonymousProtectedMethod_WithoutUserContext()
        {
            var (dispatcher, provider) = CreateDispatcher();
            using (provider)
            {
                var response = await dispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.PublicPing)), TestContext.Current.CancellationToken);

                Assert.True(response.Success, response.Error?.Message);
                Assert.Equal("public-pong", response.Result);
            }
        }

        [Fact]
        public async Task ErrorStackTrace_IsOmittedByDefault_AndIncludedWhenEnabled()
        {
            var (defaultDispatcher, defaultProvider) = CreateDispatcher();
            using (defaultProvider)
            {
                var response = await defaultDispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Boom)), TestContext.Current.CancellationToken);

                Assert.False(response.Success);
                Assert.Contains("deliberate remote failure", response.Error?.Message);
                Assert.Null(response.Error?.StackTrace);
            }

            var (debugDispatcher, debugProvider) = CreateDispatcher(includeErrorStackTrace: true);
            using (debugProvider)
            {
                var response = await debugDispatcher.InvokeAsync(Request(nameof(IRemoteProtectedService.Boom)), TestContext.Current.CancellationToken);

                Assert.False(response.Success);
                Assert.False(string.IsNullOrWhiteSpace(response.Error?.StackTrace));
            }
        }

        [Fact]
        public void AddRemoteServer_RegistersHttpUserContext_WithoutOverridingCustom()
        {
            var services = new ServiceCollection();
            services.AddRemoteServer(options => options.AutoRegisterEntityServices = false);
            using (var provider = services.BuildServiceProvider())
            using (var scope = provider.CreateScope())
            {
                Assert.NotNull(scope.ServiceProvider.GetService<IUserContext>());
                Assert.Equal("HttpUserContext", scope.ServiceProvider.GetRequiredService<IUserContext>().GetType().Name);
            }

            var custom = new TestUserContext();
            var customServices = new ServiceCollection();
            customServices.AddSingleton<IUserContext>(custom);
            customServices.AddRemoteServer(options => options.AutoRegisterEntityServices = false);
            using (var provider = customServices.BuildServiceProvider())
            using (var scope = provider.CreateScope())
            {
                Assert.Same(custom, scope.ServiceProvider.GetRequiredService<IUserContext>());
            }
        }
    }
}
