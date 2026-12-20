using LiteOrm.Common;
using LiteOrm.Service;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// 远程服务调用分发器。接收 <see cref="RemoteInvocationRequest"/>，解析服务与方法，
    /// 从 DI 容器获取服务实例并调用，返回 <see cref="RemoteInvocationResponse"/>。
    /// </summary>
    public class RemoteServiceDispatcher
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ITypeNameResolver _resolver;
        private readonly ILogger<RemoteServiceDispatcher>? _logger;
        private readonly bool _includeErrorStackTrace;
        private readonly bool _useGlobalType;
        private readonly Func<Type, bool>? _serviceFilter;
        private readonly Func<MethodInfo, bool>? _methodFilter;

        /// <summary>
        /// 初始化 <see cref="RemoteServiceDispatcher"/> 类的新实例。
        /// </summary>
        public RemoteServiceDispatcher(
            IServiceProvider serviceProvider,
            ITypeNameResolver resolver,
            ILogger<RemoteServiceDispatcher>? logger = null,
            RemoteServerOptions? options = null)
        {
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            _logger = logger;
            _includeErrorStackTrace = options?.IncludeErrorStackTrace ?? false;
            _useGlobalType = options?.UseGlobalType ?? true;
            _serviceFilter = options?.ServiceFilter;
            _methodFilter = options?.MethodFilter;
        }

        /// <summary>
        /// 异步分发远程调用请求。
        /// <para>
        /// 若 <see cref="RemoteInvocationRequest.Method"/> 为 <c>null</c>（未经 <see cref="ParseRequest"/> 解析），
        /// 则通过 <see cref="RemoteInvocationRequest.ServiceName"/> 查找服务类型并按方法名解析 <see cref="MethodInfo"/>。
        /// </para>
        /// </summary>
        public async Task<RemoteInvocationResponse> InvokeAsync(RemoteInvocationRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));

            var response = new RemoteInvocationResponse
            {
                RequestID = request.RequestID
            };
            MethodInfo? method = null;
            try
            {
                // 1. 解析服务类型（支持泛型服务名，如 IEntityService<User>）
                var serviceType = ResolveServiceType(request.ServiceName);
                if (serviceType is null)
                {
                    response.Success = false;
                    response.Error = new RemoteErrorInfo
                    {
                        Type = nameof(ServiceException),
                        Message = $"Remote service '{request.ServiceName}' is not registered."
                    };
                    _logger?.LogWarning("[{RequestID}] Remote service '{ServiceName}' not found by resolver.", request.RequestID, request.ServiceName);
                    return response;
                }

                // 2. 从 DI 解析服务实例
                var serviceInstance = _serviceProvider.GetService(serviceType);
                if (serviceInstance is null)
                {
                    response.Success = false;
                    response.Error = new RemoteErrorInfo
                    {
                        Type = nameof(ServiceException),
                        Message = $"Service implementation for '{request.ServiceName}' ({serviceType.FullName}) is not registered in DI container."
                    };
                    _logger?.LogWarning("[{RequestID}] Service implementation for '{ServiceName}' ({ServiceType}) not resolved from DI.", request.RequestID, request.ServiceName, serviceType.FullName);
                    return response;
                }

                // 3. 匹配方法
                method = request.Method;
                if (method is null)
                {
                    response.Success = false;
                    response.Error = new RemoteErrorInfo
                    {
                        Type = nameof(ServiceException),
                        Message = $"Method '{request.Method?.Name}' with matching signature not found on service '{request.ServiceName}'."
                    };
                    _logger?.LogWarning("[{RequestID}] Method '{MethodName}' not found on service '{ServiceName}'.", request.RequestID, request.Method?.Name, request.ServiceName);
                    return response;
                }

                // 4. 执行服务权限校验（fail-closed：默认要求已注册 IUserContext 且已认证/角色命中）
                var userContext = _serviceProvider.GetService(typeof(IUserContext)) as IUserContext;
                ServiceAuthorization.Ensure(method, serviceType, userContext, request.ServiceName, requireContext: true);

                // 5. 绑定参数（CancellationToken 自动注入，可选参数使用默认值）
                var arguments = ArgumentBinder.BindFromObjects(method, request.Arguments, cancellationToken);

                // 6. 调用方法
                _logger?.LogDebug("[{RequestID}] Invoking {ServiceName}.{MethodName}", request.RequestID, request.ServiceName, method.Name);
                var result = method.Invoke(serviceInstance, arguments);

                // 7. 处理返回值
                await ProcessReturnValue(result, response, method).ConfigureAwait(false);

                // 8. 回写标记的参数（从 MethodInfo 推算回写索引）
                BuildWriteBackResponse(response, method, arguments);

                response.Success = true;
                _logger?.LogDebug("[{RequestID}] Invoked {ServiceName}.{MethodName} successfully.", request.RequestID, request.ServiceName, method.Name);
            }
            catch (TargetInvocationException tie)
            {
                var inner = tie.InnerException ?? tie;
                response.Success = false;
                response.Error = new RemoteErrorInfo
                {
                    Type = inner.GetType().FullName,
                    Message = inner.Message,
                    StackTrace = _includeErrorStackTrace ? inner.StackTrace : null
                };
                _logger?.LogError(inner, "[{RequestID}] Remote service '{ServiceName}.{MethodName}' threw an exception.", request.RequestID, request.ServiceName, method?.Name);
            }
            catch (Exception ex)
            {
                response.Success = false;
                response.Error = new RemoteErrorInfo
                {
                    Type = ex.GetType().FullName,
                    Message = ex.Message,
                    StackTrace = _includeErrorStackTrace ? ex.StackTrace : null
                };
                _logger?.LogError(ex, "[{RequestID}] Failed to dispatch remote call to '{ServiceName}.{MethodName}'.", request.RequestID, request.ServiceName, method?.Name);
            }
            return response;
        }

        /// <summary>
        /// 从 JSON 字符串解析 <see cref="RemoteInvocationRequest"/>。
        /// <para>
        /// 解析流程：
        /// 1. 读取 JSON，提取 <see cref="RemoteInvocationRequest.ServiceName"/>；
        /// 2. 通过 <see cref="ITypeNameResolver"/> 匹配服务类型；
        /// 3. 从 JSON 读取方法名，在服务类型上查找 <see cref="MethodInfo"/>；
        /// 4. 按 <see cref="MethodInfo"/> 参数类型反序列化 <see cref="RemoteInvocationRequest.Arguments"/>。
        /// </para>
        /// <para>
        /// 此方法不使用默认的 <see cref="JsonSerializer.Deserialize{T}(string, JsonSerializerOptions)"/>，
        /// 因为 <see cref="RemoteInvocationRequest.Method"/>（<see cref="MethodInfo"/>）需要服务类型上下文才能解析。
        /// </para>
        /// </summary>
        /// <param name="json">请求 JSON 字符串。</param>
        /// <param name="options">JSON 序列化选项。</param>
        /// <returns>已解析的 <see cref="RemoteInvocationRequest"/>，<see cref="RemoteInvocationRequest.Method"/> 已赋值。</returns>
        public RemoteInvocationRequest ParseRequest(string json, JsonSerializerOptions options)
        {
            if (string.IsNullOrEmpty(json)) throw new ArgumentNullException(nameof(json));

            using var doc = JsonDocument.Parse(json);
            var envelope = RemoteEnvelope.ReadRequest(doc.RootElement);

            // 1. 提取 ServiceName 与 RequestID
            var serviceName = envelope.ServiceName;
            var serviceType = ResolveServiceType(serviceName);
            if (serviceType is null)
                throw new ServiceException($"Remote service '{serviceName}' is not registered.");

            var requestId = envelope.RequestID;

            // 2. 提取方法名，查找 MethodInfo
            var methodName = envelope.Method;

            var method = FindMethod(serviceType, methodName);
            if (method is null)
                throw new ServiceException($"Method '{methodName}' with matching signature not found on service '{serviceName}'.");

            // 3. 按方法参数类型反序列化 Arguments
            object?[] arguments = Array.Empty<object?>();
            if (envelope.Arguments is { ValueKind: JsonValueKind.Array } argsProp)
            {
                var paramTypes = method.GetParameters()
                    .Where(p => p.ParameterType != typeof(CancellationToken))
                    .Select(p => p.ParameterType)
                    .ToArray();

                var argList = new List<object?>();
                int paramIndex = 0;
                foreach (var element in argsProp.EnumerateArray())
                {
                    Type? declaredType = paramIndex < paramTypes.Length ? paramTypes[paramIndex] : null;
                    argList.Add(RemoteInvocationRequestConverter.DeserializeTypedValue(element, declaredType, options, _resolver));
                    paramIndex++;
                }
                arguments = argList.ToArray();
            }

            return new RemoteInvocationRequest
            {
                ServiceName = serviceName,
                RequestID = requestId,
                Method = method,
                Arguments = arguments,
            };
        }

        /// <summary>
        /// 按方法名解析服务方法；无法解析时抛出 <see cref="ServiceException"/>。
        /// </summary>
        private MethodInfo? FindMethod(Type serviceType, string? methodName)
        {
            if (string.IsNullOrEmpty(methodName)) return null;
            try
            {
                return ServiceMethodResolver.Resolve(
                    serviceType,
                    methodName!,
                    name => TypeNameParser.ResolveTypeArgument(name, _resolver, _useGlobalType),
                    ignoreCase: false,
                    methodFilter: _methodFilter);
            }
            catch (Exception ex) when (ex is KeyNotFoundException || ex is ArgumentException || ex is AmbiguousMatchException || ex is NotSupportedException)
            {
                throw new ServiceException(ex.Message, ex);
            }
        }

        /// <summary>
        /// 解析服务类型。
        /// <para>
        /// 优先使用 <see cref="ITypeNameResolver"/> 直接按 <paramref name="serviceName"/> 解析；
        /// 失败且名称为泛型形式（如 <c>IEntityService&lt;User&gt;</c>）时，拆出基名与类型参数名，
        /// 解析开放泛型定义后调用 <see cref="Type.MakeGenericType"/> 构造封闭泛型类型。
        /// </para>
        /// </summary>
        private Type? ResolveServiceType(string? serviceName)
        {
            if (string.IsNullOrEmpty(serviceName)) return null;

            var serviceType = _resolver.GetType(serviceName);
            if (serviceType is not null)
                return IsServiceAllowed(serviceType) ? serviceType : null;

            // 泛型服务名（如 IEntityService<User>）→ 基名 IEntityService + 类型参数名 [User]
            if (serviceName!.IndexOf('<') <= 0 || !serviceName.EndsWith(">", StringComparison.Ordinal))
                return null;

            var (baseName, argNames) = TypeNameParser.ParseGenericName(serviceName);
            if (argNames is null || argNames.Length == 0)
                return null;

            // 开放泛型定义：优先 CLR 名（IEntityService`1），再回退基名（如服务端注册映射的键）
            var openGeneric = _resolver.GetType(baseName + "`" + argNames.Length)
                ?? _resolver.GetType(baseName);
            if (openGeneric is null || !openGeneric.IsGenericTypeDefinition)
                return null;

            var typeArgs = new Type[argNames.Length];
            for (int i = 0; i < argNames.Length; i++)
            {
                var argType = TypeNameParser.ResolveTypeArgument(argNames[i], _resolver, _useGlobalType);
                if (argType is null) return null;
                typeArgs[i] = argType;
            }

            try
            {
                var closedType = openGeneric.MakeGenericType(typeArgs);
                return IsServiceAllowed(closedType) ? closedType : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private bool IsServiceAllowed(Type serviceType)
        {
            if (_serviceFilter is null) return true;
            if (serviceType.IsGenericType && !serviceType.IsGenericTypeDefinition)
                serviceType = serviceType.GetGenericTypeDefinition();
            return _serviceFilter(serviceType);
        }

        /// <summary>
        /// 处理方法返回值。使用共享解包器处理同步/异步返回值，
        /// 当实际类型与声明返回类型不一致时，以 <see cref="TypeWrappedValue"/> 包装。
        /// </summary>
        private async Task ProcessReturnValue(object? result, RemoteInvocationResponse response, MethodInfo method)
        {
            var value = await ResultUnwrapper.UnwrapAsync(method, result).ConfigureAwait(false);
            if (value is null) return;

            var returnType = ResultUnwrapper.GetResultType(method.ReturnType);
            if (returnType is null || returnType == typeof(void)) return;

            returnType = Nullable.GetUnderlyingType(returnType) ?? returnType;

            if (value.GetType() == returnType ||
                RemoteInvocationRequestConverter.IsCollectionInterface(returnType) ||
                RemoteInvocationRequestConverter.IsPrimitiveLike(returnType) ||
                RemoteInvocationRequestConverter.IsListOrArray(returnType))
                response.Result = value;
            else
                response.Result = new TypeWrappedValue(value, _resolver);
        }

        /// <summary>
        /// 构建回写参数响应，使用共享 <see cref="OutArgumentWriter"/> 生成回写值，
        /// 键为参数在请求参数列表（不含 CancellationToken）中的索引。
        /// </summary>
        private void BuildWriteBackResponse(RemoteInvocationResponse response, MethodInfo method, object?[] arguments)
        {
            OutArgumentWriter.Collect(method, arguments, _serviceProvider, (wireIndex, _, value) =>
            {
                (response.OutArguments ??= new SortedList<int, object>())[wireIndex] = value;
            });
        }
    }
}
