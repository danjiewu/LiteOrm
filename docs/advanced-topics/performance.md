# 性能优化

本文介绍 LiteOrm 的性能优化技巧。

## 1. 连接池配置

### 1.1 配置参数

```json
{
  "LiteOrm": {
    "DataSources": [
      {
        "Name": "DefaultConnection",
        "ConnectionString": "Server=localhost;Database=TestDb;...",
        "PoolSize": 16,
        "MaxPoolSize": 100,
        "KeepAliveDuration": "00:10:00"
      }
    ]
  }
}
```

| 参数 | 默认值 | 说明 |
|------|--------|------|
| `PoolSize` | 16 | 连接池缓存的最大连接数 |
| `MaxPoolSize` | 100 | 最大并发连接数 |
| `KeepAliveDuration` | 00:10:00 | 连接保活时长 |

### 1.2 合理设置池大小

- **小并发**：PoolSize=5, MaxPoolSize=20
- **中等并发**：PoolSize=16, MaxPoolSize=100
- **大并发**：PoolSize=50, MaxPoolSize=500

### 1.3 池与会话怎么配合

上面这几个参数最终作用在四个对象上，它们管的其实是同一件事：连接从哪来、给谁用、用完去哪。

- **`DAOContext`**（`DAOContext.cs:22`）包一条 `DbConnection`。连接何时打开、超时怎么算、事务怎么开和提交、命令缓存放哪，都归它。它用一个 `SemaphoreSlim(1,1)` 保证同一时刻只有一个线程在用这条连接。连续失败到阈值后标记失效，不再复用。
- **`DAOContextPool`**（`DAOContextPool.cs:48`）按数据源管池子。`PeekContext` 取一条，池里有就复用，没有就新建；`ReturnContext` 还回去，还之前先 `Reset` 掉没提交的事务，池满了淘汰最旧的一条。配了只读副本池的话，用递增索引轮流分摊。
- **`DAOContextPoolFactory`**（`DAOContextPoolFactory.cs:47`）是池子的唯一入口。构造时按数据源配置一次把池全建好，名字重复直接抛异常。
- **`SessionManager`**（`SessionManager.cs:40`）是会话。它按数据源记住用过的连接，键是 `{name}:RW` 和 `{name}:RO`（`:538`、`:550`），所以一次会话里访问同一个库，始终是同一条连接。事务也归它管。

```mermaid
flowchart LR
    S["SessionManager.GetDaoContext"] --> K{"会话缓存命中？"}
    K -->|是且有效| R["直接复用"]
    K -->|无效| X["移除并销毁"]
    X --> P
    K -->|否| P["DAOContextPool.PeekContext"]
    P --> V{"池中有有效连接？"}
    V -->|是| R
    V -->|否| N["CreateNewContext（新建 DbConnection）"]
    R --> U["用毕 ReturnContext"]
    N --> U
    U --> RS["Reset 回滚残留事务"]
    RS --> G{"仍有效且池未满？"}
    G -->|是| EQ["入池待复用"]
    G -->|否| DIS["直接销毁"]
```

三个机制接力：会话级缓存让一次会话里同数据源复用同一连接，池级复用让连接在会话之间流转，老化与失效则保证坏连接不外泄。

有一点容易被忽略：`MaxPoolSize` 只是上限，真正决定池子会不会被打满的是结果对象的释放时机。查询默认惰性求值，结果不释放，连接就不还。

### 1.4 启动预热

`Warmup` 与 `WarmupAsync`（`DAOContextPool.cs:531`、`:562`）在启动阶段把指定实体的表结构检查一次做完，首个请求就不必再等这段 DDL 检查。

```csharp
var factory = app.Services.GetRequiredService<DAOContextPoolFactory>();
factory.GetPool()?.Warmup(new[] { typeof(User), typeof(Order) });
```

`continueOnError` 默认 `true`，某个类型建表失败只记一条 Error 日志，其余类型照常处理；传 `false` 则直接抛出。预热走的是主库池，只读副本池不受影响。

## 2. 参数化查询

LiteOrm 默认使用参数化查询，防止 SQL 注入的同时提高查询计划缓存命中率。

### 2.1 自动参数化

```csharp
var minAge = 18;
var users = await userService.SearchAsync(u => u.Age >= minAge);
// 生成 SQL: SELECT * FROM Users WHERE Age >= @0
```

