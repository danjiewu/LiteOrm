# LiteOrm.Remote.Server

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

`LiteOrm.Remote.Server` is the server-side package for LiteOrm remote service invocation. It receives HTTP calls from `LiteOrm.Remote` clients, resolves the `[Service]` from DI, invokes the method, and returns the result with identity/out values.

### Installation

```bash
dotnet add package LiteOrm.Remote.Server
```

Requires .NET 8.0+ and `Microsoft.AspNetCore.App`. Clients should use `LiteOrm.Remote` for protocol compatibility.

### Quick Start

```csharp
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Host.RegisterLiteOrm();
builder.Services.AddRemoteServer();

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // also maps api/remote/signin
app.Run();
```

### Highlights

- **Zero-controller exposure**: one endpoint dispatches all `[Service]` interfaces resolved from DI.
- **Interceptors**: register `IRemoteInvocationInterceptor` for authentication, authorization, auditing, or short-circuiting.
- **Optional unified authentication**: configure `RemoteServerOptions.Authentication.ValidateApiKey` / `ValidateCredentials` and call `app.UseRemoteAuthentication()`; disabled by default.
- **Shared with MCP**: the same package provides `AddLiteOrmMcp` / `MapLiteOrmMcp` hosting extensions.

### Documentation

- [Remote Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/remote-service.en.md)
- [MCP Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.en.md)
- [GitHub Repository](https://github.com/danjiewu/LiteOrm)
- [Client Package: LiteOrm.Remote](https://www.nuget.org/packages/LiteOrm.Remote)

### License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)

---

## 中文版本

`LiteOrm.Remote.Server` 是 LiteOrm 远程服务调用的服务端包。它接收 `LiteOrm.Remote` 客户端通过 HTTP 发起的调用，从 DI 解析 `[Service]` 实现、执行方法并返回结果（含标识值/out 参数回写）。

### 安装

```bash
dotnet add package LiteOrm.Remote.Server
```

需要 .NET 8.0+ 与 `Microsoft.AspNetCore.App`；客户端应使用 `LiteOrm.Remote` 以保证协议一致。

### 快速入门

```csharp
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Host.RegisterLiteOrm();
builder.Services.AddRemoteServer();

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // 同时映射 api/remote/signin
app.Run();
```

### 主要特性

- **零 Controller 暴露**：单个端点分发所有从 DI 解析的 `[Service]` 接口。
- **请求拦截器**：注册 `IRemoteInvocationInterceptor` 可完成认证、授权、审计或短路请求。
- **可选统一鉴权**：在 `RemoteServerOptions.Authentication` 配置 `ValidateApiKey` / `ValidateCredentials` 并调用 `app.UseRemoteAuthentication()`；默认关闭。
- **同时支持 MCP 宿主**：同一包提供 `AddLiteOrmMcp` / `MapLiteOrmMcp` 扩展。

### 文档与资源

- [远程服务文档](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/remote-service.md)
- [MCP 服务文档](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.md)
- [GitHub 仓库](https://github.com/danjiewu/LiteOrm)
- [客户端包：LiteOrm.Remote](https://www.nuget.org/packages/LiteOrm.Remote)

### 开源协议

[MIT 协议](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
