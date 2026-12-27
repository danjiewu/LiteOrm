# API Index

LiteOrm no longer uses standalone `API_REFERENCE` files as the primary entry point.

Use this page as a scenario-based index inside the docs set.

## Quick links

- [Example Index](./example-index.en.md)
- [Generated SQL Examples](./sql-examples.en.md)
- [Database Compatibility Notes](./database-compatibility.en.md)

## Browse by scenario

### Startup and configuration

- `RegisterLiteOrm()` (`LiteOrm.DependencyInjection`, Autofac + AOP)
- `AddLiteOrm()` (plain MS DI, built into the base library, no AOP)
- `RegisterSqlBuilder(...)`
- `SqlBuilder.BulkProvider` (bulk insert provider)
- `[AutoRegister]` (`Lifetime` / `Policy` / `Enabled` / `Key` / `AutoActivate`) — marks a class or interface for automatic DI registration
- `[assembly: LiteOrmCodeGen]` (`LiteOrmCodeGenAttribute`) — explicitly enables source generation; also enabled automatically under an AOT build
- data source settings, connection pool settings, read-only replicas

Related guides:

- [Configuration Reference](./configuration-reference.en.md)
- [AOT and Source Generation](../advanced-topics/aot.en.md)
- [Database Compatibility Notes](./database-compatibility.en.md)

### Manual construction (no DI host)

- `LiteOrmContext`: start the chain with `new LiteOrmContext(ILoggerFactory? loggerFactory = null)`
  - `AddDataSource<TConnection>(name, connectionString, @default, syncTable, sqlBuilder, poolSize, maxPoolSize, paramCountLimit, keepAliveDuration)` — pool options and table sync are set here in one call; the provider type comes from `TConnection`
  - `AddDataSource(DataSourceConfig config, bool @default = false)` — for cases where the `DataSourceConfig` is built directly in code
  - `CreateSession()` / `CreateSession(IUserContext? userContext)` → `SessionManager` (also binds `SessionManager.Current`; `SessionManager.UserContext` is `null` when `userContext` is null)
  - `GetDataSource(name)` / `DataSources` / `DefaultDataSourceName`
  - `Dispose()`
- DAO construction: `new ObjectDAO<T>(session)` / `new ObjectViewDAO<T>(session)` / `new DataDAO<T>(session)` / `new DataViewDAO<T>(session)`
- `DataSourceConfig` (`Name` / `ConnectionString` / `ProviderType` / `SqlBuilderType` / `PoolSize` / `MaxPoolSize` / `ParamCountLimit` / `KeepAliveDuration` / `SyncTable` / `ReadOnlyConfigs`)
  - `ProviderType` / `SqlBuilderType` are assignable `Type?` values. A type-name string is only used in the `Provider` / `SqlBuilder` keys of `appsettings.json`, resolved to a `Type` immediately when configuration is loaded (throwing `TypeLoadException` on failure)

Related guides:

- [First Full Example (Manual, No DI)](../getting-started/first-example-manual.en.md)

### Entity mapping and view models

- `[Table]`
- `[Column]` (including `ColumnMode.Computed` computed columns and the `Expression` property)
- `[PropertyOrder]`
- `[ForeignType]`
- `[ForeignColumn]`
- `[TableJoin]`
- `AutoExpand`

Related guides:

- [Entity mapping and data sources](../core-usage/entity-mapping.en.md)
- [Associations](../core-usage/associations.en.md)

### Query APIs