### 2.2 字符串拼接参数化

```csharp
// 使用插值字符串，{name} 会被参数化传入
var name = "admin";
var users = await userViewDAO.Search($"WHERE UserName = {name}").ToListAsync();
```

## 3. 查询优化

### 3.1 只查询需要的字段

```csharp
using static LiteOrm.Common.Expr;
// 不推荐：查询所有字段
var users = await userService.SearchAsync();

// 推荐：使用 SearchAs 选择字段
var result = await userService.SearchAs<UserView>(
    From(typeof(UserView))
        .Where(Prop("Age") > 18)
        .Select("Id", "UserName", "DeptName")
);
```

### 3.1.1 投影思路

使用 `SearchAs<T>` 和投影来避免读取不必要的列：

```csharp
var results = await factory.SalesDAO
    .WithArgs([tableMonth])
    .SearchAs<SalesWindowView>(selectExpr)
    .ToListAsync();
```

这种模式特别适合报表、排行榜、聚合视图等“结果模型与实体模型不同”的查询。

### 3.2 使用合适的结果类型

| 场景 | 推荐类型 | 原因 |
|------|----------|------|
| 实体映射 | `ObjectViewDAO<T>` | 自动映射到强类型 |
| 大数据量处理 | `DataViewDAO<T>` | 直接返回 DataTable |
| 流式处理 | `IAsyncEnumerable` | 内存占用低 |

### 3.3 分页优化

```csharp
// 大偏移量分页（慢）
var page = await userService.SearchAsync(
    q => q.Where(u => u.Age >= 18)
          .OrderByDescending(u => u.CreateTime)
          .Skip(10000).Take(20)  // 偏移量大时慢
);

// 推荐：基于 ID 的游标分页（快）
var lastId = 10000;
var page = await userService.SearchAsync(
    q => q.Where(u => u.Age >= 18 && u.Id > lastId)
          .OrderByDescending(u => u.Id)
          .Take(20)
);
```

## 4. 批量操作

### 4.1 批量插入

```csharp
// 单条插入（多次网络往返）
for (int i = 0; i < 100; i++)
{
    await userService.InsertAsync(new User { UserName = $"user{i}", Age = 18 + i % 10, CreateTime = DateTime.Now });
}

// 批量插入（一次网络往返）
await userService.BatchInsertAsync(users);  // 推荐
```

批量初始化的多 service 并行写法已收录于 [CRUD 指南 §批量初始化示例](../core-usage/crud-guide.md)，这里不再重复。

### 4.2 批量更新

```csharp
// 单条更新（多次网络往返）
foreach (var user in users)
{
    await userService.UpdateAsync(user);
}

// 批量更新（一次网络往返）
await userService.BatchUpdateAsync(users);  // 推荐
```

### 4.2.1 批量增改删闭环

对批量操作的一组典型闭环验证：

```csharp
using static LiteOrm.Common.Expr;
await service.BatchInsertAsync(users);

var inserted = await viewService.SearchAsync(Lambda<TestUser>(u => u.Name!.StartsWith("Batch")));
foreach (var user in inserted)
    user.Age += 5;

await service.BatchUpdateAsync(inserted);
await service.BatchDeleteAsync(inserted);
```

如果你的业务需要导入一批数据、批量修正后再清理，这种模式可直接套用。

### 4.3 `IBulkProvider`（高性能批量提供器）

`IBulkProvider` 是 LiteOrm 的高性能批量操作扩展接口（可选依赖），用于大规模插入时大幅减少网络往返与数据库负载。

- 场景：导入大量数据、ETL、数据同步、冷数据回填。
- 特点：
  - 使用数据库原生批量接口（如 `SqlBulkCopy`、`MySqlBulkCopy`）。
  - 未设置 provider 时，`BatchInsert`/`BatchInsertAsync` 自动回退到多值 INSERT 或逐条插入。

使用方式：实现 `IBulkProvider` 后，直接设置到对应的 `SqlBuilder.BulkProvider` 属性即可：

```csharp
var provider = new MySqlBulkCopyProvider();
SqlBuilderFactory.Instance.GetSqlBuilder(typeof(MySqlConnection)).BulkProvider = provider;
```

