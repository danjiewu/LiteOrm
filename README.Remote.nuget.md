# LiteOrm.Remote

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

`LiteOrm.Remote` is the client-side package for LiteOrm remote service invocation. It creates dynamic proxies for `[Service]` interfaces and forwards calls over HTTP to a `LiteOrm.Remote.Server` endpoint.

### Installation

```bash
dotnet add package LiteOrm.Remote
```

Requires .NET 8.0+ or .NET Standard 2.0 (.NET Framework 4.6.1+), `LiteOrm.Common`, `Castle.Core`, `Castle.Core.AsyncInterceptor`, and a running `LiteOrm.Remote.Server` endpoint.

### Quick Start

```csharp
builder.Services.AddLiteOrmRemote(opts =>
{
    opts.RemoteServiceUri = new Uri("http://localhost:5000");
});

// Resolve a [Service] interface and call it like a local service
var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
await userService.InsertAsync(new User { UserName = "alice" });
```

`AutoRegisterEntityServices` defaults to `true`, so `[Service]` interfaces are registered automatically.

### Highlights

- Transparent RPC through dynamic proxies; `ArgumentOut` values are written back automatically.
- Supports optional authentication via `ICredentialsResolver` / `StaticCredentialsResolver` (API Key or username/password sign-in) and a pluggable `IRemoteServiceTransport`.

### Documentation

- [Remote Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/remote-service.en.md)
- [GitHub Repository](https://github.com/danjiewu/LiteOrm)
- [Server Package: LiteOrm.Remote.Server](https://www.nuget.org/packages/LiteOrm.Remote.Server)

### License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)

---

## 中文版本

`LiteOrm.Remote` 是 LiteOrm 远程服务调用的客户端包。它为 `[Service]` 接口生成动态代理，通过 HTTP 将调用转发到 `LiteOrm.Remote.Server` 端点。

### 安装

```bash
dotnet add package LiteOrm.Remote
```

需要 .NET 8.0+ 或 .NET Standard 2.0（兼容 .NET Framework 4.6.1+），依赖 `LiteOrm.Common`、`Castle.Core`、`Castle.Core.AsyncInterceptor`，并需要运行中的 `LiteOrm.Remote.Server` 端点。

### 快速入门

```csharp
builder.Services.AddLiteOrmRemote(opts =>
{
    opts.RemoteServiceUri = new Uri("http://localhost:5000");
});

// 解析 [Service] 接口并像本地服务一样调用
var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
await userService.InsertAsync(new User { UserName = "alice" });
```

`AutoRegisterEntityServices` 默认为 `true`，`[Service]` 接口会自动注册。

### 主要特性

- 动态代理透明 RPC；`ArgumentOut` 标识值自动回写。
- 可选鉴权：通过 `ICredentialsResolver` / `StaticCredentialsResolver` 支持 API Key 或用户名密码登录；传输层可通过 `IRemoteServiceTransport` 替换。

### 文档与资源

- [远程服务文档](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/remote-service.md)
- [GitHub 仓库](https://github.com/danjiewu/LiteOrm)
- [服务端包：LiteOrm.Remote.Server](https://www.nuget.org/packages/LiteOrm.Remote.Server)

### 开源协议

[MIT 协议](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