- `Search` / `SearchAsync` (including IQueryable Lambda and `IQueryable<T>` overloads)
- `SearchAs` / `SearchAsAsync` (including the `Expression<Func<IQueryable<T>, IQueryable<TResult>>>` Lambda projection extension and `IQueryable<TResult>` overloads)
- `SearchOne` / `SearchOneAsync`
- `SearchOneAs` / `SearchOneAsAsync`
- `Exists` / `ExistsAsync`
- `Count` / `CountAsync`
- `Expr`, `LogicExpr`, `QueryExpr`, `Expr.Query`
- `QuerySource<T>` (returned by `Expr.From<T>()`; implements `IQueryable<T>` / `IOrderedQueryable<T>`) and `IQuerySourceExecutor<T>`
- Multi-table sources `QuerySource<T1, T2>` ... `QuerySource<T1, ..., T7>`, each `Join<TNext>` appends one right table
- `QuerySource<T>.Join<T2>(Expression<Func<T1, T2, bool>>, TableJoinType?)` / `JoinRelated<T2>(...)`; multi-table overloads take one condition parameter per table in the order "already-joined tables first, then the new right table"; `JoinRelated` matches from back to front in join order, with the main table last
- `QuerySource<T>.GetQueryExpr()`, and `IQueryable<T>.GetQueryExpr()` / `AsSource()`
- `LambdaExprExtensions` IQueryable overloads (`Search` / `SearchOne` / `SearchAsync` / `SearchOneAsync` / `SearchAs` / `SearchOneAs` / `SearchAsAsync` / `SearchOneAsAsync`)
- `DAOExtensions` IQueryable `Search` overloads for `IDataViewDAO<TInput>`
- `SelectAll()` / `Cast(DbValueType)`
- Lambda conditional operator `?:` (rendered as `CASE`)
- case-insensitive expression names and aliases
- `DbValueType` (`Default` / `Json` / `Jsonb` / `Array`) and `DbValueTypeMap`
- `ObjectViewDAO<T>.Search(...)`
- `SearchAs<T>()`
- `LiteOrm.Pgsql` array / JSONB extensions (`ArrayToString`, `ArrayAppend`, `Any`, `JsonbExtractPath`, etc.)
- `JsonExprExtensions` (`JsonExtract`, `JsonValue`, `JsonContains`, `JsonObject`, etc.)
- `RawSql` (an `ExprString` helper marker type exclusively for inserting dynamic values unsuitable for parameterization (e.g. `LIMIT`/`OFFSET` row counts, `ASC`/`DESC`, dynamic column names); purely static text can just be written in the literal; see [ExprString Guide - Section 8](../core-usage/exprstring-guide.en.md#8-inserting-raw-sql-rawsql))

Related guides:

- [Expr Guide](../core-usage/expr-guide.en.md)
- [Query Overview](../core-usage/query-overview.en.md)
- [Example Index](./example-index.en.md)
- [Generated SQL Examples](./sql-examples.en.md)

### Write APIs

- `Insert` / `InsertAsync`
- `Update` / `UpdateAsync`
- `UpdateAll` / `UpdateAllAsync` (conditional update by `UpdateExpr`)
- `ObjectDAO<T>.Update(entity, timestamp)` / `UpdateAsync(entity, timestamp)`
- `Delete` / `DeleteAsync`
- `DeleteID` / `DeleteIDAsync` (delete by primary key)
- `DeleteAll` / `DeleteAllAsync` (conditional delete by `LogicExpr`)
- `BatchInsert` / `BatchUpdate`
- `UpdateOrInsert`
- `ObjectDAO<T>`
- `IBulkProvider`

Related guides:

- [CRUD guide](../core-usage/crud-guide.en.md)
- [Transactions](../di/transactions.en.md)
- [Example Index](./example-index.en.md)
- [Generated SQL Examples](./sql-examples.en.md)

### Service layer (entity services)

- `IEntityService<T>` / `IEntityServiceAsync<T>` — the service contract for entity CRUD, batch operations, and `UpdateOrInsert`
- `IEntityViewService<T>` / `IEntityViewServiceAsync<T>` — the read-only view service contract
- `EntityService<T>` / `EntityService<T, TView>` / `EntityViewService<T>` — default implementations of the contracts above
- `IEntityServiceEvent<T>` — callbacks around insert / update / delete / `UpdateOrInsert` / `DeleteID` / `DeleteAll` / `UpdateAll` (returning false from Before cancels the operation; batch methods fire one event per row)
- `EntityOperation<T>` / `OpDef` — the entity and operation type carried in event arguments

Related guides:

- [View models and services](../core-usage/view-models-and-services.en.md)
- [CRUD guide](../core-usage/crud-guide.en.md)

### Advanced features

- `[Transaction]`
- `IServiceInvokingEvent` / `IServiceInvokedEvent` / `IServiceExceptionEvent`
- `SessionManager` (read-only `UserContext`; constructor `(DAOContextPoolFactory, IUserContext?, ILogger<SessionManager>?)`; `NewSession(factory, logger, userContext)`)
- `IUserContext` / `UserContext` (`LiteOrm.Service` default implementation, not auto-registered; `SessionManager.UserContext` → `SqlBuildContext.UserContext` / `SqlGen.UserContext`)
- `IArged` / `TableArgs`
- window function extensions
- StringAgg aggregate extension (`ExprExtensions.StringAgg`)
- `Expr.ExistsRelated(...)`

Related guides:

- [Transactions](../di/transactions.en.md)
- [Logging and Diagnostics](../di/logging.en.md)
- [Sharding and TableArgs](../advanced-topics/sharding-and-tableargs.en.md)
- [Window functions](../advanced-topics/window-functions.en.md)
- [Example Index](./example-index.en.md)
- [Generated SQL Examples](./sql-examples.en.md)
- [Database Compatibility Notes](./database-compatibility.en.md)

### Extensibility

- `LambdaExprConverter.RegisterMethodHandler`
- `LambdaExprConverter.RegisterMemberHandler`
- `SqlBuilder.RegisterFunctionSqlHandler`
- `SqlBuilder.RegisterSimpleFunctionSqlHandler`
- `FunctionSqlHandler`
- `FunctionExprValidator`
- `CycleDetector` — detects circular references in Expr trees

Related guides:

- [Expression extension](../extensibility/expression-extension.en.md)
- [Function expression validator](../extensibility/function-validator.en.md)
- [Custom SqlBuilder and dialect extension](../extensibility/custom-sqlbuilder.en.md)
- [Database Compatibility Notes](./database-compatibility.en.md)

### Dependency injection and remote services

- `RegisterLiteOrm()` / `RegisterLiteOrm(Action<LiteOrmOptions>)` (`LiteOrm.DependencyInjection`, Autofac + AOP)
- `AddLiteOrm()` / `AddLiteOrm(Action<LiteOrmOptions>)` (base library, plain MS DI, no AOP)
- factory overloads `AddLiteOrm(Func<IServiceProvider, LiteOrmOptions>)` / `RegisterLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`
- `AddLiteOrmRemote(...)` / `AddRemoteServer(...)` / `AddRemoteService<TService>()` / `AddRemoteServiceFactory<TFactory>()`
- `[Service]` / `[ServiceMethod]`
- `ITypeNameResolver` / `TypeNameResolverFactory` / `DefaultTypeResolver`

Related guides:

- [First complete example (base library only)](../getting-started/first-example.en.md)
- [Transactions](../di/transactions.en.md)
- [Permission filtering](../advanced-topics/permission-filtering.en.md)
- [Logging and diagnostics](../di/logging.en.md)
- [Remote service invocation](../advanced-topics/remote-service.en.md)

## Source index

Use this table when you need to change framework code or confirm where a behavior is implemented.

| What you are looking for | File |
|:---|:---|
| Connection / transaction / command cache | `LiteOrm/DAOContext/DAOContext.cs` |
| Connection pool and read-only replicas | `LiteOrm/DAOContext/DAOContextPool.cs` |
| Data source to connection pool | `LiteOrm/DAOContext/DAOContextPoolFactory.cs` |
| Session and connection binding | `LiteOrm/SessionManager/SessionManager.cs` |
| DAO base class and command assembly | `LiteOrm/DAO/DAOBase.cs` |
| Write DAO | `LiteOrm/DAO/ObjectDAO.cs` |
| Read DAO | `LiteOrm/DAO/ObjectViewDAO.cs` |
| Result wrapping | `LiteOrm/DAO/ResultTypes.cs` |
| Command proxy | `LiteOrm/DbAccess/DbCommandProxy.cs` |
| Reader lock holding | `LiteOrm/DbAccess/AutoLockDataReader.cs` |
| Row to object mapping | `LiteOrm/Converter/DataReaderConverter.cs` |
| Business service and events | `LiteOrm/Service/EntityService.cs` |
| Manual entry point without DI | `LiteOrm/Classes/LiteOrmContext.cs` |
| MS DI registration | `LiteOrm/Register/LiteOrmServiceExtensions.cs` |
| Expression to SQL | `LiteOrm.Common/Converter/ExprSqlConverter.cs` |
| Expression model | `LiteOrm.Common/Expr/Expr.cs` |
| Metadata model | `LiteOrm.Common/MetaData/TableDefinition.cs` |
| Attributes to metadata | `LiteOrm.Common/MetaData/AttributeTableInfoProvider.cs` |
| SQL dialect base class | `LiteOrm/SqlBuilder/SqlBuilder.cs` |

## Extension points at a glance

| What you want to change | Where to start |
|:---|:---|
| Add a database dialect | Inherit `SqlBuilder` and register `SqlBuilderType` (see [Custom SqlBuilder](../extensibility/custom-sqlbuilder.en.md)) |
| Change value conversion | Implement `IDbValueConverter` and register it globally; per-column use `ConverterType` (see [Data Mapping](../advanced-topics/data-mapping.en.md)) |
| Add a custom expression | Extend an `Expr` subclass, add an `ExprType`, and add dispatch in `ExprSqlConverter` |
| Replace the metadata source | `TableInfoProvider.Set(factory)` |
| Hook before and after writes | Implement `IEntityServiceEvent<T>` and register it (see [Audit and Change Tracking](../typical-applications/audit-and-change-tracking.en.md)) |
| Pre-register mapping under AOT | `DataReaderConverter.RegisterMapper<T>()`, usually emitted by the source generator (see [AOT Support](../advanced-topics/aot.en.md)) |

## Related links

- [Back to docs hub](../README.en.md)
- [Example Index](./example-index.en.md)
- [Generated SQL Examples](./sql-examples.en.md)
- [Database Compatibility Notes](./database-compatibility.en.md)
