# Performance Optimization

This guide covers performance optimization techniques for LiteOrm.

## 1. Connection Pool Configuration

### 1.1 Configuration Parameters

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

| Parameter | Default | Description |
|-----------|---------|-------------|
| `PoolSize` | 16 | Maximum cached connections in the pool |
| `MaxPoolSize` | 100 | Maximum concurrent connections |
| `KeepAliveDuration` | 00:10:00 | Connection keep-alive duration |

### 1.2 Appropriate Pool Sizing

- **Low concurrency**: PoolSize=5, MaxPoolSize=20
- **Medium concurrency**: PoolSize=16, MaxPoolSize=100
- **High concurrency**: PoolSize=50, MaxPoolSize=500

### 1.3 How the pool and the session work together

Those parameters ultimately act on four objects, and all four manage the same question: where does a connection come from, who uses it, and where does it go afterwards.

- **`DAOContext`** (`DAOContext.cs:22`) wraps one `DbConnection`. It owns when the connection opens, how timeouts are counted, how transactions start and commit, and where the command cache lives. A `SemaphoreSlim(1,1)` guarantees only one thread uses that connection at a time. After repeated failures past a threshold it is marked invalid and never reused.
- **`DAOContextPool`** (`DAOContextPool.cs:48`) manages the pool per data source. `PeekContext` takes one, reusing from the pool when possible and creating otherwise; `ReturnContext` gives it back after `Reset` rolls back any uncommitted transaction, and evicts the oldest entry when the pool is full. With read-only replicas configured, an incrementing index spreads load across them.
- **`DAOContextPoolFactory`** (`DAOContextPoolFactory.cs:47`) is the single entry point for pools. It builds every pool from the data source configuration at construction time; duplicate names throw immediately.
- **`SessionManager`** (`SessionManager.cs:40`) is the session. It remembers the connections used per data source under keys `{name}:RW` and `{name}:RO` (`:538`, `:550`), so one session always talks to the same database over the same connection. Transactions are owned here too.

```mermaid
flowchart LR
    S["SessionManager.GetDaoContext"] --> K{"Session cache hit?"}
    K -->|Yes and valid| R["Reuse directly"]
    K -->|Invalid| X["Remove and destroy"]
    X --> P
    K -->|No| P["DAOContextPool.PeekContext"]
    P --> V{"Valid connection in pool?"}
    V -->|Yes| R
    V -->|No| N["CreateNewContext (new DbConnection)"]
    R --> U["ReturnContext when done"]
    N --> U
    U --> RS["Reset rolls back leftover transaction"]
    RS --> G{"Still valid and pool not full?"}
    G -->|Yes| EQ["Return to pool for reuse"]
    G -->|No| DIS["Destroy directly"]
```

Three mechanisms work in sequence: the session-level cache reuses one connection per data source within a session, pool-level reuse moves connections between sessions, and aging plus invalidation keeps broken connections from leaking out.

One thing is easy to miss: `MaxPoolSize` is only a ceiling. What actually decides whether the pool fills up is when result objects are disposed. Queries are lazily evaluated by default, so an undisposed result keeps its connection checked out.

### 1.4 Warmup at startup

`Warmup` and `WarmupAsync` (`DAOContextPool.cs:531`, `:562`) run the table-structure check for the given entity types at startup, so the first request does not pay for that DDL check.

```csharp
var factory = app.Services.GetRequiredService<DAOContextPoolFactory>();
factory.GetPool()?.Warmup(new[] { typeof(User), typeof(Order) });
```

`continueOnError` defaults to `true`: a failure on one type only logs an error and the rest still run; pass `false` to let it throw. Warmup acts on the primary pool, so read-replica pools are unaffected.

## 2. Parameterized Queries

LiteOrm uses parameterized queries by default, which prevents SQL injection and improves query plan cache hit rates.

### 2.1 Automatic Parameterization

```csharp
var minAge = 18;
var users = await userService.SearchAsync(u => u.Age >= minAge);
// Generated SQL: SELECT * FROM Users WHERE Age >= @0
```

### 2.2 String Interpolation Parameterization

```csharp
// Using interpolated strings, {name} will be parameterized
var name = "admin";
var users = await userViewDAO.Search($"WHERE UserName = {name}").ToListAsync();
```

## 3. Query Optimization

### 3.1 Only Query Required Fields

