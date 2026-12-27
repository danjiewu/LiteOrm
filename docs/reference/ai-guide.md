# LiteOrm API 使用指南（AI 适用）

## 环境与依赖包

- 运行环境：`.NET 8.0+`；`netstandard2.0` 兼容 .NET Framework 4.6.1+。
- NuGet：`LiteOrm`（自动携带 `LiteOrm.Common`）、`LiteOrm.DependencyInjection`（Autofac + Castle，AOP 事务/权限/日志）、`LiteOrm.Remote` / `LiteOrm.Remote.Server`（远程调用）。
- 数据库驱动：SQL Server `Microsoft.Data.SqlClient`、MySQL `MySqlConnector`、PostgreSQL `Npgsql`、Oracle `Oracle.ManagedDataAccess.Core`、SQLite `Microsoft.Data.Sqlite`。
- 支持 SQL Server 2012+、MySQL 8.0+、Oracle 12c+、PostgreSQL、SQLite；国产/兼容库（达梦、人大金仓、GaussDB、OceanBase、TiDB、GreatDB）继承对应主流方言。

## 一、配置与注册

### appsettings.json

```json
{
  "LiteOrm": {
    "Default": "DefaultConnection",
    "DataSources": [
      {
        "Name": "DefaultConnection",
        "ConnectionString": "Server=(local);Database=TestDB;User Id=sa;Password=123456;",
        "Provider": "System.Data.SqlClient.SqlConnection, System.Data.SqlClient",
        "SqlBuilder": null,
        "KeepAliveDuration": "00:10:00",
        "PoolSize": 16,
        "MaxPoolSize": 100,
        "ParamCountLimit": 1000,
        "SyncTable": false,
        "ReadOnlyConfigs": [
          {
            "ConnectionString": "Server=replica;Database=TestDB;User Id=sa;Password=123456;",
            "KeepAliveDuration": null,
            "PoolSize": null,
            "MaxPoolSize": null,
            "ParamCountLimit": null
          }
        ]
      }
    ]
  }
}
```

| 字段                                | 类型         | 默认值        | 说明                                     |
| --------------------------------- | ---------- | ---------- | -------------------------------------- |
| `Default`                         | `string`   | —          | 默认数据源名称                                |
| `DataSources[].Name`              | `string`   | —          | 数据源名称（`[Table]` 的 `DataSource` 参数引用此值） |
| `DataSources[].ConnectionString`  | `string`   | —          | 数据库连接字符串                               |
| `DataSources[].Provider`          | `string`   | —          | 连接类型全名，格式：`TypeName, AssemblyName`（加载时解析为 `ProviderType`） |
| `DataSources[].SqlBuilder`        | `string`   | `null`     | SQL 构建器类型全名（可选，加载时解析为 `SqlBuilderType`，不填则按 Provider 自动匹配） |
| `DataSources[].KeepAliveDuration` | `TimeSpan` | `00:10:00` | 连接保活时长（`00:00:00` = 无限制）               |
| `DataSources[].PoolSize`          | `int`      | `16`       | 连接池缓存的最大连接数                            |
| `DataSources[].MaxPoolSize`       | `int`      | `100`      | 最大并发连接数限制                              |
| `DataSources[].ParamCountLimit`   | `int`      | `1000`     | SQL 参数数量上限（`0` = 无限制）                  |
| `DataSources[].SyncTable`         | `bool`     | `false`    | 是否自动同步建表；连接池级默认值，可被 `[Table(SyncTable = ...)]` 实体级配置或 `DatabaseSync.OnTableSyncing` 事件覆盖 |
| `DataSources[].ReadOnlyConfigs[]` | `array`    | `[]`       | 只读库配置列表（读写分离），各字段不填时继承主库配置             |

### 服务注册

LiteOrm 提供三种接入方式，按是否需要 DI 容器与 AOP 拦截选择：

| 方式 | 包 | 调用位置 | DI 容器 | AOP 拦截 |
| --- | --- | --- | --- | --- |
| `LiteOrmContext` | `LiteOrm`（基础库） | 直接 `new LiteOrmContext()` | ❌ 不需要 | ❌ |
| `AddLiteOrm()` | `LiteOrm`（基础库） | `builder.Services.AddLiteOrm(...)` | ✅ MS DI | ❌ |
| `RegisterLiteOrm()` | `LiteOrm.DependencyInjection` | `builder.Host.RegisterLiteOrm(...)` | ✅ MS DI + Autofac 桥接 | ✅ Autofac + Castle 动态代理 |

#### AddLiteOrm（纯 MS DI，无 AOP）

```csharp
using LiteOrm;

builder.Services.AddLiteOrm();                        // 基本注册

builder.Services.AddLiteOrm(options =>
{
    options.AutoRegisterServices = true;              // 默认 true，自动注册 [AutoRegister] 类型
    options.ConfigureServices = sc => sc.AddMyApp();  // 追加自定义服务注册钩子（可选）
});
```

#### RegisterLiteOrm（Autofac + AOP）

```csharp
using LiteOrm.DependencyInjection;

builder.Host.RegisterLiteOrm();                        // 基本注册

builder.Host.RegisterLiteOrm(options =>
{
    options.AutoRegisterServices = true;                          // 默认 true，扫描注册 [AutoRegister] 类型（含拦截器支持）
    // 作用域跟踪默认自动启用，无需配置
    options.Assemblies = new[] { typeof(MyService).Assembly };    // 限定扫描程序集（默认扫描全部）
    options.RegisterSqlBuilder("DefaultConnection", new MySqlBuilder()); // 按数据源名称注册
    options.RegisterSqlBuilder(typeof(SqlConnection), new MySqlBuilder()); // 按连接类型注册
});
```

#### LiteOrmContext（不使用 DI 容器）

不引入任何 DI 容器时，用 `LiteOrmContext` 登记数据源并创建会话，再把会话直接传给 DAO 构造函数。这条线路与上面两条**完全分开**：不注册服务、不读取 `IConfiguration`，`CreateSession()` 会把新会话绑定为 `SessionManager.Current`。需要当前用户身份时可用 `CreateSession(userContext)` 传入 `IUserContext`（未传则 `SessionManager.UserContext` 为 `null`）。

```csharp
using LiteOrm;
using Microsoft.Data.Sqlite;

using var context = new LiteOrmContext()
    .AddDataSource<SqliteConnection>("DefaultConnection", "Data Source=app.db", syncTable: true);

using var session = context.CreateSession();
var dao = new ObjectDAO<User>(session);
var viewDao = new ObjectViewDAO<UserView>(session);

await dao.InsertAsync(new User { UserName = "admin", Age = 18 });
var adults = await viewDao.Search(Expr.Prop("Age") > 18).ToListAsync();
```

- `AddDataSource<TConnection>(name, connectionString, @default, syncTable, sqlBuilder, poolSize, maxPoolSize, paramCountLimit, keepAliveDuration)`：提供程序类型取 `TConnection`，连接池参数与建表同步在**这一次调用里配齐**，上下文不提供任何后置设置方法。
- 需要显式构造配置时用 `AddDataSource(DataSourceConfig config, bool @default = false)`；`DataSourceConfig.ProviderType` / `SqlBuilderType` 是可赋值的 `Type?`（代码里只能赋 `Type`；`appsettings.json` 的 `Provider` / `SqlBuilder` 字符串键在加载时解析为 `Type`，失败抛 `TypeLoadException`）。
- API 面很窄：`AddDataSource` / `CreateSession` / `DataSources` / `DefaultDataSourceName` / `GetDataSource` / `Dispose`，日志工厂由构造函数注入。
- **建池时机**：首次 `CreateSession()` 按当前数据源配置一次建好全部连接池，此后 `AddDataSource` 抛 `InvalidOperationException`：所有 `AddDataSource` 必须排在首次 `CreateSession()` 之前。
- `Dispose()` 只销毁连接池工厂，不改 `SessionManager.Current`，因此不影响同进程内的 DI 线路。
- 需要 AOP（`[Transaction]` / `[ServicePermission]` / `[ServiceLog]`）时必须改用 `RegisterLiteOrm()`；`LiteOrmContext` 与 `AddLiteOrm()` 都不提供 AOP。

#### `[AutoRegister]` 自动注册机制

标记 `[AutoRegister]` 的类型会被自动注册到 DI 容器。注册方式按构建模式自动选择，无需手动切换：

| 构建模式 | 注册方式 | 说明 |
| --- | --- | --- |
| AOT / 裁剪（`PublishAot` / `IsAotCompatible` / `PublishTrimmed` 等为 `true`） | 编译期源生成器（`LiteOrm.Generators.AutoRegisterGenerator`） | 生成注册代码，由模块初始化器登记，无反射 |
| 非 AOT（默认） | 运行时程序集扫描 | `LiteOrmAutoRegistration.Apply()` 反射扫描引用程序集中带 `[AutoRegister]` 的类型 |

