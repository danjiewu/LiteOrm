# Remote Service (LiteOrm.Remote)

LiteOrm provides a complete remote service invocation solution, allowing business code to switch seamlessly between "local calls" and "remote calls" — **the interface definition stays the same, the call syntax stays the same**. Only the registration method needs to change to physically decouple the data access layer from the application process.

## 1. Overview

### 1.1 What Problem It Solves

In traditional monolithic applications, the data access layer and the application layer run within the same process, with database connection strings directly exposed in configuration files:

- Anyone with access to the application server can reach the database
- The frontend web project is tightly coupled with the database and cannot be independently deployed or scaled
- When multiple clients (Web, mobile, desktop) share the same codebase, database access logic cannot be reused

LiteOrm.Remote achieves physical separation of frontend and backend through **remote service proxies**:

```mermaid
graph TB
    subgraph frontend["Frontend Layer (Web / Desktop / Mobile)"]
        A1["Business Code"] --> A2["Remote Service Proxy"]
        B1["Business Code"] --> B2["Remote Service Proxy"]
    end
    subgraph backend["Backend Data Service Layer"]
        C["API Gateway / Data Service"]
        D["LiteOrm Local Service"]
        E["Database"]
    end
    A2 -->|HTTP / JSON| C
    B2 -->|HTTP / JSON| C
    C --> D --> E
```

| Value | Description |
|-------|-------------|
| **Database not exposed** | Connection strings exist only in the backend data service layer; the frontend layer cannot directly access the database |
| **Security isolation** | The frontend layer can only access data through controlled service interfaces; all queries pass through ExprValidator |
| **Multi-client reuse** | Web, desktop, and mobile share the same set of service interfaces; backend logic is maintained centrally |
| **Independent deployment** | The frontend and backend layers can be scaled and updated independently without affecting each other |
| **Interface unchanged** | Business code requires no changes — the local call `userService.InsertAsync(user)` and the remote call are written identically |

> **Compared to traditional approaches**: In traditional approaches, if both a web frontend and a desktop client need to access the database, you either maintain separate sets of data access code (redundant and error-prone) or manually wrap REST APIs (requiring extra Controllers and DTO mappings). LiteOrm.Remote makes the service interface definition itself the API protocol, eliminating the need for an additional wrapper layer.

### 1.2 Two NuGet Packages

| Package | Role | Description |
|---------|------|-------------|
| `LiteOrm.Remote` | Client | Generates dynamic proxies to intercept method calls and forward them to the server via HTTP |
| `LiteOrm.Remote.Server` | Server | Receives HTTP requests, parses them, resolves service instances from the DI container, and executes them |

Both ends share DTOs in `LiteOrm.Common` (`RemoteInvocationRequest` / `RemoteInvocationResponse`), ensuring protocol consistency.

---

## 2. Quick Start

Set up a runnable remote service invocation in 5 minutes. Both ends share the same service interface definition (typically placed in a separate `Contracts` class library).

### 2.1 Define the Service Interface

```csharp
using LiteOrm;
using LiteOrm.Service;

[Service]                                              // Mark as remote service
public interface IDemoUserService : IEntityServiceAsync<DemoUser>
{
    Task<DemoUser> GetByUserNameAsync(string userName);
}
```

### 2.2 Server

```bash
dotnet add package LiteOrm.Remote.Server
```

```csharp
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Host.RegisterLiteOrm();        // Register LiteOrm main framework (with local service implementations)
builder.Services.AddRemoteServer();    // Register remote server

var app = builder.Build();
app.MapRemoteInvokeEndpoint();         // Map remote invocation endpoint
app.Run();
```

### 2.3 Client

```bash
dotnet add package LiteOrm.Remote
```

```csharp
using LiteOrm.Remote;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLiteOrmRemote(opts =>
{
    opts.RemoteServiceUri = new Uri("http://localhost:5000");
});
var host = builder.Build();
```

### 2.4 Calling — Identical to Local Services

```csharp
using var scope = host.Services.CreateScope();
var userService = scope.ServiceProvider.GetRequiredService<IDemoUserService>();

var user = new DemoUser { UserName = "alice" };
await userService.InsertAsync(user);          // Id auto-write-back
Console.WriteLine($"New user Id = {user.Id}");

var loaded = await userService.GetByUserNameAsync("alice");
Console.WriteLine($"Loaded user: {loaded.UserName}");
```

> `AutoRegisterEntityServices` defaults to `true`. The framework automatically scans interfaces marked with `[Service]` and registers them as remote proxies — no manual registration needed.

---

## 3. Defining and Calling Services

### 3.1 `[Service]` Attribute: Declaring Remote Service Interfaces

