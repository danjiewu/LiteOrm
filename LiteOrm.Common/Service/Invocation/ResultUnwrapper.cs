using System;
using System.Reflection;
using System.Threading.Tasks;

namespace LiteOrm.Service
{
    /// <summary>
    /// 共享的服务方法返回值解包器：统一异步返回值解包。
    /// 返回对象由调用方按 <see cref="GetResultType(Type)"/> 决定是否需要类型包装或序列化。
    /// </summary>
    public static class ResultUnwrapper
    {
        /// <summary>
        /// 解包服务方法返回值：等待 <see cref="Task"/>/<see cref="Task{TResult}"/>/
        /// <c>ValueTask</c>/<c>ValueTask&lt;T&gt;</c> 并返回最终结果值；同步方法原样返回。
        /// </summary>
        /// <param name="method">被调用的服务方法。</param>
        /// <param name="rawResult">通过反射调用方法得到的原始返回值。</param>
        /// <returns>解包后的结果值；无返回值时为 null。</returns>
#if NET8_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Awaiting Task/ValueTask results uses runtime reflection on framework task types and method return types provided by DI/reflection service registration.")]
#endif
        public static async Task<object?> UnwrapAsync(MethodInfo method, object? rawResult)
        {
            if (method is null) throw new ArgumentNullException(nameof(method));
            if (rawResult is null) return null;

            if (rawResult is Task task)
            {
                await task.ConfigureAwait(false);
                var returnType = method.ReturnType;
                if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
                    return returnType.GetProperty("Result")!.GetValue(task);
                return null;
            }

            var runtimeType = rawResult.GetType();

            // ValueTask（非泛型）：使用反射 AsTask 避免在 netstandard2.0 上直接引用 ValueTask
            if (string.Equals(runtimeType.FullName, "System.Threading.Tasks.ValueTask", StringComparison.Ordinal))
            {
                var asTaskMethod = runtimeType.GetMethod("AsTask", Type.EmptyTypes);
                if (asTaskMethod is not null)
                    await ((Task)asTaskMethod.Invoke(rawResult, null)!).ConfigureAwait(false);
                return null;
            }

            if (runtimeType.IsGenericType &&
                string.Equals(runtimeType.GetGenericTypeDefinition().FullName, "System.Threading.Tasks.ValueTask`1", StringComparison.Ordinal))
            {
                var asTaskMethod = runtimeType.GetMethod("AsTask", Type.EmptyTypes)
                    ?? throw new InvalidOperationException($"Cannot await return type '{runtimeType}' for method '{method.Name}'.");
                var genericTask = (Task)asTaskMethod.Invoke(rawResult, null)!;
                await genericTask.ConfigureAwait(false);
                return genericTask.GetType().GetProperty("Result")!.GetValue(genericTask);
            }

            return rawResult;
        }

        /// <summary>
        /// 获取方法返回值的最终结果类型：<c>Task&lt;T&gt;</c>/<c>ValueTask&lt;T&gt;</c> 返回 <c>T</c>，
        /// <c>Task</c>/<c>ValueTask</c>/<c>void</c> 返回 null，其余返回自身。
        /// </summary>
        /// <param name="returnType">方法声明的返回类型。</param>
        /// <returns>结果类型；无结果时为 null。</returns>
        public static Type? GetResultType(Type returnType)
        {
            if (returnType is null) throw new ArgumentNullException(nameof(returnType));
            if (returnType == typeof(void) || returnType == typeof(Task)) return null;

            if (returnType.IsGenericType)
            {
                var def = returnType.GetGenericTypeDefinition();
                if (def == typeof(Task<>)) return returnType.GetGenericArguments()[0];
                if (string.Equals(def.FullName, "System.Threading.Tasks.ValueTask`1", StringComparison.Ordinal))
                    return returnType.GetGenericArguments()[0];
            }

            if (string.Equals(returnType.FullName, "System.Threading.Tasks.ValueTask", StringComparison.Ordinal))
                return null;

            return returnType;
        }
    }
}
