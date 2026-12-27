using LiteOrm.CodeGen;
using LiteOrm.Common;
using LiteOrm.DependencyInjection;
using LiteOrm.Service;
using LiteOrm.Tests.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Security.Principal;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 验证默认 <see cref="UserContext"/> 类型，以及 <see cref="IUserContext"/> 经
    /// <see cref="SessionManager"/> / <see cref="SqlBuildContext"/> / <see cref="SqlGen"/> 的传递与注册接线。
    /// </summary>
    public class UserContextTests
    {
        private static IPrincipal CreatePrincipal(string name, params string[] roles)
        {
            var claims = new List<Claim> { new Claim(ClaimTypes.Name, name) };
            foreach (var role in roles)
                claims.Add(new Claim(ClaimTypes.Role, role));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuthentication"));
        }

        private static Dictionary<string, string?> CreateConfigurationValues() => new()
        {
            ["LiteOrm:Default"] = "SQLite",
            ["LiteOrm:DataSources:0:Name"] = "SQLite",
            ["LiteOrm:DataSources:0:ConnectionString"] = "Data Source=:memory:",
            ["LiteOrm:DataSources:0:Provider"] = "Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite"
        };

        private static IHost BuildAutofacHost(
            Action<LiteOrm.DependencyInjection.LiteOrmServiceExtensions.LiteOrmOptions>? configureOptions = null)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(CreateConfigurationValues())
                .Build();

            return Host.CreateDefaultBuilder()
                .ConfigureAppConfiguration((_, config) => config.AddConfiguration(configuration))
                .RegisterLiteOrm(configureOptions)
                .Build();
        }

        private static IServiceCollection CreateMsDiServices()
        {
            var services = new ServiceCollection();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(CreateConfigurationValues())
                .Build();
            services.AddSingleton<IConfiguration>(configuration);
            return services;
        }

        [Fact]
        public void DefaultUserContext_CarriesPrincipal()
        {
            var principal = CreatePrincipal("alice", "Admin");

            var empty = new UserContext();
            Assert.Null(empty.UserPrincipal);

            var context = new UserContext(principal);
            Assert.Same(principal, context.UserPrincipal);

            var another = CreatePrincipal("bob");
            context.UserPrincipal = another;
            Assert.Same(another, context.UserPrincipal);
        }

        [Fact]
        public void SqlBuildContext_UserContext_DefaultsToNull_AndSurvivesInit()
        {
            var context = new SqlBuildContext(SqlBuilder.Instance);
            Assert.Null(context.UserContext);

            var userContext = new UserContext(CreatePrincipal("alice"));
            context.UserContext = userContext;

            context.Init();

            Assert.Same(userContext, context.UserContext);
        }

        [Fact]
        public void SqlGen_PropagatesUserContext()
        {
            var userContext = new UserContext(CreatePrincipal("alice"));
            var sqlGen = new SqlGen(typeof(TestUser))
            {
                SqlBuilder = SQLiteBuilder.Instance,
                UserContext = userContext
            };

            Assert.Same(userContext, sqlGen.CreateSqlBuildContext().UserContext);
            Assert.Same(userContext, sqlGen.CreateSqlBuildContext(true).UserContext);
        }

        [Fact]
        public void GenericSqlExpr_ReadsUserContextFromSqlBuildContext()
        {
            var key = "UserContextTest_" + Guid.NewGuid().ToString("N");
            GenericSqlExpr.Register(key, (context, _) =>
            {
                var principal = context.UserContext?.UserPrincipal
                    ?? throw new InvalidOperationException("User not resolved.");
                string paramName = context.OutputParams.Count.ToString();
                context.OutputParams.Add(new Param(context.SqlBuilder.ToParamName(paramName), principal.Identity?.Name));
                return $"{context.SqlBuilder.ToSqlName(nameof(TestUser.Name))} = {context.SqlBuilder.ToSqlParam(paramName)}";
            });

            var sqlGen = new SqlGen(typeof(TestUser))
            {
                SqlBuilder = SQLiteBuilder.Instance,
                UserContext = new UserContext(CreatePrincipal("alice"))
            };

            var prepared = sqlGen.ToSql(Expr.Sql(key));

            Assert.Contains("\"Name\"", prepared.Sql);
            Assert.Single(prepared.Params);
            Assert.Equal("alice", prepared.Params[0].Value);

            var sqlGenWithoutUser = new SqlGen(typeof(TestUser)) { SqlBuilder = SQLiteBuilder.Instance };
            Assert.Throws<InvalidOperationException>(() => sqlGenWithoutUser.ToSql(Expr.Sql(key)));
        }

        [Fact]
        public void Autofac_RegisterLiteOrm_InjectsScopedUserContextIntoSessionAndDao()
        {
            using var host = BuildAutofacHost(options => options.RegisterUserContext<UserContext>());

            using var scope1 = host.Services.CreateScope();
            var userContext1 = scope1.ServiceProvider.GetRequiredService<IUserContext>();
            var session1 = scope1.ServiceProvider.GetRequiredService<SessionManager>();
            Assert.Same(userContext1, session1.UserContext);

            var dao = scope1.ServiceProvider.GetRequiredService<ObjectDAO<TestUser>>();
            Assert.Same(userContext1, dao.CreateSqlBuildContext().UserContext);
            Assert.Same(userContext1, dao.CreateSqlBuildContext(true).UserContext);
            Assert.Same(userContext1, dao.WithArgs("tenant_a").CreateSqlBuildContext().UserContext);

            using var scope2 = host.Services.CreateScope();
            var userContext2 = scope2.ServiceProvider.GetRequiredService<IUserContext>();
            var session2 = scope2.ServiceProvider.GetRequiredService<SessionManager>();
            Assert.NotSame(userContext1, userContext2);
            Assert.Same(userContext2, session2.UserContext);
        }

        [Fact]
        public void Autofac_RegisterLiteOrm_WithoutUserContext_LeavesNull()
        {
            using var host = BuildAutofacHost();

            using var scope = host.Services.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<SessionManager>();
            Assert.Null(session.UserContext);

            var dao = scope.ServiceProvider.GetRequiredService<ObjectDAO<TestUser>>();
            Assert.Null(dao.CreateSqlBuildContext().UserContext);
            Assert.Null(dao.CreateSqlBuildContext(true).UserContext);
        }

        [Fact]
        public void MsDi_AddLiteOrm_InjectsScopedUserContextIntoSessionAndDao()
        {
            var services = CreateMsDiServices();
            services.AddScoped<IUserContext>(_ => new UserContext(CreatePrincipal("bob")));
            services.AddLiteOrm();

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            var userContext = scope.ServiceProvider.GetRequiredService<IUserContext>();
            var session = scope.ServiceProvider.GetRequiredService<SessionManager>();
            Assert.Same(userContext, session.UserContext);

            var dao = scope.ServiceProvider.GetRequiredService<ObjectDAO<TestUser>>();
            Assert.Same(userContext, dao.CreateSqlBuildContext().UserContext);
        }

        [Fact]
        public void MsDi_AddLiteOrm_WithoutUserContext_LeavesNull()
        {
            var services = CreateMsDiServices().AddLiteOrm();

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            var session = scope.ServiceProvider.GetRequiredService<SessionManager>();
            Assert.Null(session.UserContext);
        }

        [Fact]
        public void SessionManager_Constructor_AcceptsUserContextBeforeLogger()
        {
            using var host = BuildAutofacHost();
            var factory = host.Services.GetRequiredService<DAOContextPoolFactory>();
            var userContext = new UserContext(CreatePrincipal("erin"));

            using var withContext = new SessionManager(factory, userContext, null);
            Assert.Same(userContext, withContext.UserContext);

            using var withoutContext = new SessionManager(factory);
            Assert.Null(withoutContext.UserContext);
        }

        [Fact]
        public void SessionManagerExtensions_NewSession_WithUserContext()
        {
            using var host = BuildAutofacHost();
            var factory = host.Services.GetRequiredService<DAOContextPoolFactory>();
            var userContext = new UserContext(CreatePrincipal("carol"));

            using var session = factory.NewSession(null, userContext);
            Assert.Same(userContext, session.UserContext);

            using var plain = factory.NewSession();
            Assert.Null(plain.UserContext);
        }

        [Fact]
        public void LiteOrmContext_CreateSession_WithAndWithoutUserContext()
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"liteorm-usercontext-{Guid.NewGuid():N}.db");
            try
            {
                using var context = new LiteOrmContext()
                    .AddDataSource<SqliteConnection>("main", $"Data Source={dbPath}", @default: true);

                var userContext = new UserContext(CreatePrincipal("dave"));
                using (var session = context.CreateSession(userContext))
                {
                    Assert.Same(userContext, session.UserContext);
                }

                using (var session = context.CreateSession())
                {
                    Assert.Null(session.UserContext);
                }
            }
            finally
            {
                try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
            }
        }
    }
}