```csharp
[Service]                                        // Expose as remote service, auto-register name mapping
public interface IDemoUserService : IEntityServiceAsync<DemoUser>
{
}

[Service(Name = "UserSvc")]                      // Custom service name
public interface IUserService
{
}

[Service(IsService = false)]                     // Explicitly disable remote invocation
public interface IInternalService
{
}
```

### 3.2 `[ServiceMethod]` Attribute: Method Alias

```csharp
public interface IUserService
{
    [ServiceMethod(MethodName = "FindByAccount")]
    Task<User> GetByUserNameAsync(string userName);
}
```

When not specified, `MethodInfo.Name` is used as the method key.

### 3.3 Common Calling Patterns

#### Queries

```csharp
// Query by primary key
var user = await userService.GetObjectAsync(1);

// Lambda condition query
var admins = await userService.SearchAsync(u => u.Role == "Admin");

// Custom method
var user = await userService.GetByUserNameAsync("alice");

// Existence check and count
bool exists = await userService.ExistsAsync(u => u.UserName == "alice");
int count = await userService.CountAsync(u => u.Role == "Admin");
```

#### Writes

```csharp
// Insert (auto-increment Id auto-write-back)
var user = new User { UserName = "alice", Role = "Admin" };
await userService.InsertAsync(user);

// Update
user.DisplayName = "Alice Updated";
await userService.UpdateAsync(user);

// Batch insert (auto-increment Id per-item write-back)
var orders = new List<Order> { /* ... */ };
await orderService.BatchInsertAsync(orders);

// Update if exists, insert otherwise
await departmentService.UpdateOrInsertAsync(dept);

// Delete by condition
int deleted = await userService.DeleteAsync(u => u.UserName == "alice");
```

> Lambda condition queries are written identically to local services. The framework converts Lambda expressions to serializable `Expr` expression trees in the client process before transmission. See [Expression Guide](../core-usage/expr-guide.en.md).

---

## 4. Configuration

### 4.1 Server Configuration (`RemoteServerOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `InvokePath` | `string` | `"api/remote/invoke"` | Remote invocation HTTP endpoint path |
| `SignInPath` | `string` | `"api/remote/signin"` | HTTP endpoint path for signing in (issuing identity tickets) |
| `Authentication` | `RemoteAuthenticationOptions` | empty (anonymous) | Optional unified authentication: `ValidateApiKey` / `ValidateCredentials` delegates, `ApiKeyHeader`, `TicketLifetime`, `AllowAnonymous`; used with `app.UseRemoteAuthentication()` |
| `JsonSerializerOptions` | `JsonSerializerOptions` | `UnsafeRelaxedJsonEscaping` + case-insensitive | JSON serialization options |
| `ServiceTypeResolver` | `ITypeNameResolver` | `DefaultTypeResolver.Instance` | Service type resolver instance |
| `TypeNameResolverFactory` | `Func<IServiceProvider, ITypeNameResolver>?` | `null` | Type name resolver factory, takes precedence over `ServiceTypeResolver`; allows injecting DI services into the resolver |
| `LogJsonPayloads` | `bool` | `false` | Whether to log request/response JSON payloads received by the server (Debug level; requires enabling low-level filtering on the corresponding logging provider) |
| `AutoRegisterEntityServices` | `bool` | `true` | Auto-scan interfaces with `[Service]` attribute |
| `Assemblies` | `Assembly[]?` | `null` | Scan assembly list; scans all referenced assemblies if not set |

#### Read configuration via the `AddRemoteServer(configure)` callback

Server options are configured through the `configure` callback of `AddRemoteServer()`. Combine it with `IConfiguration` to read a configuration section; properties not present keep their defaults:

```csharp
var serverSection = builder.Configuration.GetSection("LiteOrm:RemoteServer");

builder.Services.AddRemoteServer(options =>
{
    options.InvokePath = serverSection["InvokePath"] ?? options.InvokePath;
    options.SignInPath = serverSection["SignInPath"] ?? options.SignInPath;
    options.LogJsonPayloads = serverSection.GetValue("LogJsonPayloads", options.LogJsonPayloads);
    options.AutoRegisterEntityServices = serverSection.GetValue("AutoRegisterEntityServices", options.AutoRegisterEntityServices);

    // Interface/delegate properties cannot be built from configuration; assign them manually here if needed
    // options.TypeNameResolverFactory = sp => ...;
});
```

> **Note**: Authentication delegates (`ValidateApiKey` / `ValidateCredentials`) cannot be bound from JSON configuration; assign them in the `configure` callback or in code.

### 4.2 Client Configuration (`LiteOrmRemoteOptions`)