`ObjectDAO.BatchInsert` / `BatchInsertAsync` 在执行批量插入时读取 `SqlBuilder.BulkProvider`，获取到 provider 后调用其 `BulkInsert` / `BulkInsertAsync`。

### 4.3.1 MySQL `IBulkProvider` 实现示例

下面是一个简化自 `LiteOrm.Demo.Demos.MySqlBulkCopyProvider` 的 `IBulkProvider` 实现示例：

```csharp
public class MySqlBulkCopyProvider : IBulkProvider
{
    public async Task<int> BulkInsertAsync(
        DataTable dt,
        IDbConnection dbConnection,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        MySqlBulkCopy bulkCopy = CreateBulkCopy(dbConnection, transaction, dt.TableName);

        for (int i = 0; i < dt.Columns.Count; i++)
            bulkCopy.ColumnMappings.Add(new MySqlBulkCopyColumnMapping(i, dt.Columns[i].ColumnName));

        return (await bulkCopy.WriteToServerAsync(dt).ConfigureAwait(false)).RowsInserted;
    }

    public int BulkInsert(
        DataTable dt,
        IDbConnection dbConnection,
        IDbTransaction transaction)
    {
        MySqlBulkCopy bulkCopy = CreateBulkCopy(dbConnection, transaction, dt.TableName);

        for (int i = 0; i < dt.Columns.Count; i++)
            bulkCopy.ColumnMappings.Add(new MySqlBulkCopyColumnMapping(i, dt.Columns[i].ColumnName));

        return bulkCopy.WriteToServer(dt).RowsInserted;
    }

    private static MySqlBulkCopy CreateBulkCopy(
        IDbConnection dbConnection, IDbTransaction transaction, string tableName)
    {
        var copy = new MySqlBulkCopy(
            dbConnection as MySqlConnection,
            transaction as MySqlTransaction);
        copy.DestinationTableName = tableName;
        copy.ConflictOption = MySqlBulkLoaderConflictOption.Replace;
        return copy;
    }
}

// 启用：直接设置到 SqlBuilder 的 BulkProvider 属性，无需任何自动注册
SqlBuilderFactory.Instance.GetSqlBuilder(typeof(MySqlConnection)).BulkProvider = new MySqlBulkCopyProvider();
```

这个例子说明了两点：

- `IBulkProvider` 只需实现接口并赋值给 `SqlBuilder.BulkProvider` 即可生效，基础库不做自动注册。
- 高性能批量写入通常依赖数据库原生能力，在 ORM 层循环拼接 SQL 达不到同样效果。

在 LiteOrm 中的实现位置（参考）：

- 接口： LiteOrm.IBulkProvider
- 示例实现： LiteOrm.Demo.Demos.MySqlBulkCopyProvider（演示如何使用 MySqlBulkCopy）
- 使用点： LiteOrm.ObjectDAO 在执行批量插入时读取 `SqlBuilder.BulkProvider` 并调用 `BulkInsert`/`BulkInsertAsync`

示例：批量更新（按主键）

```csharp
// 获取当前数据源对应的 SqlBuilder，并确保其 BulkProvider 已设置
var provider = SqlBuilderFactory.Instance.GetSqlBuilder(dbConnection.GetType()).BulkProvider;
// 将需要更新的数据转换为 DataTable，然后调用 provider.BulkInsert/BulkInsertAsync
await provider.BulkInsertAsync(ToDataTable(usersToUpdate), dbConnection, transaction);
```

`IBulkProvider` 只暴露 `BulkInsert` / `BulkInsertAsync` 两类方法；批量大小、事务、并发度等均由调用方自行控制（如分批构造 `DataTable`、自行管理 `IDbTransaction`）。

注意事项：

- 在使用 `IBulkProvider` 时，务必在测试环境评估索引负载、日志增长与锁等待；对于写密集型场景，考虑在导入期间禁用辅助索引或延迟索引重建。
- `IBulkProvider` 的实现会因数据库不同而不同：例如 SQL Server 常使用 `SqlBulkCopy`，MySQL 可使用 `LOAD DATA INFILE` 或 `MySqlBulkCopy`。请参考 LiteOrm.Demo 中的示例实现。

## 5. 异步编程

### 5.1 使用异步方法

