using LiteOrm.Common;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace LiteOrm.Service
{
    /// <summary>
    /// 共享的服务方法解析器：统一服务接口方法表构建、<see cref="ServiceMethodAttribute"/> 别名、
    /// <see cref="ServiceMethodAttribute.IsService"/> 隐藏、继承链去重、歧义检测与泛型方法闭合。
    /// 供 Remote 分发器与 MCP 网关共用，避免多条链路规则漂移。
    /// </summary>
    public static class ServiceMethodResolver
    {
        private static readonly ConcurrentDictionary<Type, Dictionary<string, List<MethodInfo>>> _methodMaps = new();

        /// <summary>
        /// 获取服务类型（含继承接口）上所有对外暴露的服务方法（跳过 <c>IsService = false</c> 的方法），按发现顺序去重。
        /// </summary>
        /// <param name="serviceType">服务接口或实现类型。</param>
        /// <returns>服务方法列表。</returns>
#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Service types are resolved from DI/type registry in reflection-based server paths; method enumeration only reads public methods.")]
#endif
        public static IReadOnlyList<MethodInfo> GetMethods(Type serviceType)
        {
            if (serviceType is null) throw new ArgumentNullException(nameof(serviceType));

            var result = new List<MethodInfo>();
            var seen = new HashSet<MethodInfo>();
            foreach (var type in GetTypesToScan(serviceType))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!seen.Add(method)) continue;
                    var attr = method.GetCustomAttribute<ServiceMethodAttribute>(true);
                    if (attr is { IsService: false }) continue;
                    result.Add(method);
                }
            }
            return result;
        }

        /// <summary>
        /// 获取方法的调用名：优先使用 <see cref="ServiceMethodAttribute.MethodName"/>，否则为方法名。
        /// </summary>
        /// <param name="method">服务方法。</param>
        /// <returns>调用名。</returns>
        public static string GetWireName(MethodInfo method)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));
            var attr = GetServiceMethodAttribute(method);
            return !string.IsNullOrEmpty(attr?.MethodName) ? attr!.MethodName! : method.Name;
        }

        /// <summary>
        /// 解析方法名并返回闭合后的 <see cref="MethodInfo"/>。
        /// </summary>
        /// <param name="serviceType">服务类型。</param>
        /// <param name="methodName">请求中的方法名，泛型方法形如 <c>GetConfigAsync&lt;String&gt;</c>。</param>
        /// <param name="resolveTypeArgument">泛型类型参数名解析委托；未提供或返回 null 时抛出 <see cref="ArgumentException"/>。</param>
        /// <param name="ignoreCase">精确匹配失败时是否忽略大小写回退（MCP 兼容行为）。</param>
        /// <param name="methodFilter">可选的方法筛选委托，在别名与隐藏规则之后应用。</param>
        /// <returns>已闭合的服务方法。</returns>
        /// <exception cref="KeyNotFoundException">方法不存在。</exception>
        /// <exception cref="AmbiguousMatchException">多个方法命中同一名称。</exception>
        /// <exception cref="ArgumentException">泛型方法名或泛型类型参数无法解析。</exception>
        /// <exception cref="NotSupportedException">方法声明在开放泛型类型上而无法直接调用。</exception>
