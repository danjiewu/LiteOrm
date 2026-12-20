using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace LiteOrm.Common
{
    /// <summary>
    /// 每宿主独立的类型名称解析上下文，实现 <see cref="ITypeNameResolver"/>。
    /// <para>
    /// 自定义名称 ↔ 类型注册仅保存在当前实例中，避免多个宿主/并行测试通过
    /// <see cref="TypeResolverHelper"/> 的进程级静态注册互相污染；未命中时回退到
    /// 注入的解析器（默认 <see cref="DefaultTypeResolver.Instance"/>），保留反射扫描兼容性。
    /// </para>
    /// </summary>
    public sealed class TypeRegistry : ITypeNameResolver
    {
        private readonly ConcurrentDictionary<string, Type> _nameToType = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<Type, string> _typeToName = new();
        private readonly ConcurrentDictionary<string, Type?> _cache = new(StringComparer.Ordinal);
        private ITypeNameResolver? _fallback;

        /// <summary>
        /// 初始化 <see cref="TypeRegistry"/> 类的新实例。
        /// </summary>
        /// <param name="fallback">未命中本地注册时使用的回退解析器；为 null 时使用 <see cref="DefaultTypeResolver.Instance"/>。</param>
        public TypeRegistry(ITypeNameResolver? fallback = null)
        {
            _fallback = fallback ?? DefaultTypeResolver.Instance;
        }

        /// <summary>
        /// 未命中本地注册时使用的回退解析器。可延迟设置为宿主配置的自定义解析器。
        /// </summary>
        public ITypeNameResolver? Fallback
        {
            get => Volatile.Read(ref _fallback);
            set => Volatile.Write(ref _fallback, value);
        }

        /// <summary>
        /// 在当前上下文中注册自定义的类型名称双向映射。
        /// </summary>
        /// <param name="name">自定义名称。</param>
        /// <param name="type">对应的类型。</param>
        public void Register(string name, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type type)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            if (type is null) throw new ArgumentNullException(nameof(type));

            name = TypeResolverHelper.NormalizeName(name);
            _typeToName[type] = name;
            _nameToType[name] = type;
            _cache.Clear();
        }

        /// <summary>
        /// 移除当前上下文中的自定义映射。
        /// </summary>
        /// <param name="name">已注册的名称。</param>
        /// <returns>是否成功移除。</returns>
        public bool Unregister(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var normalized = TypeResolverHelper.NormalizeName(name);
            var removed = _nameToType.TryRemove(normalized, out var type);
            if (removed && type is not null)
                _typeToName.TryRemove(type, out _);
            _cache.Clear();
            return removed;
        }

        /// <summary>
        /// 清除当前上下文中的所有自定义注册与缓存。
        /// </summary>
        public void Clear()
        {
            _nameToType.Clear();
            _typeToName.Clear();
            _cache.Clear();
        }

        /// <inheritdoc />
        public string GetName(Type type)
        {
            if (type is null) throw new ArgumentNullException(nameof(type));
            if (_typeToName.TryGetValue(type, out var customName)) return customName;
            return _fallback?.GetName(type) ?? TypeResolverHelper.GetName(type);
        }

        /// <inheritdoc />
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "Types in _nameToType are registered via Register with DynamicallyAccessedMembers(All); fallback resolvers preserve their own annotations on the reflection-based server path.")]
        [UnconditionalSuppressMessage("Trimming", "IL2068", Justification = "See IL2073 suppression: annotation is carried through Register; dictionary retrieval loses it statically.")]
#endif
        [return: DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
        public Type? GetType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return _cache.GetOrAdd(name, ResolveCore);
        }

#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "Types in _nameToType are registered via Register with DynamicallyAccessedMembers(All); fallback resolvers preserve their own annotations on the reflection-based server path.")]
        [UnconditionalSuppressMessage("Trimming", "IL2068", Justification = "See IL2073 suppression: annotation is carried through Register; dictionary retrieval loses it statically.")]
#endif
        [return: DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
        private Type? ResolveCore(string name)
        {
            var normalized = TypeResolverHelper.NormalizeName(name);
            if (_nameToType.TryGetValue(normalized, out var exact)) return exact;

            foreach (var kv in _nameToType)
            {
                if (string.Equals(kv.Key, normalized, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }

            var fallback = Fallback;
            if (fallback is null) return null;
            var resolved = fallback.GetType(normalized);
            if (resolved is not null) return resolved;
            return string.Equals(normalized, name, StringComparison.Ordinal) ? null : fallback.GetType(name);
        }
    }
}