```csharp
// 同步（阻塞线程）
var users = userService.Search();

// 异步（释放线程）
var users = await userService.SearchAsync();  // 推荐
```

### 5.2 并行查询

```csharp
// 串行查询
var users = await userService.SearchAsync();
var departments = await departmentService.SearchAsync();

// 并行查询
var userTask = userService.SearchAsync();
var departmentTask = departmentService.SearchAsync();
await Task.WhenAll(userTask, departmentTask);
var users = userTask.Result;
var departments = departmentTask.Result;
```

### 5.3 什么时候适合并行

- 两个查询互不依赖，并且不会共享同一个必须串行访问的事务上下文时。
- 首页聚合面板、仪表盘统计、多个独立列表同时加载时。
- 不要把强关联的小查询无脑并行化；如果能通过一个关联查询解决，优先减少数据库往返。

## 6. 索引优化

确保查询条件字段有适当索引：

```sql
-- 查询条件
WHERE DeptId = 2 AND Age >= 18

-- 建议索引
CREATE INDEX idx_users_dept_age ON Users(DeptId, Age);
```

## 7. 避免 N+1 查询

### 7.1 使用关联查询

```csharp
// N+1 查询（不推荐）
var sales = await salesService.SearchAsync(tableArgs: [DateTime.Now.ToString("yyyyMM")]);
foreach (var sale in sales)
{
    var user = await userService.GetObjectAsync(sale.SalesUserId);  // 每次查询
}

// 关联查询（推荐）
var sales = await salesService.SearchAsAsync<SalesRecordView>(tableArgs: [DateTime.Now.ToString("yyyyMM")]);
// 自动 JOIN，一次查询
```

### 7.2 使用 EXISTS 代替 COUNT

```csharp
// 低效
int count = await userService.CountAsync(u => u.Age >= 18);
if (count > 0) { ... }

// 高效
bool exists = await userService.ExistsAsync(u => u.Age >= 18);
if (exists) { ... }
```

### 7.2.1 存在性判断示例

直接对比 `ExistsAsync` 和 `CountAsync` 的差异化用途：

```csharp
using static LiteOrm.Common.Expr;
bool exists = await viewService.ExistsAsync(Lambda<TestUser>(u => u.Name == "Unique"));
int count = await viewService.CountAsync(Lambda<TestUser>(u => u.Age >= 50));
```

- 只关心“有没有”时用 `ExistsAsync`
- 需要精确数量时才用 `CountAsync`

## 8. 连接管理

### 8.1 使用 Scoped 生命周期

```csharp
// ASP.NET Core 中使用 Scoped（作用域跟踪默认自动启用）
builder.Host.RegisterLiteOrm();
```

### 8.2 及时释放连接

```csharp
var sessionManager = SessionManager.Current;
sessionManager.BeginTransaction();
try
{
    // 操作
    sessionManager.Commit();
}
catch
{
    sessionManager.Rollback();
    throw;
}
```

## 9. 内存优化

### 9.1 使用 Stream 处理大数据

```csharp
using static LiteOrm.Common.Expr;
// 大数据量查询
await foreach (var user in userViewDAO.Search(Prop("Age") >= 18))
{
    // 流式处理，避免一次性加载到内存
    Process(user);
}
```

### 9.1.1 使用建议

- 适合日志导出、报表遍历、后台批处理。
- 如果你只是为了拿几十条分页结果，不必使用流式遍历。
- 流式处理时尽量把单条记录的处理逻辑做轻，避免拖长连接占用时间。

### 9.2 避免大对象

```csharp
// 不推荐：存储大文本
[Column("Content")]
public string LargeContent { get; set; }  // 可能很大

// 推荐：存储引用
[Column("ContentId")]
public long ContentId { get; set; }  // 外键引用
```

## 10. 性能基准

LiteOrm 相比其他 ORM 的性能优势，基于 `LiteOrm.Benchmark` 项目跑出的 BenchmarkDotNet 实测数据（最新报告为 MySQL 单项基准）。下表所有数值为各基准维度上的 `Mean`；**批量耗时/批量内存为单次基准运行的数值**。加粗为该行最优，`—` 表示该框架未参与该项基准。`SearchAsDict` 仅对比 SqlSugar、LiteOrm、Dapper、FreeSql，EFCore 未参与。

