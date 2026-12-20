using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace LiteOrm.Service
{
    /// <summary>
    /// 共享的 <see cref="ArgumentOutAttribute"/> 参数输出生成器：
    /// 遍历方法参数，解析处理器并生成回写值，通过回调交由 Remote 分发器或 MCP 网关按各自协议输出。
    /// </summary>
    public static class OutArgumentWriter
    {
        /// <summary>
        /// 收集所有标记了 <see cref="ArgumentOutAttribute"/> 的参数回写值。
        /// </summary>
        /// <param name="method">被调用的服务方法。</param>
        /// <param name="arguments">与方法参数列表一一对应的实参数组。</param>
        /// <param name="serviceProvider">用于解析回写处理器的服务提供者。</param>
        /// <param name="write">
        /// 回写回调：参数依次为参数在请求参数列表（不含 <see cref="CancellationToken"/>）中的索引、
        /// 参数信息与生成的回写值。
        /// </param>
#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Constructing List<T> for collection out arguments requires dynamic code; only used in reflection-based Remote/MCP server paths.")]
#endif
        public static void Collect(
            MethodInfo method,
            object?[] arguments,
            IServiceProvider serviceProvider,
            Action<int, ParameterInfo, object> write)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));
            if (arguments is null) throw new ArgumentNullException(nameof(arguments));
            if (write is null) throw new ArgumentNullException(nameof(write));

            var parameters = method.GetParameters();
            int wireIndex = 0;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.ParameterType == typeof(CancellationToken)) continue;

                var attribute = parameter.GetCustomAttribute<ArgumentOutAttribute>(true);
                if (attribute is null)
                {
                    wireIndex++;
                    continue;
                }

                if (i >= arguments.Length || arguments[i] is null)
                {
                    wireIndex++;
                    continue;
                }

                var handler = ArgumentOutHandlerResolver.Resolve(attribute, serviceProvider);
                if (handler is null)
                {
                    wireIndex++;
                    continue;
                }

                var argument = arguments[i]!;
                object? returnValue;
                if (attribute.Mode == ArgumentMode.Collection)
                {
                    if (argument is not IEnumerable collection)
                    {
                        wireIndex++;
                        continue;
                    }

                    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(handler.ReturnType))!;
                    foreach (var item in collection)
                    {
                        var itemValue = handler.GenerateReturnValue(item);
                        if (itemValue is not null)
                            list.Add(itemValue);
                    }
                    returnValue = list;
                }
                else
                {
                    returnValue = handler.GenerateReturnValue(argument);
                    if (returnValue is null)
                    {
                        wireIndex++;
                        continue;
                    }
                }

                write(wireIndex, parameter, returnValue);
                wireIndex++;
            }
        }
    }
}
