using LiteOrm;
using LiteOrm.Common;
using LiteOrm.Service;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 共享服务调用内核（<see cref="ServiceMethodResolver"/>、<see cref="ArgumentBinder"/>、
    /// <see cref="ResultUnwrapper"/>、<see cref="OutArgumentWriter"/>、<see cref="TypeNameParser"/>）单元测试。
    /// </summary>
    public class ServiceInvocationKernelTests
    {
        public interface IBaseKernelService
        {
            [ServiceMethod]
            string BaseMethod(int x);
        }

        public interface IDerivedKernelService : IBaseKernelService
        {
            string DerivedMethod(int x);
        }

        public interface IKernelService
        {
            string Plain(int x);

            [ServiceMethod(MethodName = "alias")]
            string AliasMethod(string s);

            [ServiceMethod(IsService = false)]
            string Hidden();

            string Echo<T>(T value);

            string Optional(string name, int times = 2);

            string WithToken(CancellationToken cancellationToken, string message);

            [ServiceMethod(MethodName = "Save")]
            string MarkedSave();

            string Save();
        }

        public interface IAmbiguousService
        {
            [ServiceMethod(MethodName = "dup")]
            string A();

            [ServiceMethod(MethodName = "dup")]
            string B();
        }

        public interface IOutDemoService
        {
            void Single(int x, [ArgumentOut(typeof(EchoOutHandler), typeof(string))] string value);

            void Collection([ArgumentOut(typeof(EchoOutHandler), typeof(string), Mode = ArgumentMode.Collection)] List<string> values);

            void WithToken(CancellationToken cancellationToken, [ArgumentOut(typeof(EchoOutHandler), typeof(string))] string value);
        }

        public sealed class EchoOutHandler : IArgumentOutHandler
        {
            public EchoOutHandler(Type returnType)
            {
                ReturnType = returnType;
            }

            public Type ReturnType { get; }

            public object? GenerateReturnValue(object? argument) => argument?.ToString();

            public void WriteBack(object? originalArg, object? returnValue) { }
        }

        private sealed class ProbeService
        {
            public int SyncValue() => 1;
            public Task<int> TaskValue() => Task.FromResult(2);
            public Task TaskVoid() => Task.CompletedTask;
            public ValueTask<int> ValueTaskValue() => ValueTask.FromResult(3);
            public ValueTask ValueTaskVoid() => ValueTask.CompletedTask;
        }

        private sealed class TestTypeResolver : ITypeNameResolver
        {
            private readonly Dictionary<string, Type> _map;
            public TestTypeResolver(Dictionary<string, Type> map) => _map = map;
            public string GetName(Type type) => TypeResolverHelper.GetName(type);
            public Type? GetType(string name) => _map.TryGetValue(name, out var type) ? type : null;
        }

        // ===== ServiceMethodResolver =====

        [Fact]
        public void Resolve_AliasAndCaseInsensitive()
        {
            var method = ServiceMethodResolver.Resolve(typeof(IKernelService), "alias");
            Assert.Equal(nameof(IKernelService.AliasMethod), method.Name);

            Assert.Throws<KeyNotFoundException>(() => ServiceMethodResolver.Resolve(typeof(IKernelService), "ALIAS", ignoreCase: false));

            var insensitive = ServiceMethodResolver.Resolve(typeof(IKernelService), "ALIAS", ignoreCase: true);
            Assert.Equal(nameof(IKernelService.AliasMethod), insensitive.Name);
        }

        [Fact]
        public void Resolve_HiddenMethod_IsNotExposed()
        {
            Assert.DoesNotContain(ServiceMethodResolver.GetMethods(typeof(IKernelService)), m => m.Name == nameof(IKernelService.Hidden));
            Assert.Throws<KeyNotFoundException>(() => ServiceMethodResolver.Resolve(typeof(IKernelService), nameof(IKernelService.Hidden)));
        }

        [Fact]
        public void Resolve_InheritedInterfaceMethod()
        {
            Assert.Equal(nameof(IBaseKernelService.BaseMethod),
                ServiceMethodResolver.Resolve(typeof(IDerivedKernelService), nameof(IBaseKernelService.BaseMethod)).Name);
            Assert.Equal(nameof(IDerivedKernelService.DerivedMethod),
                ServiceMethodResolver.Resolve(typeof(IDerivedKernelService), nameof(IDerivedKernelService.DerivedMethod)).Name);
        }

        [Fact]
        public void Resolve_MarkedAlias_WinsOverUnmarkedSameName()
        {
            var method = ServiceMethodResolver.Resolve(typeof(IKernelService), "Save");

            Assert.Equal(nameof(IKernelService.MarkedSave), method.Name);
        }

        [Fact]
        public void Resolve_AmbiguousName_Throws()
        {
            Assert.Throws<AmbiguousMatchException>(() => ServiceMethodResolver.Resolve(typeof(IAmbiguousService), "dup"));
        }

        [Fact]
        public void Resolve_NotFound_ThrowsWithAvailableMethods()
        {
            var ex = Assert.Throws<KeyNotFoundException>(() => ServiceMethodResolver.Resolve(typeof(IKernelService), "NoSuchMethod"));

            Assert.Contains("NoSuchMethod", ex.Message);
            Assert.Contains(nameof(IKernelService.Plain), ex.Message);
        }

        [Fact]
        public void Resolve_GenericMethod_ClosesWithResolvedTypeArgument()
        {
            var method = ServiceMethodResolver.Resolve(typeof(IKernelService), "Echo<int>", name => name == "int" ? typeof(int) : null);

            Assert.True(method.IsGenericMethod);
            Assert.Equal(typeof(int), method.GetGenericArguments()[0]);
            Assert.Equal(nameof(IKernelService.Echo), method.Name);
        }

        [Fact]
        public void Resolve_GenericMethod_Errors()
        {
            Assert.Throws<ArgumentException>(() => ServiceMethodResolver.Resolve(typeof(IKernelService), "Echo"));
            var ex = Assert.Throws<ArgumentException>(() =>
                ServiceMethodResolver.Resolve(typeof(IKernelService), "Echo<Unknown>", _ => null));
            Assert.Contains("Unknown", ex.Message);
        }

        // ===== ArgumentBinder =====

        private static MethodInfo Method<T>(string name) => typeof(T).GetMethod(name) ?? throw new InvalidOperationException(name);

        [Fact]
        public void BindFromObjects_InjectsCancellationToken_AndUsesOptionDefaults()
        {
            using var cts = new CancellationTokenSource();
            var method = Method<IKernelService>(nameof(IKernelService.Optional));
            var optional = ArgumentBinder.BindFromObjects(method, new object?[] { "alice" }, cts.Token);
            Assert.Equal(new object?[] { "alice", 2 }, optional);

            var withTokenMethod = Method<IKernelService>(nameof(IKernelService.WithToken));
            var withToken = ArgumentBinder.BindFromObjects(withTokenMethod, new object?[] { "hello" }, cts.Token);
            Assert.Equal(cts.Token, (CancellationToken)withToken[0]!);
            Assert.Equal("hello", withToken[1]);

            var missing = Assert.Throws<ArgumentException>(() =>
                ArgumentBinder.BindFromObjects(Method<IKernelService>(nameof(IKernelService.Plain)), Array.Empty<object?>(), cts.Token));
            Assert.Contains("x", missing.Message);
        }

        [Fact]
        public void BindFromJson_SupportsNamedAndPositionalArguments()
        {
            var method = Method<IKernelService>(nameof(IKernelService.Optional));
            using var namedDoc = JsonDocument.Parse("{\"name\":\"alice\"}");
            var named = ArgumentBinder.BindFromJson(method, namedDoc.RootElement.Clone(), new JsonSerializerOptions(), TestContext.Current.CancellationToken);
            Assert.Equal(new object?[] { "alice", 2 }, named);

            using var arrayDoc = JsonDocument.Parse("[\"bob\", 3]");
            var positional = ArgumentBinder.BindFromJson(method, arrayDoc.RootElement.Clone(), new JsonSerializerOptions(), TestContext.Current.CancellationToken);
            Assert.Equal(new object?[] { "bob", 3 }, positional);
        }

        [Fact]
        public void BindFromJson_ValidatesUnknownCancellationTokenAndMissingArguments()
        {
            var method = Method<IKernelService>(nameof(IKernelService.WithToken));

            using var ctDoc = JsonDocument.Parse("{\"cancellationToken\":\"x\",\"message\":\"m\"}");
            var ctError = Assert.Throws<ArgumentException>(() =>
                ArgumentBinder.BindFromJson(method, ctDoc.RootElement.Clone(), new JsonSerializerOptions(), TestContext.Current.CancellationToken));
            Assert.Contains("CancellationToken", ctError.Message);

            using var unknownDoc = JsonDocument.Parse("{\"unknown\":1}");
            var unknownError = Assert.Throws<ArgumentException>(() =>
                ArgumentBinder.BindFromJson(method, unknownDoc.RootElement.Clone(), new JsonSerializerOptions(), TestContext.Current.CancellationToken));
            Assert.Contains("Unknown", unknownError.Message);

            using var missingDoc = JsonDocument.Parse("{}");
            var missingError = Assert.Throws<ArgumentException>(() =>
                ArgumentBinder.BindFromJson(method, missingDoc.RootElement.Clone(), new JsonSerializerOptions(), TestContext.Current.CancellationToken));
            Assert.Contains("message", missingError.Message);
        }

        // ===== ResultUnwrapper =====

        [Fact]
        public async Task ResultUnwrapper_HandlesSyncTaskAndValueTaskResults()
        {
            Assert.Equal(1, await ResultUnwrapper.UnwrapAsync(Method<ProbeService>(nameof(ProbeService.SyncValue)), 1));
            Assert.Equal(2, await ResultUnwrapper.UnwrapAsync(Method<ProbeService>(nameof(ProbeService.TaskValue)), Task.FromResult(2)));
            Assert.Null(await ResultUnwrapper.UnwrapAsync(Method<ProbeService>(nameof(ProbeService.TaskVoid)), Task.CompletedTask));

            var probe = new ProbeService();
            Assert.Equal(3, await ResultUnwrapper.UnwrapAsync(Method<ProbeService>(nameof(ProbeService.ValueTaskValue)), probe.ValueTaskValue()));
            Assert.Null(await ResultUnwrapper.UnwrapAsync(Method<ProbeService>(nameof(ProbeService.ValueTaskVoid)), probe.ValueTaskVoid()));
        }

        [Fact]
        public void ResultUnwrapper_GetResultType()
        {
            Assert.Equal(typeof(int), ResultUnwrapper.GetResultType(typeof(Task<int>)));
            Assert.Equal(typeof(string), ResultUnwrapper.GetResultType(typeof(ValueTask<string>)));
            Assert.Null(ResultUnwrapper.GetResultType(typeof(Task)));
            Assert.Null(ResultUnwrapper.GetResultType(typeof(void)));
            Assert.Equal(typeof(int), ResultUnwrapper.GetResultType(typeof(int)));
        }

        // ===== OutArgumentWriter =====

        [Fact]
        public void OutArgumentWriter_SingleAndCollection_WireIndexSkipsCancellationToken()
        {
            var method = Method<IOutDemoService>(nameof(IOutDemoService.Single));
            var values = new Dictionary<int, object>();
            OutArgumentWriter.Collect(method, new object?[] { 7, "hello" }, null!, (index, _, value) => values[index] = value);
            Assert.Equal("hello", Assert.Single(values, kv => kv.Key == 1).Value);

            var tokenMethod = Method<IOutDemoService>(nameof(IOutDemoService.WithToken));
            values.Clear();
            OutArgumentWriter.Collect(tokenMethod, new object?[] { CancellationToken.None, "world" }, null!, (index, _, value) => values[index] = value);
            // 线序索引不包含 CancellationToken，value 是第 0 个请求参数
            Assert.Equal("world", Assert.Single(values, kv => kv.Key == 0).Value);

            var collectionMethod = Method<IOutDemoService>(nameof(IOutDemoService.Collection));
            values.Clear();
            OutArgumentWriter.Collect(collectionMethod, new object?[] { new List<string> { "a", "b" } }, null!, (index, _, value) => values[index] = value);
            var list = Assert.IsType<List<string>>(values[0]);
            Assert.Equal(new[] { "a", "b" }, list);
        }

        // ===== TypeNameParser =====

        [Fact]
        public void TypeNameParser_ParsesNestedGenericNames()
        {
            var parsed = TypeNameParser.ParseGenericName("IEntityService<Dictionary<String,Int32>,User>");

            Assert.Equal("IEntityService", parsed.BaseName);
            Assert.Equal(new[] { "Dictionary<String,Int32>", "User" }, parsed.ArgumentNames);
            Assert.Equal(("Plain", (string[]?)null), TypeNameParser.ParseGenericName(" Plain "));
            Assert.Throws<ArgumentException>(() => TypeNameParser.ParseGenericName("A<"));
            Assert.Throws<ArgumentException>(() => TypeNameParser.ParseGenericName("A<>"));
            Assert.Throws<ArgumentException>(() => TypeNameParser.ParseGenericName("<X>"));
        }

        [Fact]
        public void TypeNameParser_ResolvesBasicWhitelistAndGlobalSwitch()
        {
            Assert.Equal(typeof(int), TypeNameParser.ResolveBasicType("int"));
            Assert.Equal(typeof(string), TypeNameParser.ResolveBasicType("String"));
            Assert.Equal(typeof(int), TypeNameParser.ResolveBasicType("System.Int32"));
            Assert.Null(TypeNameParser.ResolveBasicType("NotAKnownBasicType"));

            var qualified = typeof(StringBuilder).AssemblyQualifiedName!;
            Assert.Null(TypeNameParser.ResolveTypeArgument(qualified, null, useGlobalType: false));
            Assert.Equal(typeof(StringBuilder), TypeNameParser.ResolveTypeArgument(qualified, null, useGlobalType: true));

            var customResolver = new TestTypeResolver(new Dictionary<string, Type> { ["Custom"] = typeof(Uri) });
            Assert.Equal(typeof(Uri), TypeNameParser.ResolveTypeArgument("Custom", customResolver, useGlobalType: false));
        }
    }
}