| Property | Type | Description |
|----------|------|-------------|
| `RemoteServiceUri` | `Uri?` | Remote service base address. When set, automatically registers `HttpRemoteServiceTransport` based on `HttpClient` |
| `RemoteServicePath` | `string` | Request path relative to `RemoteServiceUri`, default `api/remote/invoke` |
| `RemoteSignInPath` | `string` | Sign-in path relative to `RemoteServiceUri`, default `api/remote/signin` (only used with built-in `StaticCredentialsResolver`) |
| `CredentialsResolver` | `ICredentialsResolver?` | Credentials resolver instance. On each `InvokeAsync`, the resolver provides an identity ticket written to the HTTP request header; `null` means anonymous connection |
| `CredentialsResolverFactory` | `Func<IServiceProvider, ICredentialsResolver>?` | Credentials resolver factory. Receives `IServiceProvider`, returns `ICredentialsResolver` instance. Takes precedence over `CredentialsResolver`, allowing DI service injection in the resolver |
| `ApiKey` | `string?` | API Key value; when set, sent in `ApiKeyHeader` on every request of the default transport |
| `ApiKeyHeader` | `string` | API Key header name, default `X-Api-Key` |
| `ConfigureHttpClient` | `Action<HttpClient>?` | Configure the internal `HttpClient` (timeout, default headers, etc.) |
| `Transport` | `IRemoteServiceTransport?` | Custom transport layer instance. Takes precedence over `RemoteServiceUri` |
| `LogJsonPayloads` | `bool` | Whether to log request/response JSON payloads of remote calls (Debug level; requires enabling low-level filtering on the corresponding logging provider), default `false` |
| `AutoRegisterEntityServices` | `bool` | Whether to auto-register all entity services as remote proxies, default `true` |
| `Assemblies` | `Assembly[]?` | Custom interface scan assembly list; scans all referenced assemblies if not set |

> **Required**: At least one of `Transport` or `RemoteServiceUri` must be set, otherwise `InvalidOperationException` is thrown when resolving `IRemoteServiceTransport`.

#### Read configuration via the `AddLiteOrmRemote(Factory overload)`

`AddLiteOrmRemote` provides a factory overload that registers `LiteOrmRemoteOptions`: the factory receives `IServiceProvider`, from which dependencies such as `IConfiguration` can be resolved. At runtime the factory-built options take precedence (over the `configure`-callback overload). Use `.Get<T>()` to bind the whole options from the `LiteOrm:Remote` section; delegate properties must be assigned manually because they cannot be read from configuration:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLiteOrmRemote(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var options = config.GetSection("LiteOrm:Remote").Get<LiteOrmRemoteOptions>() ?? new LiteOrmRemoteOptions();

    // Ensure the required URI exists
    if (options.RemoteServiceUri == null)
        throw new InvalidOperationException("LiteOrm:Remote:RemoteServiceUri is required in configuration.");

    // Hard-coded delegates cannot be read from configuration; assign them manually
    options.ConfigureHttpClient = client => client.Timeout = TimeSpan.FromSeconds(30);

    return options;
});
var host = builder.Build();
```

> **Note**: `.Get<T>()` only binds string/value-type properties convertible from configuration; interface/delegate properties such as `CredentialsResolver`, `CredentialsResolverFactory`, `Transport`, and `ConfigureHttpClient` cannot be built from configuration (.NET 8+ skips binding them) and must be assigned manually after binding. Using `.Get<T>()` requires the `Microsoft.Extensions.Configuration.Binder` package.

#### HTTP client tuning example

```csharp
opts.RemoteServiceUri = new Uri("http://localhost:5000");
opts.RemoteServicePath = "api/remote/invoke";
opts.ConfigureHttpClient = client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("X-Api-Key", "...");
};
```

### 4.3 `AutoRegisterEntityServices` Auto-Registration

Both server and client provide this setting, defaulting to `true`. The framework automatically scans interfaces marked with `[Service]` (and `IsService == true`):

- **Client**: Registers interfaces as remote proxies (Castle DynamicProxy), forwarding all method calls to the remote server
- **Server**: Registers name mappings, ensuring ServiceName consistency between both ends

**Registration rules**:
- If `[Service(Name = "CustomName")]` sets `Name`, that name is used
- Otherwise, the short name generated by `TypeResolverHelper.GetName(type)` is used (e.g. `IDemoUserService`, `IEntityServiceAsync<DemoUser>`)

### 4.4 Manual Registration and Factory Pattern

`AddRemoteService<TService>()` registers any service interface as a remote proxy. It does **not depend on `AutoRegisterEntityServices`** and can be used standalone or coexist with it (manual registration takes priority; auto-scan skips already registered interfaces):

```csharp
// Standalone: register one by one
services.AddRemoteService<IUserService>()
        .AddRemoteService<IOrderService>();