### 10.1 批量耗时（µs，越低越好）

| 操作 | 数据量 | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|------|------:|--------:|-------:|--------:|---------:|-------:|
| Insert | 10 | 3,364 | **3,241** | 3,379 | 3,526 | 5,808 |
| Insert | 100 | 5,306 | **4,875** | 5,808 | 5,638 | 18,958 |
| Insert | 1000 | **18,590** | 25,763 | 35,837 | 36,514 | 153,993 |
| Insert | 10000 | **160,705** | 225,720 | 324,292 | 327,628 | 1,659,390 |
| Update | 10 | **3,609** | 3,747 | 3,982 | 4,498 | 5,955 |
| Update | 100 | **5,615** | 5,787 | 7,678 | 8,087 | 16,356 |
| Update | 1000 | **28,251** | 38,600 | 68,290 | 57,558 | 127,364 |
| Update | 10000 | **251,494** | 346,540 | 482,678 | 536,663 | 1,206,357 |
| Upsert | 10 | 4,103 | **3,604** | 4,399 | 5,463 | 6,175 |
| Upsert | 100 | 6,404 | **5,562** | 6,155 | 9,376 | 18,652 |
| Upsert | 1000 | **25,580** | 34,611 | 32,303 | 112,120 | 134,494 |
| Upsert | 10000 | **224,003** | 296,340 | 241,432 | 6,449,188 | 1,335,298 |
| JoinQuery | 10 | **313** | 498 | 613 | 774 | 1,045 |
| JoinQuery | 100 | **1,014** | 1,406 | 1,686 | 2,055 | 2,861 |
| JoinQuery | 1000 | **7,097** | 8,775 | 10,273 | 21,704 | 13,626 |
| JoinQuery | 10000 | **64,417** | 86,056 | 108,030 | 154,720 | 159,546 |
| SearchAs | 10 | **442** | 495 | 598 | 607 | 765 |
| SearchAs | 100 | **609** | 621 | 836 | 790 | 1,030 |
| SearchAs | 1000 | 2,021 | **1,966** | 3,288 | 2,226 | 2,799 |
| SearchAs | 10000 | **13,249** | 20,656 | 38,199 | 17,878 | 14,417 |
| SearchAsDict | 10 | **248** | 497 | 556 | 626 | — |
| SearchAsDict | 100 | **416** | 625 | 765 | 1,033 | — |
| SearchAsDict | 1000 | **1,902** | 1,980 | 2,716 | 5,287 | — |
| SearchAsDict | 10000 | **13,407** | 18,530 | 31,331 | 53,356 | — |

### 10.2 批量内存（KB，越低越好）

| 操作 | 数据量 | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|------|------:|--------:|-------:|--------:|---------:|-------:|
| Insert | 10 | 79 | **61** | 122 | 103 | 457 |
| Insert | 100 | **171** | 548 | 1,146 | 880 | 3,232 |
| Insert | 1000 | **1,616** | 5,372 | 11,283 | 8,667 | 32,022 |
| Insert | 10000 | **16,068** | 55,427 | 113,504 | 87,514 | 313,528 |
| Update | 10 | 96 | **79** | 184 | 208 | 396 |
| Update | 100 | **232** | 674 | 1,407 | 1,504 | 2,482 |
| Update | 1000 | **2,083** | 6,407 | 14,597 | 14,536 | 23,402 |
| Update | 10000 | **20,775** | 65,535 | 145,985 | 147,022 | 232,541 |
| Upsert | 10 | 122 | **74** | 82 | 294 | 428 |
| Upsert | 100 | 722 | 625 | **518** | 2,035 | 2,684 |
| Upsert | 1000 | **2,175** | 5,915 | 4,421 | 41,562 | 25,946 |
| Upsert | 10000 | **21,568** | 60,556 | 44,142 | 3,409,800 | 259,891 |
| JoinQuery | 10 | 27 | **18** | 45 | 169 | 239 |
| JoinQuery | 100 | **43** | 77 | 159 | 999 | 1,072 |
| JoinQuery | 1000 | **198** | 668 | 1,305 | 9,312 | 9,450 |
| JoinQuery | 10000 | **1,857** | 6,746 | 12,941 | 92,597 | 94,176 |
| SearchAs | 10 | 32 | **9** | 34 | 56 | 138 |
| SearchAs | 100 | 43 | **23** | 70 | 68 | 280 |
| SearchAs | 1000 | **158** | 172 | 445 | 183 | 1,740 |
| SearchAs | 10000 | **1,289** | 1,634 | 4,157 | 1,308 | 16,328 |
| SearchAsDict | 10 | 24 | **9** | 43 | 68 | — |
| SearchAsDict | 100 | 58 | **28** | 93 | 273 | — |
| SearchAsDict | 1000 | 409 | **216** | 671 | 2,287 | — |
| SearchAsDict | 10000 | 3,903 | **2,072** | 6,311 | 22,555 | — |