- `AutoRegisterServices` 选项（默认 `true`）只控制**用户自定义**服务与 DAO 的自动注册，由 `RuntimeFeature.IsDynamicCodeSupported` 在两种方式间自动分流；设为 `false` 时跳过这部分注册，需手动注册自定义服务。
- 框架内置的泛型 DAO 与服务（`ObjectDAO<>` / `ObjectViewDAO<>` / `EntityService<>` / `EntityViewService<>` 及其接口）不受该选项影响，由 `AddLiteOrm()` 固定注册，`AutoRegisterServices` 为 `false` 时同样可用。
- 注册范围由 `[AutoRegister]` 的 `Policy` 枚举 `RegisterPolicy` 控制：`All`（默认，实现类型自身 + 接口）、`Self`（仅自身）、`Interface`（仅接口）。
- `RegisterLiteOrm()`：Autofac 程序集扫描注册，并自动应用 `[InterceptAttribute]`、`IEntityService` 系列接口，以及带 `[Service]`（`IsService=true`）特性的类型的 Castle 拦截器（`ServiceInvokeInterceptor`）。
- 源生成默认在 AOT 构建时自动启用；如需在普通构建里也生成（例如提前验证 AOT 兼容性），在程序集上显式声明 `[assembly: LiteOrmCodeGen]`（`LiteOrmCodeGenAttribute`）。

AOT 构建下的完整注意事项（DI 线路、关联元数据、固定切片、转换器声明）见 [NativeAOT 支持](../advanced-topics/aot.md)。

## 二、实体与视图定义

```csharp
[Table("Users")]
public class User : ObjectBase
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }
    [Column("UserName")]
    public string? UserName { get; set; }
    [Column("Age")]
    public int Age { get; set; }
    [Column("DeptId")]
    [ForeignType(typeof(Department), Alias = "Dept")]
    public int? DeptId { get; set; }
}

// 视图（用于关联查询）
public class UserView : User
{
    [ForeignColumn(typeof(Department), Property = "DeptName")]
    public string? DeptName { get; set; }
}
```

### `[Table]` 特性

| 参数 | 说明 |
| --- | --- |
| `Name` | 数据库表名，支持占位符分表。 |
| `DataSource` | 指定当前实体所属数据源。未设置时回退到程序集级 `[assembly: DataSource]` 的 `DataSourceName`，仍未设置则使用默认数据源；优先级：`[Table]` > 程序集 > 默认数据源。 |
| `SyncTable` | 实体级表结构同步模式，枚举 `SyncTableMode`（`Default` / `Never` / `Always`），默认 `Default`。`Never`/`Always` 覆盖数据源级 `SyncTable` 配置；`Default` 时回退到程序集级 `[assembly: DataSource(SyncTable = ...)]`。 |
| `AutoGenerateColumns` | 是否为未标注 `[Column]` 的属性自动生成列，默认 `true`。设为 `false` 时只有显式标注 `[Column]` 的属性才映射为列，未标注的一律忽略，`[ForeignColumn]` 不受影响。未显式设置时回退到程序集级 `[assembly: DataSource(AutoGenerateColumns = ...)]`。 |

```csharp
[Table("Logs", SyncTable = SyncTableMode.Always)] // 始终自动建表，即使数据源 SyncTable=false
public class Log { ... }

[Table("Legacy", SyncTable = SyncTableMode.Never)] // 永不自动建表，即使数据源开启了 SyncTable
public class Legacy { ... }
```

> `SyncTable` 判定优先级：`OnTableSyncing` 事件 > `[Table(SyncTable = ...)]`（`Never`/`Always`）> 程序集级 `[assembly: DataSource(SyncTable = ...)]` > 连接池级 `SyncTable`。

## 三、服务定义

```csharp
// 实体类型 == 视图类型（EntityService<T>，等价于 EntityService<T, T>）
public interface IUserService
    : IEntityService<User>, IEntityServiceAsync<User>,
      IEntityViewService<User>, IEntityViewServiceAsync<User>
{ }
public class UserService : EntityService<User>, IUserService { }

// 实体类型 != 视图类型（EntityService<T, TView>，TView 必须继承自 T）
public interface IUserService
    : IEntityService<User>, IEntityServiceAsync<User>,
      IEntityViewService<UserView>, IEntityViewServiceAsync<UserView>
{ }
public class UserService : EntityService<User, UserView>, IUserService { }
```

## 四、API 参考

### IEntityService<T>（增删改）

| 方法                                                   | 返回类型   |
| ---------------------------------------------------- | ------ |
| `Insert(T entity)`                                   | `bool` |
| `Update(T entity)`                                   | `bool` |
| `UpdateOrInsert(T entity)`                           | `bool` |
| `Delete(T entity)`                                   | `bool` |
| `DeleteID(object id, params string[] tableArgs)`     | `bool` |
| `DeleteAll(LogicExpr expr, params string[] tableArgs)`  | `int`  |
| `UpdateAll(UpdateExpr expr, params string[] tableArgs)` | `int`  |
| `BatchInsert(IEnumerable<T> entities)`               | `void` |
| `BatchUpdate(IEnumerable<T> entities)`               | `void` |
| `BatchUpdateOrInsert(IEnumerable<T> entities)`       | `void` |
| `BatchDelete(IEnumerable<T> entities)`               | `void` |
| `Batch(IEnumerable<EntityOperation<T>> entities)`    | `void` |

### IEntityServiceAsync<T>（异步增删改）

| 方法                                                                                        | 返回类型         |
| ----------------------------------------------------------------------------------------- | ------------ |
| `InsertAsync(T entity, CancellationToken ct = default)`                                   | `Task<bool>` |
| `UpdateAsync(T entity, CancellationToken ct = default)`                                   | `Task<bool>` |
| `UpdateOrInsertAsync(T entity, CancellationToken ct = default)`                           | `Task<bool>` |
| `DeleteAsync(T entity, CancellationToken ct = default)`                                   | `Task<bool>` |
| `DeleteIDAsync(object id, string[] tableArgs = null, CancellationToken ct = default)`     | `Task<bool>` |
| `DeleteAllAsync(LogicExpr expr, string[] tableArgs = null, CancellationToken ct = default)`  | `Task<int>`  |
| `UpdateAllAsync(UpdateExpr expr, string[] tableArgs = null, CancellationToken ct = default)` | `Task<int>`  |
| `BatchInsertAsync(IEnumerable<T> entities, CancellationToken ct = default)`               | `Task`       |
| `BatchUpdateAsync(IEnumerable<T> entities, CancellationToken ct = default)`               | `Task`       |
| `BatchUpdateOrInsertAsync(IEnumerable<T> entities, CancellationToken ct = default)`       | `Task`       |
| `BatchDeleteAsync(IEnumerable<T> entities, CancellationToken ct = default)`               | `Task`       |
| `BatchAsync(IEnumerable<EntityOperation<T>> entities, CancellationToken ct = default)`     | `Task`       |

### IEntityViewService<TView>（查询，Expr 风格）

| 方法                                                                  | 返回类型          |
| ------------------------------------------------------------------- | ------------- |
| `GetObject(object id, params string[] tableArgs)`                   | `TView`       |
| `SearchOne(Expr expr, params string[] tableArgs)`                   | `TView`       |
| `Search(Expr expr = null, params string[] tableArgs)`               | `List<TView>` |
| `SearchAs<TResult>(QueryExpr selectExpr, params string[] tableArgs)` | `List<TResult>` |
| `SearchOneAs<TResult>(QueryExpr selectExpr, params string[] tableArgs)` | `TResult` |
| `ForEach(Expr expr, Action<TView> func, params string[] tableArgs)` | `void`        |
| `ExistsID(object id, params string[] tableArgs)`                    | `bool`        |
| `Exists(Expr expr, params string[] tableArgs)`                      | `bool`        |
| `Count(Expr expr = null, params string[] tableArgs)`                | `int`         |

### IEntityViewServiceAsync<TView>（异步查询）

| 方法                                                                                                           | 返回类型                |
| ------------------------------------------------------------------------------------------------------------ | ------------------- |
| `GetObjectAsync(object id, string[] tableArgs = null, CancellationToken ct = default)`                       | `Task<TView>`       |
| `SearchOneAsync(Expr expr, string[] tableArgs = null, CancellationToken ct = default)`                       | `Task<TView>`       |
| `SearchAsync(Expr expr = null, string[] tableArgs = null, CancellationToken ct = default)`                   | `Task<List<TView>>` |
| `SearchAsAsync<TResult>(QueryExpr selectExpr, params string[] tableArgs)`                                   | `Task<List<TResult>>` |
| `SearchOneAsAsync<TResult>(QueryExpr selectExpr, params string[] tableArgs)`                                | `Task<TResult>` |
| `ForEachAsync(Expr expr, Func<TView, Task> func, string[] tableArgs = null, CancellationToken ct = default)` | `Task`              |
| `ExistsIDAsync(object id, string[] tableArgs = null, CancellationToken ct = default)`                        | `Task<bool>`        |
| `ExistsAsync(Expr expr, string[] tableArgs = null, CancellationToken ct = default)`                          | `Task<bool>`        |
| `CountAsync(Expr expr = null, string[] tableArgs = null, CancellationToken ct = default)`                    | `Task<int>`         |

