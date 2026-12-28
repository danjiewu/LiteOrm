# LiteOrm

> 一个轻量级、高性能的 .NET ORM 框架

[![NuGet](https://img.shields.io/nuget/v/LiteOrm.svg)](https://www.nuget.org/packages/LiteOrm/)
[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

<p align="center">
  <img src="docs/assets/logo/logo.svg" alt="LiteOrm 标志" width="220">
</p>

***

## 📖 Language / 语言

**[English](./README.en.md)** | **中文**

***

## 📚 文档导航

LiteOrm 兼顾微型 ORM 的执行效率和完整 ORM 的易用性，适合对性能敏感且又需要灵活处理复杂 SQL 的业务场景。

建议从**文档中心**进入，按学习路径阅读完整文档：

**官网主页**：[https://danjiewu.github.io/LiteOrm/](https://danjiewu.github.io/LiteOrm/) ｜ 本地文档导航：**[docs/README.md](./docs/README.md)**

- **入门篇**：快速完成安装、注册和第一个可运行示例
- **核心使用篇**：实体映射、Expr / 查询指南、CRUD、关联查询、Lambda 与 Expr 组合
- **高级特性篇**：事务、分表、性能、窗口函数、权限过滤、日志诊断、远程服务
- **扩展开发篇**：表达式扩展、Expr 序列化、前端 `QueryString` / 原生 `Expr` 查询接入、国产数据库方言

快速入门示例见 [docs/getting-started](./docs/getting-started/first-example.md)，各 API 速查见 [API 索引](./docs/reference/api-index.md)。

## 🎯 核心特性

- **极速性能**：性能接近原生 Dapper，远超 EF Core
- **多数据库支持**：SQL Server、MySQL、Oracle、PostgreSQL、SQLite；内置达梦、人大金仓、华为 GaussDB、OceanBase、TiDB、GreatDB 等国产 / 兼容数据库方言
- **灵活查询**：Lambda、`Expr`、`ExprString` 三种查询方式
- **自动关联**：通过特性实现无损的 JOIN 查询，无需手写 SQL
- **声明式事务**：`[Transaction]` 特性实现 AOP 事务管理
- **日志与诊断**：`ServiceLog`、`Log` 特性及慢查询日志
- **动态分表**：`IArged` 接口支持分表路由
- **异步支持**：完整的 async/await 支持
- **类型安全**：强类型泛型接口，编译时类型检查

## 📋 环境要求

- **.NET 8.0+** / **.NET Standard 2.0**（兼容 .NET Framework 4.6.1+）
- **依赖库**：Autofac、Castle.Core
- **支持的数据库**：SQL Server 2012+、Oracle 12c+、PostgreSQL、MySQL 8.0+、SQLite、达梦（DM）、人大金仓（KingbaseES）、华为 GaussDB / openGauss、OceanBase、TiDB、GreatDB

  > 目标数据库版本较旧时可能需要自定义分页，参见[自定义分页](./docs/advanced-topics/custom-paging.md)。

## 📦 包与安装

| 包 | 说明 |
|----|------|
| `LiteOrm` | 核心库 |
| `LiteOrm.DependencyInjection` | DI 注册（`RegisterLiteOrm`）与 AOP 支持 |
| `LiteOrm.Remote` | Remote 客户端 |
| `LiteOrm.Remote.Server` | Remote 服务端 |

```bash
dotnet add package LiteOrm
dotnet add package LiteOrm.DependencyInjection   # DI 注册（RegisterLiteOrm）需要引用该包
```

## 🚀 快速开始

配置连接、注册 LiteOrm、定义实体与服务，以及首个可运行示例，见：

- [第一个完整示例（DI 扩展）](./docs/getting-started/first-example-di.md)
- [第一个完整示例（手动构造，无 DI）](./docs/getting-started/first-example-manual.md)

## ⚡ 性能基准

基于 LiteOrm.Benchmark 项目的最新对比测试结果（.NET 11.0.0 / .NET SDK 11.0.100, Linux Ubuntu 24.04.5 LTS, Intel Xeon Platinum 8358P CPU 2.60GHz, MySQL）：

### 插入性能对比（ms）

| 框架          |    100 条 |    1000 条 |   10000 条 |
|:---------- | -------: | --------: | --------: |
| **LiteOrm** |     5.31 | **18.59** | **160.70** |
| SqlSugar    |     5.64 |     36.51 |     327.63 |
| FreeSql     |     5.81 |     35.84 |     324.29 |
| EF Core     |    18.96 |    153.99 |   1,659.39 |
| Dapper      | **4.87** |     25.76 |     225.72 |

### 更新性能对比（ms）

| 框架          |    100 条 |    1000 条 |    10000 条 |
|:---------- | -------: | --------: | ---------: |
| **LiteOrm** | **5.62** | **28.25** | **251.49** |
| SqlSugar    |     8.09 |     57.56 |     536.66 |
| FreeSql     |     7.68 |     68.29 |     482.68 |
| EF Core     |    16.36 |    127.36 |   1,206.36 |
| Dapper      |     5.79 |     38.60 |     346.54 |

### Upsert 性能对比（ms）

| 框架          |    100 条 |    1000 条 |    10000 条 |
|:---------- | -------: | --------: | ---------: |
| LiteOrm     |     6.40 | **25.58** | **224.00** |
| SqlSugar    |     9.38 |    112.12 |   6,449.19 |
| FreeSql     |     6.16 |     32.30 |     241.43 |
| EF Core     |    18.65 |    134.49 |   1,335.30 |
| Dapper      | **5.56** |     34.61 |     296.34 |

### 关联查询性能对比（ms）

| 框架          |    100 条 |   1000 条 |   10000 条 |
|:---------- | -------: | -------: | --------: |
| **LiteOrm** | **1.01** | **7.10** | **64.42** |
| SqlSugar    |     2.06 |    21.70 |    154.72 |
| FreeSql     |     1.69 |    10.27 |    108.03 |
| EF Core     |     2.86 |    13.63 |    159.55 |
| Dapper      |     1.41 |     8.77 |     86.06 |

### 投影查询性能对比（SearchAs，ms）

| 框架          |    100 条 |    1000 条 |   10000 条 |
|:---------- | -------: | --------: | --------: |
| **LiteOrm** | **0.61** |     2.02 | **13.25** |
| SqlSugar    |     0.79 |     2.23 |     17.88 |
| FreeSql     |     0.84 |     3.29 |     38.20 |
| EF Core     |     1.03 |     2.80 |     14.42 |
| Dapper      |     0.62 | **1.97** |     20.66 |

### 字典投影性能对比（SearchAsDict，ms）

| 框架          |    100 条 |    1000 条 |   10000 条 |
|:---------- | -------: | --------: | --------: |
| **LiteOrm** | **0.42** | **1.90** | **13.41** |
| SqlSugar    |     1.03 |     5.29 |     53.36 |
| FreeSql     |     0.76 |     2.72 |     31.33 |
| Dapper      |     0.62 |     1.98 |     18.53 |
| EF Core     |        — |        — |        — |

> 注：EF Core 未参与 SearchAsDict 基准。

### 内存分配对比（1000 条数据，KB）

| 框架          |         插入 |           更新 |       Upsert |       关联查询 |   SearchAs | SearchAsDict |
|:---------- | ---------: | -----------: | -----------: | ---------: | ---------: | -----------: |
| **LiteOrm** | **1,616.29** | **2,082.91** | **2,174.85** | **197.99** | **158.35** |       409.45 |
| SqlSugar    |   8,666.62 |    14,536.15 |    41,561.77 |   9,312.02 |     183.25 |     2,286.73 |
| FreeSql     |  11,283.48 |    14,596.98 |     4,420.56 |   1,305.37 |     444.55 |       671.13 |
| EF Core     |  32,021.64 |    23,402.31 |    25,945.54 |   9,450.03 |   1,739.98 |            — |
| Dapper      |   5,372.03 |     6,407.45 |     5,915.27 |     667.94 |     172.36 | **216.15** |

> 📊 详细的性能基准报告见 [LiteOrm.Benchmark](./LiteOrm.Benchmark/LiteOrm.Benchmark.OrmBenchmark-report-github.md)

## 📚 文档与示例

| 资源 | 说明 |
|:--- |:--- |
| [文档中心](./docs/README.md) | 按学习路径组织的中英文文档导航 |
| [English Docs Hub](./docs/README.md) | Bilingual docs hub organized by learning path |
| [API 索引](./docs/reference/api-index.md) | 按使用场景整理的接口与能力入口 |
| [AI 使用指南](./docs/reference/ai-guide.md) | 面向 AI 和快速查阅场景的附录 |
| [变更日志](./docs/CHANGELOG.md) | 按版本号记录的功能性变更 |
| [Demo 项目](./LiteOrm.Demo/) | 主要特性的演示工程 |
| [性能报告](./LiteOrm.Benchmark/) | 详细的性能基准测试报告 |
| [单元测试](./LiteOrm.Tests/) | 行为与回归测试覆盖 |

## 🤝 贡献与反馈

如发现问题或有改进建议，欢迎提交 [Issue](https://github.com/danjiewu/LiteOrm/issues) 或 [Pull Request](https://github.com/danjiewu/LiteOrm/pulls)。

## 📄 开源协议

基于 [MIT](LICENSE) 协议发布。