#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Closing generic service methods is only used in reflection-based Remote/MCP server paths.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "MakeGenericMethod requires dynamic code; only used in reflection-based Remote/MCP server paths.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Method metadata is obtained from service types resolved via DI/type registry in reflection-based server paths.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Interface attribute lookup only reads CustomAttributes from service types resolved in reflection-based server paths.")]
#endif
        public static MethodInfo Resolve(
            Type serviceType,
            string methodName,
            Func<string, Type?>? resolveTypeArgument = null,
            bool ignoreCase = false,
            Func<MethodInfo, bool>? methodFilter = null)
        {
            if (serviceType is null) throw new ArgumentNullException(nameof(serviceType));

            var (baseName, genericArgumentNames) = TypeNameParser.ParseGenericName(methodName);
            if (baseName.Length == 0)
                throw new KeyNotFoundException($"Method '{methodName}' was not found on service '{serviceType.Name}'.");

            var map = methodFilter is null
                ? GetMethodMap(serviceType)
                : BuildMethodMap(serviceType, methodFilter);

            var candidates = LookupCandidates(map, baseName, ignoreCase);
            if (candidates.Count == 0)
            {
                var available = map.Keys.OrderBy(n => n, StringComparer.Ordinal);
                throw new KeyNotFoundException(
                    $"Method '{baseName}' was not found on service '{serviceType.Name}'. Available methods: {string.Join(", ", available)}.");
            }
            if (candidates.Count > 1)
            {
                throw new AmbiguousMatchException(
                    $"Method name '{baseName}' matches multiple methods on service '{serviceType.Name}': " +
                    $"{string.Join("; ", candidates.Select(FormatMethodSignature))}. " +
                    "Use [ServiceMethod(MethodName=...)] aliases to disambiguate.");
            }

            var method = candidates[0];
            if (!method.ContainsGenericParameters) return method;

            if (!method.IsGenericMethodDefinition)
            {
                throw new NotSupportedException(
                    $"Method '{method.Name}' is declared on an open generic type and cannot be invoked remotely without binding the declaring type's generic arguments.");
            }

            var typeParams = method.GetGenericArguments();
            if (genericArgumentNames is null || genericArgumentNames.Length != typeParams.Length)
            {
                throw new ArgumentException(
                    $"Method '{baseName}' on service '{serviceType.Name}' is generic and requires {typeParams.Length} type argument(s) with names, but received {genericArgumentNames?.Length ?? 0}.");
            }

            var typeArguments = new Type[typeParams.Length];
            for (int i = 0; i < typeParams.Length; i++)
            {
                var argName = genericArgumentNames[i];
                var typeArg = resolveTypeArgument?.Invoke(argName);
                if (typeArg is null)
                {
                    throw new ArgumentException(
                        $"Unable to resolve generic type argument '{argName}' for method '{baseName}' on service '{serviceType.Name}'.");
                }
                typeArguments[i] = typeArg;
            }

            try
            {
                return method.MakeGenericMethod(typeArguments);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException(
                    $"Generic type arguments for method '{baseName}' on service '{serviceType.Name}' are invalid: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取缓存的名称 → 方法候选表。
        /// </summary>
        private static Dictionary<string, List<MethodInfo>> GetMethodMap(Type serviceType)
            => _methodMaps.GetOrAdd(serviceType, type => BuildMethodMap(type, null));

#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Service types are resolved from DI/type registry in reflection-based server paths; method enumeration only reads public methods.")]
#endif
        private static Dictionary<string, List<MethodInfo>> BuildMethodMap(Type serviceType, Func<MethodInfo, bool>? methodFilter)
        {
            var map = new Dictionary<string, List<MethodInfo>>(StringComparer.Ordinal);
            var markedKeys = new HashSet<string>(StringComparer.Ordinal);
            var unmarked = new List<MethodInfo>();
            var seen = new HashSet<MethodInfo>();

            foreach (var type in GetTypesToScan(serviceType))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!seen.Add(method)) continue;

                    var attr = method.GetCustomAttribute<ServiceMethodAttribute>(true);
                    if (attr is { IsService: false }) continue;
                    if (methodFilter is not null && !methodFilter(method)) continue;

                    if (attr is { IsService: true })
                    {
                        var key = !string.IsNullOrEmpty(attr.MethodName) ? attr.MethodName! : method.Name;
                        AddCandidate(map, key, method);
                        markedKeys.Add(key);
                    }
                    else
                    {
                        unmarked.Add(method);
                    }
                }
            }

            foreach (var method in unmarked)
            {
                // 显式标记的 [ServiceMethod] 别名优先于同名未标记方法
                if (markedKeys.Contains(method.Name)) continue;
                AddCandidate(map, method.Name, method);
            }

            return map;
        }

        private static void AddCandidate(Dictionary<string, List<MethodInfo>> map, string key, MethodInfo method)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<MethodInfo>();
                map[key] = list;
            }
            list.Add(method);
        }

        private static List<MethodInfo> LookupCandidates(Dictionary<string, List<MethodInfo>> map, string baseName, bool ignoreCase)
        {
            if (map.TryGetValue(baseName, out var exact))
                return exact;

            if (!ignoreCase)
                return new List<MethodInfo>();

            var matched = new List<MethodInfo>();
            var seen = new HashSet<MethodInfo>();
            foreach (var kv in map)
            {
                if (!string.Equals(kv.Key, baseName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var method in kv.Value)
                {
                    if (seen.Add(method)) matched.Add(method);
                }
            }
            return matched;
        }

#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Interface enumeration is only used to inspect service interfaces resolved in reflection-based server paths.")]
#endif
        private static IEnumerable<Type> GetTypesToScan(Type serviceType)
        {
            yield return serviceType;
            foreach (var interfaceType in serviceType.GetInterfaces())
                yield return interfaceType;
        }

        private static ServiceMethodAttribute? GetServiceMethodAttribute(MethodInfo method)
        {
            var attr = method.GetCustomAttribute<ServiceMethodAttribute>(true);
            if (attr is not null) return attr;
            return method.IsGenericMethod
                ? method.GetGenericMethodDefinition().GetCustomAttribute<ServiceMethodAttribute>(true)
                : null;
        }

        private static string FormatMethodSignature(MethodInfo method)
        {
            var parameters = string.Join(", ", method.GetParameters().Select(p => $"{TypeResolverHelper.GetName(p.ParameterType)} {p.Name}"));
            return $"{method.Name}({parameters})";
        }
    }
}