### Lambda 表达式扩展方法

> 以下方法来自 `LambdaExprExtensions`，无需修改服务类即可使用。

| 方法                                                                                                                                             | 返回类型                |
| ---------------------------------------------------------------------------------------------------------------------------------------------- | ------------------- |
| `DeleteAll(Expression<Func<T, bool>> expression, params string[] tableArgs)`                                                                   | `int`               |
| `DeleteAllAsync(Expression<Func<T, bool>> expression, string[] tableArgs = null, CancellationToken ct = default)`                              | `Task<int>`         |
| `Search(Expression<Func<TView, bool>> expression, string[] tableArgs = null)`                                                                  | `List<TView>`       |
| `Search(Expression<Func<IQueryable<TView>, IQueryable<TView>>> expression, string[] tableArgs = null)`                                         | `List<TView>`       |
| `Search(IQueryable<TView> query, string[] tableArgs = null)`                                                                                   | `List<TView>`       |
| `SearchOne(Expression<Func<TView, bool>> expression, string[] tableArgs = null)`                                                               | `TView`             |
| `SearchOne(Expression<Func<IQueryable<TView>, IQueryable<TView>>> expression, string[] tableArgs = null)`                                      | `TView`             |
| `SearchOne(IQueryable<TView> query, string[] tableArgs = null)`                                                                                | `TView`             |
| `Exists(Expression<Func<TView, bool>> expression, params string[] tableArgs)`                                                                  | `bool`              |
| `Count(Expression<Func<TView, bool>> expression, params string[] tableArgs)`                                                                   | `int`               |
| `SearchAsync(Expression<Func<TView, bool>> expression, string[] tableArgs = null, CancellationToken ct = default)`                             | `Task<List<TView>>` |
| `SearchAsync(Expression<Func<IQueryable<TView>, IQueryable<TView>>> expression, string[] tableArgs = null, CancellationToken ct = default)`    | `Task<List<TView>>` |
| `SearchAsync(IQueryable<TView> query, string[] tableArgs = null, CancellationToken ct = default)`                                              | `Task<List<TView>>` |
| `SearchOneAsync(Expression<Func<TView, bool>> expression, string[] tableArgs = null, CancellationToken ct = default)`                          | `Task<TView>`       |
| `SearchOneAsync(Expression<Func<IQueryable<TView>, IQueryable<TView>>> expression, string[] tableArgs = null, CancellationToken ct = default)` | `Task<TView>`       |
| `SearchOneAsync(IQueryable<TView> query, string[] tableArgs = null, CancellationToken ct = default)`                                           | `Task<TView>`       |
| `ExistsAsync(Expression<Func<TView, bool>> expression, string[] tableArgs = null, CancellationToken ct = default)`                             | `Task<bool>`        |
| `CountAsync(Expression<Func<TView, bool>> expression, string[] tableArgs = null, CancellationToken ct = default)`                              | `Task<int>`         |
| `SearchAs(Expression<Func<IQueryable<TView>, IQueryable<TResult>>> expression, string[] tableArgs = null)`                                     | `List<TResult>`     |
| `SearchAs(IQueryable<TResult> query, string[] tableArgs = null)`                                                                               | `List<TResult>`     |
| `SearchOneAs(Expression<Func<IQueryable<TView>, IQueryable<TResult>>> expression, string[] tableArgs = null)`                                  | `TResult`           |
| `SearchOneAs(IQueryable<TResult> query, string[] tableArgs = null)`                                                                            | `TResult`           |
| `SearchAsAsync(Expression<Func<IQueryable<TView>, IQueryable<TResult>>> expression, string[] tableArgs = null, CancellationToken ct = default)` | `Task<List<TResult>>` |
| `SearchAsAsync(IQueryable<TResult> query, string[] tableArgs = null, CancellationToken ct = default)`                                          | `Task<List<TResult>>` |
| `SearchOneAsAsync(Expression<Func<IQueryable<TView>, IQueryable<TResult>>> expression, string[] tableArgs = null, CancellationToken ct = default)` | `Task<TResult>`     |
| `SearchOneAsAsync(IQueryable<TResult> query, string[] tableArgs = null, CancellationToken ct = default)`                                       | `Task<TResult>`     |

> 补充说明：Service 查询公开入口包括 `Expr`、其 Lambda 扩展（含 `SearchAs` / `SearchOneAs` / `SearchAsAsync` / `SearchOneAsAsync` 投影）、接收 `IQueryable<T>` 的重载，以及基于 `QueryExpr` 的 `SearchAs(...)` / `SearchAsAsync(...)`；`Expr.Query` 与 IQueryable Lambda 写法均保持可用。如果需要 `ExprString`、完整 SQL 或 DataTable 查询，请切换到 DAO。

### ObjectDAO<T>（仅增删改）

| 方法                                                                                  | 返回类型                         |
| ----------------------------------------------------------------------------------- | ---------------------------- |
| `Insert(T entity)`                                                                  | `bool`                       |
| `Update(T entity, object timestamp = null)`                                         | `bool`                       |
| `Delete(T entity)`                                                                  | `bool`                       |
| `Delete(LogicExpr expr)`                                                            | `int`                        |
| `Update(UpdateExpr expr)`                                                           | `int`                        |
| `BatchInsert(IEnumerable<T> entities)`                                               | `void`                       |
| `BatchUpdate(IEnumerable<T> entities)`                                               | `void`                       |
| `BatchDelete(IEnumerable<T> entities)`                                               | `void`                       |
| `UpdateOrInsert(T entity)`                                                          | `UpdateOrInsertResult`       |
| `BatchUpdateOrInsert(IEnumerable<T> entities)`                                      | `void`                       |
| `InsertAsync(T entity, CancellationToken ct = default)`                              | `Task<bool>`                 |
| `UpdateAsync(T entity, object timestamp = null, CancellationToken ct = default)`    | `Task<bool>`                 |
| `DeleteAsync(T entity, CancellationToken ct = default)`                              | `Task<bool>`                 |
| `DeleteAsync(LogicExpr expr, CancellationToken ct = default)`                       | `Task<int>`                  |
| `UpdateAsync(UpdateExpr expr, CancellationToken ct = default)`                      | `Task<int>`                  |
| `BatchInsertAsync(IEnumerable<T> entities, CancellationToken ct = default)`       | `Task`                       |
| `BatchUpdateAsync(IEnumerable<T> entities, CancellationToken ct = default)`         | `Task`                       |
| `BatchDeleteAsync(IEnumerable<T> entities, CancellationToken ct = default)`         | `Task`                       |
| `UpdateOrInsertAsync(T entity, CancellationToken ct = default)`                      | `Task<UpdateOrInsertResult>` |
| `BatchUpdateOrInsertAsync(IEnumerable<T> entities, CancellationToken ct = default)` | `Task`                       |
| `DeleteByKeys(params object[] keys)`                                                | `bool`                       |
| `DeleteByKeysAsync(object[] keys, CancellationToken ct = default)`                  | `Task<bool>`                 |
| `BatchDeleteByKeys(IEnumerable keys)`                                               | `void`                       |
| `BatchDeleteByKeysAsync(IEnumerable keys, CancellationToken ct = default)`          | `Task`                       |

### ObjectViewDAO<T>（仅查询）

`EnumerableResult<T>` 支持：`.ToList()` / `.ToListAsync()` / `.FirstOrDefault()` / `.FirstOrDefaultAsync()` / `.GetResult()` / `.GetResultAsync()` / `await foreach`

| 方法                                                                                                                            | 返回类型                        |
| ----------------------------------------------------------------------------------------------------------------------------- | --------------------------- |
| `Search(Expr expr = null)`                                                                                                    | `EnumerableResult<T>`       |
| `Search(Expression<Func<IQueryable<T>, IQueryable<T>>> expr)`                                                                 | `EnumerableResult<T>`       |
| `Search(IQueryable<T> query)`                                                                                                 | `EnumerableResult<T>`       |
| `Search(ref ExprString sqlBody, bool isFull = false)`                                                                         | `EnumerableResult<T>`       |
| `SearchAs<TResult>(QueryExpr selectExpr, Func<AutoLockDataReader, TResult> readerFunc = null)`                               | `EnumerableResult<TResult>` |
| `SearchAs<TResult>(Expression<Func<IQueryable<T>, IQueryable<TResult>>> expr, Func<AutoLockDataReader, TResult> readerFunc = null)` | `EnumerableResult<TResult>` |
| `SearchAs<TResult>(IQueryable<TResult> query, Func<AutoLockDataReader, TResult> readerFunc = null)`                           | `EnumerableResult<TResult>` |
| `SearchAs<TResult>(ref ExprString sqlBody)`                                                                                  | `EnumerableResult<TResult>` |
| `GetObject(params object[] keys)`                                                                                             | `EnumerableResult<T>`       |
| `Count(Expr expr)`                                                                                                            | `ValueResult<int>`          |
| `Exists(object o)` / `Exists(T o)`                                                                                            | `ValueResult<bool>`         |
| `ExistsKey(params object[] keys)`                                                                                             | `ValueResult<bool>`         |
| `Exists(Expr expr)`                                                                                                           | `ValueResult<bool>`         |

