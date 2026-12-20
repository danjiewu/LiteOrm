using LiteOrm.Common;
using LiteOrm.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// 服务端注册选项。
    /// </summary>
    public class RemoteServerOptions
    {
        /// <summary>
        /// 远程调用 HTTP 端点路径。默认为 <c>api/remote/invoke</c>，需与客户端 <see cref="HttpRemoteServiceTransport"/> 的 requestUri 一致。
        /// </summary>
        public string InvokePath { get; set; } = "api/remote/invoke";

        /// <summary>
        /// 登录（签发身份票据）的 HTTP 端点路径。默认为 <c>api/remote/signin</c>，
        /// 需与客户端 <see cref="StaticCredentialsResolver"/> 的 signInUri 一致。
        /// </summary>
        public string SignInPath { get; set; } = "api/remote/signin";

        /// <summary>
        /// JSON 序列化选项。默认使用 UnsafeRelaxedJsonEscaping + 大小写不敏感。
        /// </summary>
        public JsonSerializerOptions JsonSerializerOptions { get; set; } = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>
        /// 获取或设置类型名称解析器实例。默认为 <see cref="DefaultTypeResolver"/>（全程序集短名扫描）。
        /// 可替换为指定命名空间列表的 <see cref="DefaultTypeResolver"/> 或自定义 <see cref="ITypeNameResolver"/> 实现。
        /// 若需要依赖其他 DI 服务构造解析器，可使用 <see cref="TypeNameResolverFactory"/>。
        /// </summary>
        public ITypeNameResolver ServiceTypeResolver { get; set; } = DefaultTypeResolver.Instance;

        /// <summary>
        /// 获取或设置自定义类型名称解析器的工厂函数。
        /// 工厂接收 <see cref="IServiceProvider"/>，返回 <see cref="ITypeNameResolver"/> 实例，
        /// 可用于在解析器中注入其他 DI 服务。
        /// 优先级高于 <see cref="ServiceTypeResolver"/>：若同时设置，工厂优先生效。
        /// </summary>
        public Func<IServiceProvider, ITypeNameResolver>? TypeNameResolverFactory { get; set; }

        /// <summary>
        /// 是否自动扫描带 <see cref="ServiceAttribute"/> 特性的接口，通过 <see cref="TypeResolverHelper.Register"/>
        /// 注册到全局名称映射。默认为 true。
        /// <para>
        /// 设置为 true 时，框架会扫描 <see cref="Assemblies"/>（未设置则扫描所有引用程序集）中标记了
        /// <see cref="ServiceAttribute"/>（且 <c>IsService == true</c>）的接口，调用 <see cref="TypeResolverHelper.Register"/>
        /// 注册名称映射。注册后 <see cref="DefaultTypeResolver"/> 可通过自定义注册名优先匹配服务类型。
        /// </para>
        /// <para>
        /// 若 <see cref="ServiceAttribute.Name"/> 非空，使用该名称注册；否则使用 <see cref="TypeResolverHelper.GetName"/> 生成的短名。
        /// </para>
        /// </summary>
        public bool AutoRegisterEntityServices { get; set; } = true;

        /// <summary>
        /// 要扫描的程序集列表（用于 <see cref="AutoRegisterEntityServices"/> 扫描 <see cref="ServiceAttribute"/> 接口）。
        /// 未设置时扫描所有引用的程序集。
        /// </summary>
        public Assembly[]? Assemblies { get; set; }

        /// <summary>
        /// 可选鉴权配置：配置 <see cref="RemoteAuthenticationOptions.ValidateApiKey"/> 或
        /// <see cref="RemoteAuthenticationOptions.ValidateCredentials"/> 即启用 API Key / 用户名密码鉴权，
        /// 配合 <c>app.UseRemoteAuthentication()</c> 使用。
        /// </summary>
        public RemoteAuthenticationOptions Authentication { get; set; } = new();

        /// <summary>
        /// 是否在日志中记录服务端接收到的请求 JSON 与返回的响应 JSON 报文。默认为 false。
        /// <para>
        /// 设置为 true 时，<see cref="LiteOrmRemoteServerExtensions.MapRemoteInvokeEndpoint"/>
        /// 在解析请求后与输出响应前，会以 Debug 级别记录请求 JSON 与响应 JSON
        /// （需关闭相应日志提供程序的低级别过滤以观察到输出）。
        /// </para>
        /// </summary>
        public bool LogJsonPayloads { get; set; }

        /// <summary>
        /// 远程调用失败时是否在 <see cref="RemoteErrorInfo.StackTrace"/> 中返回服务端异常堆栈。
        /// 默认为 false，避免向客户端泄漏服务端实现细节；排障时可临时设为 true。
        /// </summary>
        public bool IncludeErrorStackTrace { get; set; }

        /// <summary>
        /// 服务接口筛选委托：返回 <c>true</c> 的服务类型才允许通过远程调用解析；服务类型为泛型时可接收泛型类型定义。
        /// 为 <c>null</c> 时不筛选（兼容现状，安全边界由宿主鉴权与类型解析器控制）。
        /// </summary>
        public Func<Type, bool>? ServiceFilter { get; set; }

        /// <summary>
        /// 服务方法筛选委托：返回 <c>true</c> 的方法才允许被远程调用。为 <c>null</c> 时不筛选。
        /// 在 <see cref="ServiceMethodAttribute.IsService"/> 排除规则之后应用。
        /// </summary>
        public Func<MethodInfo, bool>? MethodFilter { get; set; }

        /// <summary>
        /// 是否允许类型名称解析在解析器未命中时回退到 <see cref="Type.GetType(string)"/> 等全局类型查找。
        /// 默认为 <c>true</c>（兼容现状）；推荐设为 <c>false</c> 以仅允许解析器中显式注册的类型与安全基础类型白名单。
        /// </summary>
        public bool UseGlobalType { get; set; } = true;

        /// <summary>
        /// 校验服务端选项：端点路径必填、序列化与解析器非空，并校验鉴权选项。
        /// </summary>
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(InvokePath))
                throw new ArgumentException("InvokePath is required.", nameof(InvokePath));
            if (string.IsNullOrWhiteSpace(SignInPath))
                throw new ArgumentException("SignInPath is required.", nameof(SignInPath));
            if (JsonSerializerOptions is null)
                throw new ArgumentNullException(nameof(JsonSerializerOptions));
            if (ServiceTypeResolver is null)
                throw new ArgumentNullException(nameof(ServiceTypeResolver));
            if (Authentication is null)
                throw new ArgumentNullException(nameof(Authentication));
            Authentication.Validate();
        }
    }

    /// <summary>
    /// 基于 <see cref="IHttpContextAccessor"/> 的默认用户上下文实现：
    /// 从当前 HTTP 请求的 <c>HttpContext.User</c> 获取用户主体，供 Remote 端点执行 <c>[ServicePermission]</c> 校验。
    /// </summary>
    internal sealed class HttpUserContext : IUserContext
    {
        private readonly IHttpContextAccessor _accessor;

        public HttpUserContext(IHttpContextAccessor accessor)
        {
            _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        }

        public System.Security.Principal.IPrincipal? UserPrincipal => _accessor.HttpContext?.User;
    }

    /// <summary>
    /// LiteOrm.Remote.Server 服务端扩展方法。
    /// </summary>
    public static class LiteOrmRemoteServerExtensions
    {
        /// <summary>
        /// 注册远程服务服务端到 DI 容器。
        /// <para>
        /// 所有选项统一通过 <paramref name="configure"/> 回调配置（端点路径、解析器、鉴权等），
        /// 注册后以解析出的单例实例为准。
        /// </para>
        /// 默认使用 <see cref="DefaultTypeResolver"/>（全程序集短名扫描）解析服务类型，
        /// 可通过 <see cref="RemoteServerOptions.ServiceTypeResolver"/> 或 <see cref="RemoteServerOptions.TypeNameResolverFactory"/> 替换。
        /// 服务类型解析优先级：<see cref="RemoteServerOptions.TypeNameResolverFactory"/> &gt; <see cref="RemoteServerOptions.ServiceTypeResolver"/>。
        /// <para>
        /// 鉴权可通过 <see cref="RemoteAuthenticationOptions.ValidateApiKey"/> /
        /// <see cref="RemoteAuthenticationOptions.ValidateCredentials"/> 配置，并调用 <c>app.UseRemoteAuthentication()</c>。
        /// </para>
        /// <para>
        /// 请求拦截器通过 DI 注册：<c>services.AddSingleton&lt;IRemoteInvocationInterceptor, MyInterceptor&gt;()</c>。
        /// </para>
        /// </summary>
        /// <param name="services">服务集合。</param>
        /// <param name="configure">配置回调，用于设置端点路径、解析器与鉴权。</param>
        /// <returns>服务集合。</returns>
        public static IServiceCollection AddRemoteServer(
            this IServiceCollection services,
            Action<RemoteServerOptions>? configure = null)
        {
            var options = new RemoteServerOptions();
            configure?.Invoke(options);
            options.Validate();

            // 每宿主独立的类型解析上下文，自动注册的服务名称仅写入当前宿主，避免多宿主/并行测试互相污染。
            var registry = GetOrCreateRegistry(services);
            if (options.AutoRegisterEntityServices)
            {
                // 自动扫描带 [Service] 特性的接口，注册名称映射到宿主类型上下文
                AutoRegisterServiceTypes(registry, options.Assemblies);
            }

            // 注册 RemoteServerOptions 单例，所有选项以该实例为准。
            services.TryAddSingleton(options);

            // 注册 ITypeNameResolver：宿主 registry 优先匹配本地注册，未命中时回退到配置的解析器
            // （TypeNameResolverFactory 优先，否则使用 ServiceTypeResolver，默认 DefaultTypeResolver）。
            services.TryAddSingleton<ITypeNameResolver>(sp =>
            {
                var serverOptions = sp.GetRequiredService<RemoteServerOptions>();
                var configured = serverOptions.TypeNameResolverFactory is not null
                    ? serverOptions.TypeNameResolverFactory(sp)
                    : serverOptions.ServiceTypeResolver;
                var hostRegistry = sp.GetRequiredService<TypeRegistry>();
                hostRegistry.Fallback = configured;
                return hostRegistry;
            });

            // IHttpContextAccessor 便于业务侧通过 HttpUserContext 获取当前用户；
            // 默认注册从 HttpContext.User 取主体的 IUserContext，宿主已注册自定义实现时不被覆盖。
            services.AddHttpContextAccessor();
            services.TryAddScoped<IUserContext, HttpUserContext>();
            services.AddDataProtection();
            services.TryAddSingleton<RemoteTicketProtector>();

            services.AddScoped<RemoteServiceDispatcher>();
            return services;
        }

        /// <summary>
        /// 映射远程调用 HTTP 端点。接收 POST 请求，读取 JSON 并通过
        /// <see cref="RemoteServiceDispatcher.ParseRequest"/> 解析为 <see cref="RemoteInvocationRequest"/>
        /// （先匹配服务类型，再按方法名查找 <see cref="MethodInfo"/>，最后按参数类型反序列化参数），
        /// 然后调用 <see cref="RemoteServiceDispatcher.InvokeAsync"/>，返回 <see cref="RemoteInvocationResponse"/>。
        /// <para>
        /// 同时映射 <see cref="RemoteServerOptions.SignInPath"/> 端点：接收 <see cref="RemoteCredentials"/> JSON，
        /// 由 <see cref="RemoteAuthenticationOptions.ValidateCredentials"/> 校验并签发 Bearer 票据返回。
        /// 配置了鉴权时，Invoke 端点会先校验 API Key 或 Bearer 票据并把用户主体写入 <c>HttpContext.User</c>。
        /// </para>
        /// <para>
        /// 分发前会依次执行注册在 DI 中的 <see cref="IRemoteInvocationInterceptor"/>，
        /// 可用于权限校验、审计日志等；拦截器短路时直接返回其设置的响应。
        /// </para>
        /// </summary>
        /// <param name="endpoints">端点路由构建器。</param>
        /// <param name="path">Invoke 端点路径。为 null 时使用 <see cref="RemoteServerOptions.InvokePath"/>。</param>
        /// <returns>端点路由构建器。</returns>
        public static IEndpointRouteBuilder MapRemoteInvokeEndpoint(
            this IEndpointRouteBuilder endpoints,
            string? path = null)
        {
            var sp = endpoints.ServiceProvider;
            var options = sp.GetRequiredService<RemoteServerOptions>();

            var actualPath = path ?? options.InvokePath;
            if (!actualPath.StartsWith('/'))
                actualPath = "/" + actualPath;

            endpoints.MapPost(actualPath, async (HttpContext context) =>
            {
                var ticketProtector = context.RequestServices.GetRequiredService<RemoteTicketProtector>();
                if (!await RemoteAuthenticationCore.AuthenticateAsync(context, options, ticketProtector).ConfigureAwait(false))
                    return;

                var dispatcher = context.RequestServices.GetRequiredService<RemoteServiceDispatcher>();
                var serializerOptions = options.JsonSerializerOptions;

                // 读取请求体 JSON 字符串
                string json;
                try
                {
                    json = await new System.IO.StreamReader(context.Request.Body).ReadToEndAsync(context.RequestAborted)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    var errorResponse = new RemoteInvocationResponse
                    {
                        Success = false,
                        Error = new RemoteErrorInfo
                        {
                            Type = ex.GetType().FullName,
                            Message = $"Failed to read request body: {ex.Message}",
                        }
                    };
                    await JsonSerializer.SerializeAsync(context.Response.Body, errorResponse, serializerOptions, context.RequestAborted)
                        .ConfigureAwait(false);
                    return;
                }

                // 记录服务端接收到的请求 JSON 报文（排障用）
                if (options.LogJsonPayloads)
                {
                    var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("LiteOrm.Remote.Server");
                    logger?.LogDebug(">>> RemoteInvoke Request JSON: {RequestJson}", json);
                }

                // 通过 dispatcher.ParseRequest 解析请求：匹配服务 → 查找方法 → 反序列化参数
                RemoteInvocationRequest request;
                try
                {
                    request = dispatcher.ParseRequest(json, serializerOptions);
                }
                catch (Exception ex)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    var errorResponse = new RemoteInvocationResponse
                    {
                        Success = false,
                        Error = new RemoteErrorInfo
                        {
                            Type = ex.GetType().FullName,
                            Message = $"Failed to parse request: {ex.Message}",
                        }
                    };
                    var errorResponseJson = JsonSerializer.Serialize(errorResponse, serializerOptions);
                    if (options.LogJsonPayloads)
                    {
                        var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("LiteOrm.Remote.Server");
                        logger?.LogDebug(ex, "Failed to parse remote invocation request, returning: {ResponseJson}", errorResponseJson);
                    }
                    context.Response.ContentType = "application/json; charset=utf-8";
                    await context.Response.WriteAsync(errorResponseJson, context.RequestAborted)
                        .ConfigureAwait(false);
                    return;
                }

                // 执行拦截器管道，再由最终分发器调用服务方法
                var invocationContext = new RemoteInvocationContext(context, request);
                await InvokeWithInterceptorsAsync(invocationContext, dispatcher).ConfigureAwait(false);

                // 拦截器可能已直接写入响应体
                if (context.Response.HasStarted)
                    return;

                var response = invocationContext.Response;
                if (response is null)
                {
                    invocationContext.Reject(
                        StatusCodes.Status500InternalServerError,
                        "Remote invocation was intercepted without producing a response.");
                    response = invocationContext.Response!;
                }

                context.Response.StatusCode = invocationContext.StatusCode;

                // 记录服务端返回的响应 JSON 报文（排障用）
                var responseJson = JsonSerializer.Serialize(response, serializerOptions);
                if (options.LogJsonPayloads)
                {
                    var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("LiteOrm.Remote.Server");
                    logger?.LogDebug("<<< RemoteInvoke Response JSON: {ResponseJson}", responseJson);
                }

                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(responseJson, context.RequestAborted)
                    .ConfigureAwait(false);
            });

            MapSignInEndpoint(endpoints, options);

            return endpoints;
        }

        /// <summary>
        /// 按注册顺序执行所有 <see cref="IRemoteInvocationInterceptor"/>，末端调用
        /// <see cref="RemoteServiceDispatcher.InvokeAsync"/> 并将结果写入
        /// <see cref="RemoteInvocationContext.Response"/>。
        /// </summary>
        private static async Task InvokeWithInterceptorsAsync(
            RemoteInvocationContext invocationContext,
            RemoteServiceDispatcher dispatcher)
        {
            var interceptors = invocationContext.HttpContext.RequestServices
                .GetServices<IRemoteInvocationInterceptor>()
                .ToArray();

            Func<Task> next = async () =>
            {
                invocationContext.Response = await dispatcher
                    .InvokeAsync(invocationContext.Request, invocationContext.HttpContext.RequestAborted)
                    .ConfigureAwait(false);
            };

            for (int i = interceptors.Length - 1; i >= 0; i--)
            {
                var interceptor = interceptors[i];
                var inner = next;
                next = () => interceptor.InvokeAsync(invocationContext, inner);
            }

            await next().ConfigureAwait(false);
        }

        /// <summary>
        /// 映射 SignIn 端点：POST 提交 <see cref="RemoteCredentials"/>，由
        /// <see cref="RemoteAuthenticationOptions.ValidateCredentials"/> 校验用户身份并签发 Bearer 票据。
        /// </summary>
        private static void MapSignInEndpoint(IEndpointRouteBuilder endpoints, RemoteServerOptions options)
        {
            var signInPath = options.SignInPath;
            if (!signInPath.StartsWith('/'))
                signInPath = "/" + signInPath;

            endpoints.MapPost(signInPath, async (HttpContext context) =>
            {
                var auth = options.Authentication;
                if (!auth.IsEnabled)
                {
                    await RemoteAuthenticationCore.RejectAsync(
                        context,
                        StatusCodes.Status400BadRequest,
                        "Authentication is not configured.").ConfigureAwait(false);
                    return;
                }

                RemoteCredentials? credentials = null;
                using (var reader = new System.IO.StreamReader(context.Request.Body, Encoding.UTF8, false, 4096, true))
                {
                    var body = await reader.ReadToEndAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            credentials = JsonSerializer.Deserialize<RemoteCredentials>(body, options.JsonSerializerOptions);
                        }
                        catch { }
                    }
                }

                ClaimsPrincipal? principal = null;
                if (credentials is not null)
                {
                    if (credentials.GrantType == AuthGrantType.ApiKey)
                    {
                        if (auth.ValidateApiKey is not null && !string.IsNullOrEmpty(credentials.ApiKey))
                        {
                            principal = await auth.ValidateApiKey(credentials.ApiKey!, context.RequestAborted).ConfigureAwait(false);
                        }
                    }
                    else if (auth.ValidateCredentials is not null)
                    {
                        principal = await auth.ValidateCredentials(credentials, context.RequestAborted).ConfigureAwait(false);
                    }
                }

                if (principal?.Identity?.IsAuthenticated != true)
                {
                    await RemoteAuthenticationCore.RejectAsync(
                        context,
                        StatusCodes.Status401Unauthorized,
                        "Authentication failed: invalid credentials.").ConfigureAwait(false);
                    return;
                }

                var ticketProtector = context.RequestServices.GetRequiredService<RemoteTicketProtector>();
                var ticket = ticketProtector.Issue(principal);
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json; charset=utf-8";
                await JsonSerializer.SerializeAsync(context.Response.Body,
                    new { Success = true, Ticket = ticket },
                    options.JsonSerializerOptions, context.RequestAborted)
                    .ConfigureAwait(false);
            });
        }

        /// <summary>
        /// 扫描程序集，将标记了 <see cref="ServiceAttribute"/>（且 <c>IsService == true</c>）的接口
        /// 通过 <see cref="TypeResolverHelper.Register"/> 注册到全局名称映射。
        /// <para>
        /// 若 <see cref="ServiceAttribute.Name"/> 非空，使用该名称注册；否则使用 <see cref="TypeResolverHelper.GetName"/> 生成的短名。
        /// 注册后 <see cref="DefaultTypeResolver"/> 的 FindType 优先返回自定义注册的类型，确保客户端与服务端 ServiceName 一致。
        /// </para>
        /// </summary>
        /// <param name="assemblies">要扫描的程序集列表。为 null 时扫描所有引用的程序集。</param>
        private static void AutoRegisterServiceTypes(TypeRegistry registry, Assembly[]? assemblies)
        {
            var scanAssemblies = assemblies ?? AssemblyAnalyzer.GetAllReferencedAssemblies().ToArray();

            foreach (var assembly in scanAssemblies)
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException)
                {
                    continue;
                }

                foreach (var type in types)
                {
                    if (!type.IsInterface || type.IsGenericTypeDefinition)
                        continue;

                    var attr = type.GetCustomAttribute<ServiceAttribute>(true);
                    if (attr is null || !attr.IsService)
                        continue;

                    var name = !string.IsNullOrEmpty(attr.Name)
                        ? attr.Name
                        : TypeResolverHelper.GetName(type);
                    if (registry is not null)
                        registry.Register(name!, type);
                    else
                        TypeResolverHelper.Register(name!, type);
                }
            }
            RegisterGenericService(registry, typeof(IEntityService<>));
            RegisterGenericService(registry, typeof(IEntityServiceAsync<>));
            RegisterGenericService(registry, typeof(IEntityViewService<>));
            RegisterGenericService(registry, typeof(IEntityViewServiceAsync<>));
        }

        private static void RegisterGenericService(TypeRegistry? registry, Type genericServiceType)
        {
            if (registry is not null)
                registry.Register(genericServiceType.Name, genericServiceType);
            else
                TypeResolverHelper.Register(genericServiceType.Name, genericServiceType);
        }

        /// <summary>
        /// 获取当前服务集合中已注册的宿主 <see cref="TypeRegistry"/>；不存在时创建并注册新实例。
        /// </summary>
        private static TypeRegistry GetOrCreateRegistry(IServiceCollection services)
        {
            for (int i = 0; i < services.Count; i++)
            {
                var descriptor = services[i];
                if (descriptor.ServiceType == typeof(TypeRegistry) && descriptor.ImplementationInstance is TypeRegistry existing)
                    return existing;
            }

            var registry = new TypeRegistry();
            services.AddSingleton(registry);
            return registry;
        }
    }
}