```csharp
using static LiteOrm.Common.Expr;
// Not recommended: query all fields
var users = await userService.SearchAsync();

// Recommended: use SearchAs to select specific fields
var result = await userService.SearchAs<UserView>(
    From(typeof(UserView))
        .Where(Prop("Age") > 18)
        .Select("Id", "UserName", "DeptName")
);
```

### 3.1.1 Projection Pattern

Use `SearchAs<T>` with projection to avoid reading unnecessary columns:

```csharp
var results = await factory.SalesDAO
    .WithArgs([tableMonth])
    .SearchAs<SalesWindowView>(selectExpr)
    .ToListAsync();
```

This pattern is especially useful for reports, leaderboards, and aggregate views where the result model differs from the entity model.

### 3.2 Use Appropriate Result Types

| Scenario | Recommended Type | Reason |
|----------|-----------------|--------|
| Entity mapping | `ObjectViewDAO<T>` | Auto-maps to strongly-typed results |
| Large data processing | `DataViewDAO<T>` | Returns DataTable directly |
| Stream processing | `IAsyncEnumerable` | Low memory footprint |

### 3.3 Pagination Optimization

```csharp
// Large offset pagination (slow)
var page = await userService.SearchAsync(
    q => q.Where(u => u.Age >= 18)
          .OrderByDescending(u => u.CreateTime)
          .Skip(10000).Take(20)  // Slow with large offsets
);

// Recommended: ID-based cursor pagination (fast)
var lastId = 10000;
var page = await userService.SearchAsync(
    q => q.Where(u => u.Age >= 18 && u.Id > lastId)
          .OrderByDescending(u => u.Id)
          .Take(20)
);
```

## 4. Batch Operations

### 4.1 Batch Insert

```csharp
// Single insert (multiple network round trips)
for (int i = 0; i < 100; i++)
{
    await userService.InsertAsync(new User { UserName = $"user{i}", Age = 18 + i % 10, CreateTime = DateTime.Now });
}

// Batch insert (single network round trip)
await userService.BatchInsertAsync(users);  // Recommended
```

The multi-service parallel batch-initialization pattern is captured in [CRUD guide § Batch initialization example](../core-usage/crud-guide.en.md) — not repeated here.

### 4.2 Batch Update

```csharp
// Single updates (multiple network round trips)
foreach (var user in users)
{
    await userService.UpdateAsync(user);
}

// Batch update (single network round trip)
await userService.BatchUpdateAsync(users);  // Recommended
```

### 4.2.1 Complete Batch Insert/Update/Delete Cycle

A typical complete cycle validation for batch operations:

```csharp
using static LiteOrm.Common.Expr;
await service.BatchInsertAsync(users);

var inserted = await viewService.SearchAsync(Lambda<TestUser>(u => u.Name!.StartsWith("Batch")));
foreach (var user in inserted)
    user.Age += 5;

await service.BatchUpdateAsync(inserted);
await service.BatchDeleteAsync(inserted);
```

You can apply this pattern directly if your business requires importing a batch of data, making batch corrections, then cleaning up.

### 4.3 `IBulkProvider` (High-Performance Bulk Provider)

`IBulkProvider` is LiteOrm's high-performance bulk operation extension interface (optional dependency), significantly reducing network round trips and database load for large-scale inserts.

- **Use cases**: Data import, ETL, data sync, cold data backfill.
- **Features**:
  - Uses database-native bulk interfaces (e.g., `SqlBulkCopy`, `MySqlBulkCopy`).
  - When no provider is set, `BatchInsert`/`BatchInsertAsync` automatically falls back to multi-value INSERT or row-by-row inserts.

**How to use**: implement `IBulkProvider` and assign it directly to the `BulkProvider` property of the matching `SqlBuilder`:

```csharp
var provider = new MySqlBulkCopyProvider();
SqlBuilderFactory.Instance.GetSqlBuilder(typeof(MySqlConnection)).BulkProvider = provider;
```

`ObjectDAO.BatchInsert` / `BatchInsertAsync` reads `SqlBuilder.BulkProvider` when executing batch inserts and calls the provider's `BulkInsert` / `BulkInsertAsync`.

### 4.3.1 MySQL `IBulkProvider` Implementation Example

Below is a simplified `IBulkProvider` example adapted from `LiteOrm.Demo.Demos.MySqlBulkCopyProvider`:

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

