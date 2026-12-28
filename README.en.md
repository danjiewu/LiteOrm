# LiteOrm

> A lightweight, high-performance .NET ORM framework

[![NuGet](https://img.shields.io/nuget/v/LiteOrm.svg)](https://www.nuget.org/packages/LiteOrm/)
[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

<p align="center">
  <img src="docs/assets/logo/logo.svg" alt="LiteOrm logo" width="220">
</p>

***

## 📖 Language / 语言

**English** | **[中文](./README.md)**

***

## 📚 Documentation

LiteOrm combines micro-ORM speed with full-ORM ergonomics. It fits projects that need predictable performance while still handling rich SQL scenarios cleanly.

Start with the **docs hub**, then follow the learning-path navigation to read the full documentation:

**Homepage**: [https://danjiewu.github.io/LiteOrm/](https://danjiewu.github.io/LiteOrm/) ｜ Local docs nav: **[docs/README.en.md](./docs/README.en.md)**

- **Getting Started**: install, register, and run your first working example
- **Core Usage**: entity mapping, Expr / query guides, CRUD, associations, mixing Lambda with Expr
- **Advanced Topics**: transactions, sharding, performance, window functions, permission filtering, diagnostics, remote service
- **Extensibility**: expression extension, Expr serialization, frontend QueryString / native Expr integration, domestic database dialects

The quick-start examples live under [docs/getting-started](./docs/getting-started/first-example.en.md); for API lookup see the [API Index](./docs/reference/api-index.en.md).

## 🎯 Core Features

- **Ultra-Fast Performance**: Performance close to native Dapper, far exceeding EF Core
- **Multi-Database Support**: SQL Server, MySQL, Oracle, PostgreSQL, SQLite; built-in Dameng, KingbaseES, Huawei GaussDB / openGauss, OceanBase, TiDB, GreatDB dialects
- **Flexible Querying**: Lambda, `Expr`, and `ExprString` query methods
- **Automatic Associations**: Attribute-based, seamless JOIN queries without manual SQL
- **Declarative Transactions**: AOP transaction management via `[Transaction]`
- **Logging and Diagnostics**: `ServiceLog`, `Log`, and slow-query diagnostics
- **Dynamic Sharding**: Table routing via the `IArged` interface
- **Async Support**: Complete async/await support
- **Type Safety**: Strong-typed generic interfaces with compile-time type checking

## 📋 Requirements

- **.NET 8.0+** / **.NET Standard 2.0** (.NET Framework 4.6.1+ compatible)
- **Dependencies**: Autofac, Castle.Core
- **Supported databases**: SQL Server 2012+, Oracle 12c+, PostgreSQL, MySQL 8.0+, SQLite, Dameng (DM), KingbaseES, Huawei GaussDB / openGauss, OceanBase, TiDB, and GreatDB

  > Older database versions may require custom paging. See [Custom Paging](./docs/advanced-topics/custom-paging.en.md).

## 📦 Packages & Installation

| Package | Description |
|---------|-------------|
| `LiteOrm` | Core library |
| `LiteOrm.DependencyInjection` | DI registration (`RegisterLiteOrm`) and AOP support |
| `LiteOrm.Remote` | Remote client |
| `LiteOrm.Remote.Server` | Remote server |

```bash
dotnet add package LiteOrm
dotnet add package LiteOrm.DependencyInjection   # required for DI registration (RegisterLiteOrm)
```

## 🚀 Quick Start

For configuring the connection, registering LiteOrm, defining entities and services, and running the first example, see:

- [First Full Example (DI Extension)](./docs/getting-started/first-example-di.en.md)
- [First Full Example (Manual, No DI)](./docs/getting-started/first-example-manual.en.md)

## ⚡ Performance Benchmarks

Latest comparison test results based on the LiteOrm.Benchmark project (.NET 11.0.0 / .NET SDK 11.0.100, Linux Ubuntu 24.04.5 LTS, Intel Xeon Platinum 8358P CPU 2.60GHz, MySQL):

### Insert Performance Comparison (ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| **LiteOrm** | 5.31 | **18.59** | **160.70** |
| SqlSugar | 5.64 | 36.51 | 327.63 |
| FreeSql | 5.81 | 35.84 | 324.29 |
| EF Core | 18.96 | 153.99 | 1,659.39 |
| Dapper | **4.87** | 25.76 | 225.72 |

### Update Performance Comparison (ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| **LiteOrm** | **5.62** | **28.25** | **251.49** |
| SqlSugar | 8.09 | 57.56 | 536.66 |
| FreeSql | 7.68 | 68.29 | 482.68 |
| EF Core | 16.36 | 127.36 | 1,206.36 |
| Dapper | 5.79 | 38.60 | 346.54 |

### Upsert Performance Comparison (ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| LiteOrm | 6.40 | **25.58** | **224.00** |
| SqlSugar | 9.38 | 112.12 | 6,449.19 |
| FreeSql | 6.16 | 32.30 | 241.43 |
| EF Core | 18.65 | 134.49 | 1,335.30 |
| Dapper | **5.56** | 34.61 | 296.34 |

### Join Query Performance Comparison (ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| **LiteOrm** | **1.01** | **7.10** | **64.42** |
| SqlSugar | 2.06 | 21.70 | 154.72 |
| FreeSql | 1.69 | 10.27 | 108.03 |
| EF Core | 2.86 | 13.63 | 159.55 |
| Dapper | 1.41 | 8.77 | 86.06 |

### Projection Query Performance Comparison (SearchAs, ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| **LiteOrm** | **0.61** | 2.02 | **13.25** |
| SqlSugar | 0.79 | 2.23 | 17.88 |
| FreeSql | 0.84 | 3.29 | 38.20 |
| EF Core | 1.03 | 2.80 | 14.42 |
| Dapper | 0.62 | **1.97** | 20.66 |

### Dictionary Projection Performance Comparison (SearchAsDict, ms)

| Framework | 100 rows | 1000 rows | 10000 rows |
|:----------| --------:| ---------:| ----------:|
| **LiteOrm** | **0.42** | **1.90** | **13.41** |
| SqlSugar | 1.03 | 5.29 | 53.36 |
| FreeSql | 0.76 | 2.72 | 31.33 |
| Dapper | 0.62 | 1.98 | 18.53 |
| EF Core | — | — | — |

> Note: EF Core does not participate in the SearchAsDict benchmark.

### Memory Allocation Comparison (1000 rows, KB)

| Framework | Insert | Update | Upsert | Join Query | SearchAs | SearchAsDict |
|:----------| ------:| ------:| ------:| ----------:| --------:| ------------:|
| **LiteOrm** | **1,616.29** | **2,082.91** | **2,174.85** | **197.99** | **158.35** | 409.45 |
| SqlSugar | 8,666.62 | 14,536.15 | 41,561.77 | 9,312.02 | 183.25 | 2,286.73 |
| FreeSql | 11,283.48 | 14,596.98 | 4,420.56 | 1,305.37 | 444.55 | 671.13 |
| EF Core | 32,021.64 | 23,402.31 | 25,945.54 | 9,450.03 | 1,739.98 | — |
| Dapper | 5,372.03 | 6,407.45 | 5,915.27 | 667.94 | 172.36 | **216.15** |

> 📊 For detailed performance benchmark reports, see [LiteOrm.Benchmark](./LiteOrm.Benchmark/LiteOrm.Benchmark.OrmBenchmark-report-github.md)

## 📚 Documentation & Resources

| Resource | Description |
|:--- |:--- |
| [Documentation Hub](./docs/README.en.md) | English docs hub organized by learning path |
| [中文文档中心](./docs/README.md) | 按学习路径组织的中英文文档导航 |
| [API Index](./docs/reference/api-index.en.md) | Scenario-based API and capability entry points |
| [AI Guide](./docs/reference/ai-guide.en.md) | Compact appendix for assistants and quick API orientation |
| [Changelog](./docs/CHANGELOG.en.md) | Functional changes by version |
| [Demo Project](./LiteOrm.Demo/) | Main feature demonstration project |
| [Performance Report](./LiteOrm.Benchmark/) | Detailed benchmark reports |
| [Unit Tests](./LiteOrm.Tests/) | Behavior and regression coverage |

## 🤝 Contributing

Found a bug or have an improvement suggestion? Please submit an [Issue](https://github.com/danjiewu/LiteOrm/issues) or [Pull Request](https://github.com/danjiewu/LiteOrm/pulls).

## 📄 License

Released under the [MIT](LICENSE) license.