### DataViewDAO<T>（查询，返回 DataTable）

`DataTableResult` 支持：`.GetResult()` / `.GetResultAsync()`

| 方法                                                    | 返回类型              |
| ----------------------------------------------------- | ----------------- |
| `Search(Expr expr)`                                   | `DataTableResult` |
| `Search(string[] propertyNames, Expr expr)`           | `DataTableResult` |
| `Search(ref ExprString sqlBody, bool isFull = false)` | `DataTableResult` |
| `Search<TInput, TResult>(IQueryable<TResult> query)`（扩展） | `DataTableResult` |
| `Search<TInput, TResult>(string[] propertyNames, IQueryable<TResult> query)`（扩展） | `DataTableResult` |

### DataDAO<T>（按列值批量更新）

不加载实体，直接按「属性名 → 值」集合更新，适合只需修改若干列的场景。

| 方法                                                                                   | 返回类型              |
| ------------------------------------------------------------------------------------ | ----------------- |
| `UpdateAllValues(IEnumerable<KeyValuePair<string, object>> values, LogicExpr expr)`  | `NonQueryResult`  |
| `UpdateValues(IEnumerable<KeyValuePair<string, object>> values, params object[] keys)` | `NonQueryResult`  |

`values` 的 key 是实体**属性名**（不是列名），不存在时抛异常；返回的 `NonQueryResult` 通过 `.Execute()` / `.ExecuteAsync()` 执行。

## 五、事务

```csharp
// 声明式
[Transaction]
public void Transfer() { ... }

// 手动
var sessionManager = SessionManager.Current;
sessionManager.BeginTransaction();
try { sessionManager.Commit(); }
catch { sessionManager.Rollback(); throw; }
```

### 并发与读写分离

- 乐观并发：`[Column("Version", IsTimestamp = true)]` 标记时间戳列；更新时把读到的旧值传给 `Update(entity, oldVersion)` / `UpdateAsync(entity, oldVersion, ct)`。冲突时影响 0 行并返回 `false`，不抛异常；新值取自实体当前属性，框架不做自增。
- 按主键 `Delete` / `DeleteID` 不带时间戳条件；需要并发保护时改用 `DeleteAll(Prop("Id") == id & Prop("Version") == oldVersion)`。
- 配置 `DataSources[].ReadOnlyConfigs` 后，视图 DAO（`IsView = true`）的查询走只读副本；事务内查询强制走主库；同一会话复用已选中的副本，多个副本轮询；需要强一致时把读取放进事务，或覆盖 `IsView => false`。

## 六、高级特性

### 分表

```csharp
[Table("Orders_{0}")]
public class Order : ObjectBase, IArged
{
    public string[] GetArgs() => new string[] { (UserId % 10).ToString() };
}
```

### 多数据源

```csharp
[Table("Users", DataSource = "Secondary")]
public class User : ObjectBase { ... }

// 程序集级默认值（仅覆盖 Table 属性，不定义连接串/Provider/连接池等数据源配置）
[assembly: DataSource("Secondary", SyncTable = SyncTableMode.Never, AutoGenerateColumns = false)]
```

优先级：实体 `[Table]` > 程序集 `[assembly: DataSource]` > 全局默认。

### 自定义 DAO / Service

```csharp
public interface IUserCustomDAO : IObjectViewDAO<UserView> { ... }
public class UserCustomDAO : ObjectViewDAO<UserView>, IUserCustomDAO { ... }

public interface IUserService : IEntityService<User>, IEntityServiceAsync<User> { ... }
public class UserService : EntityService<User>, IUserService { ... }
```

### ServiceFactory

```csharp
public interface ServiceFactory
{
    IUserService UserService { get; }
    IUserCustomDAO UserCustomDAO { get; }
}
services.AddServiceGenerator<ServiceFactory>();
var factory = scope.ServiceProvider.GetRequiredService<ServiceFactory>();
```

### Service 异常处理事件

通过注入 `IServiceExceptionEvent` 订阅服务方法异常（通知性质，不影响调用流程）：

```csharp
public class ExceptionEvent : IServiceExceptionEvent
{
    public void OnException(ServiceExceptionContext context)
    {
        // 读取异常、方法名、参数、SQL 栈等上下文
    }
}

services.AddScoped<ExceptionEvent>();
services.AddScoped<IServiceExceptionEvent>(sp => sp.GetRequiredService<ExceptionEvent>());
```

- `ServiceInvokeInterceptor` 通过 `IServiceInvokingEvent` / `IServiceInvokedEvent` / `IServiceExceptionEvent` 三个注入式事件接口通知调用生命周期
- 异常事件为通知性质，异常仍会原样抛出
- `RemoteServiceInvokeInterceptor.ExceptionHandling` 为远程服务保留的静态事件，可把异常转成约定返回结果

### 实体服务事件（IEntityServiceEvent<T>）

实现 `IEntityServiceEvent<T>` 并注册到容器，即可在实体操作前后插入审计日志、缓存失效、变更通知等逻辑。Before 系列返回 `false` 会取消该次操作（全部返回 `true` 才继续），After 系列在操作成功后触发。接口成员为抽象方法，只关心部分回调时可继承 `EntityServiceEventBase<T>`。

```csharp
public class UserAuditEvent : EntityServiceEventBase<User>
{
    public override bool OnInserting(User entity) => entity.Age >= 0;   // 返回 false 取消插入
    public override void OnInserted(User entity) { /* 审计日志、缓存失效 */ }
}

services.AddScoped<IEntityServiceEvent<User>, UserAuditEvent>();
```

可覆盖的回调：`OnInserting` / `OnUpdating` / `OnUpdatingOrInserting` / `OnDeleting` 与对应 `OnInserted` / `OnUpdated` / `OnUpdatedOrInserted` / `OnDeleted`；按 ID 的 `OnDeleteIDing` / `OnBatchDeleteIDing`；按条件的 `OnDeleteAlling` / `OnUpdateAlling` 及对应 `*ed` 回调（携带受影响行数）。批量方法逐条触发单条事件。

事件订阅者是惰性解析的：构造实体服务实例不会触碰订阅者，首次真正触发事件通知时才从容器索取并缓存，此后所有操作复用同一份集合。因此订阅者构造函数中抛出的异常会在首次实体操作时暴露，而不是在解析 `IEntityService<T>` 时暴露。

> `IEntityServiceEvent<T>` 是实体业务事件，与拦截器层的 `IServiceInvokingEvent` / `IServiceInvokedEvent` / `IServiceExceptionEvent` 是两套独立机制。

## 七、特性速查

| 特性                                                           | 用途                           |
| ------------------------------------------------------------ | ---------------------------- |
| `[Table("TableName")]`                                       | 指定表名，可选 `DataSource` 参数      |
| `[Column("ColName", IsPrimaryKey, IsIdentity, IdentityStart, IdentityIncreasement)]` | 指定列名和属性；`IdentityStart`/`IdentityIncreasement` 自定义自增起始值与增量（SQL Server/达梦/Oracle 列级支持，MySQL 表级 `AUTO_INCREMENT=n`，SQLite/PG 不支持） |
| `[ForeignType(typeof(T), Alias, AutoExpand)]`                | 指定外键关联类型，`AutoExpand` 扩展关联路径 |
| `[TableJoin(typeof(T), ForeignKeys, AliasName, AutoExpand)]` | 类级关联定义，支持复合键和路径复用            |
| `[ForeignColumn(typeof(T), Property)]`                       | 从关联表获取的列（用于视图）               |
| `[Transaction]`                                              | 声明式事务                        |
| `[AutoRegister]`                                             | 自动注册到 DI 容器；AOT 模式由源生成器编译期生成注册代码，非 AOT 模式运行时程序集扫描 |
| `[assembly: LiteOrmCodeGen]`                                 | 程序集级显式启用源生成（AOT 构建下自动启用），用于非 AOT 构建提前验证 AOT 兼容性 |

## 八、Expr 表达式系统

### 三种查询方式

| 方式                           | 适用场景                  |
| ---------------------------- | --------------------- |
| Lambda 表达式 `u => u.Age > 18` | 常规固定条件（首选），编译时类型安全     |
| Expr 对象（运算符 / Fluent 方法）     | 动态条件累加、跨层复用、需要 Expr 专属能力 |
| ExprString 插值字符串             | 自定义 DAO 中的条件片段或完整 SQL |

### Expr 静态工厂方法