// Enable it: assign directly to SqlBuilder.BulkProvider, no auto-registration needed
SqlBuilderFactory.Instance.GetSqlBuilder(typeof(MySqlConnection)).BulkProvider = new MySqlBulkCopyProvider();
```

This example demonstrates two key points:

- `IBulkProvider` takes effect simply by implementing the interface and assigning it to `SqlBuilder.BulkProvider`; the base library does no auto-registration.
- True high-performance bulk writing typically relies on database-native capabilities rather than ORM-level loop-generated SQL.

**Implementation locations in LiteOrm (reference)**:

- Interface: `LiteOrm.IBulkProvider`
- Sample implementation: `LiteOrm.Demo.Demos.MySqlBulkCopyProvider` (demonstrates how to use MySqlBulkCopy)
- Usage point: `LiteOrm.ObjectDAO` reads `SqlBuilder.BulkProvider` when executing batch inserts

**Example: Bulk update (by primary key)**

```csharp
// Get the SqlBuilder for the current data source and make sure its BulkProvider is set
var provider = SqlBuilderFactory.Instance.GetSqlBuilder(dbConnection.GetType()).BulkProvider;
// Convert data to update into DataTable, then call provider's BulkInsert/BulkInsertAsync
await provider.BulkInsertAsync(ToDataTable(usersToUpdate), dbConnection, transaction);
```

`IBulkProvider` exposes only two methods: `BulkInsert` and `BulkInsertAsync`. Batch size, transaction, and concurrency are all controlled by the caller (e.g. partitioning into `DataTable`s and managing `IDbTransaction` yourself).

**Caveats**:

- When using `IBulkProvider`, evaluate index load, log growth, and lock waits in a test environment. For write-intensive scenarios, consider disabling non-essential indexes during import or deferring index rebuilds.
- `IBulkProvider` implementations vary by database: SQL Server typically uses `SqlBulkCopy`, MySQL can use `LOAD DATA INFILE` or `MySqlBulkCopy`. See sample implementations in LiteOrm.Demo.

## 5. Async Programming

### 5.1 Use Async Methods

```csharp
// Synchronous (blocks thread)
var users = userService.Search();

// Async (releases thread)
var users = await userService.SearchAsync();  // Recommended
```

### 5.2 Parallel Queries

```csharp
// Serial queries
var users = await userService.SearchAsync();
var departments = await departmentService.SearchAsync();

// Parallel queries
var userTask = userService.SearchAsync();
var departmentTask = departmentService.SearchAsync();
await Task.WhenAll(userTask, departmentTask);
var users = userTask.Result;
var departments = departmentTask.Result;
```

### 5.3 When to Use Parallelism

- Two queries are independent and don't share a transaction context that must be serial.
- Dashboard aggregation panels, statistics, multiple independent lists loading simultaneously.
- Don't mindlessly parallelize strongly related small queries. If you can solve it with one join query, prioritize reducing database round trips.

## 6. Index Optimization

Ensure query condition fields have appropriate indexes:

```sql
-- Query condition
WHERE DeptId = 2 AND Age >= 18

-- Recommended index
CREATE INDEX idx_users_dept_age ON Users(DeptId, Age);
```

## 7. Avoiding N+1 Queries

### 7.1 Use JOIN Queries

```csharp
// N+1 query (not recommended)
var sales = await salesService.SearchAsync(tableArgs: [DateTime.Now.ToString("yyyyMM")]);
foreach (var sale in sales)
{
    var user = await userService.GetObjectAsync(sale.SalesUserId);  // Query each time
}

// JOIN query (recommended)
var sales = await salesService.SearchAsAsync<SalesRecordView>(tableArgs: [DateTime.Now.ToString("yyyyMM")]);
// Automatic JOIN, single query
```

### 7.2 Use EXISTS Instead of COUNT

```csharp
// Inefficient
int count = await userService.CountAsync(u => u.Age >= 18);
if (count > 0) { ... }

