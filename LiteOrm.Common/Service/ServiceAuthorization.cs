using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Principal;

namespace LiteOrm.Service
{
    /// <summary>
    /// 服务权限校验的统一入口。
    /// <para>
    /// 统一 <see cref="ServicePermissionAttribute"/> 的查找顺序：方法 → 声明类型 → 服务接口/实现类型及其接口，
    /// 并集中处理匿名放行、缺少用户上下文、认证状态与角色匹配规则，供 DI 拦截器、Remote 分发器与 MCP 网关共用。
    /// </para>
    /// </summary>
    public static class ServiceAuthorization
    {
        /// <summary>
        /// 查找生效的 <see cref="ServicePermissionAttribute"/>。
        /// 顺序：方法 → 方法声明类型 → <paramref name="serviceType"/> → <paramref name="serviceType"/> 的所有接口。
        /// </summary>
        /// <param name="method">被调用的服务方法。</param>
        /// <param name="serviceType">服务类型（接口或实现类型），可为 null。</param>
        /// <returns>命中的权限特性；未声明时返回 null。</returns>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Service types passed here are registered/resolved through DI or reflection paths that already preserve their members; interface attribute lookup only reads CustomAttributes.")]
#endif
        public static ServicePermissionAttribute? GetPermission(MethodInfo method, Type? serviceType = null)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));

            var permission = method.GetCustomAttribute<ServicePermissionAttribute>(true);
            if (permission is not null) return permission;

            if (method.DeclaringType is not null)
            {
                permission = method.DeclaringType.GetCustomAttribute<ServicePermissionAttribute>(true);
                if (permission is not null) return permission;
            }

            if (serviceType is not null)
            {
                permission = serviceType.GetCustomAttribute<ServicePermissionAttribute>(true);
                if (permission is not null) return permission;

                foreach (var interfaceType in serviceType.GetInterfaces())
                {
                    permission = interfaceType.GetCustomAttribute<ServicePermissionAttribute>(true);
                    if (permission is not null) return permission;
                }
            }

            return null;
        }

        /// <summary>
        /// 解析 <see cref="ServicePermissionAttribute.AllowRoles"/> 声明为角色数组（逗号分隔，去除空白项）。
        /// </summary>
        /// <param name="allowRoles">逗号分隔的角色声明。</param>
        /// <returns>裁剪空白后的非空角色数组。</returns>
        public static string[] ParseRoles(string? allowRoles)
        {
            if (string.IsNullOrWhiteSpace(allowRoles)) return Array.Empty<string>();
            var parts = allowRoles!.Split(',');
            var roles = new List<string>(parts.Length);
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.Length > 0) roles.Add(trimmed);
            }
            return roles.ToArray();
        }

        /// <summary>
        /// 校验方法访问权限。
        /// </summary>
        /// <param name="method">被调用的服务方法。</param>
        /// <param name="serviceType">服务类型（接口或实现类型）。</param>
        /// <param name="context">当前用户上下文；为 null 表示宿主未提供身份来源。</param>
        /// <param name="serviceName">用于错误消息的服务名称；为空时使用类型解析名。</param>
        /// <param name="requireContext">
        /// 为 true（fail-closed，Remote/MCP 边界）时缺少用户上下文抛 <see cref="ServicePermissionException"/>；
        /// 为 false（fail-open，DI 兼容模式）时缺少上下文直接放行。
        /// </param>
        /// <exception cref="ServicePermissionException">未认证或角色不匹配时抛出。</exception>
        public static void Ensure(
            MethodInfo method,
            Type? serviceType,
            IUserContext? context,
            string? serviceName = null,
            bool requireContext = true)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));

            var permission = GetPermission(method, serviceType);
            if (permission is null || permission.AllowAnonymous) return;

            var name = !string.IsNullOrEmpty(serviceName)
                ? serviceName
                : TypeResolverHelper.GetName(serviceType ?? method.DeclaringType);

            if (context is null)
            {
                if (!requireContext) return;
                throw new ServicePermissionException(
                    $"Access to '{name}.{method.Name}' requires an authenticated user, but IUserContext is not registered or available.");
            }

            var principal = context.UserPrincipal;
            if (principal?.Identity?.IsAuthenticated != true)
                throw new ServicePermissionException(
                    $"Access to '{name}.{method.Name}' requires an authenticated user.");

            var roles = ParseRoles(permission.AllowRoles);
            if (roles.Length > 0 && !MatchesAnyRole(principal, roles))
                throw new ServicePermissionException(
                    $"Access to '{name}.{method.Name}' requires one of the roles: {string.Join(", ", roles)}.");
        }

        private static bool MatchesAnyRole(IPrincipal principal, string[] roles)
        {
            foreach (var role in roles)
            {
                if (principal.IsInRole(role)) return true;
            }
            return false;
        }
    }
}
