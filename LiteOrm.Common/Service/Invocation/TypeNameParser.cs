using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace LiteOrm.Service
{
    /// <summary>
    /// 共享的类型名称解析规则：泛型名称拆分、顶层逗号分割与基础类型白名单解析。
    /// 供 Remote 分发器、MCP 目录与调用内核共用。
    /// </summary>
    public static class TypeNameParser
    {
        private static readonly Dictionary<string, Type> BasicTypes = CreateBasicTypes();

        /// <summary>
        /// 解析可能带泛型参数的类型/方法名称，例如 <c>IEntityService&lt;User&gt;</c> → <c>("IEntityService", ["User"])</c>。
        /// 非泛型名称原样返回（去除首尾空白），类型参数为 null。
        /// </summary>
        /// <param name="name">类型或方法名称。</param>
        /// <returns>基名与类型参数名列表；非泛型时参数列表为 null。</returns>
        /// <exception cref="ArgumentException">泛型名称格式非法（缺少闭合尖括号、空基名或空参数）。</exception>
        public static (string BaseName, string[]? ArgumentNames) ParseGenericName(string? name)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) return (trimmed, null);

            var ltIndex = trimmed.IndexOf('<');
            if (ltIndex < 0) return (trimmed, null);
            if (!trimmed.EndsWith(">", StringComparison.Ordinal))
                throw new ArgumentException($"Invalid generic name '{name}'.");

            var baseName = trimmed.Substring(0, ltIndex).Trim();
            var argsText = trimmed.Substring(ltIndex + 1, trimmed.Length - ltIndex - 2).Trim();
            if (baseName.Length == 0 || argsText.Length == 0)
                throw new ArgumentException($"Invalid generic name '{name}'.");

            var args = SplitTopLevelCommas(argsText);
            foreach (var arg in args)
            {
                if (arg.Length == 0)
                    throw new ArgumentException($"Invalid generic name '{name}'.");
            }
            return (baseName, args.Length > 0 ? args : null);
        }

        /// <summary>
        /// 按顶层逗号分割字符串，忽略嵌套尖括号内部的逗号。
        /// 例如 <c>"Dictionary&lt;string,int&gt;,User"</c> 分割为 <c>["Dictionary&lt;string,int&gt;", "User"]</c>。
        /// </summary>
        /// <param name="text">待分割文本。</param>
        /// <returns>去除首尾空白后的片段数组。</returns>
        public static string[] SplitTopLevelCommas(string text)
        {
            var result = new List<string>();
            if (text is null) return Array.Empty<string>();

            int depth = 0;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    depth++;
                }
                else if (c == '>')
                {
                    if (--depth < 0)
                        throw new ArgumentException($"Invalid generic argument list '{text}'.");
                }
                else if (c == ',' && depth == 0)
                {
                    result.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            if (depth != 0)
                throw new ArgumentException($"Invalid generic argument list '{text}'.");
            result.Add(text.Substring(start).Trim());
            return result.ToArray();
        }

        /// <summary>
        /// 解析类型参数名称：优先使用注入的 <paramref name="resolver"/>；
        /// <paramref name="useGlobalType"/> 为 true 时允许 <see cref="Type.GetType(string)"/> 全局回退；
        /// 最后回退到安全的基础类型白名单（如 <c>String</c>、<c>Int32</c>）。
        /// </summary>
        /// <param name="name">类型名称。</param>
        /// <param name="resolver">可选的宿主类型解析器。</param>
        /// <param name="useGlobalType">是否允许全局类型查找回退。</param>
        /// <returns>解析到的类型；无法解析时返回 null。</returns>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Resolvers used here are host-provided and already preserve member metadata; result is only used for generic type argument construction in reflection-based server paths.")]
        [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "Resolvers used here are host-provided and already preserve member metadata; result is only used for generic type argument construction in reflection-based server paths.")]
        [UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "Global Type.GetType fallback is only used when the host explicitly enables UseGlobalType in reflection-based server paths.")]
#endif
        public static Type? ResolveTypeArgument(string name, ITypeNameResolver? resolver = null, bool useGlobalType = true)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var normalized = name.Trim();

            var type = resolver?.GetType(normalized);
            if (type is not null) return type;

            if (useGlobalType)
            {
                type = Type.GetType(normalized, throwOnError: false);
                if (type is not null) return type;
            }

            return ResolveBasicType(normalized);
        }

        /// <summary>
        /// 从基础类型白名单解析类型：支持 C# 别名（<c>int</c>/<c>string</c> 等）、
        /// CLR 基础类型全名与短名（<c>System.Int32</c>/<c>Int32</c>/<c>String</c> 等），不区分大小写。
        /// </summary>
        /// <param name="name">类型名称。</param>
        /// <returns>匹配的基础类型；不在白名单内时返回 null。</returns>
        public static Type? ResolveBasicType(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return BasicTypes.TryGetValue(name!.Trim(), out var type) ? type : null;
        }

        private static Dictionary<string, Type> CreateBasicTypes()
        {
            var map = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            var types = new (string? Alias, Type Type)[]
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
                ("object", typeof(object)),
                (null, typeof(DateTime)),
                (null, typeof(DateTimeOffset)),
                (null, typeof(TimeSpan)),
                (null, typeof(Guid)),
                (null, typeof(byte[])),
            };

            foreach (var (alias, type) in types)
            {
                if (alias is not null) map[alias] = type;
                if (type.FullName is not null) map[type.FullName] = type;
                map[type.Name] = type;
            }
            return map;
        }
    }
}
