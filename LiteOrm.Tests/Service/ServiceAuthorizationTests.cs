using LiteOrm;
using LiteOrm.Service;
using System.Reflection;
using System.Security.Claims;
using System.Security.Principal;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 共享服务鉴权入口 <see cref="ServiceAuthorization"/> 的单元测试：
    /// 特性查找顺序、角色解析、认证/角色矩阵与 fail-open/fail-closed 上下文语义。
    /// </summary>
    public class ServiceAuthorizationTests
    {
        [ServicePermission(AllowRoles = "InterfaceRole")]
        public interface IInterfacePermissionService
        {
            string Run();
        }

        public sealed class InterfacePermissionServiceImpl : IInterfacePermissionService
        {
            public string Run() => nameof(Run);
        }

        [ServicePermission(AllowRoles = "InterfaceTypeRole")]
        public interface IMethodPermissionService
        {
            [ServicePermission(AllowRoles = "MethodRole")]
            string Run();

            [ServicePermission(true)]
            string Anonymous();
        }

        [ServicePermission(AllowRoles = "DeclaringTypeRole")]
        public sealed class DeclaringTypePermissionService
        {
            public string Run() => nameof(Run);
        }

        private sealed class TestUserContext : IUserContext
        {
            public IPrincipal? UserPrincipal { get; set; }
        }

        private static IPrincipal CreatePrincipal(params string[] roles)
        {
            var claims = roles.Select(r => new Claim(ClaimTypes.Role, r));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        private static MethodInfo GetMethod<T>(string name) => typeof(T).GetMethod(name) ?? throw new InvalidOperationException(name);

        [Fact]
        public void GetPermission_FindsInterfaceTypePermission()
        {
            var method = GetMethod<InterfacePermissionServiceImpl>(nameof(IInterfacePermissionService.Run));

            var permission = ServiceAuthorization.GetPermission(method, typeof(InterfacePermissionServiceImpl));
            var fromInterfaceMethod = GetMethod<IInterfacePermissionService>(nameof(IInterfacePermissionService.Run));
            var byInterface = ServiceAuthorization.GetPermission(fromInterfaceMethod, typeof(InterfacePermissionServiceImpl));

            Assert.NotNull(permission);
            Assert.Equal("InterfaceRole", permission!.AllowRoles);
            Assert.NotNull(byInterface);
            Assert.Equal("InterfaceRole", byInterface!.AllowRoles);
        }

        [Fact]
        public void GetPermission_MethodAttribute_WinsOverInterfaceTypeAttribute()
        {
            var method = GetMethod<IMethodPermissionService>(nameof(IMethodPermissionService.Run));

            var permission = ServiceAuthorization.GetPermission(method, typeof(IMethodPermissionService));

            Assert.NotNull(permission);
            Assert.Equal("MethodRole", permission!.AllowRoles);
        }

        [Fact]
        public void GetPermission_DeclaringTypeAttribute_UsedWhenMethodHasNone()
        {
            var method = GetMethod<DeclaringTypePermissionService>(nameof(DeclaringTypePermissionService.Run));

            var permission = ServiceAuthorization.GetPermission(method);

            Assert.NotNull(permission);
            Assert.Equal("DeclaringTypeRole", permission!.AllowRoles);
        }

        [Fact]
        public void ParseRoles_TrimsAndSkipsBlankEntries()
        {
            var roles = ServiceAuthorization.ParseRoles(" Admin, , Manager , ");

            Assert.Equal(new[] { "Admin", "Manager" }, roles);
            Assert.Empty(ServiceAuthorization.ParseRoles(null));
            Assert.Empty(ServiceAuthorization.ParseRoles("   "));
        }

        [Fact]
        public void Ensure_AnonymousMethod_AllowsWithoutContext()
        {
            var method = GetMethod<IMethodPermissionService>(nameof(IMethodPermissionService.Anonymous));

            ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), null, "Svc", requireContext: true);
        }

        [Fact]
        public void Ensure_NoPermission_AllowsWithoutContext()
        {
            var method = GetMethod<UnprotectedService>(nameof(UnprotectedService.Run));

            ServiceAuthorization.Ensure(method, typeof(UnprotectedService), null, "Svc", requireContext: true);
        }

        [Fact]
        public void Ensure_MissingContext_FailClosedThrows_FailOpenAllows()
        {
            var method = GetMethod<IMethodPermissionService>(nameof(IMethodPermissionService.Run));

            Assert.Throws<ServicePermissionException>(() =>
                ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), null, "Svc", requireContext: true));

            ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), null, "Svc", requireContext: false);
        }

        [Fact]
        public void Ensure_NullOrUnauthenticatedPrincipal_Throws()
        {
            var method = GetMethod<IMethodPermissionService>(nameof(IMethodPermissionService.Run));
            var context = new TestUserContext();

            Assert.Throws<ServicePermissionException>(() =>
                ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), context, "Svc", requireContext: true));

            context.UserPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
            Assert.Throws<ServicePermissionException>(() =>
                ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), context, "Svc", requireContext: true));
        }

        [Fact]
        public void Ensure_RoleMatrix_MatchAllows_MismatchThrows()
        {
            var method = GetMethod<IMethodPermissionService>(nameof(IMethodPermissionService.Run));
            var context = new TestUserContext { UserPrincipal = CreatePrincipal("Guest") };

            var mismatch = Assert.Throws<ServicePermissionException>(() =>
                ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), context, "Svc", requireContext: true));
            Assert.Contains("MethodRole", mismatch.Message);

            context.UserPrincipal = CreatePrincipal("MethodRole");
            ServiceAuthorization.Ensure(method, typeof(IMethodPermissionService), context, "Svc", requireContext: true);
        }

        [Fact]
        public void Ensure_AuthenticatedWithoutRoles_AllowsWhenRolesNotDeclared()
        {
            var method = GetMethod<AuthenticatedOnlyService>(nameof(AuthenticatedOnlyService.Run));
            var context = new TestUserContext { UserPrincipal = CreatePrincipal() };

            ServiceAuthorization.Ensure(method, typeof(AuthenticatedOnlyService), context, "Svc", requireContext: true);
        }

        [ServicePermission]
        private sealed class AuthenticatedOnlyService
        {
            public string Run() => nameof(Run);
        }

        private sealed class UnprotectedService
        {
            public string Run() => nameof(Run);
        }
    }
}
