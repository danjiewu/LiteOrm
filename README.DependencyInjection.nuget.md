# LiteOrm.DependencyInjection

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

`LiteOrm.DependencyInjection` is the DI/AOP integration layer for LiteOrm. It switches the host container to Autofac, scans `[AutoRegister]` types, applies Castle DynamicProxy interception, and registers LiteOrm core services, entity services, and DAOs automatically.

### Installation

```bash
dotnet add package LiteOrm.DependencyInjection
```

Requires .NET 8.0+ or .NET Standard 2.0 (.NET Framework 4.6.1+). References `Autofac`, `Castle.Core`, `Castle.Core.AsyncInterceptor`, `LiteOrm`, and `LiteOrm.Common`.

### Quick Start

Configure the `LiteOrm` section in `appsettings.json` (data sources, provider, connection strings), then:

```csharp
using LiteOrm.DependencyInjection;

// ASP.NET Core
builder.Host.RegisterLiteOrm();

// Console app
var host = Host.CreateDefaultBuilder(args).RegisterLiteOrm().Build();
```

`RegisterLiteOrm()` must be called on `builder.Host` because it replaces the underlying container with Autofac. `[AutoRegister]` services, `IEntityService<T>` / `IEntityViewService<T>`, and `IObjectDAO<T>` / `IObjectViewDAO<T>` are then resolved from DI.

### Highlights

- Autofac container with MS DI bridge; explicit core service registration and scope tracking.
- `[AutoRegister]` scanning, AOP interception (`[Transaction]`, `[ServicePermission]`, `[ServiceLog]`), and startup schema synchronization.
- ❌ Not AOT-compatible (depends on Autofac and dynamic proxies).

### Documentation

- [Configuration & Registration Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/reference/configuration-reference.md)
- [GitHub Repository](https://github.com/danjiewu/LiteOrm)
- [Demo Project](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo)

### License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)

---

## 中文版本

`LiteOrm.DependencyInjection` 是 LiteOrm 的 DI/AOP 集成层。它将宿主容器切换为 Autofac，扫描 `[AutoRegister]` 类型，应用 Castle DynamicProxy 拦截，并自动注册 LiteOrm 核心服务、实体服务与 DAO。

### 安装

```bash
dotnet add package LiteOrm.DependencyInjection
```

需要 .NET 8.0+ 或 .NET Standard 2.0（兼容 .NET Framework 4.6.1+），依赖 `Autofac`、`Castle.Core`、`Castle.Core.AsyncInterceptor`、`LiteOrm` 与 `LiteOrm.Common`。

### 快速入门

在 `appsettings.json` 中配置 `LiteOrm` 节点（数据源、提供程序、连接串），然后：

```csharp
using LiteOrm.DependencyInjection;

// ASP.NET Core
builder.Host.RegisterLiteOrm();

// 控制台应用
var host = Host.CreateDefaultBuilder(args).RegisterLiteOrm().Build();
```

`RegisterLiteOrm()` 必须调用在 `builder.Host` 上，因为它会将底层容器替换为 Autofac。之后可直接从 DI 解析 `[AutoRegister]` 服务、`IEntityService<T>` / `IEntityViewService<T>` 与 `IObjectDAO<T>` / `IObjectViewDAO<T>`。

### 主要特性

- Autofac 容器与 MS DI 桥接；核心服务显式注册并支持作用域跟踪。
- 支持 `[AutoRegister]` 扫描、AOP 拦截（`[Transaction]`、`[ServicePermission]`、`[ServiceLog]`）与启动时表结构同步。
- ❌ 不支持 AOT（依赖 Autofac 与动态代理）。

### 文档与资源

- [配置与注册文档](https://github.com/danjiewu/LiteOrm/blob/master/docs/reference/configuration-reference.md)
- [GitHub 仓库](https://github.com/danjiewu/LiteOrm)
- [Demo 项目](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo)

### 开源协议

[MIT 协议](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