// Or coexist with AutoRegisterEntityServices
services.AddRemoteService<ISpecialService>();
```

| Registration Method | Applicable Scenario | Detection Method |
|---------------------|---------------------|------------------|
| `AutoRegisterEntityServices` | Auto-scan interfaces with `[Service]` attribute | `[Service]` attribute |
| `AddRemoteService<TService>()` | Manually register any service interface | Explicit type specification |
| `AddRemoteServiceFactory<TFactory>()` | Aggregate multiple services through a factory | Auto-scan factory return types |

#### Factory Pattern

Define a factory interface aggregating multiple business services, register once via `AddRemoteServiceFactory`:

```csharp
public interface RemoteServiceFactory
{
    IDemoUserService DemoUserService { get; }
    IDemoOrderService DemoOrderService { get; }
    IDemoDepartmentService DemoDepartmentService { get; }
}

services.AddRemoteServiceFactory<RemoteServiceFactory>();

var factory = scope.ServiceProvider.GetRequiredService<RemoteServiceFactory>();
var user = await factory.DemoUserService.GetByUserNameAsync("alice");
```

---

## 5. Unified Authentication (Optional)

`LiteOrm.Remote.Server` provides an optional lightweight authentication mechanism shared by `LiteOrm.Remote`, `liteorm-cli`, and MCP clients:

- **API Key**: sent in a request header (`X-Api-Key` by default); the server maps it to a `ClaimsPrincipal` user identity through a delegate.
- **Username/password**: the client POSTs `RemoteCredentials` to `api/remote/signin`; the server validates them and issues a Data Protection protected Bearer ticket, sent as `Authorization: Bearer <ticket>` on subsequent requests.
- **Optional**: when neither `ValidateApiKey` nor `ValidateCredentials` is configured, authentication is disabled (anonymous access, backward compatible). Configuring either enables it and rejects unauthenticated requests by default; set `AllowAnonymous = true` to allow anonymous requests while still populating the user when credentials are present.

### 5.1 Server Configuration

```csharp
using LiteOrm.Common;
using LiteOrm.Remote.Server;
using System.Security.Claims;

builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };

    // API Key validation: return a ClaimsPrincipal bound to a user, or null if invalid
    options.Authentication.ValidateApiKey = (apiKey, ct) =>
        ValueTask.FromResult(apiKey == "alice-key"
            ? CreateUserPrincipal("alice", "LiteOrmUser")
            : null);

    // Username/password validation (API key login reuses ValidateApiKey)
    options.Authentication.ValidateCredentials = (credentials, ct) =>
        ValueTask.FromResult(
            credentials.GrantType == AuthGrantType.Password &&
            credentials.Username == "alice" &&
            credentials.Password == "demo-password"
                ? CreateUserPrincipal("alice", "LiteOrmUser")
                : null);

    // Optional settings
    // options.Authentication.ApiKeyHeader = "X-Api-Key";             // default
    // options.Authentication.TicketLifetime = TimeSpan.FromHours(2);  // default 2 hours
    // options.Authentication.AllowAnonymous = true;                  // allow anonymous requests
});

var app = builder.Build();
app.UseRemoteAuthentication(); // validates API Key / Bearer ticket and populates HttpContext.User (except SignIn)
app.MapRemoteInvokeEndpoint(); // maps api/remote/signin and api/remote/invoke
app.Run();

static ClaimsPrincipal CreateUserPrincipal(string userName, string role)
    => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.Name, userName),
        new Claim(ClaimTypes.Role, role),
    }, "LiteOrm"));
```

- Call `app.UseRemoteAuthentication()` before mapping protected endpoints; it is a no-op when no authentication delegate is configured.
- The `ClaimsPrincipal` returned by the validators is written to `HttpContext.User`; role authorization can be enforced via `[ServicePermission(AllowRoles = "...")]` in services or host middleware.
- `RemoteServiceDispatcher` enforces `[ServicePermission]` before invoking (fail-closed): missing `IUserContext`, an unauthenticated principal, or a role mismatch returns a failed response (`ServicePermissionException`). `AddRemoteServer()` registers a default `HttpUserContext` via `TryAddScoped` reading `HttpContext.User`; a custom `IUserContext` from the host is not overridden.
- `RemoteServerOptions.IncludeErrorStackTrace` defaults to `false`, so remote error responses omit server exception stack traces; set it to `true` only while troubleshooting.
- Sign-in tickets are protected with ASP.NET Core Data Protection (self-contained claims + expiry), suitable for single-instance or shared data-protection key rings. For external JWT/OIDC, validate it in your own middleware and set `HttpContext.User` without configuring the built-in validators.
- No SignOut endpoint is provided; clear the cached client ticket or shorten `TicketLifetime`.

### 5.2 Client Authentication

**`LiteOrm.Remote` (username/password)**

```csharp
builder.Services.AddLiteOrmRemote(options =>
{
    options.RemoteServiceUri = new Uri("http://localhost:5000");
});