| 方法                                               | 返回类型              | 说明                                          |
| ------------------------------------------------ | ----------------- | ------------------------------------------- |
| `Expr.Prop("Name")`                              | `PropertyExpr`    | 属性表达式                                       |
| `Expr.Prop("alias", "Name")`                     | `PropertyExpr`    | 带表别名的属性表达式                                  |
| `Expr.Value(obj)`                                | `ValueExpr`       | 参数化值                                        |
| `Expr.Const(obj)`                                | `ValueExpr`       | 常量值（内联到 SQL，不参数化）                           |
| `Expr.Func("ABS", expr)`                         | `FunctionExpr`    | 函数调用                                        |
| `Expr.Aggregate("SUM", expr, isDistinct)`        | `FunctionExpr`    | 聚合函数（IsAggregate=true）                      |
| `Expr.Concat(e1, e2)`                            | `ValueSet`        | CONCAT 字符串拼接（扩展方法）                          |
| `Expr.Lambda<T>(u => u.Age > 18)`                | `LogicExpr`       | Lambda 转 Expr                               |
| `Expr.From(type, tableArgs)`                     | `TableExpr`       | 按 `Type` 构造链式查询起点；泛型场景用 `Expr.From<T>()` 获取 `QuerySource<T>` |
| `Expr.From<T>(tableArgs)`                        | `QuerySource<T>`  | 构造查询源；Lambda 内由解析器接管，Lambda 外可拼 IQueryable 查询，无执行器时不能取数 |
| `Expr.From<T>()...GetQueryExpr()`                | `Expr`            | 把 IQueryable 查询链转成 Expr，不需要执行器            |
| `QuerySource<T1>.Join<T2>(on)` / `JoinRelated<T2>()` | `QuerySource<T1, T2>` | 连接一张右表，返回元素为 `(T1, T2)` 的查询源 |
| `QuerySource<T1,...,Tn>.Join<Tn+1>(on)` / `JoinRelated<Tn+1>()` | `QuerySource<T1,...,Tn+1>` | 链式追加右表，n 最多 7，结果元组始终平铺；每步只写一张右表类型 |
| `IQueryable<T>.AsSource()`                       | `QuerySource<T>`  | 把 `IQueryable<T>` 静态类型收窄回查询源，继续调用异步方法 |
| `Expr.Sql("key", arg)`                           | `GenericSqlExpr`  | 动态 SQL 片段                                   |
| `Expr.Delete<T>(tableArgs)`                      | `DeleteExpr`      | 创建 DELETE 表达式                               |
| `Expr.If(condition, thenExpr, elseExpr)`         | `FunctionExpr`    | IF 表达式                                      |
| `Expr.Case(cases, elseExpr)`                     | `FunctionExpr`    | CASE 表达式（元组数组形式）                          |
| `Expr.Case(params (LogicExpr, ValueTypeExpr)[])` | `FunctionExpr`    | CASE 表达式（元组数组形式，无 ELSE）                  |
| `Expr.Case(params Expr[])`                       | `FunctionExpr`    | CASE 表达式（交替参数形式）                          |
| `Expr.Query<T>(expression)`                      | `Expr`            | IQueryable Lambda 转 Expr                    |
| `Expr.Query<T, TResult>(expression)`             | `Expr`            | 带返回值的 IQueryable Lambda 转 Expr              |
| `Expr.Exists(type, innerExpr, tableArgs)`        | `ForeignExpr`     | 关联表 EXISTS 查询                               |
| `Expr.ExistsRelated(type, innerExpr, tableArgs)` | `ForeignExpr`     | 自动关联的 EXISTS 查询                             |
| `Expr.Exists<T>(lambda)`                         | `bool`            | 仅用于 Lambda 表达式中构造 EXISTS 查询（直接调用会抛出异常）      |
| `Expr.ExistsRelated<T>(lambda)`                  | `bool`            | 仅用于 Lambda 表达式中构造自动关联的 EXISTS 查询（直接调用会抛出异常） |
| `Expr.FromRelated<T>(tableArgs)`                 | `QuerySource<T>`  | 同 `Expr.From<T>()`，Lambda 内额外补上自动关联条件                     |

> `Join` / `JoinRelated` 只用于实体表；视图模型已通过 `[ForeignColumn]` 自动生成关联 JOIN，不要与视图混用。显式多表连接使用实体类型，按关联表过滤使用 `ExistsRelated`。

补充规则：

- `PropertyExpr`、`TableExpr`、`ForeignExpr`、`FunctionExpr`、`QueryExpr`、`SelectItemExpr`、`CommonTableExpr`、`GenericSqlExpr` 等表达式，在对象比较和哈希计算时，名称与别名按**忽略大小写**处理。
- 因此 `Prop("User", "Name")` 与 `Prop("user", "name")` 可以视为同一个表达式；别名 `T0` 与 `t0` 也会被视为相同别名。

### ExprVisitor 遍历方法

`ExprVisitor` 提供四种遍历模式，所有方法均支持可选的 `CancellationToken` 参数用于外部中断：

| 方法 | 遍历模式 | 短路终止 | 说明 |
|------|---------|---------|------|
| `ExprVisitor.Visit(Func<Expr,bool>, root, order?, ct?)` | `Func<Expr,bool>` 委托 | ✅ | 返回 `false` 或取消令牌终止 |
| `ExprVisitor.Visit(Action<Expr>, root, order?, ct?)` | `Action<Expr>` 委托 | ❌ | 总是完整遍历（除非取消） |
| `ExprVisitor.Visit(IExprNodeVisitor, root, ct?)` | `IExprNodeVisitor` 接口 | ❌ | BeginVisit(前序) + EndVisit(后序) |
| `ExprVisitor.Validate(ExprValidator, root, order?, ct?)` | `ExprValidator` 基类 | ✅ | Validate 返回 `false` 或取消终止 |

> `IExprNodeVisitor` 的 `BeginVisit(Expr, CancellationToken)` 和 `EndVisit(Expr, CancellationToken)` 接收取消令牌。若在回调内通过 `CancellationTokenSource.Cancel()` 取消，遍历将中断。

### CycleDetector 循环引用检测

`CycleDetector` 使用 `ExprVisitor` 检测 `Expr` 树中的循环引用（如 `Source` 链回环）：

| 方法 | 说明 |
|------|------|
| `CycleDetector.HasCycle(Expr root)` | 是否存在循环引用 |
| `CycleDetector.FindCycle(Expr root)` | 返回造成循环的节点，无循环返回 `null` |
| `CycleDetector.Detect(Expr root)` | 返回 `CycleResult`（含 `CycleNode` 和 `Path`） |

检测基于引用相等性（`ReferenceEquals`），通过 `CancellationTokenSource` 中断遍历，不使用异常控制流。

### 运算符重载

`PropertyExpr` / `ValueTypeExpr` 上的运算符：

| 运算符                         | 说明          | 返回类型            |
| --------------------------- | ----------- | --------------- |
| `==` `!=` `>` `<` `>=` `<=` | 比较          | `LogicExpr`     |
| `+` `-` `*` `/` `%`         | 算术          | `ValueTypeExpr` |
| `-expr` `~expr`             | 一元负号 / 按位取反 | `ValueTypeExpr` |

`LogicExpr` 上的运算符：

| 运算符  | 说明                           | 返回类型      |
| ---- | ---------------------------- | --------- |
| `&`  | AND（左或右为 null 时返回另一侧，适合动态累加） | `AndExpr` |
| `\|`  | OR （左或右为 null 时返回另一侧，适合动态累加） | `OrExpr`  |
| `!`  | NOT                          | `NotExpr` |

补充说明：

- Lambda 中的三目运算符 `a ? b : c` 会自动转换为 `Expr.If(...)`，最终生成 SQL `CASE`

### PropertyExpr 扩展方法

| 分类   | 方法                                                                                                         |
| ---- | ---------------------------------------------------------------------------------------------------------- |
| 比较   | `.Equal(v)` `.NotEqual(v)` `.GreaterThan(v)` `.LessThan(v)` `.GreaterThanOrEqual(v)` `.LessThanOrEqual(v)` |
| 集合   | `.In(IEnumerable)` `.In(params items)` `.In(Expr)`                                                         |
| 范围   | `.Between(low, high)`                                                                                      |
| 字符串  | `.Like(pattern)` `.Contains(text)` `.StartsWith(text)` `.EndsWith(text)`                                   |
| Null | `.IsNull()` `.IsNotNull()`                                                                                 |
| 类型转换 | `.Cast(DbValueType)`                                                                                             |
| 别名   | `.As("alias")` → `SelectItemExpr`                                                                          |
| 聚合   | `.Count(isDistinct)` `.Sum()` `.Avg()` `.Max()` `.Min()` `.StringAgg(separator, orderBy)`              |
| 排序   | `.Asc()` `.Desc()` → `OrderByItemExpr`                                                                     |

### LogicExpr 扩展方法

`.And(right)` `.Or(right)` `.Not()`

### 链式查询构建

`Expr.From<T>()` 起点，支持如下链式调用（顺序按 SQL 子句顺序）：

