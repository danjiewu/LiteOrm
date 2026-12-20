using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;

namespace LiteOrm.Service
{
    /// <summary>
    /// 共享的服务方法参数绑定器：按方法签名装配参数，统一 <see cref="CancellationToken"/> 注入、
    /// 可选参数默认值、位置/命名参数绑定与类型错误提示。
    /// </summary>
    public static class ArgumentBinder
    {
        /// <summary>
        /// 将已反序列化的对象参数数组绑定到方法签名（Remote 分发路径）。
        /// <see cref="CancellationToken"/> 参数自动注入 <paramref name="cancellationToken"/>；
        /// 缺失的非可选参数抛出 <see cref="ArgumentException"/>；缺失的可选参数使用默认值。
        /// </summary>
        /// <param name="method">目标服务方法。</param>
        /// <param name="arguments">按位置传入的非 CancellationToken 参数值。</param>
        /// <param name="cancellationToken">注入到 CancellationToken 参数的取消令牌。</param>
        /// <returns>与方法参数列表一一对应的实参数组。</returns>
        public static object?[] BindFromObjects(MethodInfo method, object?[]? arguments, CancellationToken cancellationToken = default)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));

            var parameters = method.GetParameters();
            var result = new object?[parameters.Length];
            arguments ??= Array.Empty<object?>();

            int argIndex = 0;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.ParameterType == typeof(CancellationToken))
                {
                    result[i] = cancellationToken;
                    continue;
                }

                if (argIndex < arguments.Length)
                {
                    result[i] = arguments[argIndex++];
                }
                else if (parameter.HasDefaultValue)
                {
                    result[i] = parameter.DefaultValue;
                }
                else
                {
                    throw new ArgumentException(
                        $"Missing required argument '{parameter.Name}' for service method '{method.Name}'.");
                }
            }

            return result;
        }

        /// <summary>
        /// 将 JSON 参数（对象按键名或数组按位置）绑定到方法签名（MCP 网关路径）。
        /// <see cref="CancellationToken"/> 参数由服务端注入；JSON 中显式提供 CancellationToken 键会报错。
        /// </summary>
        /// <param name="method">目标服务方法。</param>
        /// <param name="argumentsElement">JSON 参数对象/数组；为 null 时全部使用默认值或报缺失。</param>
        /// <param name="jsonOptions">反序列化参数值使用的 JSON 选项。</param>
        /// <param name="cancellationToken">注入到 CancellationToken 参数的取消令牌。</param>
        /// <returns>与方法参数列表一一对应的实参数组。</returns>
        public static object?[] BindFromJson(
            MethodInfo method,
            JsonElement? argumentsElement,
            JsonSerializerOptions jsonOptions,
            CancellationToken cancellationToken = default)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));
            jsonOptions ??= new JsonSerializerOptions();

            var parameters = method.GetParameters();
            var result = new object?[parameters.Length];
            var nonCancellationParameters = new List<ParameterInfo>();
            foreach (var parameter in parameters)
            {
                if (parameter.ParameterType == typeof(CancellationToken))
                    result[parameter.Position] = cancellationToken;
                else
                    nonCancellationParameters.Add(parameter);
            }

            if (argumentsElement is null || argumentsElement.Value.ValueKind == JsonValueKind.Null)
            {
                foreach (var parameter in nonCancellationParameters)
                {
                    if (parameter.HasDefaultValue)
                        result[parameter.Position] = parameter.DefaultValue;
                    else
                        throw new ArgumentException($"Missing required argument '{parameter.Name}' for service method '{method.Name}'.");
                }
                return result;
            }

            var root = argumentsElement.Value;
            if (root.ValueKind == JsonValueKind.Object)
            {
                var matched = new HashSet<ParameterInfo>();
                foreach (var property in root.EnumerateObject())
                {
                    if (parameters.Any(p => p.ParameterType == typeof(CancellationToken) && string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException($"CancellationToken parameter '{property.Name}' is injected by the server and must be omitted.");

                    var parameter = FindParameter(nonCancellationParameters, property.Name);
                    if (parameter is null)
                    {
                        throw new ArgumentException(
                            $"Unknown argument '{property.Name}' for service method '{method.Name}'. Available parameters: {FormatParameterNames(nonCancellationParameters)}.");
                    }
                    if (!matched.Add(parameter))
                        throw new ArgumentException($"Argument '{parameter.Name}' was specified more than once.");

                    result[parameter.Position] = DeserializeArgument(property.Value, parameter, method.Name, jsonOptions);
                }

                foreach (var parameter in nonCancellationParameters)
                {
                    if (matched.Contains(parameter)) continue;
                    if (parameter.HasDefaultValue)
                        result[parameter.Position] = parameter.DefaultValue;
                    else
                        throw new ArgumentException($"Missing required argument '{parameter.Name}' for service method '{method.Name}'.");
                }
                return result;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                var items = root.EnumerateArray().ToList();
                if (items.Count > nonCancellationParameters.Count)
                {
                    throw new ArgumentException(
                        $"Too many arguments for service method '{method.Name}': expected at most {nonCancellationParameters.Count}, got {items.Count}.");
                }
                for (int i = 0; i < nonCancellationParameters.Count; i++)
                {
                    var parameter = nonCancellationParameters[i];
                    if (i < items.Count)
                        result[parameter.Position] = DeserializeArgument(items[i], parameter, method.Name, jsonOptions);
                    else if (parameter.HasDefaultValue)
                        result[parameter.Position] = parameter.DefaultValue;
                    else
                        throw new ArgumentException($"Missing required argument '{parameter.Name}' for service method '{method.Name}'.");
                }
                return result;
            }

            throw new ArgumentException("Service arguments must be a JSON object keyed by parameter name or a JSON array in parameter order.");
        }

        private static object? DeserializeArgument(JsonElement value, ParameterInfo parameter, string methodName, JsonSerializerOptions jsonOptions)
        {
            var parameterType = parameter.ParameterType;
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                    throw new ArgumentException($"Argument '{parameter.Name}' for service method '{methodName}' cannot be null.");
                return null;
            }

            try
            {
                return DeserializeJson(value, parameterType, jsonOptions);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException(
                    $"Invalid value for argument '{parameter.Name}' of service method '{methodName}': {ex.Message}", ex);
            }
        }

#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Shared invocation binder is used by reflection-based Remote/MCP server paths; AOT clients use source-generated JSON contracts instead.")]
        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Shared invocation binder is used by reflection-based Remote/MCP server paths; AOT clients use source-generated JSON contracts instead.")]
#endif
        private static object? DeserializeJson(JsonElement value, Type parameterType, JsonSerializerOptions jsonOptions)
            => JsonSerializer.Deserialize(value.GetRawText(), parameterType, jsonOptions);

        private static ParameterInfo? FindParameter(List<ParameterInfo> parameters, string name)
        {
            foreach (var parameter in parameters)
            {
                if (string.Equals(parameter.Name, name, StringComparison.Ordinal))
                    return parameter;
            }

            ParameterInfo? match = null;
            foreach (var parameter in parameters)
            {
                if (string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (match is not null) return null;
                    match = parameter;
                }
            }
            return match;
        }

        private static string FormatParameterNames(IEnumerable<ParameterInfo> parameters)
        {
            var names = new List<string>();
            foreach (var parameter in parameters)
            {
                if (!string.IsNullOrEmpty(parameter.Name)) names.Add(parameter.Name!);
            }
            return names.Count > 0 ? string.Join(", ", names) : "(none)";
        }
    }
}
