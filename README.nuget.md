# LiteOrm

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

LiteOrm is a lightweight, high-performance .NET ORM combining micro-ORM speed with full-ORM ergonomics.

### Features

- **Multi-database**: SQL Server, MySQL, Oracle, PostgreSQL, SQLite, plus built-in dialects for Dameng, KingbaseES, GaussDB/openGauss, OceanBase, TiDB, and GreatDB.
- **Flexible querying**: Lambda, `Expr`, and `ExprString` share one expression tree.
- **Full ORM capabilities**: attribute-based JOINs, `[Transaction]` AOP transactions, `IArged` sharding, async APIs, and strong-typed services/DAOs.
- **NativeAOT friendly**: `net8.0`/`net10.0`/`net11.0` targets are AOT-compatible; `LiteOrm.Generators` supplies compile-time registration, and `Expr` JSON uses source generation.
- **Optional DI/AOP**: use plain `AddLiteOrm()` or add `LiteOrm.DependencyInjection` for Autofac and AOP.

### Requirements & Installation

- .NET 8.0+ or .NET Standard 2.0 (.NET Framework 4.6.1+)

```bash
dotnet add package LiteOrm
```

`LiteOrm` references `LiteOrm.Common`.

### Quick Start

```csharp
using LiteOrm;
using LiteOrm.Common;
using Microsoft.Data.Sqlite;

using var liteOrm = new LiteOrmContext()
    .AddDataSource<SqliteConnection>("main", "Data Source=app.db", @default: true, syncTable: true);
using var session = liteOrm.CreateSession();
var userDao = new ObjectDAO<User>(session);
var viewDao = new ObjectViewDAO<User>(session);

var user = new User { UserName = "admin", Age = 18 };
await userDao.InsertAsync(user);
var loaded = await viewDao.GetObject(user.Id).FirstOrDefaultAsync();
var adults = await viewDao.Search(Expr.Prop(nameof(User.Age)) > 18).ToListAsync();
```

With DI, call `builder.Services.AddLiteOrm()` (reads the `LiteOrm` configuration section). For automatic session management, declarative transactions, and logging, use [LiteOrm.DependencyInjection](https://www.nuget.org/packages/LiteOrm.DependencyInjection).

### Documentation

- [Docs Hub](https://github.com/danjiewu/LiteOrm/blob/master/docs/README.md)
- [GitHub Repository](https://github.com/danjiewu/LiteOrm)
- [Demo Project](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo)

### License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)

---

## 中文版本

LiteOrm 是一个轻量级、高性能的 .NET ORM 框架，兼顾微型 ORM 的执行效率与完整 ORM 的易用性。

### 核心特性

- **多数据库支持**：SQL Server、MySQL、Oracle、PostgreSQL、SQLite，内置达梦、人大金仓、GaussDB/openGauss、OceanBase、TiDB、GreatDB 等方言。
- **灵活查询**：Lambda、`Expr`、`ExprString` 统一收敛到同一表达式树。
- **完整 ORM 能力**：特性驱动 JOIN、`[Transaction]` AOP 事务、`IArged` 动态分表、完整异步接口与强类型服务/DAO。
- **NativeAOT 友好**：`net8.0`/`net10.0`/`net11.0` 目标兼容 AOT；`LiteOrm.Generators` 提供编译期注册，`Expr` JSON 使用源生成序列化。
- **可选 DI/AOP**：使用基础库 `AddLiteOrm()`，或添加 `LiteOrm.DependencyInjection` 获得 Autofac 与 AOP 能力。

### 环境要求与安装

- .NET 8.0+ 或 .NET Standard 2.0（兼容 .NET Framework 4.6.1+）

```bash
dotnet add package LiteOrm
```

`LiteOrm` 会自动引用 `LiteOrm.Common`。

### 快速入门

```csharp
using LiteOrm;
using LiteOrm.Common;
using Microsoft.Data.Sqlite;

using var liteOrm = new LiteOrmContext()
    .AddDataSource<SqliteConnection>("main", "Data Source=app.db", @default: true, syncTable: true);
using var session = liteOrm.CreateSession();
var userDao = new ObjectDAO<User>(session);
var viewDao = new ObjectViewDAO<User>(session);

var user = new User { UserName = "admin", Age = 18 };
await userDao.InsertAsync(user);
var loaded = await viewDao.GetObject(user.Id).FirstOrDefaultAsync();
var adults = await viewDao.Search(Expr.Prop(nameof(User.Age)) > 18).ToListAsync();
```

使用 DI 时调用 `builder.Services.AddLiteOrm()`（读取 `LiteOrm` 配置节点）。如需自动会话管理、声明式事务与日志等能力，请使用 [LiteOrm.DependencyInjection](https://www.nuget.org/packages/LiteOrm.DependencyInjection)。

### 文档与资源

- [文档中心](https://github.com/danjiewu/LiteOrm/blob/master/docs/README.md)
- [GitHub 仓库](https://github.com/danjiewu/LiteOrm)
- [Demo 项目](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Demo)

### 开源协议

[MIT 协议](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