// Efficient
bool exists = await userService.ExistsAsync(u => u.Age >= 18);
if (exists) { ... }
```

### 7.2.1 Existence Check Example

Directly compare the different purposes of `ExistsAsync` and `CountAsync`:

```csharp
using static LiteOrm.Common.Expr;
bool exists = await viewService.ExistsAsync(Lambda<TestUser>(u => u.Name == "Unique"));
int count = await viewService.CountAsync(Lambda<TestUser>(u => u.Age >= 50));
```

- Use `ExistsAsync` when you only care about "whether any exist"
- Only use `CountAsync` when you need the exact count

## 8. Connection Management

### 8.1 Use Scoped Lifecycle

```csharp
// In ASP.NET Core, use Scoped (scope tracking is enabled by default)
builder.Host.RegisterLiteOrm();
```

### 8.2 Release Connections Promptly

```csharp
var sessionManager = SessionManager.Current;
sessionManager.BeginTransaction();
try
{
    // Operations
    sessionManager.Commit();
}
catch
{
    sessionManager.Rollback();
    throw;
}
```

## 9. Memory Optimization

### 9.1 Use Streams for Large Data

```csharp
using static LiteOrm.Common.Expr;
// Large data query
await foreach (var user in userViewDAO.Search(Prop("Age") >= 18))
{
    // Stream processing, avoid loading all into memory at once
    Process(user);
}
```

### 9.1.1 Usage Recommendations

- Ideal for log export, report traversal, and background batch processing.
- If you only need a few pages of results, you don't need stream processing.
- Keep individual record processing logic lightweight during stream processing to avoid holding connections for extended periods.

### 9.2 Avoid Large Objects

```csharp
// Not recommended: storing large text
[Column("Content")]
public string LargeContent { get; set; }  // Could be very large

