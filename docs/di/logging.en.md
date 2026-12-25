# Logging and Diagnostics

LiteOrm writes runtime logs through `Microsoft.Extensions.Logging`. If the host application already has logging providers configured, such as Console, Debug, or Serilog, LiteOrm service-call logs, exception logs, and slow-SQL logs flow through the same pipeline.

## 1. What LiteOrm logs

Most built-in logging is centered around the service interceptor:

- **invoke logs** for service name, method name, and arguments
- **return logs** for return value and elapsed time
- **exception logs** for arguments and exception details
- **slow-SQL logs**: when a single SQL statement exceeds the configured data-source threshold, the data-access layer emits that statement and its elapsed time.

The built-in generic service interfaces already opt in to service logging:

```csharp
[ServiceLog(LogLevel = ServiceLogLevel.Debug)]
public interface IEntityServiceAsync<T> : IEntityServiceAsync
{
}
```

So when your application reuses `EntityService` or `EntityViewService`, you usually already have baseline service-call logging.

## 2. Wire host logging first

### 2.1 ASP.NET Core / Web

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

builder.Host.RegisterLiteOrm();
```

### 2.2 Console / Worker

```csharp
var host = Host.CreateDefaultBuilder(args)
    .ConfigureLogging(logging =>
    {
        logging.ClearProviders();
        logging.AddConsole();
        logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Information);
    })
    .RegisterLiteOrm()
    .Build();
```

### 2.3 `LoggerFactory` inside `RegisterLiteOrm(options => ...)`

```csharp
builder.Host.RegisterLiteOrm(options =>
{
    options.LoggerFactory = LoggerFactory.Create(logging =>
    {
        logging.AddConsole();
        logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Information);
    });
});
```

`options.LoggerFactory` is mainly used for **framework registration and assembly-scan logging**. Regular service-call logs still use the host DI container's `ILoggerFactory`.

## 3. Using `ServiceLog`

`[ServiceLog]` controls **service method invocation logging** and can be applied to:

- methods
- classes
- interfaces
- assemblies (as the default log configuration for service methods in that assembly)

Resolution priority: method > class/interface > assembly > default (`Information` / `Full`).

Its two main settings are:

- `LogLevel`: `ServiceLogLevel.Trace / Debug / Information / Warning / Error / Critical / None`
- `LogFormat`: `LogFormat.None / Args / ReturnValue / Full`

### 3.1 Simplest form

```csharp
[ServiceLog]
public interface IUserService
{
    Task<User?> GetByIdAsync(int id);
}
```

This is equivalent to:

```csharp
[ServiceLog(LogLevel = ServiceLogLevel.Information, LogFormat = LogFormat.Full)]
```

### 3.2 Set a default policy for the whole service

```csharp
[ServiceLog(LogLevel = ServiceLogLevel.Debug, LogFormat = LogFormat.Args)]
public interface IOrderService
{
    Task<Order?> GetAsync(int id);
    Task<IReadOnlyList<Order>> SearchAsync(string keyword);
}
```

This works well during development when you want to see what gets called and with which inputs, but do not want full return bodies.

You can also declare a default logging policy at the assembly level, used by service methods in that assembly without their own log configuration:

```csharp
[assembly: ServiceLog(LogLevel = ServiceLogLevel.Debug, LogFormat = LogFormat.Args)]
```

`[ServiceLog]` on a method or class/interface still overrides the assembly-level default.

### 3.3 Override logging for one method

```csharp
public interface IAccountService
{
    [ServiceLog(LogLevel = ServiceLogLevel.Warning, LogFormat = LogFormat.Full)]
    Task<bool> TransferAsync(long fromId, long toId, decimal amount);

    [ServiceLog(LogLevel = ServiceLogLevel.None)]
    Task<string> GetHealthAsync();
}
```

- `TransferAsync` is elevated for audit-worthy operations.
- `GetHealthAsync` disables service logs entirely to avoid noisy high-frequency entries.

### 3.4 `LogFormat` guidance

| Setting | Best for |
|------|----------|
| `None` | Disable invoke/return logs |
| `Args` | Input-focused troubleshooting |
| `ReturnValue` | Result-focused diagnostics |
| `Full` | End-to-end debugging with both inputs and outputs |

## 4. Two common uses of `Log`

`[Log]` and `[Log(false)]` control **which data is allowed into logs**.

### 4.1 On method parameters: hide sensitive inputs

The service interceptor reads `LogAttribute` from method parameters. If a parameter is marked as `[Log(false)]`, LiteOrm replaces its value with `*` in the invocation log.

```csharp
public interface IAuthService
{
    Task<LoginResult> LoginAsync(string userName, [Log(false)] string password);
}
```

That keeps plaintext passwords out of logs.

> `CancellationToken` is excluded by default even without `[Log(false)]`.

### 4.2 On entity properties: keep fields out of object logs

`ObjectBase` implements `ILogable`. When LiteOrm logs an entity object, it prefers `ToLog()`, and `ObjectBase.ToLog()` respects `LogAttribute` on properties.

```csharp
[Table("Users")]
public class User : ObjectBase
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("UserName")]
    public string UserName { get; set; } = string.Empty;

    [Column("PasswordHash")]
    [Log(false)]
    public string PasswordHash { get; set; } = string.Empty;

    [Column("PasswordSalt")]
    [Log(false)]
    public string PasswordSalt { get; set; } = string.Empty;
}
```

With that setup, `PasswordHash` and `PasswordSalt` stay out of the generated log text.

### 4.3 Customize log text for complex objects

If the default `ObjectBase.ToLog()` output is not enough, a type can implement `ILogable` directly:

```csharp
public class PaymentRequest : ILogable
{
    public string CardNo { get; set; } = string.Empty;
    public decimal Amount { get; set; }