using var host = builder.Build();
var resolver = host.Services.GetRequiredService<ICredentialsResolver>();
await ((StaticCredentialsResolver)resolver).LoginAsync(new RemoteCredentials
{
    GrantType = AuthGrantType.Password,
    Username = "alice",
    Password = "demo-password",
});
```

`StaticCredentialsResolver` uses the shared `RemoteAuthProtocol.SignInAsync` protocol; `HttpRemoteServiceTransport` sends tickets as `Authorization: Bearer {0}` by default. For multi-user scenarios implement a custom `ICredentialsResolver` and register it via `CredentialsResolverFactory`.

**`LiteOrm.Remote` (API Key)**

```csharp
// Mode 1: send the API key header directly on every request
builder.Services.AddLiteOrmRemote(options =>
{
    options.RemoteServiceUri = new Uri("http://localhost:5000");
    options.ApiKey = "alice-key"; // default header X-Api-Key; customize via ApiKeyHeader
});

// Mode 2: sign in with the API key to obtain a Bearer ticket
await ((StaticCredentialsResolver)resolver).LoginAsync(new RemoteCredentials
{
    GrantType = AuthGrantType.ApiKey,
    ApiKey = "alice-key",
});
```

**`liteorm-cli` / MCP**

```bash
liteorm-cli entity list --remote http://localhost:5000 --api-key "alice-key"
liteorm-cli entity list --remote http://localhost:5000 --username alice --password demo-password
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key"
# Or any custom auth header (e.g. an existing Bearer token)
liteorm-cli entity list --remote http://localhost:5000 --header "Authorization: Bearer <token>"
```

See [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md).

### 5.3 Raw Protocol

- Sign-in: `POST api/remote/signin` with `RemoteCredentials` (`grantType` number: 0=Password with `username`/`password`, 1=ApiKey with `apiKey`); returns `{"Success":true,"Ticket":"..."}` or 401.
- Invoke: send `Authorization: Bearer <Ticket>` or directly send `X-Api-Key: <key>`; API key sign-in reuses `ValidateApiKey`.
- Current user in business code: register an `IUserContext` implementation reading `IHttpContextAccessor.HttpContext?.User` (`RegisterLiteOrm(options => options.RegisterUserContext<HttpUserContext>())`).

## 6. Type Resolution and ServiceName

The server finds the corresponding `Type` based on `ServiceName` in the request, and the client generates `ServiceName`. Understanding this section helps with custom service names and handling same-name type conflicts.

### 6.1 `TypeResolverHelper` — Bidirectional Type Name ↔ Type Resolution

`LiteOrm.Common.TypeResolverHelper` is a public utility class providing bidirectional conversion between type names and `Type`.

| Method | Description |
|--------|-------------|
| `GetName(Type)` | Generates a serializable type name. Non-generic returns `Type.Name`; generic returns `BaseName<ParamShortName1,...>` (strips the backtick arity suffix) |
| `FindType(string typeName, string? defaultNamespace = null)` | Looks up a type by name |
| `Register(string name, Type type)` | Registers a custom name ↔ type mapping (**highest priority**) |
| `Unregister(string name)` | Unregisters a custom mapping |
| `TryParseGenericServiceName(string)` | Parses a generic service name into (baseName, paramName array), e.g. `IEntityService<User>` → `("IEntityService", ["User"])` |

`FindType` resolution order: custom registrations → `Type.GetType` → exact full name match → default namespace + short name → short name scan.

> **Generic type names**: Generic types should use the CLR name format `Foo`1` (with backtick arity suffix), to avoid conflicts with non-generic types of the same name.

### 6.2 `ITypeNameResolver` — Server Type Resolver

The server uses `ITypeNameResolver` to resolve the `ServiceName` (short type name) in the request to the actual service interface type.

| Implementation | Behavior |
|---------------|----------|
| `DefaultTypeResolver` | Default implementation. Scans all assemblies by short type name when no namespace is given; you can provide a `Namespaces` list to match namespaces in order (exact match via `Namespace.TypeName`, falling back to full assembly short-name scan on failure) |
| `DelegateTypeNameResolver` | Custom resolution logic via delegate |
| Custom `ITypeNameResolver` | Full control over the resolution process |

```csharp
// Default: scan all assemblies by short type name
options.ServiceTypeResolver = DefaultTypeResolver.Instance;

// Specify a namespace list (matched in order via `Namespace.TypeName` to speed up resolution and avoid name conflicts)
options.ServiceTypeResolver = new DefaultTypeResolver("MyApp.Services", "MyApp.Models");

// Or use a factory (can inject other DI services)
builder.Services.AddRemoteServer(options =>
{
    options.TypeNameResolverFactory = sp =>
        new DefaultTypeResolver("MyApp.Services", "MyApp.Models");
});
```

### 6.3 ServiceName Consistency Convention