### 10.3 批量 GC（G0 / G1 / G2 千次合计）

> `0` 表示该代未触发 GC；小数是按基准运行 / 数据量分摊后的均值。

| 操作 | 数据量 | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|------|------:|--------:|-------:|--------:|---------:|-------:|
| Insert | 10 | **0 / 0 / 0** | **0 / 0 / 0** | 3.91 / 0 / 0 | 3.91 / 0 / 0 | 15.62 / 0 / 0 |
| Insert | 100 | **0 / 0 / 0** | 15.62 / 7.81 / 0 | 39.06 / 7.81 / 0 | 31.25 / 7.81 / 0 | 125 / 93.75 / 0 |
| Insert | 1000 | **62.5 / 0 / 0** | 312.5 / 281.25 / 187.5 | 468.75 / 218.75 / 31.25 | 406.25 / 375 / 93.75 | 1,250 / 1,000 / 0 |
| Insert | 10000 | **333.33 / 0 / 0** | 2,000 / 1,666.67 / 666.67 | 4,000 / 500 / 0 | 3,000 / 1,000 / 0 | 13,000 / 7,000 / 1,000 |
| Update | 10 | 3.91 / 0 / 0 | **0 / 0 / 0** | **0 / 0 / 0** | 7.81 / 0 / 0 | 15.62 / 7.81 / 0 |
| Update | 100 | **7.81 / 0 / 0** | 23.44 / 7.81 / 0 | 54.69 / 15.62 / 0 | 46.88 / 15.62 / 0 | 93.75 / 31.25 / 0 |
| Update | 1000 | **62.5 / 31.25 / 0** | 312.5 / 250 / 125 | 500 / 200 / 0 | 600 / 400 / 200 | 800 / 400 / 0 |
| Update | 10000 | **500 / 0 / 0** | 2,000 / 1,500 / 500 | 5,000 / 1,000 / 0 | 5,000 / 3,000 / 1,000 | 9,000 / 4,000 / 0 |
| Upsert | 10 | **0 / 0 / 0** | **0 / 0 / 0** | **0 / 0 / 0** | 7.81 / 0 / 0 | 15.62 / 7.81 / 0 |
| Upsert | 100 | 23.44 / 7.81 / 0 | 23.44 / 7.81 / 0 | **15.62 / 0 / 0** | 78.12 / 15.62 / 0 | 93.75 / 31.25 / 0 |
| Upsert | 1000 | **62.5 / 31.25 / 0** | 312.5 / 281.25 / 156.25 | 187.5 / 125 / 62.5 | 1,600 / 800 / 0 | 1,000 / 750 / 0 |
| Upsert | 10000 | **666.67 / 333.33 / 0** | 2,000 / 1,500 / 500 | 1,333.33 / 666.67 / 0 | 139,000 / 4,000 / 1,000 | 10,000 / 4,000 / 0 |
| JoinQuery | 10 | 0.98 / 0.49 / 0 | **0 / 0 / 0** | 0.98 / 0 / 0 | 6.84 / 0 / 0 | 7.81 / 3.91 / 0 |
| JoinQuery | 100 | **0 / 0 / 0** | 1.95 / 0 / 0 | 5.86 / 1.95 / 0 | 39.06 / 0 / 0 | 42.97 / 11.72 / 0 |
| JoinQuery | 1000 | **7.81 / 0 / 0** | 15.62 / 0 / 0 | 46.88 / 15.62 / 0 | 375 / 93.75 / 0 | 375 / 156.25 / 0 |
| JoinQuery | 10000 | **0 / 0 / 0** | 142.86 / 0 / 0 | 666.67 / 500 / 166.67 | 3,750 / 1,250 / 0 | 4,000 / 1,750 / 500 |
| SearchAs | 10 | 0.98 / 0 / 0 | **0 / 0 / 0** | 0.98 / 0 / 0 | 1.95 / 0 / 0 | 4.88 / 1.95 / 0 |
| SearchAs | 100 | 0.98 / 0 / 0 | **0 / 0 / 0** | 1.95 / 0.98 / 0 | 1.95 / 0 / 0 | 9.77 / 3.91 / 0 |
| SearchAs | 1000 | **3.91 / 0 / 0** | **3.91 / 0 / 0** | 15.62 / 3.91 / 0 | **3.91 / 0 / 0** | 70.31 / 23.44 / 0 |
| SearchAs | 10000 | 46.88 / 15.62 / 0 | 62.5 / 31.25 / 0 | 156.25 / 62.5 / 0 | **31.25 / 0 / 0** | 656.25 / 328.12 / 0 |
| SearchAsDict | 10 | 0.73 / 0.24 / 0 | **0 / 0 / 0** | 1.46 / 0.49 / 0 | 1.95 / 0 / 0 | — |
| SearchAsDict | 100 | 1.95 / 0.98 / 0 | **0.98 / 0 / 0** | 2.93 / 0.98 / 0 | 10.74 / 1.95 / 0 | — |
| SearchAsDict | 1000 | 15.62 / 5.86 / 0 | **7.81 / 1.95 / 0** | 27.34 / 7.81 / 0 | 117.19 / 70.31 / 39.06 | — |
| SearchAsDict | 10000 | 156.25 / 109.38 / 0 | **78.12 / 31.25 / 0** | 250 / 125 / 0 | 818.18 / 727.27 / 90.91 | — |