    public string ToLog()
    {
        var tail = CardNo.Length >= 4 ? CardNo[^4..] : CardNo;
        return $"CardNo:****{tail}, Amount:{Amount}";
    }
}
```

When such an object is logged by the interceptor, LiteOrm uses `ToLog()`.

## 5. Service invoke events: observing the call lifecycle

`ServiceInvokeInterceptor` exposes three **dependency-injected** event interfaces so subscribers can observe a service method's lifecycle — useful for metrics, auditing, and unified alerting.

| Interface | When it runs | Context |
|-----------|--------------|---------|
| `IServiceInvokingEvent.OnInvoking` | right before the service method runs | `ServiceInvokeContext` |
| `IServiceInvokedEvent.OnInvoked` | after the service method returns (duration and result are filled in) | `ServiceInvokeContext` |
| `IServiceExceptionEvent.OnException` | when the service method throws | `ServiceExceptionContext` |

All three callbacks are **notification-only**: they do not affect the call flow or the return value, and an exception is always rethrown as-is.

A subscriber only implements the interfaces it cares about (each can be registered independently):

```csharp
public class MetricEvent : IServiceInvokedEvent, IServiceExceptionEvent
{
    public void OnInvoked(ServiceInvokeContext context)
    {
        // record context.ServiceName / context.MethodName / context.Duration
    }

    public void OnException(ServiceExceptionContext context)
    {
        // unified alerting and logging
    }
}
```

Registration example:

```csharp
services.AddScoped<MetricEvent>();
services.AddScoped<IServiceInvokedEvent>(sp => sp.GetRequiredService<MetricEvent>());
services.AddScoped<IServiceExceptionEvent>(sp => sp.GetRequiredService<MetricEvent>());
```

### 5.1 When each runs

- Before: create `ServiceInvokeContext` and raise `OnInvoking`.
- After a successful return: fill `Duration` and `Result`, then raise `OnInvoked`.
- On exception: create `ServiceExceptionContext`, raise `OnException`, then log and rethrow the original exception.

> Nested calls (the same interceptor already in progress) do not re-raise `OnInvoking` / `OnInvoked`.

### 5.2 What `ServiceInvokeContext` contains

- `context.ServiceName` / `context.MethodName` / `context.ServiceType`: current service and method
- `context.Arguments`: raw arguments (no masking)
- `context.SessionId`: current session ID
- `context.Duration`: elapsed time (valid only in `OnInvoked`)
- `context.Result`: return value (valid only in `OnInvoked`)

### 5.3 What `ServiceExceptionContext` contains

- `context.Exception`: the original exception
- `context.ServiceName` / `context.MethodName`: current service and method
- `context.Arguments` / `context.LogArguments`: raw and log-safe arguments
- `context.SessionId`: current session ID
- `context.SqlStack`: current SQL stack

> `RemoteServiceInvokeInterceptor` still exposes `RemoteServiceInvokeInterceptor.ExceptionHandling` so a remote call can convert an exception into a result. The local `ServiceInvokeInterceptor` now uses the injected exception event above and no longer supports suppressing exceptions via `.Handle()`.

## 6. Slow-SQL and volume controls

The slow-SQL threshold is configured per data source and defaults to 3 seconds:

```json
{
  "LiteOrm": {
    "DataSources": [
      {
        "Name": "DefaultConnection",
        "SlowQueryThreshold": "00:00:03"
      }
    ]
  }
}
```

`DbCommandProxy` times each command and emits a `<SlowSQL>` entry (statement plus elapsed time) through the connection pool logger when a single statement exceeds the threshold. Read-only replicas inherit the primary threshold unless configured separately; `00:00:00` disables slow-SQL logging.

The log expansion limit for collection arguments/results is still controlled by the service interceptor:

```csharp
ServiceInvokeInterceptor.MaxExpandedLogLength = 10;
```

- `SlowQueryThreshold`: data-source-level slow-SQL threshold; can be overridden via `DAOContextPool.SlowQueryThreshold` and `DAOContext.SlowQueryThreshold`, and adjusted per proxy via `DbCommandProxy.SlowQueryThreshold` after creation.
- `MaxExpandedLogLength`: limits collection expansion to keep logs from exploding in size.

## 7. Recommended practice

1. Put `ServiceLog` on service interfaces so logging stays aligned with service boundaries.
2. Treat passwords, tokens, keys, and sensitive identifiers as opt-out-by-default: use `[Log(false)]` or a custom `ILogable`.
3. Use `Debug + Full` during local troubleshooting, then narrow to `Information` or `Warning` in production.
4. Use the injected `IServiceExceptionEvent` event for unified alerts, compensation, and extra logging.
5. Silence high-frequency, low-value methods with `ServiceLogLevel.None`.

## Related Links

- [Back to docs hub](../README.en.md)
- [Configuration Reference](../reference/configuration-reference.en.md)
- [Transactions](./transactions.en.md)
- [Service Authorization](./service-authorization.en.md)
- [Performance](../advanced-topics/performance.en.md)
