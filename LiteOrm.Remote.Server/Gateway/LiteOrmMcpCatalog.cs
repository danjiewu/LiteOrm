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
        private readonly Lazy<Dictionary<string, Type>> _entityNames;
        private readonly Lazy<Dictionary<string, Type>> _serviceNames;
        private readonly Lazy<IReadOnlyList<Type>> _genericServiceTypes;
        private readonly Lazy<(Dictionary<Type, Type> BaseEntityTypes, Dictionary<Type, Type> ViewTypes)> _entityTypeMappings;

        public LiteOrmMcpCatalog(LiteOrmMcpOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _entityTypes = new Lazy<IReadOnlyList<Type>>(BuildEntityTypes, LazyThreadSafetyMode.ExecutionAndPublication);
            _serviceTypes = new Lazy<IReadOnlyList<Type>>(BuildServiceTypes, LazyThreadSafetyMode.ExecutionAndPublication);
            _entityNames = new Lazy<Dictionary<string, Type>>(BuildEntityNames, LazyThreadSafetyMode.ExecutionAndPublication);
            _serviceNames = new Lazy<Dictionary<string, Type>>(BuildServiceNames, LazyThreadSafetyMode.ExecutionAndPublication);
            _genericServiceTypes = new Lazy<IReadOnlyList<Type>>(BuildGenericServiceTypes, LazyThreadSafetyMode.ExecutionAndPublication);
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
        /// 按名称解析实体类型：支持目录内短名、全名、类型解析名；仅当 <see cref="LiteOrmMcpOptions.UseGlobalType"/> 为 <c>true</c> 时回退 <see cref="TypeResolverHelper.FindType"/>，且仍受 <c>EntityFilter</c> 与表元数据约束。
        /// </summary>
        public Type ResolveEntity(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Entity name is required.");

            var normalized = name.Trim();
            var entity = FindEntity(normalized);
            if (entity is not null) return entity;

            if (_options.UseGlobalType)
            {
                var found = TypeResolverHelper.FindType(normalized);
                if (found is not null && !found.IsInterface && IsEntityAllowed(found) && TableInfoProvider.Instance.GetTableDefinition(found) is not null)
                    return found;
            }

            throw new KeyNotFoundException($"Entity '{name}' was not found. Use liteorm_list_entities to discover available entities.");
        }

        /// <summary>
        /// 按名称解析服务接口：支持目录中的非泛型服务与 <c>IEntityViewService&lt;User&gt;</c> 形式的泛型服务名；仅当 <see cref="LiteOrmMcpOptions.UseGlobalType"/> 为 <c>true</c> 时回退 <see cref="TypeResolverHelper.FindType"/>，且仍受 <c>ServiceFilter</c> 约束。
        /// </summary>
        public Type ResolveService(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Service name is required.");

            var normalized = name.Trim();
            var service = FindServiceInCatalog(normalized) ?? TryResolveGenericService(normalized);
            if (service is null && _options.UseGlobalType)
                service = TypeResolverHelper.FindType(normalized);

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
        /// 获取类型对应的基础实体类型：若该类型名称以 <c>View</c> 结尾且存在同名基础实体，则返回其基础实体类型；否则返回自身。
        /// </summary>
        public Type GetBaseEntityType(Type type)
            => _entityTypeMappings.Value.BaseEntityTypes.TryGetValue(type, out var baseType) ? baseType : type;

        /// <summary>
        /// 获取类型对应的视图类型：若类型本身是视图则返回自身；若为基础实体且存在名称带 <c>View</c> 后缀的视图则返回对应视图；否则返回 null。
        /// </summary>
        public Type? GetViewType(Type type)
        {
            var mappings = _entityTypeMappings.Value;
            if (mappings.BaseEntityTypes.ContainsKey(type)) return type;
            return mappings.ViewTypes.TryGetValue(type, out var viewType) ? viewType : null;
        }

        /// <summary>
        /// 解析查询使用的类型：优先返回对应的视图类型，没有视图时返回实体类型本身。
        /// </summary>
        public Type ResolveQueryType(Type type) => GetViewType(type) ?? type;

        /// <summary>
        /// 解析动态查询的基础标量结果类型：支持基础类型白名单内的 C# 别名、简单名或 CLR 全名（大小写不敏感）；
        /// 不是基础类型时返回 null，由调用方回退字典模式。
        /// </summary>
        internal static Type? ResolveScalarResultType(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return ScalarResultTypes.TryGetValue(name.Trim(), out var scalarType) ? scalarType : null;
        }

        private static readonly Dictionary<string, Type> ScalarResultTypes = CreateScalarResultTypes();

        private static Dictionary<string, Type> CreateScalarResultTypes()
        {
            var map = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (var (alias, type) in new (string? Alias, Type Type)[]
            {
                ("bool", typeof(bool)),
                ("byte", typeof(byte)),
                ("sbyte", typeof(sbyte)),
                ("char", typeof(char)),
                ("short", typeof(short)),
                ("ushort", typeof(ushort)),
                ("int", typeof(int)),
                ("uint", typeof(uint)),
                ("long", typeof(long)),
                ("ulong", typeof(ulong)),
                ("float", typeof(float)),
                ("double", typeof(double)),
                ("decimal", typeof(decimal)),
                ("string", typeof(string)),
                (null, typeof(DateTime)),
                (null, typeof(DateTimeOffset)),
                (null, typeof(TimeSpan)),
                (null, typeof(Guid)),
                (null, typeof(byte[])),
            })
            {
                if (alias is not null) map[alias] = type;
                if (type.FullName is not null) map[type.FullName] = type;
                map[type.Name] = type;
            }
            return map;
        }

        /// <summary>
        /// 解析 C# 基础类型别名（如 <c>int</c>、<c>string</c>）或 <c>System.*</c> 简单名（如 <c>Int32</c>、<c>DateTime</c>）；无法解析时返回 null。
        /// 供服务方法泛型参数解析使用，非结果类型白名单。
        /// </summary>
        internal static Type? ResolveSimpleClrType(string typeName)
        {
            if (ResolveScalarResultType(typeName) is { } scalarType) return scalarType;
            if (typeName.IndexOf('.') < 0)
                return Type.GetType($"System.{char.ToUpperInvariant(typeName[0])}{typeName[1..]}", throwOnError: false);
            return null;
        }

        private Type? FindEntity(string normalized)
        {
            return _entityNames.Value.TryGetValue(normalized, out var type) ? type : null;
        }

        private Type? FindServiceInCatalog(string normalized)
        {
            return _serviceNames.Value.TryGetValue(normalized, out var type) ? type : null;
        }

        private Dictionary<string, Type> BuildEntityNames()
        {
            var names = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in GetEntityTypes())
            {
                names.TryAdd(type.Name, type);
                if (type.FullName is not null) names.TryAdd(type.FullName, type);
                names.TryAdd(TypeResolverHelper.GetName(type), type);
            }
            return names;
        }

        private Dictionary<string, Type> BuildServiceNames()
        {
            var names = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in GetServiceTypes())
            {
                names.TryAdd(type.Name, type);
                if (type.FullName is not null) names.TryAdd(type.FullName, type);
                var alias = type.GetCustomAttribute<ServiceAttribute>(true)?.Name;
                if (!string.IsNullOrEmpty(alias)) names.TryAdd(alias!, type);
                names.TryAdd(TypeResolverHelper.GetName(type), type);
            }
            return names;
        }

        private IReadOnlyList<Type> BuildGenericServiceTypes()
        {
            var assemblies = GetAssemblies().Concat(new[] { typeof(ServiceAttribute).Assembly }).Distinct();
            var result = new List<Type>();
            foreach (var type in ScanTypes(assemblies))
            {
                if (!type.IsInterface || !type.IsGenericTypeDefinition) continue;
                if (!IsServiceAllowed(type)) continue;
                result.Add(type);
            }
            return result;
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
            if (_options.UseGlobalType)
            {
                var direct = TypeResolverHelper.FindType($"{baseName}`{arity}") ?? TypeResolverHelper.FindType(baseName);
                if (direct is { IsGenericTypeDefinition: true } && IsServiceAllowed(direct)) return direct;
            }

            foreach (var type in _genericServiceTypes.Value)
            {
                if (type.GetGenericArguments().Length != arity) continue;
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

            if (_options.UseGlobalType)
            {
                var type = TypeResolverHelper.FindType(normalized)
                    ?? Type.GetType(normalized, throwOnError: false);
                if (type is not null) return type;
            }

            return ResolveSimpleClrType(normalized);
        }

        /// <summary>
        /// 解析服务方法泛型参数类型：优先目录实体，其次基础类型白名单；仅在 <see cref="LiteOrmMcpOptions.UseGlobalType"/> 开启时允许全局类型回退。
        /// </summary>
        internal Type? ResolveGenericMethodArgument(string name)
            => ResolveTypeArgument(name);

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
            var entityByName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (var type in entityTypes)
                entityByName.TryAdd(type.Name, type);

            var baseEntityTypes = new Dictionary<Type, Type>();
            var viewTypes = new Dictionary<Type, Type>();
            foreach (var type in entityTypes)
            {
                if (!type.Name.EndsWith("View", StringComparison.OrdinalIgnoreCase)) continue;
                var baseName = type.Name[..^4];
                if (baseName.Length > 0 && entityByName.TryGetValue(baseName, out var baseType) && baseType != type)
                {
                    baseEntityTypes[type] = baseType;
                    viewTypes[baseType] = type;
                }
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