// Recommended: store reference
[Column("ContentId")]
public long ContentId { get; set; }  // Foreign key reference
```

## 10. Performance Benchmarks

LiteOrm's performance advantage vs other ORMs, based on BenchmarkDotNet measurements from the `LiteOrm.Benchmark` project (the latest report is MySQL-only). All numbers below are `Mean`. **Batch time / batch memory are per-run values.** **Bold = best in row**, and `—` means the framework did not take part in that benchmark. `SearchAsDict` only compares SqlSugar, LiteOrm, Dapper and FreeSql; EFCore does not participate.

### 10.1 Batch timings (µs, lower is better)

| Operation | Rows | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|-----------|-----:|--------:|-------:|--------:|---------:|-------:|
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

### 10.2 Batch memory (KB, lower is better)

| Operation | Rows | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|-----------|-----:|--------:|-------:|--------:|---------:|-------:|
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

### 10.3 Batch GC (Gen0 / Gen1 / Gen2, thousands of runs)

> `0` means that generation did not collect. The decimals are amortized over the run / row count.

| Operation | Rows | LiteOrm | Dapper | FreeSql | SqlSugar | EFCore |
|-----------|-----:|--------:|-------:|--------:|---------:|-------:|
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

### 10.4 Overall score (batch only, geometric mean, lower is better)

Each ORM's **batch time / batch memory / batch GC** across the five common benchmarks (Insert / Update / Upsert / JoinQuery / SearchAs) × four row counts is normalized cell by cell to "× relative to the best ORM in that cell", then averaged geometrically per dimension; the final score is the geometric mean of the three dimensions. `1.00×` = the best in that dimension. GC counts `G0 + G1 + G2` total collections with a +1 smoothing to handle zero-collection cells. `SearchAsDict` has no EFCore counterpart, so it is excluded from the score and shown only in the detailed tables.

| ORM | Batch time | Batch memory | Batch GC | Overall |
|-----|-----------:|-------------:|---------:|--------:|
| LiteOrm | **1.02×** | **1.20×** | **1.30×** | **1.17×** |
| Dapper | 1.21× | 1.88× | 3.58× | 2.01× |
| FreeSql | 1.52× | 3.54× | 6.22× | 3.22× |
| SqlSugar | 2.02× | 7.13× | 13.80× | 5.84× |
| EFCore | 2.94× | 13.37× | 31.30× | 10.72× |

### 10.5 Test Environment

| Configuration | Value |
|---------------|-------|
| Test framework | BenchmarkDotNet v0.15.8 |
| .NET version | .NET SDK 11.0.100 / .NET 11.0.0 (net11.0) |
| Runtime | X64 RyuJIT x86-64-v4 |
| OS | Linux Ubuntu 24.04.5 LTS (Noble Numbat) |
| CPU | Intel Xeon Platinum 8358P CPU 2.60GHz (1 CPU / 4 logical / 4 physical cores) |
| Database | MySQL (the benchmark project uses MySQL only) |
| Test data volume | BatchCount: 10 / 100 / 1000 / 10000 rows |
| Benchmark mode | `[MemoryDiagnoser]` + `[MediumRunJob]` (Job=MediumRun, InProcessEmitToolchain, IterationCount=15, LaunchCount=1, WarmupCount=10) |
| Compared ORMs | LiteOrm, Dapper, FreeSql, SqlSugar, EFCore; SearchAsDict excludes EFCore |

> The full report is committed as `LiteOrm.Benchmark/LiteOrm.Benchmark.OrmBenchmark-report-github.md`; after running the benchmark, BenchmarkDotNet's detailed output goes to `BenchmarkDotNet.Artifacts/results/`. Visualization: https://aad8b2de3fba877d3.app.workbuddy.link/

### 10.6 Numbers worth calling out

- `Insert @10000`: LiteOrm `160,705µs`, **10.3×** faster than EFCore's `1,659,390µs`; **1.40×** faster than Dapper's `225,720µs`. Memory at the same scale: LiteOrm `16,068KB` vs EFCore `313,528KB` — **19.5×** less. GC: LiteOrm `333.33 / 0 / 0` (G0/G1/G2) vs EFCore `13,000 / 7,000 / 1,000` — about **1/39** the Gen0 collections.
- `Upsert @10000`: SqlSugar `6,449,188µs` time / `3,409,800KB` memory / GC `139,000 / 4,000 / 1,000` — all three dimensions collapse. Time is **28.8×** LiteOrm, memory **158×**, Gen0 GC **209×**.
- `JoinQuery @10000`: LiteOrm `64,417µs` — **2.48×** faster than EFCore's `159,546µs` and **1.34×** faster than Dapper's `86,056µs`. Memory `1,857KB` is **50.7×** less than EFCore's `94,176KB`, with GC `0 / 0 / 0`.
- `SearchAs @10000`: LiteOrm `13,249µs` ranks first; EFCore `14,417µs` (8.8% slower), SqlSugar `17,878µs`, Dapper `20,656µs`, FreeSql `38,199µs` (2.88× LiteOrm). Memory `1,289KB` is also best; EFCore `16,328KB` (about 12.7×). At 1000 rows Dapper `1,966µs` edges out LiteOrm `2,021µs` (2.8%), while LiteOrm leads at 10 / 100 rows.
- `SearchAsDict @10000`: LiteOrm `13,407µs` is fastest; Dapper `18,530µs` (38% slower), FreeSql `31,331µs` (2.34×), SqlSugar `53,356µs` (3.98×). On memory Dapper `2,072KB` is best; LiteOrm `3,903KB`, FreeSql `6,311KB`, SqlSugar `22,555KB`.

## 11. Trade-offs and what they cost

The techniques above rest on a fixed set of internal trade-offs. Each one has a cost, so keep them in mind while tuning.

| Decision | What it does | Cost / boundary |
|:---|:---|:---|
| Metadata cache | `TableInfoProvider` singleton caches `TableDefinition` / `TableView` | Runtime metadata changes must happen before the first query |
| Command cache | Caches the `DbCommand` instance keyed by `(Type, methodName)` | The key does not include SQL text, so statements whose SQL varies must pass `useCache=false` |
| Hand-written pool | Named per data source, with read-only replica round-robin; connections are opened outside the pool lock | Aging, invalidation and return semantics are all managed manually |
| Context lock | `SemaphoreSlim(1,1)` exclusive access plus `AutoLockDataReader` extending the hold | One connection is serial, and long result sets occupy it |
| Lazy results | `EnumerableResult` / `ValueResult` defer execution | Evaluation point and command scope must be released together |
| Dual init paths | `LiteOrmContext` (no DI) / `AddLiteOrm` (MS DI) / `RegisterLiteOrm` (Autofac) | The paths are independent, so one must be chosen explicitly |
| Constant slice | `Column.Constant` → `TableDefinition.ConstFilter` | Slices on joined tables can only be derived through `AliasConstFilter` |

The command cache row is stated per statement: constant-filter statements are `GetObject`, `ExistsKey`, `Update`, `Delete`, `DeleteByKeys`, plus batch update, batch delete and batch ID existence checks. `Insert` and `BatchInsert` always use the cache. The constant-slice mechanism itself is covered in [Permission Filtering and User Scopes](./permission-filtering.en.md).

## Related Links

- [Back to docs hub](../README.en.md)
- [Associations](../core-usage/associations.en.md)
- [Transactions](../di/transactions.en.md)
- [Expression Extension](../extensibility/expression-extension.en.md)