- When both ends enable `AutoRegisterEntityServices`, the framework ensures consistency automatically: `AddRemoteServer` / `AddLiteOrmRemote` writes auto-registered names into the host's own `TypeRegistry` (isolated per host, preventing cross-host/parallel-test pollution through static registrations) and falls back to the configured resolver on a miss; `TypeResolverHelper` remains as a compatibility static facade and source-generator entry point
- When manually registering custom names, prefer writing to the current host `TypeRegistry`, or call `TypeResolverHelper.Register` on both ends (global)
- Generic service interfaces use the CLR name format `Foo`1` to look up open generics

### 6.4 Remote Boundary Options

| Option | Default | Description |
| --- | --- | --- |
| `ServiceFilter` | `null` | Optional service-type filter delegate (generic types are passed as generic definitions); services returning `false` are treated as not registered |
| `MethodFilter` | `null` | Optional service-method filter delegate applied after `[ServiceMethod(IsService = false)]` exclusion; filtered methods fail resolution |
| `UseGlobalType` | `true` | Whether generic type-argument resolution may fall back to `Type.GetType` and other global lookups when the resolver misses; the default keeps compatibility, while new hosts are encouraged to set it to `false` (only the host resolver/`TypeRegistry` and the basic type whitelist are then allowed) |
| `IncludeErrorStackTrace` | `false` | Whether error responses include the server exception stack trace |

The `System.` short-name fallback for generic type arguments is limited to the basic type whitelist (such as `int`/`String`/`DateTime`/`Guid`), so arbitrary system types are not loaded.

---

## 7. Argument Write-back (ArgumentOut)

> Due to the **loss of reference semantics** in remote calls (parameters are deserialized new instances on the server), modifications to parameters on the server are not automatically reflected back to the client. The `[ArgumentOut]` family of attributes is used to declare parameters that need write-back, with the framework extracting write-back values on the server and applying them on the client.

### 7.1 `[IdentityOut]` — Auto-increment Primary Key Write-back

`IEntityServiceAsync<T>`'s `InsertAsync` / `BatchInsertAsync` are already annotated with `[IdentityOut]` by default. After calling, the Id is automatically written back:

```csharp
var user = new User { UserName = "alice" };
await userService.InsertAsync(user);
Console.WriteLine($"New user Id = {user.Id}");  // Id has been written back

var orders = new List<Order> { /* ... */ };
await orderService.BatchInsertAsync(orders);
foreach (var o in orders)
    Console.WriteLine($"OrderNo={o.OrderNo}, Id={o.Id}");  // Each Id has been written back
```

> **Dependency**: `IdentityOutAttribute` resolves the Identity column through `TableInfoProvider.Instance`. Both client and server must register it (`LiteOrm` main library's `LiteOrmCoreInitializer` initializes it automatically).

### 7.2 `[CopyableOut]` — Full Object Write-back

Applicable to parameter types that implement the `ICopyable` interface. The server returns the parameter object itself directly, and the client copies it entirely to the original object via `ICopyable.CopyFrom`.

```csharp
public class CopyableUser : ICopyable
{
    public long Id { get; set; }
    public string Name { get; set; }
    public DateTime CreatedAt { get; set; }

    public void CopyFrom(object other)
    {
        var src = (CopyableUser)other;
        Id = src.Id;
        Name = src.Name;
        CreatedAt = src.CreatedAt;
    }
}

public interface ICopyableUserService
{
    Task CreateAsync([CopyableOut(typeof(CopyableUser))] CopyableUser user);
}
```

### 7.3 `ArgumentMode` Enum

| Value | Description | `ReturnType` Meaning |
|-------|-------------|----------------------|
| `Single` (default) | Single parameter write-back | The type of the write-back value |
| `Collection` | Iterates `IEnumerable`/`IList`, calling handler per item | Write-back value type for **each element** (framework automatically wraps as `List<ReturnType>` for serialization) |

### 7.4 Custom Write-back Handler

Implement the `IArgumentOutHandler` interface (in the `LiteOrm.Common` namespace), and mark the parameter with `[ArgumentOut(typeof(YourHandler), typeof(ReturnType))]`:

```csharp
using LiteOrm.Common;

public class TimestampOutHandler : IArgumentOutHandler
{
    public Type ReturnType { get; }

    // Constructor must accept a Type parameter (the framework passes attribute.ReturnType)
    public TimestampOutHandler(Type returnType) { ReturnType = returnType; }

    // Server: extract the value to send back from the parameter object
    public object GenerateReturnValue(object argument)
    {
        var entity = (MyEntity)argument;
        return entity.UpdatedAt;   // Return the server-generated timestamp
    }