```csharp
using static LiteOrm.Common.Expr;
var query = From(typeof(User))
    .Where(Prop("Age") > 18)                         // QueryExpr.Where
    .SelectAll()                                     // QueryExpr，等价于 SELECT *
    .Where(Prop("Status") == 1)
    .OrderBy(Prop("DeptId").Asc())                   // QueryExpr
    .Section(0, 20);                                 // QueryExpr (skip, take)
```

也可以按需显式选择字段：

```csharp
using static LiteOrm.Common.Expr;
var query = From(typeof(User))
    .Where(Prop("Age") > 18)                         // QueryExpr.Where
    .GroupBy(Prop("DeptId"))                         // QueryExpr
    .Having(Prop("Id").Count() > 5)                  // QueryExpr
    .Select(Prop("DeptId"),                          // QueryExpr
            Prop("Id").Count().As("Cnt"))
    .OrderBy(Prop("DeptId").Asc())                   // QueryExpr
    .Section(0, 20);                                 // QueryExpr (skip, take)
```

`QueryExpr` 可用于 IN 子查询：

```csharp
using static LiteOrm.Common.Expr;
// IN 子查询
var subQuery = From(typeof(Department))
    .Where(Prop("Name") == "IT")
    .Select("Id");
var expr = Prop("DeptId").In(subQuery);
```

UpdateExpr / DeleteExpr（用于 `ObjectDAO.Delete(LogicExpr)` / `ObjectDAO.Update(UpdateExpr)`，以及 Service 层的 `IEntityService<T>.DeleteAll(LogicExpr)` / `UpdateAll(UpdateExpr)` 等）：

```csharp
using static LiteOrm.Common.Expr;
var update = new UpdateExpr(From(typeof(User)), Prop("Id") == 1);
update.Set(("UserName", Value("NewName")), ("Age", Value(30)));

var delete = new DeleteExpr(From(typeof(User)), Prop("Age") < 18);
```

### ExprString

插值字符串处理器，可在 DAO 的 `Search(...)` / `SearchAs(...)` 等支持 `ExprString` 的方法参数中直接嵌入 Expr 对象。Service 不提供 `ExprString` 查询入口：

```csharp
using static LiteOrm.Common.Expr;
// 嵌入 Expr 对象自动转为带参数 SQL 片段
var result = dao.Search($"WHERE {Prop("DeptName") == deptName} AND {Prop("Age") > 18}");

// 需要完整 SQL 时，在 DAO 中配合 isFull: true 使用
var table = dataViewDao.Search(
    $"SELECT [Id], [UserName] FROM [Users] WHERE {Prop("Age")} > {minAge}",
    isFull: true
);
```

> 在 `ExprString` 里手写表名、列名时，可以用 `[`、`]` 作为通用引用符占位；LiteOrm 会在命令真正执行前替换成当前数据库的真实标识符引用符。
>
> `ExprString` 不支持把 `QueryExpr.With(name)` / `CommonTableExpr` 这种 CTE 表达式自动展开成 `WITH` SQL。需要 CTE 时，请使用 `Expr` / `QueryExpr` 结构化构建；如果必须走 `ExprString`，请手动写完整 `WITH ... SELECT ...` SQL。

#### RawSql：插入原始 SQL 片段

`RawSql` 是独立的 `readonly struct`（**不**继承 `Expr`），作为 `ExprString` 的辅助入口存在。在插值字符串中插入 `RawSql` 时，其内容会**原样拼入 SQL**，不参数化、不做语法处理、不替换 `[ ]` 占位符。专用于**不适合参数化的动态值**；纯静态的 SQL 文本直接写在 `ExprString` 字面量中即可，无需使用 `RawSql`：

```csharp
using LiteOrm.Common;
using static LiteOrm.Common.Expr;

// 1) LIMIT/OFFSET 动态分页（数值类，校验范围：非负整数+上限）
int pageSize = 20;
int offset = pageSize * pageIndex;
var paged = await dataViewDAO.Search(
    $"WHERE {Prop("Age")} >= {minAge} ORDER BY Id LIMIT {new RawSql(offset.ToString())}, {new RawSql(pageSize.ToString())}"
).ToListAsync();

// 2) 动态排序方向 ASC/DESC（SQL 关键字类，白名单枚举）
string direction = ascending ? "ASC" : "DESC";
var sorted = await dataViewDAO.Search(
    $"WHERE {Prop("Age")} >= {minAge} ORDER BY Id {new RawSql(direction)}"
).ToListAsync();

// 3) 动态列名/排序字段（标识符类，白名单校验：仅允许实体真实列名 + 字符集校验）
string[] allowed = { "Id", "Name", "Age", "CreatedAt" };
string sortField = allowed.Contains(userField) ? userField : "Id";
var result = await dataViewDAO.Search(
    $"WHERE {Prop("Age")} >= {minAge} ORDER BY {new RawSql(sortField)} {new RawSql(direction)}"
).ToListAsync();
// 注：简单列名也可用 Expr.Prop(sortField)（自带名称校验和引用符包裹，更安全）；
//     仅当列为复杂表达式或确需绕过名称校验时才用 RawSql。
```

**安全约束（务必遵守）**：

| 规则 | 说明 |
|------|------|
| 数值类动态值需范围校验 | 如 `LIMIT` 行数：非负整数 + 合理上限 |
| 字符串/token 类需白名单校验 | `ASC`/`DESC` 用枚举白名单；列名用实体列名白名单 + 字符集校验 |
| 纯静态内容不要用 RawSql | 写死的 SQL 片段直接写在 `ExprString` 字面量中即可，包成 `RawSql` 反而掩盖真实意图 |
| 不被验证器扫描 | `RawSql` 不是 `Expr`，`ExprValidator.CreateQueryOnly()` 不会扫描它 |
| 不支持 JSON 往返 | `RawSql` 不能通过 `ExprJsonConverter` 序列化/反序列化，前端 Expr JSON 不能携带 |
| 优先用 Expr | 简单列名用 `Expr.Prop`（自带名称校验和引用符包裹）；凡是能用 `Expr.Func`/`Expr.Sql`（预注册 `GenericSqlExpr`）表达的，不要用 `RawSql` |