### 10.4 综合得分（批量，几何平均，越低越好）

把每个 ORM 在 5 项共同基准（Insert / Update / Upsert / JoinQuery / SearchAs）× 4 个数据量上的 **耗时 / 内存 / GC** 三个维度，逐格换算为「相对该格最优值的倍数」，再取**几何平均**得到各维度得分，最后对三个维度取几何平均得到综合得分。`1.00×` = 该维度全场最优。GC 以 `G0 + G1 + G2` 总次数计（加 1 平滑以处理 0 次 GC 的格子）。`SearchAsDict` 缺少 EFCore 对照，不纳入综合得分，仅在明细表中展示。

| ORM | 批量耗时 | 批量内存 | 批量 GC | 综合 |
|-----|--------:|--------:|--------:|----:|
| LiteOrm | **1.02×** | **1.20×** | **1.30×** | **1.17×** |
| Dapper | 1.21× | 1.88× | 3.58× | 2.01× |
| FreeSql | 1.52× | 3.54× | 6.22× | 3.22× |
| SqlSugar | 2.02× | 7.13× | 13.80× | 5.84× |
| EFCore | 2.94× | 13.37× | 31.30× | 10.72× |

### 10.5 测试环境

| 配置项 | 值 |
|--------|-----|
| 测试框架 | BenchmarkDotNet v0.15.8 |
| .NET 版本 | .NET SDK 11.0.100 / .NET 11.0.0 (net11.0) |
| 运行时 | X64 RyuJIT x86-64-v4 |
| 操作系统 | Linux Ubuntu 24.04.5 LTS (Noble Numbat) |
| CPU | Intel Xeon Platinum 8358P CPU 2.60GHz（1 CPU / 4 逻辑核 / 4 物理核） |
| 数据库 | MySQL（基准项目仅使用 MySQL） |
| 测试数据量 | BatchCount: 10 / 100 / 1000 / 10000 条 |
| 基准模式 | `[MemoryDiagnoser]` + `[MediumRunJob]`（Job=MediumRun，InProcessEmitToolchain，IterationCount=15，LaunchCount=1，WarmupCount=10） |
| 对比对象 | LiteOrm、Dapper、FreeSql、SqlSugar、EFCore；SearchAsDict 未包含 EFCore |

> 完整报告已提交为 `LiteOrm.Benchmark/LiteOrm.Benchmark.OrmBenchmark-report-github.md`；运行基准后，BenchmarkDotNet 的明细输出位于 `BenchmarkDotNet.Artifacts/results/` 目录。可视化分析页：https://aad8b2de3fba877d3.app.workbuddy.link/