    // Client: apply the write-back value to the original parameter object (keeping the reference unchanged)
    public void WriteBack(object originalArg, object returnValue)
    {
        var entity = (MyEntity)originalArg;
        entity.UpdatedAt = (DateTime)returnValue;
    }
}

// Usage
public interface IMyService
{
    Task InsertAsync([ArgumentOut(typeof(TimestampOutHandler), typeof(DateTime))] MyEntity entity);
}
```

**Handler instantiation rules**:

1. If the attribute itself directly implements `IArgumentOutHandler` (e.g. `[IdentityOut]`, `[CopyableOut]`), use the attribute instance itself
2. Otherwise, prefer resolving `HandlerType` from the DI container
3. If DI resolution fails, create via `(Type returnType)` constructor

> **Note**: The argument to `GenerateReturnValue` is a **deserialized copy generated on the server**; modifications to it do not affect the client. Write-back can only be done through return value + `WriteBack`.

---

## 8. Custom Transport Layer

Beyond the default HTTP transport, you can implement custom transports based on named pipes, gRPC, message queues, etc.

### 8.1 `IRemoteServiceTransport` Interface

The base interface for all transport layer implementations, containing only the invocation method — Connect/session management is no longer part of the transport layer:

```csharp
public interface IRemoteServiceTransport
{
    Task<RemoteInvocationResponse> InvokeAsync(
        RemoteInvocationRequest request, CancellationToken cancellationToken = default);
}
```

Authentication tickets are written to the request header inside `InvokeAsync` by `ICredentialsResolver`; the transport layer no longer maintains a separate Connect session.

### 8.2 `JsonRemoteServiceTransport` Abstract Base Class (Recommended)

In the `LiteOrm.Remote` namespace, handles request/response serialization and deserialization via `System.Text.Json`. **Custom transport layers should prefer inheriting from this class**, only needing to implement one abstract method:

```csharp
public abstract class JsonRemoteServiceTransport : IRemoteServiceTransport
{
    // Already implemented: serialize request → call GetResponseJsonAsync → deserialize response
    public virtual async Task<RemoteInvocationResponse> InvokeAsync(
        RemoteInvocationRequest request, CancellationToken cancellationToken = default);

    // Subclass must implement: send the JSON string to the remote, return the response JSON string
    public abstract Task<string> GetResponseJsonAsync(
        string requestJson, CancellationToken cancellationToken = default);
}
```

**Built-in serialization config**: `UnsafeRelaxedJsonEscaping` + `PropertyNameCaseInsensitive = true`.

**Inheritance example** (named pipe based):

```csharp
using LiteOrm.Common;

public class NamedPipeTransport : JsonRemoteServiceTransport
{
    private readonly string _pipeName;
    public NamedPipeTransport(string pipeName) => _pipeName = pipeName;

    public override async Task<string> GetResponseJsonAsync(
        string requestJson, CancellationToken cancellationToken = default)
    {
        using var client = new NamedPipeClientStream(".", _pipeName);
        await client.ConnectAsync(cancellationToken);
        var bytes = Encoding.UTF8.GetBytes(requestJson);
        await client.WriteAsync(bytes.AsMemory(0, bytes.Length), cancellationToken);
        // Read response JSON ...
        return responseJson;
    }
}

opts.Transport = new NamedPipeTransport("liteorm-remote");
```

### 8.3 Default HTTP Transport (`HttpRemoteServiceTransport`)

Built-in subclass of `JsonRemoteServiceTransport`, based on `HttpClient`. Configure via `RemoteServiceUri` + `ConfigureHttpClient` (see [Section 4.2](#42-client-configuration-liteormremoteoptions)).

The constructor accepts an `ICredentialsResolver?`; in `GetResponseJsonAsync` it obtains the ticket via `GetTicketAsync` and writes it to the HTTP request header using `TicketHeaderName` (default `Authorization`) and `TicketFormat` (default `Bearer {0}`):

```csharp
public sealed class HttpRemoteServiceTransport : JsonRemoteServiceTransport
{
    public string TicketHeaderName { get; set; } = "Authorization";   // ticket request header name
    public string TicketFormat { get; set; } = "Bearer {0}";          // ticket format template

    public HttpRemoteServiceTransport(HttpClient httpClient,
        ICredentialsResolver? credentialsResolver = null,
        string requestUri = "api/remote/invoke");
}
```

### 8.4 Fully Custom Transport

Implement `IRemoteServiceTransport` directly (without inheriting `JsonRemoteServiceTransport`), handling serialization yourself:

```csharp
public class MyTransport : IRemoteServiceTransport
{
    public Task<RemoteInvocationResponse> InvokeAsync(
        RemoteInvocationRequest request, CancellationToken cancellationToken)
    {
        // Must handle request serialization, transport, and response deserialization on your own
        // Tickets can be obtained at call time via an ICredentialsResolver injected through the constructor
    }
}

