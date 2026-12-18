using LiteOrm.Common;
using LiteOrm.Mcp;
using System.Reflection;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// MCP 工具使用的实体/服务目录：负责程序集扫描、名称解析和服务方法枚举。
    /// </summary>
    internal sealed class LiteOrmMcpCatalog
    {
        private readonly LiteOrmMcpOptions _options;
        private readonly Lazy<IReadOnlyList<Type>> _entityTypes;
        private readonly Lazy<IReadOnlyList<Type>> _serviceTypes;
        private readonly Lazy<(Dictionary<Type, Type> BaseEntityTypes, Dictionary<Type, Type> ViewTypes)> _entityTypeMappings;

        public LiteOrmMcpCatalog(LiteOrmMcpOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _entityTypes = new Lazy<IReadOnlyList<Type>>(BuildEntityTypes, LazyThreadSafetyMode.ExecutionAndPublication);
            _serviceTypes = new Lazy<IReadOnlyList<Type>>(BuildServiceTypes, LazyThreadSafetyMode.ExecutionAndPublication);
            _entityTypeMappings = new Lazy<(Dictionary<Type, Type>, Dictionary<Type, Type>)>(BuildEntityTypeMappings, LazyThreadSafetyMode.ExecutionAndPublication);
        }

        /// <summary>
        /// 获取所有实体类型（带 <see cref="TableAttribute"/> 的类与 <c>EntityTypes</c> 显式类型，并经 <c>EntityFilter</c> 筛选）。
        /// </summary>
        public IReadOnlyList<Type> GetEntityTypes() => _entityTypes.Value;

        /// <summary>
        /// 获取所有服务接口（带 <see cref="ServiceAttribute"/> 且 <c>IsService = true</c> 的非泛型定义接口，并经 <c>ServiceFilter</c> 筛选）。
        /// </summary>
        public IReadOnlyList<Type> GetServiceTypes() => _serviceTypes.Value;

        /// <summary>
        /// 按名称解析实体类型：支持短名、全名、类型解析名，失败后回退 <see cref="TypeResolverHelper.FindType"/>。
        /// </summary>
        public Type ResolveEntity(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Entity name is required.");

            var normalized = name.Trim();
            var entity = FindEntity(normalized);
            if (entity is not null) return entity;

            var found = TypeResolverHelper.FindType(normalized);
            if (found is not null && !found.IsInterface && IsEntityAllowed(found) && TableInfoProvider.Instance.GetTableDefinition(found) is not null)
                return found;

            throw new KeyNotFoundException($"Entity '{name}' was not found. Use liteorm_list_entities to discover available entities.");
        }

        /// <summary>
        /// 按名称解析服务接口：支持目录中的非泛型服务，也支持 <c>IEntityViewService&lt;User&gt;</c> 形式的泛型服务名。
        /// </summary>
        public Type ResolveService(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Service name is required.");

            var normalized = name.Trim();
            var service = FindServiceInCatalog(normalized)
                ?? TryResolveGenericService(normalized)
                ?? TypeResolverHelper.FindType(normalized);

            if (service is null || !service.IsInterface || !IsServiceAllowed(service))
                throw new KeyNotFoundException($"Service '{name}' was not found. Use liteorm_list_services to discover available services.");

            return service;
        }

        /// <summary>
        /// 获取服务接口的服务方法（含别名解析、<see cref="ServiceMethodAttribute.IsService"/> 过滤与 <c>MethodFilter</c> 筛选）。
        /// 与远程服务分发器保持相同的查找规则。
        /// </summary>
        public IReadOnlyList<McpServiceMethod> GetServiceMethods(Type serviceType)
        {
            var methods = new List<McpServiceMethod>();
            var seen = new HashSet<MethodInfo>();

            foreach (var type in new[] { serviceType }.Concat(serviceType.GetInterfaces()))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!seen.Add(method)) continue;

                    var attr = method.GetCustomAttribute<ServiceMethodAttribute>(true);
                    if (attr is { IsService: false }) continue;
                    if (_options.MethodFilter is { } methodFilter && !methodFilter(method)) continue;

                    var wireName = !string.IsNullOrEmpty(attr?.MethodName) ? attr!.MethodName! : method.Name;
                    methods.Add(new McpServiceMethod(method, wireName));
                }
            }

            return methods
                .OrderBy(m => m.WireName, StringComparer.Ordinal)
                .ThenBy(m => m.Method.DeclaringType?.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// 获取类型对应的基础实体类型：若该类型是目录中某个实体的同表派生视图，则返回其基础实体类型；否则返回自身。
        /// </summary>
        public Type GetBaseEntityType(Type type)
        {
            var mappings = _entityTypeMappings.Value;
            return mappings.BaseEntityTypes.TryGetValue(type, out var baseType) ? baseType : type;
        }

        /// <summary>
        /// 获取类型对应的视图类型：若类型本身是视图则返回自身；若为基础实体且存在同表派生视图则返回对应视图；否则返回 null。
        /// </summary>
        public Type? GetViewType(Type type)
        {
            var mappings = _entityTypeMappings.Value;
            if (mappings.BaseEntityTypes.TryGetValue(type, out var baseType))
            {
                if (baseType != type) return type;
                return mappings.ViewTypes.TryGetValue(baseType, out var viewType) ? viewType : null;
            }

            string? tableName;
            try
            {
                tableName = TableInfoProvider.Instance.GetTableDefinition(type)?.Name;
            }
            catch
            {
                return null;
            }
            if (string.IsNullOrEmpty(tableName)) return null;

            return GetEntityTypes()
                .Where(t => t != type && type.IsAssignableFrom(t))
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(t =>
                {
                    try
                    {
                        return string.Equals(TableInfoProvider.Instance.GetTableDefinition(t)?.Name, tableName, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });
        }

        /// <summary>
        /// 解析查询使用的类型：优先返回对应的视图类型，没有视图时返回实体类型本身。
        /// </summary>
        public Type ResolveQueryType(Type type) => GetViewType(type) ?? type;

        /// <summary>
        /// 解析投影结果类型：支持目录实体短名/全名，以及通过类型解析器、全名、C# 基础类型别名或 <c>System.*</c> 简单名查找的具体类型；未指定时返回 <paramref name="defaultType"/>。
        /// </summary>
        public Type ResolveResultType(string? name, Type defaultType)
        {
            if (string.IsNullOrWhiteSpace(name)) return defaultType;
            var normalized = name.Trim();
            var entity = FindEntity(normalized);
            if (entity is not null) return entity;

            var resolved = TypeResolverHelper.FindType(normalized)
                ?? Type.GetType(normalized, throwOnError: false)
                ?? ResolveSimpleClrType(normalized);
            if (resolved is not null && !resolved.IsInterface && !resolved.IsAbstract && !resolved.IsGenericTypeDefinition)
                return resolved;

            throw new KeyNotFoundException($"Result type '{name}' was not found. Use a concrete entity or DTO type name, a C# basic type alias such as 'string'/'int', or a System.* type name.");
        }

        private static readonly Dictionary<string, Type> CSharpAliasTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["bool"] = typeof(bool),
            ["byte"] = typeof(byte),
            ["sbyte"] = typeof(sbyte),
            ["char"] = typeof(char),
            ["decimal"] = typeof(decimal),
            ["double"] = typeof(double),
            ["float"] = typeof(float),
            ["int"] = typeof(int),
            ["uint"] = typeof(uint),
            ["long"] = typeof(long),
            ["ulong"] = typeof(ulong),
            ["short"] = typeof(short),
            ["ushort"] = typeof(ushort),
            ["object"] = typeof(object),
            ["string"] = typeof(string),
        };

        /// <summary>
        /// 解析 C# 基础类型别名（如 <c>int</c>、<c>string</c>）或 <c>System.*</c> 简单名（如 <c>Int32</c>、<c>DateTime</c>）；无法解析时返回 null。
        /// </summary>
        internal static Type? ResolveSimpleClrType(string typeName)
        {
            if (CSharpAliasTypes.TryGetValue(typeName, out var aliasType)) return aliasType;
            if (typeName.IndexOf('.') < 0)
                return Type.GetType($"System.{char.ToUpperInvariant(typeName[0])}{typeName[1..]}", throwOnError: false);
            return null;
        }

        private Type? FindEntity(string normalized)
        {
            return GetEntityTypes().FirstOrDefault(t =>
                string.Equals(t.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.FullName, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(TypeResolverHelper.GetName(t), normalized, StringComparison.OrdinalIgnoreCase));
        }

        private Type? FindServiceInCatalog(string normalized)
        {
            return GetServiceTypes().FirstOrDefault(t =>
                string.Equals(t.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.FullName, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.GetCustomAttribute<ServiceAttribute>(true)?.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(TypeResolverHelper.GetName(t), normalized, StringComparison.OrdinalIgnoreCase));
        }

        private Type? TryResolveGenericService(string name)
        {
            var ltIndex = name.IndexOf('<');
            if (ltIndex <= 0 || !name.EndsWith(">", StringComparison.Ordinal))
                return null;

            var baseName = name.Substring(0, ltIndex).Trim();
            var argsPart = name.Substring(ltIndex + 1, name.Length - ltIndex - 2);
            var argNames = SplitTopLevelCommas(argsPart);
            if (argNames.Length == 0) return null;

            var openGeneric = FindOpenGenericInterface(baseName, argNames.Length);
            if (openGeneric is null)
                return null;

            var typeArgs = new Type[argNames.Length];
            for (int i = 0; i < argNames.Length; i++)
            {
                var argType = ResolveTypeArgument(argNames[i]);
                if (argType is null) return null;
                typeArgs[i] = argType;
            }

            try
            {
                return openGeneric.MakeGenericType(typeArgs);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private Type? FindOpenGenericInterface(string baseName, int arity)
        {
            var direct = TypeResolverHelper.FindType($"{baseName}`{arity}") ?? TypeResolverHelper.FindType(baseName);
            if (direct is { IsGenericTypeDefinition: true } && IsServiceAllowed(direct)) return direct;

            var assemblies = GetAssemblies().Concat(new[] { typeof(ServiceAttribute).Assembly }).Distinct();
            foreach (var type in ScanTypes(assemblies))
            {
                if (!type.IsInterface || !type.IsGenericTypeDefinition) continue;
                if (type.GetGenericArguments().Length != arity) continue;
                if (!IsServiceAllowed(type)) continue;
                var name = type.Name;
                var tick = name.IndexOf('`');
                if (tick > 0) name = name.Substring(0, tick);
                if (string.Equals(name, baseName, StringComparison.OrdinalIgnoreCase))
                    return type;
            }
            return null;
        }

        private Type? ResolveTypeArgument(string name)
        {
            var normalized = name.Trim();
            if (normalized.Length == 0) return null;

            var entity = FindEntity(normalized);
            if (entity is not null) return entity;

            var type = TypeResolverHelper.FindType(normalized);
            if (type is not null) return type;

            type = Type.GetType(normalized, throwOnError: false);
            if (type is not null) return type;

            if (normalized.IndexOf('.') < 0)
                return Type.GetType("System." + normalized, throwOnError: false);
            return null;
        }

        private static string[] SplitTopLevelCommas(string s)
        {
            var result = new List<string>();
            int depth = 0;
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '<') depth++;
                else if (c == '>') { if (depth > 0) depth--; }
                else if (c == ',' && depth == 0)
                {
                    result.Add(s.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            result.Add(s.Substring(start).Trim());
            return result.Where(x => x.Length > 0).ToArray();
        }

        private (Dictionary<Type, Type> BaseEntityTypes, Dictionary<Type, Type> ViewTypes) BuildEntityTypeMappings()
        {
            var entityTypes = GetEntityTypes();
            var entityTypeSet = new HashSet<Type>(entityTypes);
            var tableNames = new Dictionary<Type, string?>();
            foreach (var type in entityTypes)
            {
                string? tableName = null;
                try
                {
                    tableName = TableInfoProvider.Instance.GetTableDefinition(type)?.Name;
                }
                catch
                {
                    // 单个实体元数据异常不影响其他类型的映射
                }
                tableNames[type] = tableName;
            }

            var baseEntityTypes = new Dictionary<Type, Type>();
            foreach (var type in entityTypes)
            {
                var baseType = type;
                while (true)
                {
                    Type? parent = baseType.BaseType;
                    Type? matched = null;
                    while (parent is not null)
                    {
                        if (entityTypeSet.Contains(parent) &&
                            !string.IsNullOrEmpty(tableNames[type]) &&
                            string.Equals(tableNames[type], tableNames.GetValueOrDefault(parent), StringComparison.OrdinalIgnoreCase))
                        {
                            matched = parent;
                            break;
                        }
                        parent = parent.BaseType;
                    }
                    if (matched is null) break;
                    baseType = matched;
                }
                baseEntityTypes[type] = baseType;
            }

            var viewTypes = new Dictionary<Type, Type>();
            foreach (var baseType in entityTypes)
            {
                if (!baseEntityTypes.TryGetValue(baseType, out var mappedBase) || mappedBase != baseType) continue;
                var candidates = entityTypes
                    .Where(t => t != baseType && baseEntityTypes.TryGetValue(t, out var b) && b == baseType)
                    .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (candidates.Count == 0) continue;

                var preferred = candidates.FirstOrDefault(t => string.Equals(t.Name, baseType.Name + "View", StringComparison.OrdinalIgnoreCase))
                    ?? candidates[0];
                viewTypes[baseType] = preferred;
            }

            return (baseEntityTypes, viewTypes);
        }

        private IReadOnlyList<Type> BuildEntityTypes()
        {
            var result = new List<Type>();
            var seen = new HashSet<Type>();

            if (_options.EntityTypes is not null)
            {
                foreach (var type in _options.EntityTypes)
                {
                    if (type is not null && IsEntityAllowed(type) && seen.Add(type)) result.Add(type);
                }
            }

            foreach (var type in ScanTypes(GetAssemblies()))
            {
                if (type.IsClass && !type.IsGenericTypeDefinition &&
                    type.GetCustomAttribute<TableAttribute>(true) is not null &&
                    IsEntityAllowed(type) &&
                    seen.Add(type))
                {
                    result.Add(type);
                }
            }

            return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private IReadOnlyList<Type> BuildServiceTypes()
        {
            var result = new List<Type>();
            var seen = new HashSet<Type>();

            foreach (var type in ScanTypes(GetAssemblies()))
            {
                if (!type.IsInterface || type.IsGenericTypeDefinition) continue;

                var attr = type.GetCustomAttribute<ServiceAttribute>(true);
                if (attr is null || !attr.IsService) continue;
                if (!IsServiceAllowed(type)) continue;

                if (seen.Add(type)) result.Add(type);
            }

            return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private bool IsEntityAllowed(Type type)
        {
            return _options.EntityFilter?.Invoke(type) ?? true;
        }

        private bool IsServiceAllowed(Type type)
        {
            if (_options.ServiceFilter is null) return true;
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
                type = type.GetGenericTypeDefinition();
            return _options.ServiceFilter(type);
        }

        private IEnumerable<Assembly> GetAssemblies()
        {
            return _options.Assemblies ?? AssemblyAnalyzer.GetAllReferencedAssemblies().ToArray();
        }

        private static IEnumerable<Type> ScanTypes(IEnumerable<Assembly> assemblies)
        {
            foreach (var assembly in assemblies)
            {
                if (assembly is null) continue;

                Type?[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }
                catch
                {
                    continue;
                }

                foreach (var type in types)
                {
                    if (type is not null) yield return type;
                }
            }
        }
    }

    /// <summary>
    /// 服务方法及其远程/代理调用名。
    /// </summary>
    internal sealed record McpServiceMethod(MethodInfo Method, string WireName);
}