### 10.6 几个值得点出的事实

- `Insert@10000` LiteOrm 用时 `160,705µs`，相比 EFCore 的 `1,659,390µs` 快 **10.3×**；相比 Dapper 的 `225,720µs` 快 **1.40×**。同场景下 LiteOrm 内存 `16,068KB`，EFCore `313,528KB`，省 **19.5×**。GC 方面 LiteOrm `333.33 / 0 / 0`（G0/G1/G2），EFCore `13,000 / 7,000 / 1,000`：Gen0 触发次数约为 EFCore 的 **1/39**。
- `Upsert@10000` SqlSugar 用时 `6,449,188µs`、内存 `3,409,800KB`、GC `139,000 / 4,000 / 1,000`，三项均严重退化：耗时是 LiteOrm 的 **28.8×**、内存是 **158×**、Gen0 GC 是 **209×**。
- `JoinQuery@10000` LiteOrm 用时 `64,417µs`，相比 EFCore 的 `159,546µs` 快 **2.48×**，相比 Dapper 的 `86,056µs` 快 **1.34×**；内存 `1,857KB` 相比 EFCore 的 `94,176KB` 省 **50.7×**，GC 为 `0 / 0 / 0`。
- `SearchAs@10000` LiteOrm 用时 `13,249µs` 排名第一，EFCore `14,417µs`（慢 8.8%）、SqlSugar `17,878µs`、Dapper `20,656µs`、FreeSql `38,199µs`（是 LiteOrm 的 2.88×）；内存 `1,289KB` 同样最优，EFCore 为 `16,328KB`（约 12.7×）。1000 条时 Dapper 以 `1,966µs` 略快于 LiteOrm 的 `2,021µs`（2.8%），10 / 100 条则由 LiteOrm 领先。
- `SearchAsDict@10000` LiteOrm 用时 `13,407µs` 最快，Dapper `18,530µs`（慢 38%）、FreeSql `31,331µs`（2.34×）、SqlSugar `53,356µs`（3.98×）；内存方面 Dapper `2,072KB` 最优，LiteOrm `3,903KB`、FreeSql `6,311KB`、SqlSugar `22,555KB`。

## 11. 设计取舍与代价

前面那些优化手段，落到框架内部是几条固定的取舍。每条都有代价，用的时候心里要有数。

| 决策 | 做法 | 代价 / 边界 |
|:---|:---|:---|
| 元数据缓存 | `TableInfoProvider` 单例缓存 `TableDefinition` / `TableView` | 运行期改元数据必须早于首次查询 |
| 命令缓存 | 以 `(Type, methodName)` 为键缓存 `DbCommand` 本体 | 键不含 SQL 文本，SQL 随元数据变化的语句必须 `useCache=false` |
| 连接池自研 | 按数据源命名、支持只读副本轮询；取连接时锁外打开 | 老化、失效、归还语义都得自己处理 |
| 上下文锁 | `SemaphoreSlim(1,1)` 独占 + `AutoLockDataReader` 延长持锁 | 同一条连接串行，长结果集读取会占住连接 |
| 结果惰性求值 | `EnumerableResult` / `ValueResult` 延迟执行 | 求值时点和命令作用域要成对释放 |
| 双初始化线路 | `LiteOrmContext`（无 DI）/ `AddLiteOrm`（MS DI）/ `RegisterLiteOrm`（Autofac） | 三条线路互相独立，得显式选一条 |
| 固定切片 | `Column.Constant` → `TableDefinition.ConstFilter` | 关联表的切片只能由 `AliasConstFilter` 派生 |

命令缓存那一行的口径是按语句算的：带固定筛选条件的是 `GetObject`、`ExistsKey`、`Update`、`Delete`、`DeleteByKeys` 以及批量更新、批量删除、批量 ID 存在性判断；`Insert` 与 `BatchInsert` 恒走缓存。固定切片机制本身见 [权限过滤与用户范围](./permission-filtering.md)。

## 相关链接

- [返回目录](../README.md)
- [关联查询](../core-usage/associations.md)
- [事务处理](../di/transactions.md)
- [表达式扩展](../extensibility/expression-extension.md)