opts.Transport = new MyTransport();
```

---

## 9. Serialization Constraints

Remote service invocation **completely relies on JSON serialization of input parameters and return values**. Understanding the following constraints helps avoid common pitfalls.

| Constraint | Description |
|------------|-------------|
| **Loss of reference semantics** | Parameter objects are deserialized new instances on the server; modifications to them are not automatically reflected back to the client. Use `[ArgumentOut]` attributes when write-back is needed |
| **Circular references not supported** | `System.Text.Json` does not support circular references by default; parameter/return value object graphs must be tree-shaped |
| **Types must be serializable** | Parameter and return value types must be public, have a parameterless constructor, and public readable/writable properties. Private fields and read-only collections do not participate in serialization |
| **`CancellationToken` not serialized** | The cancellation token is passed end-to-end by the transport layer as call context and does not appear in `Arguments` |
| **`Expr` parameters serialized by declared type** | Lambda expressions written in business code are **first converted to `Expr` derived classes** in the client process by `LambdaExprConverter.ToLogicExpr` before transmission. `Expression<Func<T,bool>>` itself is never serialized |

For the JSON structure of requests and responses, see [Expression Serialization](../extensibility/expr-serialization.en.md) and the source code `LiteOrm.Common/Remote/RemoteInvocationMessage.cs`.

---

## 10. Notes

1. **`ForEachAsync` is not supported for remote calls**: Streaming iteration requires continuous data return, which the remote protocol does not support; throws `NotSupportedException`
2. **`CancellationToken` transparent passing**: The cancellation token is not serialized; it is passed end-to-end by the transport layer
3. **Client and server must register the same `TableInfoProvider.Instance`**: `IdentityOutAttribute` resolves the Identity column through `TableInfoProvider.Instance`, with no reflection fallback
4. **`ServiceName` consistency**: When both ends enable `AutoRegisterEntityServices`, the framework ensures consistency automatically; when manually registering custom names, both ends must call `TypeResolverHelper.Register`
5. **Generic service interfaces**: `DefaultTypeResolver` uses the CLR name format `Foo`1` to look up open generics, avoiding conflicts with non-generic types of the same name
6. **Base interface method inheritance**: Methods declared in the service type and all its base interfaces can be invoked; throws `AmbiguousMatchException` on duplicate method keys
7. **Castle DynamicProxy compatibility**: When intercepting methods inherited from base interfaces, the framework automatically resolves the most derived service interface

### Comparison with Local Services

| Dimension | Local Service | Remote Service |
|-----------|---------------|----------------|
| Registration | `RegisterLiteOrm` auto-scans `[Service]` | `AddLiteOrmRemote` + proxy registration |
| Invocation | Direct reflection call | Dynamic proxy interception + HTTP forwarding |
| Transactions | `[Transaction]` AOP | Cross-process transactions not supported (see [Transactions Guide](../di/transactions.en.md)) |
| `ForEachAsync` | Streaming iteration | Throws `NotSupportedException` |
| Parameter write-back | Direct object modification | Serialized write-back via `OutArguments` |
| Exception propagation | Original exception | `RemoteInvocationResponse.Error` carries exception info |

---

## 11. Features and Advantages

| Feature | Description |
|---------|-------------|
| **Zero intrusion** | Business code requires no changes — local and remote calls are written identically; only the registration method changes |
| **Interface as contract** | The service interface definition itself is the API protocol; no need to write Controllers, DTO mappings, or OpenAPI docs |
| **Auto Identity write-back** | `[IdentityOut]` attribute automatically handles auto-increment primary key write-back; batch insert supports collection mode write-back |
| **Flexible transport layer** | Built-in HTTP transport; quickly implement named pipe, gRPC, and other custom transports by inheriting `JsonRemoteServiceTransport` |
| **Smart type resolution** | `$type` wrapping strategy automatically handles parameter type polymorphism; `TypeResolverHelper` supports custom service name registration |
| **Auto-registration** | `AutoRegisterEntityServices` enabled by default; scans `[Service]` attribute to automatically complete name mapping and proxy registration |
| **Progressive evolution** | Smoothly evolve from a monolithic app (`RegisterLiteOrm`) to frontend-backend separation (`AddLiteOrmRemote`) without changing service interface definitions |

---

## Related Links

- [Configuration Reference](../reference/configuration-reference.en.md) — Full documentation for `RegisterLiteOrm` / `AddLiteOrmRemote`
- [Expression Guide](../core-usage/expr-guide.en.md) — Lambda condition queries, also applicable to remote calls
- [Expression Serialization](../extensibility/expr-serialization.en.md) — Serialization mechanism for `Expr` expression trees
- [RemoteServiceDemo.cs](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo/Demos/RemoteServiceDemo.cs) — 13 typical client operation scenarios