> 需要在自定义 SQL 中传递运行时字符串/复杂值时，请用 `GenericSqlExpr.Register` 注册回调，在回调内部使用 `context.OutputParams` 参数化。详见 [ExprString 指南 - 第 8 节](../core-usage/exprstring-guide.md#8-插入原始-sqlrawsql) 与 [安全性](../advanced-topics/security.md)。

### 常用模式

```csharp
using static LiteOrm.Common.Expr;
// 动态条件累加（& 对 null 安全）
LogicExpr condition = null;
if (minAge.HasValue)  condition &= Prop("Age") >= minAge.Value;
if (deptId.HasValue)  condition &= Prop("DeptId") == deptId.Value;
if (!string.IsNullOrEmpty(name)) condition &= Prop("UserName").Contains(name);
var users = await dao.Search(condition).ToListAsync();

// 关联表 EXISTS 查询
var expr = Exists<Department>(Prop("Name") == "IT");
// 等价 Lambda 写法（在 Lambda 查询中）：
var expr = Lambda<User>(u => Exists<Department>(d => d.Name == "IT"));

// SearchAs 选择部分字段（首选 Lambda 投影）
var result = dao.SearchAs(
    From<User>()
        .Where(u => u.Age > 18)
        .Select(u => new { u.Id, u.UserName })
).ToList();

// 需要 QueryExpr 专属能力（按字符串动态选列、If(...).As("Level") 等）时再用它
var result2 = dao.SearchAs(
    From(typeof(User))
        .Where(Prop("Age") > 18)
        .Select("Id", "UserName")
).ToList();
```

### ExistsRelated 使用说明

`ExistsRelated` 通过关联表条件过滤主表，不需要在视图模型中显式暴露关联字段。

**关联匹配顺序：正向关联优先，未找到正向关联再尝试反向关联。多条关联路径时以** **`OR`** **连接。**

```csharp
using static LiteOrm.Common.Expr;
// 按关联部门过滤用户
var expr = ExistsRelated<Department>(Prop("Name") == "IT");
var users = await objectViewDAO.Search(expr).ToListAsync();

// Lambda 写法
var lambdaExpr = Lambda<User>(u => ExistsRelated<Department>(d => d.Name == "IT"));
```

### 扩展点（按需）

- 自定义函数：`SqlBuilder.Instance.RegisterFunctionSqlHandler("MyFunc", handler)`；处理器内用 `expr.Args[i].ToSql(context)` 渲染参数（非根渲染，不重置上下文）。
- 自定义 SQL 片段：`GenericSqlExpr.Register(key, callback)`，必须预注册，回调内参数化渲染。
- 表达式扩展：`LambdaExprConverter.RegisterMethodHandler` / `RegisterMemberHandler`，把业务方法 / 属性映射成 SQL 表达式（见[表达式扩展](../extensibility/expression-extension.md)）。
- 方言扩展：继承 `SqlBuilder` 或具体方言 Builder，覆盖分页、标识符转换、类型映射等方法，再用 `RegisterSqlBuilder` 注册（见[自定义 SqlBuilder](../extensibility/custom-sqlbuilder.md)）。

## 九、CTE（公共表表达式）

```csharp
using static LiteOrm.Common.Expr;

// 1) 定义 CTE：QueryExpr.With(alias) 返回 CommonTableExpr
var activeUsers = From(typeof(User))
    .Where(Prop("Age") >= 18)
    .Select(Prop("Id").As("Id"), Prop("UserName").As("Name"))
    .With("ActiveUsers");

// 2) 引用 CTE 构建主查询
var query = activeUsers
    .Where(Prop("Name").Contains("A"))
    .Select(Prop("Id"), Prop("Name"))
    .OrderBy(Prop("Id").Asc())
    .Section(0, 20);

// 3) 根节点渲染：自动输出 WITH
var sql = query.ToPreparedSql(context);
```

- CTE 只接收 `QueryExpr`：`QueryExpr.With(name)` → `CommonTableExpr`；之后可继续 `Where` / `Select` / `OrderBy` / `UnionAll`。`UnionAll` 两侧可复用同一个 `CommonTableExpr`，`WITH` 只输出一份。
- 递归 CTE：定义体内用 `new CommonTableExpr { Alias = "Tree" }`（只写别名、`Source == null`）自引用，再与锚点 `UnionAll`；`WITH RECURSIVE` 由 `ISqlBuilder.ExplicitRecursive` 决定。
- 收集机制：`CommonTableExpr` 渲染时调用 `SqlBuildContext.AddCommonTableExpr`，把定义写入 `context.CommonTableExprs`（对定义主体做一次后序遍历，依赖的 CTE 排在前面），当前位置只输出别名；根节点渲染结束后由 `ExprSqlConverter.BuildCteSql(context)` 拼出 `WITH [RECURSIVE]` 放到 SQL 最前。
- 根节点与嵌套渲染：`ToPreparedSql(context)` / `ToSql(context, true)` 是根节点，会调用 `context.Init()` 并输出 `WITH`；自定义函数处理器、`GenericSqlExpr` 回调等嵌套场景使用 `ToSql(context)`（默认 `isRoot = false`），不重置上下文，其收集到的 CTE 由最外层统一输出。**嵌套场景禁止传 `true`**，否则会清空已收集的 CTE 与作用域。
- 同别名校验：定义相等只保留一份；定义不同抛 `InvalidOperationException`；只有别名、找不到完整定义抛异常。
- 参数编号：CTE 定义在主体之后渲染，CTE 内的参数编号排在主体条件之后；`BuildCteSql` 会把这些参数前移到 `OutputParams` 开头，使集合顺序与 SQL 文本一致。参数按名称绑定，编号先后不影响执行。
- `ExprString` 不会自动展开 CTE；需要 CTE 时用 `Expr` / `QueryExpr` 结构化构建，或手写完整 `WITH ... SELECT ...`。
- DAO 内部手工拼接的 UPDATE / DELETE / SELECT（`DataDAO.UpdateAllValues`、固定筛选条件等）会自动把 `WITH` 补到语句最前。

## 十、分页、排序、分组与窗口函数

```csharp
using static LiteOrm.Common.Expr;

var query = From(typeof(User))
    .Where(Prop("Age") >= 18)                  // QueryExpr.Where
    .GroupBy(Prop("DeptId"))                   // QueryExpr
    .Having(Prop("Id").Count() > 5)            // QueryExpr
    .Select(Prop("DeptId"), Prop("Id").Count().As("Cnt"))
    .OrderBy(Prop("Cnt").Desc())               // QueryExpr，可传多个 OrderByItemExpr
    .Section(0, 20);                           // QueryExpr：Skip, Take
```

- `.Section(skip, take)` 是唯一的分页入口；重复调用复用同一个 `QueryExpr`，直接更新 `Skip` / `Take`。
- JSON 中分页是 `QueryExpr` 上的 `skip` / `take` 字段；排序是同一对象上的 `orderBys`（元素 `{ "field": ..., "asc": bool }`）。
- `LIMIT/OFFSET`、`OFFSET ... FETCH`、Oracle `ROW_NUMBER`、MySQL `LIMIT a,b` 等差异由方言 `SqlBuilder` 处理，业务代码不区分数据库。
- 翻页必须用唯一列兜底（如再追加 `Prop("Id").Desc()`），否则可能重复或漏行。
- 窗口函数通过 `FunctionExpr.Over(partitionExprs, orderExprs)` 使用：

```csharp
var runningTotal = Func("SUM", Prop("Amount"))
    .Over(new[] { Prop("ProductId") }, new[] { Prop("SaleTime").Asc() });
```

## 十一、Expr JSON、前端查询与 SQL 调试

序列化与反序列化直接使用 `System.Text.Json`（`ExprJsonConverter` 默认输出极简格式）：

```csharp
string json = JsonSerializer.Serialize<Expr>(expr);
Expr reloaded = JsonSerializer.Deserialize<Expr>(json)!;
```

极简格式标记：

| 标记 | 含义 |
| --- | --- |
| `#` | 列引用：`{"#":"Name"}`、`{"#":"T0.Name"}` |
| `@` | 变量值（参数）：`{"@":42}`（反序列化为参数化 `ValueExpr`） |
| 直接值 | 常量标量/数组裸写：`42`、`"abc"`、`[1,2,3]`；CLR 类型标记：`{"$datetime":"..."}` |
| `$const` | 常量字典（仅字典类型常量使用）：`{"$const":{"a":1}}` |
| `<op>` | 二元运算：`{"==":[{"#":"Name"},{"@":"alice"}]}`、`{">=":[{"#":"Age"},{"@":18}]}`；值二元：`{"+":[{"#":"X"},{"@":1}]}` |
| `&` / `\|` / `!` | 逻辑与 / 或 / 非：`{"&":[...]}`、`{"\|":[...]}`、`{"!":<expr>}` |
| `$fn` / `$agg` | 普通函数 / 聚合函数：`{"$fn":["SUM",{"#":"Price"}]}`、`{"$agg":["COUNT",{"#":"Id"}]}`、零参数 `{"$fn":["NOW"]}` |
| `$query` / `$table` / `$join` / `$cte` | 查询块与数据源片段；`{"$":"sql",...}` 用于 GenericSql 等特殊表达式 |

- 查询为单个 `QueryExpr`：`$query` 的值是数据源（表、子查询、CTE 或 `null`），`where`、`joins`、`groupBys`、`having`、`orderBys`、`skip`、`take`、`selects`、`setBranches`、`setOperator` 与 `$query` 同级。
- 比较操作符：`==`、`!=`、`>`、`>=`、`<`、`<=`；字符串/集合操作符：`in`、`notin`、`like`、`notlike`、`contains`、`notcontains`、`startswith`、`notstartswith`、`endswith`、`notendswith`、`regexp`、`notregexp`。
- 完整形状见 [Expr JSON 序列化格式](../extensibility/expr-serialization.md)。

接收前端 JSON 时必须校验：

```csharp
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),        // 只允许 SELECT 查询类表达式
    FunctionExprValidator.AllowRegisted     // 只允许已注册的函数
);
if (!ExprVisitor.Validate(validator, expr))   // 必须用 ExprVisitor.Validate 遍历整棵树
    throw new UnauthorizedAccessException($"不允许的表达式: {validator.FailedExpr}");
```

SQL 生成与调试（不连数据库）：

```csharp
var sqlGen = new SqlGen(typeof(User)) { SqlBuilder = SQLiteBuilder.Instance };
PreparedSql sql = sqlGen.ToSql(expr);       // 根节点渲染，CTE 的 WITH 会自动输出
Console.WriteLine(sql.Sql);
foreach (Param p in sql.Params) Console.WriteLine($"{p.Name} = {p.Value}");
```

## 十二、安全与参数化

- 所有业务值都经 `SqlBuildContext.OutputParams` 参数化，占位符 SQL Server/MySQL/PostgreSQL/SQLite 为 `@n`、Oracle 为 `:n`；不要把用户输入拼进 SQL 文本。
- `Expr.Value(v)` 参数化；`Expr.Const(v)` 内联为常量（不参数化）。数值与布尔常量直接内联；字符串常量在 `SqlBuilder.TryAppendSqlLiteral` 支持时以 `'...'` 内联（单引号翻倍），含反斜杠或控制字符时退回参数化；`DateTime` 等其它类型参数化。
- `null` 比较自动转 `IS NULL`（`Prop("X") == null` → `X IS NULL`），避免 `= NULL` 的语义错误。
- `Contains` / `Like` 自动添加通配符并转义 `%`、`_`、`[`、`]`，确有通配符时追加 `ESCAPE '/'`。
- 自定义 SQL 片段必须预注册，回调内用表达式渲染而不是字符串拼值：

```csharp
GenericSqlExpr.Register("OwnerScope", (context, arg) =>
{
    if (arg is null) return null;
    LogicExpr own = Prop("OwnerId") == arg.AsValue();
    return own.ToSql(context);      // 非根渲染，参数化并保持当前作用域
});
```

- `GenericSqlExpr` 回调可从 `context.UserContext` 读取当前用户（`IUserContext`，由 `SessionManager.UserContext` 传入；未注册时为 `null`，安全过滤应 fail-closed）；用户值同样通过 `context.OutputParams` 参数化。
- `RawSql` 只用于无法参数化的动态值（如 `LIMIT` 行数、排序方向），必须先做数值范围或白名单校验；它不是 `Expr`，不被验证器扫描、不能 JSON 往返。
- `ExprString` 只在 DAO 层可用：字面量是开发者写死的 SQL，格式化项中的普通值自动参数化，`Expr` 项按表达式渲染；SQL 标识符可用 `[` `]` 占位，执行前替换为方言引用符。

## 十三、固定筛选条件与数据权限

- `[Column("State", Constant = RecordState.Enabled)]`：给整张表加全局固定筛选，收敛为 `TableDefinition.ConstFilter`。查询、条件更新/删除、按主键读取/更新/删除、批量语句都会带上它；关联查询中还会进入 `JOIN ... ON`。
- `Constant` 支持枚举、数值（`Constant = 1`）、字符串（`Constant = "tenant_a"`）等可转换为属性类型的常量；只适合**永远不变**的规则。
- 运行时上下文（当前用户 / 租户）优先用 `Expr` 在查询入口统一叠加：

```csharp
LogicExpr filter = BuildBusinessFilter(request)
    & (Prop("IsDeleted") == false);
if (!IsAdmin(currentUser))
    filter &= Prop("CreatedByUserId") == currentUser.Id;
```

- 需要让运行时条件自动覆盖关联与写入路径时，写成 `GenericSqlExpr` 并赋给 `TableDefinition.ConstFilter`（见[权限过滤](../advanced-topics/permission-filtering.md)与[数据权限](../typical-applications/data-permission.md)）。
- 列表过滤不能替代对象级校验：详情、修改、删除接口仍要显式校验归属，否则可绕过。
- 多租户的四种落地层次：运行时 `Expr`、`TableArgs` 分表、`ConstFilter` 切片、按 `DataSource` 分库。

## 十四、分表、数据映射与自定义转换器

### 分表

```csharp
[Table("Logs_{0}")]                 // {0} 由 TableArgs 替换
public class Log : IArged
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }
    [Column("Level")] public string? Level { get; set; }
    [Column("CreateTime")] public DateTime CreateTime { get; set; }
    string[] IArged.TableArgs => new[] { CreateTime.ToString("yyyyMM") };
}

var logs = await logService.SearchAsync(
    l => l.CreateTime >= start && l.CreateTime <= end,
    tableArgs: new[] { "202603" });      // 查询时显式指定分表参数
```

- 写入时按 `IArged.TableArgs` 自动路由；查询 / 删除用 `tableArgs` 参数指定；多个占位符对应多个参数。

### 数据映射

- `DbValueType` 描述数据库取值类型；数组/JSON 等复杂类型需显式 `DbType`（`Array`、`Json`、`Jsonb`），未标注 `[Column]` 的自定义类型不会自动映射为列。
- `JsonNode` 自动映射为 `DbValueType.Json`；数组在 PostgreSQL 落原生数组，其余方言回退文本。
- 自定义转换器按 `SqlBuilder` 泛型类型注册（对所有方言生效就注册到基类）：

```csharp
SqlBuilder.Instance.RegisterDbValueConverter<SqlBuilder, string, OrderSettings>(
    targetType: DbValueType.Json,
    fromDb: s => JsonSerializer.Deserialize<OrderSettings>(s)!,
    toDb: v => JsonSerializer.Serialize(v)
);
```

- 列级也可声明 `[Column(..., ConverterType = typeof(MyConverter))]`；NativeAOT 下必须显式声明或预注册，且转换器需要公共无参构造函数。

## 十五、日志、服务鉴权与远程服务

- 日志：基于 `Microsoft.Extensions.Logging`。`[ServiceLog(LogLevel = ServiceLogLevel.Debug, LogFormat = LogFormat.Full)]` 可标在方法 / 类 / 接口 / 程序集（优先级：方法 > 类/接口 > 程序集 > 默认）；`IEntityServiceAsync<T>` 等内置接口默认 Debug 级；慢SQL日志由 `DbCommandProxy` 按单条 SQL 耗时输出，阈值通过数据源 `SlowQueryThreshold` 配置。
- 服务鉴权：`[ServicePermission]`（要求已认证）、`[ServicePermission(AllowRoles = "Admin, Manager")]`、`[ServicePermission(true)]`（匿名）。需要注册 `IUserContext`（`IPrincipal UserPrincipal`）后角色才生效；未注册时放行；失败抛 `ServicePermissionException`。依赖 `RegisterLiteOrm()` 的 AOP。默认实现 `LiteOrm.Service.UserContext` 可供测试/手动使用，不会自动注册；DI 注册的 `IUserContext` 会注入作用域内 `SessionManager.UserContext`（只读），并传递到 `SqlBuildContext.UserContext` / `SqlGen.UserContext`。
- 远程服务：两端共享 `[Service]` 接口定义；服务端 `builder.Services.AddRemoteServer()`，客户端 `AddRemoteService<T>()`（或 `AddRemoteServiceFactory<TFactory>()`）并配置 `RemoteServiceUri`。接口签名与本地调用完全一致。

## 十六、性能与 NativeAOT

- 连接池：`PoolSize`（默认 16）、`MaxPoolSize`（默认 100）、`KeepAliveDuration`（默认 10 分钟）；`ParamCountLimit`（默认 1000）是单条 SQL 参数上限，批量方法据此计算每批记录数。
- 查询结果惰性求值：`EnumerableResult<T>` / `DataTableResult` 未消费或未释放时连接不会归还，注意 `ToList()` / `await foreach` 后及时释放。
- 只查需要的列（`SearchAs` 投影）、批量写入用 `BatchInsert` / `BatchUpdate`、批量删除用 `BatchDelete`。
- NativeAOT：基础库支持，源生成器编译期生成元数据与映射；`LiteOrm.DependencyInjection`（Autofac/Castle）与 `LiteOrm.Remote` 不支持 AOT；AOP（事务/权限/日志特性）在 AOT 下不可用，改用手工事务、运行时 `Expr` 与服务事件。
- AOT 下投影类型/匿名类型没有生成映射，回退反射路径；自定义转换器需显式声明或预注册。

## 十七、常见错误与检查清单

| 现象 | 原因 / 正确做法 |
| --- | --- |
| `Expr.Exists<T>(...)` 直接调用抛异常 | 它只能出现在 Lambda 内，由解析器接管；Lambda 外请用 `Expr.Exists(type, innerExpr, tableArgs)` |
| `From<T>()` 与 `From(typeof(T))` 混用出错 | `From<T>()` 返回 `QuerySource<T>`（IQueryable 链）；`From(typeof(T))` 返回 `TableExpr`（Expr 链），不要混用 |
| Service 上找不到 `ExprString` 重载 | `ExprString` 只在 DAO 层提供；需要手写 SQL 时切到 DAO |
| 查询 SQL 里出现 `WITH` 缺失或重复 | 根节点必须走 `ToPreparedSql` / `ToSql(context, true)`；嵌套处理器用 `ToSql(context)` |
| 自定义函数处理器里上下文被清空 | 不要在渲染过程中调用顶层 `ToSql(context, true)`，它执行 `Init()` |
| 分页出现重复/漏行 | 排序缺少唯一列兜底 |
| 多表查询列名歧义 | 用 `Expr.Prop("别名", "列名")` 明确别名，或使用视图 + `[ForeignColumn]` |
| `ConstFilter` 未生效 | `Column.Constant` 需要可转换为属性类型的常量；运行时条件请用 `Expr` 或 `GenericSqlExpr` 赋给 `TableDefinition.ConstFilter` |
| 执行更新/删除一直返回 0 | 检查是否被 `ConstFilter`（含列常量）挡住了 |
| 时间戳并发保护未生效 | 必须把旧值作为 `timestamp` 传入 `Update` / `UpdateAsync`，并检查返回值 |
| `[Transaction]` 不生效 | 需要 `RegisterLiteOrm()`、方法为 `public`、且通过接口代理调用 |
| 事务中读不到刚写入的数据 | 事务中的查询强制走主库；未提交前其他会话看不到 |
| 只读副本读到旧数据 | 视图 DAO 查询默认走只读副本；需要强一致时把读取放在事务内或覆盖 `IsView => false` |
| 计算列表达式抛 `NotSupportedException` | `ColumnDefinition.ExpressionExpr` 只允许固定 SQL，不能用 `Expr.Value(...)` 产生参数 |
| AOT 下 AOP / 远程不可用 | 改用 `AddLiteOrm()`、手工事务与服务事件 |

## 相关链接

- [返回目录](../README.md)
- [API 索引](./api-index.md)
- [术语表](./glossary.md)
