using LiteOrm.Common;
using LiteOrm.Remote;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// WP3 远程边界测试：每宿主 <see cref="TypeRegistry"/> 隔离、全局类型回退开关与服务/方法过滤器。
    /// </summary>
    public class RemoteBoundaryTests
    {
        public interface IMultiHostService
        {
            string Ping();
        }

        public interface IMultiHostServiceA : IMultiHostService { }

        public interface IMultiHostServiceB : IMultiHostService { }

        private sealed class MultiHostServiceA : IMultiHostServiceA
        {
            public string Ping() => "A";
        }

        private sealed class MultiHostServiceB : IMultiHostServiceB
        {
            public string Ping() => "B";
        }

        public interface IGenericEchoService
        {
            T Echo<T>(T value);
        }

        private sealed class GenericEchoService : IGenericEchoService
        {
            public T Echo<T>(T value) => value;
        }

        public interface IFilteredService
        {
            string Allowed();

            string Blocked();
        }

        private sealed class FilteredService : IFilteredService
        {
            public string Allowed() => "allowed";

            public string Blocked() => "blocked";
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        };

        [Fact]
        public void TypeRegistry_IsolatesRegistrationsBetweenHosts()
        {
            var registryA = new TypeRegistry();
            var registryB = new TypeRegistry();
            registryA.Register("SharedService", typeof(IMultiHostServiceA));
            registryB.Register("SharedService", typeof(IMultiHostServiceB));

            Assert.Equal(typeof(IMultiHostServiceA), registryA.GetType("SharedService"));
            Assert.Equal(typeof(IMultiHostServiceB), registryB.GetType("SharedService"));
            Assert.Equal("SharedService", registryA.GetName(typeof(IMultiHostServiceA)));
            Assert.Equal("SharedService", registryB.GetName(typeof(IMultiHostServiceB)));

            var resolverA = new DelegateTypeNameResolver(TypeResolverHelper.GetName, name => name == "SharedService" ? typeof(IMultiHostServiceA) : null);
            var resolverB = new DelegateTypeNameResolver(TypeResolverHelper.GetName, name => name == "SharedService" ? typeof(IMultiHostServiceB) : null);
            Assert.Equal(typeof(IMultiHostServiceA), registryA.GetType("SharedService"));
            Assert.Equal(typeof(IMultiHostServiceB), registryB.GetType("SharedService"));
            Assert.NotSame(registryA.Fallback, resolverA);
            Assert.NotSame(registryB.Fallback, resolverB);
        }

        [Fact]
        public async Task TwoHosts_WithSeparateRegistries_ResolveTheirOwnServiceMapping()
        {
            var registryA = new TypeRegistry();
            var registryB = new TypeRegistry();
            registryA.Register("SharedService", typeof(IMultiHostServiceA));
            registryB.Register("SharedService", typeof(IMultiHostServiceB));

            using var providerA = BuildHost(registryA, services => services.AddScoped<IMultiHostServiceA, MultiHostServiceA>());
            using var providerB = BuildHost(registryB, services => services.AddScoped<IMultiHostServiceB, MultiHostServiceB>());

            using var scopeA = providerA.CreateScope();
            using var scopeB = providerB.CreateScope();
            var dispatcherA = scopeA.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();
            var dispatcherB = scopeB.ServiceProvider.GetRequiredService<RemoteServiceDispatcher>();

            var requestA = new RemoteInvocationRequest
            {
                ServiceName = "SharedService",
                Method = typeof(IMultiHostService).GetMethod(nameof(IMultiHostService.Ping)),
            };
            var responseA = await dispatcherA.InvokeAsync(requestA, TestContext.Current.CancellationToken);
            var responseB = await dispatcherB.InvokeAsync(requestA, TestContext.Current.CancellationToken);

            Assert.True(responseA.Success, responseA.Error?.Message);
            Assert.Equal("A", responseA.Result);
            Assert.True(responseB.Success, responseB.Error?.Message);
            Assert.Equal("B", responseB.Result);
        }

        private static ServiceProvider BuildHost(TypeRegistry registry, Action<IServiceCollection> configureServices)
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.None));
            services.AddSingleton(registry);
            services.AddRemoteServer(options => options.AutoRegisterEntityServices = false);
            configureServices(services);
            return services.BuildServiceProvider();
        }

        [Fact]
        public void UseGlobalType_ControlsUnregisteredTypeArgumentResolution()
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.None));
            services.AddScoped<IGenericEchoService, GenericEchoService>();
            using var provider = services.BuildServiceProvider();

            var resolver = new DelegateTypeNameResolver(
                TypeResolverHelper.GetName,
                name => name == TypeResolverHelper.GetName(typeof(IGenericEchoService)) ? typeof(IGenericEchoService) : null);

            var methodName = $"Echo<{typeof(System.Text.StringBuilder).FullName}>";
            var json = JsonSerializer.Serialize(new
            {
                ServiceName = TypeResolverHelper.GetName(typeof(IGenericEchoService)),
                Method = methodName,
                Arguments = Array.Empty<object>(),
            }, JsonOptions);

            var globalDispatcher = new RemoteServiceDispatcher(provider, resolver, null, new RemoteServerOptions { UseGlobalType = true });
            var request = globalDispatcher.ParseRequest(json, JsonOptions);
            Assert.NotNull(request.Method);
            Assert.Equal(typeof(System.Text.StringBuilder), request.Method!.GetGenericArguments()[0]);

            var restrictedDispatcher = new RemoteServiceDispatcher(provider, resolver, null, new RemoteServerOptions { UseGlobalType = false });
            Assert.Throws<ServiceException>(() => restrictedDispatcher.ParseRequest(json, JsonOptions));
        }

        [Fact]
        public async Task ServiceAndMethodFilters_BlockDisallowedTargets()
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.None));
            services.AddScoped<IFilteredService, FilteredService>();
            using var provider = services.BuildServiceProvider();

            var resolver = new DelegateTypeNameResolver(
                TypeResolverHelper.GetName,
                name => name == TypeResolverHelper.GetName(typeof(IFilteredService)) ? typeof(IFilteredService) : null);

            var filtered = new RemoteServiceDispatcher(provider, resolver, null, new RemoteServerOptions
            {
                MethodFilter = method => method.Name == nameof(IFilteredService.Allowed),
            });

            var allowedJson = JsonSerializer.Serialize(new
            {
                ServiceName = TypeResolverHelper.GetName(typeof(IFilteredService)),
                Method = nameof(IFilteredService.Allowed),
                Arguments = Array.Empty<object>(),
            }, JsonOptions);
            var allowed = await filtered.InvokeAsync(filtered.ParseRequest(allowedJson, JsonOptions), TestContext.Current.CancellationToken);
            Assert.True(allowed.Success, allowed.Error?.Message);
            Assert.Equal("allowed", allowed.Result);

            var blockedJson = JsonSerializer.Serialize(new
            {
                ServiceName = TypeResolverHelper.GetName(typeof(IFilteredService)),
                Method = nameof(IFilteredService.Blocked),
                Arguments = Array.Empty<object>(),
            }, JsonOptions);
            Assert.Throws<ServiceException>(() => filtered.ParseRequest(blockedJson, JsonOptions));

            var serviceFiltered = new RemoteServiceDispatcher(provider, resolver, null, new RemoteServerOptions
            {
                ServiceFilter = type => type != typeof(IFilteredService),
            });
            var denied = await serviceFiltered.InvokeAsync(new RemoteInvocationRequest
            {
                ServiceName = TypeResolverHelper.GetName(typeof(IFilteredService)),
                Method = typeof(IFilteredService).GetMethod(nameof(IFilteredService.Allowed)),
            }, TestContext.Current.CancellationToken);
            Assert.False(denied.Success);
            Assert.Contains("not registered", denied.Error?.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
