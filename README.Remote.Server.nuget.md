# LiteOrm.Remote.Server

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## 📖 English Version

LiteOrm.Remote.Server is the **server-side** package of LiteOrm's remote service invocation. It receives HTTP calls dispatched by `LiteOrm.Remote` clients, resolves the target service from the DI container, executes the method, and returns the result (including identity write-back values).

### When to Use

- You want to host a centralized data-access layer that multiple frontend apps can call.
- You need to keep database access and connection strings entirely server-side.
- You want to expose LiteOrm-based `IEntityService<T>` / custom `[Service]` interfaces over HTTP without writing controllers manually.

### Requirements

- **.NET 8.0+** (server-side only; ASP.NET Core based)
- **Dependencies**: `LiteOrm.Common`, `Microsoft.AspNetCore.App`
- Clients must use **`LiteOrm.Remote`** to ensure protocol compatibility

### Installation

```bash
dotnet add package LiteOrm.Remote.Server
```

### Quick Start

```csharp
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Host.RegisterLiteOrm();        // Register the LiteOrm core framework
builder.Services.AddRemoteServer();    // Register the remote server

var app = builder.Build();
app.MapRemoteInvokeEndpoint();         // Map the remote invocation endpoint
app.Run();
```

Authentication is optional and shared by `LiteOrm.Remote`, `liteorm-cli`, and MCP clients. Configure API Key and/or username/password validators in `AddRemoteServer` and call `app.UseRemoteAuthentication()`:

```csharp
builder.Services.AddRemoteServer(options =>
{
    options.Authentication.ValidateApiKey = (apiKey, ct) =>
        ValueTask.FromResult(apiKey == "alice-key" ? CreateUserPrincipal("alice", "LiteOrmUser") : null);
    options.Authentication.ValidateCredentials = (credentials, ct) =>
        ValueTask.FromResult(credentials.Username == "alice" && credentials.Password == "pwd"
            ? CreateUserPrincipal("alice", "LiteOrmUser") : null);
});

var app = builder.Build();
app.UseRemoteAuthentication(); // validates X-Api-Key or Authorization: Bearer tickets
app.MapRemoteInvokeEndpoint(); // also maps api/remote/signin
app.Run();
```

> If neither validator is configured, authentication is disabled and anonymous access keeps the previous behavior. `AllowAnonymous = true` allows anonymous requests while still populating `HttpContext.User` when credentials are present.

### How It Works

1. Client sends a `RemoteInvocationRequest` (service name + method + arguments) via HTTP.
2. Server resolves `ServiceName` to a concrete type via `TypeResolverHelper`, gets the instance from DI.
3. Server invokes the method, collects `ArgumentOut` write-back values, and returns a `RemoteInvocationResponse`.
4. Client proxy writes back identity / out parameters and completes the task.

### Highlights

- **Zero-Controller Exposure**: no need to write controllers per service; one endpoint dispatches all `[Service]` interfaces.
- **Request Interceptors**: register `IRemoteInvocationInterceptor` in DI to authenticate, authorize, audit, or short-circuit requests before dispatch.
- **Optional Unified Authentication**: API Key (`X-Api-Key` by default, either sent directly or exchanged at `api/remote/signin` for a Data Protection protected Bearer ticket) or username/password sign-in; validators are delegates on `RemoteServerOptions.Authentication`, shared with `LiteOrm.Remote` and `liteorm-cli`; disabled by default.
- **Identity Write-back**: `ArgumentOutAttribute` + `IdentityArgumentOutHandler` return auto-generated identity values to the client automatically.
- **DI-Integrated**: services are resolved from the ASP.NET Core DI container, so scoped services and transactions work as expected.
- **Shared Protocol**: DTOs live in `LiteOrm.Common`, keeping client/server wire format in sync.

---

## 📖 中文版本

LiteOrm.Remote.Server 是 LiteOrm 远程服务调用的**服务端**包。它接收由 `LiteOrm.Remote` 客户端通过 HTTP 发起的调用，从 DI 容器解析目标服务实例、执行方法并返回结果（包含标识值回写）。

