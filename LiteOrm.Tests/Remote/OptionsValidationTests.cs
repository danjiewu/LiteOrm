using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote;
using LiteOrm.Remote.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 统一配置校验入口测试：非法配置在注册/启动阶段抛出明确异常。
    /// </summary>
    public class OptionsValidationTests
    {
        [Fact]
        public void AddRemoteServer_InvalidPathsOrAuthOptions_ThrowOnRegistration()
        {
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddRemoteServer(options => options.InvokePath = " "));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddRemoteServer(options => options.SignInPath = ""));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddRemoteServer(options => options.Authentication.ApiKeyHeader = " "));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServiceCollection().AddRemoteServer(options => options.Authentication.TicketLifetime = TimeSpan.Zero));
        }

        [Fact]
        public void AddLiteOrmMcp_InvalidOptions_ThrowOnRegistration()
        {
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmMcp(options => options.ServerName = " "));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmMcp(options => options.ServerVersion = ""));
            var numeric = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServiceCollection().AddLiteOrmMcp(options => options.MaxRows = 0));
            Assert.Equal(nameof(LiteOrmMcpOptions.MaxRows), numeric.ParamName);
        }

        [Fact]
        public void AddLiteOrmRemote_InvalidOptions_ThrowOnRegistrationOrResolution()
        {
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmRemote(options => options.RemoteServicePath = " "));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmRemote(options => options.RemoteSignInPath = ""));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmRemote(options => options.RemoteServiceUri = new Uri("relative/path", UriKind.Relative)));
            Assert.Throws<ArgumentException>(() =>
                new ServiceCollection().AddLiteOrmRemote(options =>
                {
                    options.Transport = new StubTransport();
                    options.ApiKey = "key";
                    options.ApiKeyHeader = " ";
                }));

            // 工厂重载在解析选项时校验（启动/首次使用阶段）
            var services = new ServiceCollection();
            services.AddLiteOrmRemote(_ => new LiteOrmRemoteOptions { RemoteServicePath = "" });
            using var provider = services.BuildServiceProvider();
            Assert.Throws<ArgumentException>(() => provider.GetRequiredService<IRemoteServiceTransport>());
        }

        [Fact]
        public void LiteOrmOptions_ValidateEntryPoints_AreCallable()
        {
            new LiteOrmOptions().Validate();
            new LiteOrm.DependencyInjection.LiteOrmServiceExtensions.LiteOrmOptions().Validate();
        }

        [Fact]
        public void RegisterSqlBuilder_RejectsEmptyNameAndNullBuilder()
        {
            var options = new LiteOrm.DependencyInjection.LiteOrmServiceExtensions.LiteOrmOptions();

            Assert.Throws<ArgumentException>(() => options.RegisterSqlBuilder(" ", SQLiteBuilder.Instance));
            Assert.Throws<ArgumentNullException>(() => options.RegisterSqlBuilder("Default", null!));
            Assert.Throws<ArgumentNullException>(() => options.RegisterSqlBuilder((Type)null!, SQLiteBuilder.Instance));
            Assert.Throws<ArgumentNullException>(() => options.RegisterSqlBuilder(typeof(object), null!));
        }

        [Fact]
        public void DataSourceProvider_RejectsBlankDataSourceName()
        {
            var provider = new DataSourceProvider();

            var ex = Assert.Throws<ArgumentException>(() =>
                provider.AddDataSource(new DataSourceConfig { Name = " ", ConnectionString = "Data Source=:memory:" }));
            Assert.Contains("DataSource name", ex.Message);
        }

        private sealed class StubTransport : IRemoteServiceTransport
        {
            public Task<RemoteInvocationResponse> InvokeAsync(RemoteInvocationRequest request, CancellationToken cancellationToken = default)
                => Task.FromResult(new RemoteInvocationResponse { Success = true });
        }
    }
}