### 适用场景

- 希望集中部署数据访问层，供多个前端应用调用。
- 需要把数据库访问与连接串完全保留在服务端。
- 希望在不手写 Controller 的情况下，通过 HTTP 暴露基于 LiteOrm 的 `IEntityService<T>` 或自定义 `[Service]` 接口。

### 环境要求

- **.NET 8.0+**（仅服务端，基于 ASP.NET Core）
- **依赖库**：`LiteOrm.Common`、`Microsoft.AspNetCore.App`
- 客户端必须使用 **`LiteOrm.Remote`** 以保证协议一致

### 安装

```bash
dotnet add package LiteOrm.Remote.Server
```

### 快速入门

```csharp
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Host.RegisterLiteOrm();        // 注册 LiteOrm 主框架
builder.Services.AddRemoteServer();    // 注册远程服务端

var app = builder.Build();
app.MapRemoteInvokeEndpoint();         // 映射远程调用端点
app.Run();
```

鉴权为可选能力，`LiteOrm.Remote`、`liteorm-cli` 与 MCP 客户端共用同一套机制。在 `AddRemoteServer` 中配置 API Key / 用户名密码校验委托，并调用 `app.UseRemoteAuthentication()`：

```csharp
builder.Services.AddRemoteServer(options =>
{
    options.Authentication.ValidateApiKey = (apiKey, ct) =>
        ValueTask.FromResult(apiKey == "alice-key" ? CreateUserPrincipal("alice", "LiteOrmUser") : null);
    options.Authentication.ValidateCredentials = (credentials, ct) =>
        ValueTask.FromResult(credentials.Username == "alice" && credentials.Password == "pwd"
            ? CreateUserPrincipal("alice", "LiteOrmUser") : null);
});

var app = builder.Build();
app.UseRemoteAuthentication(); // 校验 X-Api-Key 或 Authorization: Bearer 票据
app.MapRemoteInvokeEndpoint(); // 同时映射 api/remote/signin
app.Run();
```

> 两种委托均未配置时不启用鉴权，保持原有匿名行为；`AllowAnonymous = true` 允许匿名访问，但携带有效凭据时仍会填充 `HttpContext.User`。

### 工作原理

1. 客户端通过 HTTP 发送 `RemoteInvocationRequest`（服务名 + 方法 + 参数）。
2. 服务端通过 `TypeResolverHelper` 将 `ServiceName` 解析为具体类型，从 DI 获取实例。
3. 服务端执行方法，收集 `ArgumentOut` 回写值，返回 `RemoteInvocationResponse`。
4. 客户端代理回写标识值 / out 参数，完成任务。

### 主要特性

- **零 Controller 暴露**：无需为每个服务编写 Controller；单个端点分发所有 `[Service]` 接口。
- **请求拦截器**：在 DI 中注册 `IRemoteInvocationInterceptor`，可在分发前完成认证、权限校验、审计或短路请求。
- **可选统一鉴权**：API Key（默认 `X-Api-Key`，可直接携带或通过 `api/remote/signin` 换取 Data Protection 保护的 Bearer 票据）或用户名/密码登录；校验委托配置在 `RemoteServerOptions.Authentication`，与 `LiteOrm.Remote`、`liteorm-cli` 共用，默认关闭。
- **标识值自动回写**：`ArgumentOutAttribute` + `IdentityArgumentOutHandler` 自动把生成的标识值返回给客户端。
- **DI 集成**：服务从 ASP.NET Core DI 容器解析，作用域服务与事务行为符合预期。
- **共享协议**：DTO 位于 `LiteOrm.Common`，客户端 / 服务端传输格式天然一致。

---

## 📚 相关资源 / Resources

- [LiteOrm 主仓库 / Main Repository](https://github.com/danjiewu/LiteOrm)
- [远程服务文档 / Remote Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/remote-service.md)
- [客户端包 / Client Package: LiteOrm.Remote](https://www.nuget.org/packages/LiteOrm.Remote)
- [Demo 项目 / Demo Project](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo)

## 📄 License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
