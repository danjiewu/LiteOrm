# Changelog

## v8.3.3 (2026-12-27)

### Bug Fixes and Improvements

- **SQLite function handlers** (`LiteOrm`): `AddSeconds` / `AddMinutes` / `AddHours` / `AddDays` / `AddMonths` / `AddYears` now use `strftime` to preserve the time and milliseconds, fixing `DATE()` truncating results to midnight; `TotalSeconds` / `TotalDays` / `TotalHours` / `TotalMinutes` / `TotalMilliseconds` now support multi-day and negative `TimeSpan` values; `Format` fixes duplicated seconds in fractional-second output and zero-padding for single-character numeric tokens.
- **Dialect SQL generation** (`LiteOrm`): PostgreSQL `DateTime` columns now use `TIMESTAMP` in DDL; PostgreSQL JSON path functions use `#>` / `#>>` for constant paths and fall back to `jsonb_path_query_first` for dynamic paths; fixed PostgreSQL parameter names receiving a duplicate `@` prefix; completed `GetSqlTypeName` (`CAST` type name) mappings for SQLite / PostgreSQL / Oracle / SQL Server / Dameng.
- **Pagination and batch statements** (`LiteOrm`): fixed paging being ignored when only `Skip` is specified without `Take` (SQLite uses `LIMIT -1 OFFSET n`, MySQL uses `LIMIT n,18446744073709551615`, base dialects emit `OFFSET n ROWS`); fixed the syntax error from missing parentheses around composite key columns in `BuildBatchIDExistsSql`, and the operator-precedence bug when the `OR` key groups in `BuildBatchDeleteSql` are combined with a constant filter via `AND`.
- **Expression SQL generation** (`LiteOrm.Common`): `Contains` / `StartsWith` with dynamic values now use `IndexOf`; `char` constants are rendered as string literals; operands of unary negation and bitwise not are parenthesized, fixing `-(a+b)` losing parentheses and `-(-a)` producing a `--` comment.

***

## v8.3.2 (2026-12-27)

### Breaking Changes

- **Function handler and expression priority parameter changes** (`LiteOrm` / `LiteOrm.Common`): `ISqlBuilder.BuildFunctionSql`, `SqlBuilder.BuildFunctionSql`, `SqlBuilder.DefaultFunctionSqlHandler`, and `FunctionSqlHandler` no longer take a `priority` parameter; the enclosing expression priority is now provided by `SqlBuildContext.Priority`, and custom handlers take three parameters and read `context.Priority`.

### New Features and Improvements

- **User context in SQL generation** (`LiteOrm.Common` / `LiteOrm` / `LiteOrm.DependencyInjection`): added the default `UserContext` type; `SessionManager` gains a read-only `UserContext` (injected by DI), propagated to `SqlBuildContext.UserContext` and `SqlGen.UserContext`.

### Bug Fixes and Improvements

- **Constant filter generation refactor** (`LiteOrm` / `LiteOrm.Common`): `DAOBase.MakeKeyCondition` now appends `TableDefinition.ConstFilter` directly, and `AppendConstFilter` is removed; `DataDAO.UpdateAllValues` combines the condition expression with `ConstFilter` directly before output; `ExprSqlConverter` adds a `ToSql` overload that renders an expression at a specified outer priority, and constant filters are rendered at AND priority so top-level OR conditions are parenthesized correctly when joined with AND.

***

## v8.3.1 (2026-12-25)

### New Features and Improvements

- **Assembly-level table defaults** (`LiteOrm.Common` / `LiteOrm.Generators`): `DataSourceAttribute` can be applied to assemblies with `DataSourceName`, `SyncTable`, and `AutoGenerateColumns`, providing defaults for entities in the assembly when `[Table]` does not set them explicitly. It only overrides table attributes and does not define connection strings, providers, pooling, or other data-source configuration. Priority: entity `[Table]` > assembly `[assembly: DataSource]` > global defaults; runtime metadata, source generation, and startup table sync stay consistent.
- **Assembly-level service log defaults** (`LiteOrm.Common`): `ServiceLogAttribute` can be applied to an assembly; priority: method > class/interface > assembly > default.
- **MCP metadata display names** (`LiteOrm.Mcp` / `LiteOrm.Remote.Server`): added `displayName` fields to entity, column, join, service, method, and parameter metadata, read from `[DisplayName]`.

***

## v8.3.0 (2026-12-23)

### Breaking Changes

- **Flattened query expressions** (`LiteOrm.Common`): added `QueryExpr : SourceExpr` as the single query block and removed `WhereExpr`, `SelectExpr`, `FromExpr`, `GroupByExpr`, `HavingExpr`, `OrderByExpr`, `SectionExpr`, and all anchor interfaces; `Where` is unified as `QueryExpr.Where`, and `ExprType` removes `Where`, `From`, `GroupBy`, `Having`, `OrderBy`, `Section`, `Select` and adds `Query`; `Source`, `Joins`, `Where`, `GroupBys`, `Having`, `Selects`, `OrderBys`, `Skip`, `Take`, `SetBranches`, `SetOperator`, and `Alias` are now properties of `QueryExpr`.
- **Set operation naming** (`LiteOrm.Common`): `SelectSetType` is renamed to `SetOperator`, `NextSelects` to `SetBranches`, and `SetType` to `SetOperator`; set branches still live on the query block as before.
- **SQL builder interface** (`LiteOrm.Common`): `ISqlBuilder.BuildSelectSql` is renamed to `BuildQuerySql`, and `ToSelectSetTypeSql` to `ToSetOperatorSql`.
- **Flattened Expr JSON** (`LiteOrm.Common`): queries serialize as a single `$query` object with `joins`, `where`, `groupBys`, `having`, `orderBys`, `skip`, `take`, `selects`, `setBranches`, `setOperator`, and `alias`; the layered `$where`, `$from`, `$group`, `$having`, `$orderBy`, `$section`, `$select` markers and `nextSelects`, `setType` are removed, and the condition is written to the query object's `where`.
- **DAO and service signatures** (`LiteOrm` / `LiteOrm.Common` / `LiteOrm.Remote` / `LiteOrm.Mcp`): `SelectExpr` parameters become `QueryExpr`, and `DAOBase.ToSelectExpr` is renamed to `ToQueryExpr`; the `LiteOrm.Mcp` dynamic query contract, remote proxies, and CLI are updated accordingly.
- **Projection boundary and mutable building**: `QueryExpr` fluent methods mutate the current block in place; `Where`, `GroupBy`, `Having`, `Select`, `Join`, and `OrderBy` after a non-empty `Selects` create a new outer `QueryExpr`, while `Skip` and `Take` still update the current block; call `Clone()` explicitly when reusing a base query.

### Improvements

- **Expr JSON property names now default to camelCase** (`LiteOrm.Common`): deserialization ignores case for property names and markers.
- **No auto table alias for unmatched columns** (`LiteOrm.Common`): `PropertyExpr` and computed column placeholders are emitted as written when no column matches; explicit table aliases are still preserved.
- **Online skills for MCP** (`LiteOrm.Mcp`): added `liteorm_list_skills` / `liteorm_get_skill` tools and `liteorm://skills`, `liteorm://skills/{name}` resources, a built-in basic skill `liteorm-basic` (covering read-only queries and set operations), and extensibility via `LiteOrmMcpOptions.AddSkill`.
- **Set operations in Expr JSON** (`LiteOrm.Common`): `QueryExpr.SetBranches` and branch `SetOperator` now round-trip in compact JSON; MCP dynamic queries support set operations and apply paging to the combined result.

***

## v8.2.8 (2026-12-20)

### Breaking Changes

- **MCP write gating and gateway filtering**: removed `EnableWriteOperations` in favor of `ToolFilter` (read-only by default), now guarding all gateway methods; rejected calls throw `McpToolException` (`tool_disabled`).
- **MCP catalog-only name resolution**: entities, services, and generic method type arguments resolve only within the catalog by default and no longer fall back to global `TypeResolverHelper`; added `LiteOrmMcpOptions.UseGlobalType` (default `false`).
- **Remote default authorization and error responses**: `RemoteServiceDispatcher` now enforces `[ServicePermission]` (fail-closed); `AddRemoteServer` registers a default `HttpUserContext` backed by `HttpContext.User` without overriding a host-provided `IUserContext`; `RemoteServerOptions.IncludeErrorStackTrace` defaults to `false`.
- **Remote type resolution and option validation**: auto-registered names are written to a per-host `TypeRegistry` (use `TypeResolverHelper.Register` explicitly for global registration); the `System.` generic-argument fallback is limited to the basic type whitelist; added `ServiceFilter` / `MethodFilter` / `UseGlobalType`; all four Options types now expose `Validate()` and reject invalid configuration at registration/resolution time.

### New Features and Improvements

- **MCP**: custom/override tools and resources plus `liteorm://expr-format`; entity metadata adds `indexes[]` and relation queries; async data-service interfaces, structured errors, audit logs, `orderBy` / `skipped` validation, and output limits (`MaxRows` / `MaxSelectItems` / `MaxOutputCharacters`); independent DI scope per tool invocation.
- **Architecture unification**: added shared `ServiceAuthorization` and the service invocation kernel (method resolution, argument binding, result unwrapping, out-argument write-back, type-name parsing); added the AOT-safe `RemoteEnvelope`; `RemoteInvocationRequestConverter` supports constructor injection (the static `TypeNameResolver` is kept as an `[Obsolete]` forwarding shim).
- **Internal cleanup**: split `LambdaExprConverter` / `ExprJsonConverter` / `ExprSqlConverter` and `ObjectDAO` / `EntityService` into partial files and extracted `ExprMetadata`; added `ExprCoverageTests` and batch consistency tests; renamed `Initilizer` → `Initializer` and `InitialRegister` → `Initialize` (keeping an `[Obsolete]` forwarder).
- **Built-in service descriptions**: completed descriptions and nullable annotations for entity query/mutation service interfaces and methods.

***

## v8.2.7 (2026-12-17)

### Breaking Changes

- **Authentication model changes** (`LiteOrm.Common` / `LiteOrm.Remote.Server`): `RemoteCredentials` drops `ClientId` / `ClientSecret` and adds `ApiKey`; `AuthGrantType` keeps only `Password` and `ApiKey`; server authentication now uses `RemoteAuthenticationOptions` and `UseRemoteAuthentication()`, removing `IRemoteAuthenticationHandler`.

### New Features

- **MCP service** (`LiteOrm.Mcp` / `LiteOrm.Remote.Server`): supports stdio and Streamable HTTP, with metadata, Expr validation, data access tools, `liteorm://` resources, and entity/service/method filtering.
- **MCP metadata descriptions** (`LiteOrm.Mcp` / `LiteOrm.Remote.Server`): added `Description` fields to entity, column, join, service interface, service method, and parameter metadata, read from `[Description]`.
- **Unified authentication** (`LiteOrm.Common` / `LiteOrm.Remote` / `LiteOrm.Remote.Server` / `LiteOrm.Cli`): supports username/password and API Key (direct header or sign-in for a Bearer ticket).
- **CLI tool** (`LiteOrm.Cli`): adds `liteorm-cli` with `entity` / `service` / `expr` / `data` / `mcp serve` commands and NativeAOT publishing (`net10.0` / `net11.0`).
- **Composite indexes** (`LiteOrm.Common` / `LiteOrm` / `LiteOrm.Generators`): added `[TableIndex]` attribute and `IndexDefinition` / `IndexInfo` metadata with source generation and AOT support; composite/unique indexes are created during table creation and schema synchronization.

### Improvements

- **Minimal Expr JSON serialization** (`LiteOrm.Common`): default output now uses the minimal format (`{"<op>":[L,R]}`, `&`/`|`, `$fn`/`$agg`, dictionary constants via `$const`), variables stay `@`, `IsConst` round-tripping fixed; deserialization remains compatible with historical versions, docs updated.
- **Primary key ordering** (`LiteOrm.Common` / `LiteOrm`): primary keys are now ordered by `PropertyOrder`, then by property name.

***

## v8.2.6 (2026-12-08)

### Breaking Changes

- **Slow-SQL timing is now per statement** (`LiteOrm` / `LiteOrm.Common` / `LiteOrm.DependencyInjection`): `ServiceInvokeInterceptor.SlowQueryThreshold` was removed in favor of the data-source option `SlowQueryThreshold` (default 3 seconds; 0 disables), propagated through `DAOContextPool`, `DAOContext`, and `DbCommandProxy` (mutable after creation); `<SlowSQL>` is now emitted by `DbCommandProxy`, and the `<Slow>` entry plus full SQL-stack dump are no longer produced.

### Fixes

- **Avoid deadlocks under a synchronization context** (`LiteOrm` / `LiteOrm.DependencyInjection` / `LiteOrm.Remote` / `LiteOrm.Remote.Server`): library asynchronous calls now use `ConfigureAwait(false)`.

***

## v8.2.5 (2026-11-27)

### Fixes

- **No core-dependent code when only `LiteOrm.Common` is referenced** (`LiteOrm.Generators`): `DataReaderMappers` are skipped without the core library, while table metadata and property accessors are still generated.
- **Fixed CREATE TABLE generation across dialects** (`LiteOrm`): corrected column type mappings for Oracle, Dameng, MySQL, PostgreSQL, and SQL Server, and fixed SQLite identity syntax (`AUTOINCREMENT` only for a single-column `INTEGER PRIMARY KEY`; identity columns no longer carry `DEFAULT`).

***

## v8.2.4 (2026-11-26)

### Breaking Changes

- **`LiteOrmCodeGenKind.None` renamed to `Default`** (`LiteOrm.Common`): `Default` (0) behaves like the attribute not being declared, auto-detecting from AOT build properties; existing `None` usages must switch to `Default`.

### New Features

- **Server-side request interceptors** (`LiteOrm.Remote.Server`): added `IRemoteInvocationInterceptor` to run authentication, authorization, auditing, etc. before remote dispatch, with short-circuiting and a custom status code.
- **Added `LiteOrmCodeGenKind.Never`** (`LiteOrm.Common`): explicitly disables source generation, even under an AOT build; takes precedence when combined with other flags.

### Fixes

- **Removed AOT/trimming publish warnings** (`LiteOrm.Common` / `LiteOrm.Generators`): fixed the `IL2068` / `IL2110` / `IL2111` trim warnings, so `PublishTrimmed` / NativeAOT publishes no longer report them.

***

## v8.2.3 (2026-11-25)

### New Features

- **Independently configurable read-only pools** (`LiteOrm`): added `ReadOnlyDAOContextPool`; each read-only replica can now set its own pool parameters such as `FailureLimit` / `Cooldown` under `ReadOnlyConfigs`.

### Improvements

- **Constant short-circuiting in Lambda conversion** (`LiteOrm.Common`): `&&` / `||` short-circuit when one side is a compile-time constant, and `?:` only converts the matching branch when its condition is constant, avoiding redundant SQL.

### Fixes

- **Fixed PublishTrimmed build failure** (`LiteOrm.Common`): `IQuerySourceExecutor<T>` and `QuerySourceExtensions.AsSource<T>` now carry `DynamicallyAccessedMembers` annotations aligned with `ObjectViewDAO<T>`, removing the DI validation error caused by inconsistent annotations on open generic registrations.

***

## v8.2.2 (2026-11-17)

### Breaking Changes

- **Function SQL handlers now receive a `priority` parameter** (`LiteOrm` / `LiteOrm.Common`): `FunctionSqlHandler` and `BuildFunctionSql` accept the enclosing expression's priority so handlers can decide whether to add parentheses; the `*Priority` constants on `ExprSqlConverter` are now public. Custom handlers must add the fourth parameter.

### Improvements

- **Read-only pool failover** (`LiteOrm`): a read-only pool that keeps failing is skipped for a short cooldown, and traffic falls back to the primary pool when none are available; tune `FailureLimit` / `Cooldown` per replica in `ReadOnlyConfigs`.
- **Configurable materialization cache** (`LiteOrm`): the per-schema cache is now a bounded LRU (default 4096), adjustable via `DataReaderConverter.SchemaCacheSize`.
- **Connection pool warmup** (`LiteOrm`): added `DAOContextPool.Warmup` / `WarmupAsync` to check table structures at startup.

***

## v8.2.1 (2026-11-16)

### New Features

- **Added the .NET 11 target framework** (`LiteOrm.Common` / `LiteOrm` / `LiteOrm.DependencyInjection` / `LiteOrm.Remote` / `LiteOrm.Remote.Server`).

***

## v8.1.18 (2026-11-12)

### Bug Fixes

- **Fixed a metadata build race** (`LiteOrm.Common`): a view is no longer generated twice and `TableDefinition.View` matches the cached view.
- **Named-column caches are populated eagerly in constructors** (`LiteOrm.Common`): `SqlTable` / `JoinedTable` build the `property name → column` map at construction, removing the race where a concurrent first access could observe a partially populated dictionary and make `GetColumn` return null.
- **`TableInfoProvider.Set` rejects null** (`LiteOrm.Common`): passing null throws `ArgumentNullException`.
- **`CommonTableInfoProvider` is concurrency-safe** (`LiteOrm.Common`): `Register` is locked and `Install` is idempotent.

### Improvements

- **DI and the static `TableInfoProvider` share one instance** (`LiteOrm.DependencyInjection`): the container resolves `TableInfoProvider.Instance`.
- **New `LiteOrmOptions.WaitForInit`** (`LiteOrm.DependencyInjection`): block on initialization or run it in the background; defaults to blocking.

***

## v8.1.16 (2026-11-11)

### Bug Fixes

- **Fixed `[TableJoin(AutoExpand = true)]` having no effect** (`LiteOrm.Common`): nested joined tables are now expanded, with identical behavior on the JIT and AOT paths.

***

## v8.1.15 (2026-11-10)

### New Features

- **`StringAgg` aggregate function support** (`LiteOrm.Common` / `LiteOrm`): the new `ExprExtensions.StringAgg` extension renders `LISTAGG` / `GROUP_CONCAT` / `STRING_AGG` / `group_concat` per dialect, with `WITHIN GROUP` ordering and `OVER` windows.

### Breaking changes

- **An unresolvable `$type` no longer degrades silently to an empty entity** (`LiteOrm.Common` / `LiteOrm.Remote`): `RemoteInvocationRequestConverter.DeserializeTypedValue` now throws `JsonException` when `$type` cannot be resolved or `$value` is missing; client results and write-back parameters share this implementation.

***

## v8.1.14 (2026-10-28)

### New Features

- **`SqlBuildContext` gains CTE collection and `Init()`** (`LiteOrm.Common`): the context exposes a new `CommonTableExprs` list that receives every `CommonTableExpr` encountered while rendering, plus `Init()`, which resets the scope, alias sequence and collected CTEs while keeping the constructor's table/alias, `TableArgs`, `SingleTable` and `OutputParams`.

### Improvements

- **CTEs are collected while rendering** (`LiteOrm.Common`): the pre-render walk over the whole expression tree is removed; the `CommonTableExpr` rendering path now calls `SqlBuildContext.AddCommonTableExpr`. That method walks the definition body once in post-order, collecting referenced CTEs (dependencies first) before itself, deduplicates by alias, throws on differing definitions, and moves alias-only nodes to the end once a full definition arrives. After the main query is rendered, the `WITH` / `WITH RECURSIVE` clause is emitted once at the front of the statement.

- **`Expr.ToSql(...)` takes an `isRoot` parameter** (`LiteOrm.Common`): `ToSql(this Expr expr, SqlBuildContext context, bool isRoot = false)` calls `Init()` and emits the `WITH` clause only when `isRoot` is `true`; nested rendering such as function handlers and `GenericSqlExpr` callbacks keeps the default `false`, leaves the context untouched, and the CTEs they collect are emitted by the outermost call. `ToPreparedSql` always renders as a root.

- **`WITH` parameters follow SQL text order** (`LiteOrm.Common`): `BuildCteSql` moves the parameters produced while rendering CTE definitions to the front of `OutputParams` so the collection matches the SQL text. CTE parameter numbering differs from 8.1.13 (body conditions first, CTEs after); parameters bind by name, so execution is unaffected.

***

## v8.1.13 (2026-10-22)

### Breaking changes

- **`Expr.From<T>()` / `Expr.FromRelated<T>()` return `QuerySource<T>`** (`LiteOrm.Common`): the return types change from `TableExpr` and `IEnumerable<T>` to the new `QuerySource<T>`. `Expr.From(Type)` is unchanged.

- **Redundant generic lambda overloads are removed** (`LiteOrm.Common`): `Expr.Exists<T>(LogicExpr, ...)` and `Expr.ExistsRelated<T>(LogicExpr?, ...)` are deleted, and `ISourceAnchor.Where<T>(Expression<Func<T, bool>>)` is deleted as well.

- **The `TableRef` abstract class is removed** (`LiteOrm.Common`): `JoinedTable` now derives from `SqlObject`; `ColumnRef.Table` and the two-argument constructor take `JoinedTable?` instead of `TableRef?`.

### New Features

- **New `QuerySource<T>` query source** (`LiteOrm.Common` / `LiteOrm`): implements `IOrderedQueryable<T>`, so queries can be composed outside a lambda; pass an executor (`IQuerySourceExecutor<T>`, implemented by `ObjectViewDAO<T>`) to run them directly. After `Where` / `Select`, call `AsSource()` to narrow back to `QuerySource<T>` and use the async methods. `GetQueryExpr()` turns a composed chain into an `Expr` without an executor, and a same-named extension on `IQueryable<T>` covers the static types after `OrderBy`. `ObjectViewDAO<T>` gains matching `SearchAs(IQueryable<TResult>)` and `Search(IQueryable<T>)` overloads.

- **New query overloads accepting `IQueryable`** (`LiteOrm.Common` / `LiteOrm`): `LambdaExprExtensions` gains eight `IQueryable<T>` / `IQueryable<TResult>` overloads (`Search` / `SearchOne` / `SearchAsync` / `SearchOneAsync` / `SearchAs` / `SearchOneAs` / `SearchAsAsync` / `SearchOneAsAsync`), and `DAOExtensions` adds `Search` overloads with and without `propertyNames` for `IDataViewDAO<TInput>`. Start the chain with `Expr.From<T>()` and pass it in, or keep using the existing IQueryable Lambda form. `Expr.Query` and these Lambda methods remain available and are not marked obsolete in this release.

- **Method handlers support generic definitions** (`LiteOrm.Common`): `LambdaExprConverter` looks up registered handlers by specialized type first, then by the generic type definition.

- **Root-level aggregate functions in lambdas** (`LiteOrm.Common`): `Count`, `LongCount`, `Sum`, `Average`, `Avg`, `Max` and `Min` now convert directly inside an IQueryable lambda.

- **`Join` / `JoinRelated` and multi-arity query sources are added** (`LiteOrm.Common`): `Expr.From<T1>()` returns `QuerySource<T1>`, which exposes the instance methods `Join<T2>`, `JoinRelated<T2>()` and `JoinRelated<T2>(on)`, so only the right table type is named. New `QuerySource<T1, T2>` … `QuerySource<T1, ..., T7>` arity types append exactly one right table per `Join<TNext>` call and return the next arity, so `QuerySource<T1, T2>.Join<T3>` yields `QuerySource<T1, T2, T3>`; the tuple stays flat and the `on` parameters take one table each, with the already-joined tables first and the new right table last. Results still flow into `Where` / `OrderBy` through `IEnumerable<(T1, ..., Tn)>`; a following `Select` changes the element type, so `TResult` must be compatible with the projection (for example `IEnumerable<object>`). `x.Item1` / `x.Item2` and so on resolve to the correct aliases instead of being treated as columns named `Item1`. Joins build expressions both inside a lambda and outside one.

- **`LambdaExprConverter` supports nested parameter contexts** (`LiteOrm.Common`): a constructor overload accepts a parent converter, letting a child inherit the parent's parameter mappings and share its alias sequence; the constructor registers every lambda parameter, with `param[0]` as the root table aliased `T0` and the rest getting fresh aliases `T{n}`.

- **Association metadata and constant filters are generated under AOT** (`LiteOrm.Common` / `LiteOrm.Generators`): `TableInfoGenerator` writes `[TableJoin]`, `[ForeignType]` and `[ForeignColumn]` into `TableInfo.JoinedTables` and `ColumnInfo.ForeignTables` / `ForeignColumn`, and renders `[Column(Constant = ...)]` as a literal into `ColumnInfo.Constant`; at runtime `CommonTableInfoProvider` assembles the complete `TableView` and `TableDefinition.ConstFilter` from them, matching JIT.

### Fixes

- **Inner lambda parameters no longer shadow outer parameters with the same name** (`LiteOrm.Common`): when a nested lambda parameter shared a name with an outer one, the mapping was removed by name after conversion, so outer references failed (`ConvertParameter` returned null and `((IArged)u).TableArgs` assignments were skipped). Fixed together with the reference-keyed parameter scopes.

***

## v8.1.12 (2026-10-16)

### Breaking changes

- **Lambda delete extension methods renamed to `DeleteAll` / `DeleteAllAsync`** (`LiteOrm.Common`): `LambdaExprExtensions.Delete` and `DeleteAsync` are renamed to `DeleteAll` and `DeleteAllAsync` respectively, aligning with `IEntityService<T>.DeleteAll(LogicExpr)`.

### New Features

- **`AutoGenerateColumns` added to `[Table]`** (`LiteOrm.Common`): defaults to `true`, auto-mapping unmarked scalar properties as columns; when set to `false`, only properties explicitly marked with `[Column]` are mapped as columns, while `[Column(false)]` and `[ForeignColumn]` keep their meaning. The runtime (`AttributeTableInfoProvider`) and the AOT source generator (`TableInfoGenerator`) behave identically.

- **`Expr.Delete<T>` now accepts a Lambda condition** (`LiteOrm.Common`): the new `Expr.Delete<T>(Expression<Func<T, bool>>? whereExpression)` overload builds a `DeleteExpr` directly from a Lambda condition; a new `Expr.Delete(Type objectType, LogicExpr? whereExpr, params string[] tableArgs)` overload builds one from a `LogicExpr`.

### Enhancements

- **The WHERE condition on `Expr.Update<T>` is now optional** (`LiteOrm.Common`): the `whereExpression` parameter accepts `null`, so an `UpdateExpr` can be built without a WHERE clause.

### Fixes

- **Fixed unresolved table aliases in single-table UPDATE / DELETE statements** (`LiteOrm.Common`): references to the outer parameter from nested Lambdas such as `Expr.Exists`, as well as property aliases when building `UpdateExpr` / `DeleteExpr` from Lambdas, are now qualified by the target table name (substituted before WHERE conditions and assignments are processed), rather than the default alias `T0`, which does not exist in single-table statements.

***

## v8.1.11 (2026-09-29)

### New Features

- **`RegisterMemberHandler` can now register by type** (`LiteOrm.Common`): the new `RegisterMemberHandler(Type type, string? memberName = null, handler)` overload installs a member fallback for the type when `memberName` is null; an explicitly registered member takes precedence.

### Enhancements

- **`ExprString` and `RawSql` moved into `LiteOrm.Common`** (`LiteOrm.Common`): moved down alongside the expression infrastructure; the namespace is unchanged, so consuming code needs no change.

### Fixes

- **Corrected `CAST` type names on MySQL** (`LiteOrm`): `MySqlBuilder` now overrides `GetSqlTypeName`, rendering integers as `SIGNED` / `UNSIGNED` and strings or Guids as `CHAR`. OceanBase, TiDB and GreatDB are fixed along with it.

- **Fixed a bug where the connection was not released when the database open failed** (`LiteOrm`): `DAOContextPool.PeekContext(Async)` left the context undisposed on a failed open, the context is now released on failure.

***

## v8.1.10 (2026-09-27)

### Breaking changes

- **Declaring `Computed` no longer implies `Read`** (`LiteOrm.Common`): a computed column declared with `Computed` alone stays out of `SELECT` and serves query conditions only.

### New Features

- **Computed columns can be referenced in a nested fashion** (`LiteOrm.Common`): a `{Property}` placeholder may point at another computed column or a foreign column (`[ForeignColumn]`) on the same entity, expanded recursively into a nested expression with each level in its own parentheses.

- **Added the `SqlTable.View` property** (`LiteOrm.Common`): table and view definitions can now reach each other.

### Enhancements

- **Entities with `SyncTable = Never` are no longer touched at initialization** (`LiteOrm.DependencyInjection`): no table is created and no table metadata is preloaded, so their invalid metadata configuration can no longer abort the whole sync pass.

- **Command caching is now decided per statement** (`LiteOrm`): the new `useCache` parameter on `GetPreparedCommand(Async)` lets `Insert` / `BatchInsert` reuse the cache again, with the previous overloads kept.

- **`GenericSqlExpr` supports an implicit conversion to `ValueTypeExpr`** (`LiteOrm.Common`): the result of `Expr.Sql(...)` can be used directly in value positions, with no manual `AsValue()` call.

***

## v8.1.9 (2026-09-22)

### Breaking changes

- **`[Intercept]` now uses Autofac's built-in attribute** (`LiteOrm.Common` / `LiteOrm.DependencyInjection`): LiteOrm's own `InterceptAttribute` (formerly `LiteOrm.Common/Attributes/InterceptAttribute.cs`) was removed in favour of `Autofac.Extras.DynamicProxy.InterceptAttribute`; code using the attribute must add `using Autofac.Extras.DynamicProxy;`. Auto registration now calls `EnableInterfaceInterceptors()` for implementation types declaring it, so the interceptors it lists take effect.

### New Features

- **Service authorization** (`LiteOrm.DependencyInjection` / `LiteOrm.Common`): the anonymous and role restrictions declared by `[ServicePermission]` are now enforced in `ServiceInvokeInterceptor`, with the caller's principal obtained from the injected `IUserContext.UserPrincipal` (authentication from `Identity.IsAuthenticated`, role matching via `IsInRole`; `LiteOrmOptions.RegisterUserContext` accepts a type, an instance or a factory). A failed check throws the new `ServicePermissionException`. Methods declaring `AllowAnonymous`, and calls made while no `IUserContext` is registered, pass through without a role check. The built-in `IEntityViewService<T>` is declared anonymous and `IEntityService<T>` requires authentication, so once `IUserContext` is registered a write with no principal is rejected.

### Enhancements

- **Simplified exception logging** (`LiteOrm` / `LiteOrm.DependencyInjection`): syncing schema at startup, beginning a transaction and initializing a connection pool no longer log the exception and then rethrow it; they throw directly and let the caller decide, so the same exception is no longer recorded twice. `LiteOrmCoreInitializer.SyncTables` drops the try/catch wrapping the whole sync pass and keeps only the per-table failure log.

***

## v8.1.8 (2026-09-20)

### Breaking changes

- **`DbCommandProxy` is now a per-call wrapper** (`LiteOrm`): the constructor is an internal overload `(DAOContext, DbCommand, bool ownsTarget)`, `Target` is private and `IsReusable` is read-only; `DAOContext.PreparedCommands` caches `DbCommand` and each call creates a proxy that does not own the cached command, so releasing the proxy no longer affects the cache.

- **`SqlBuildContext` now takes the builder in its constructor** (`LiteOrm.Common` / `LiteOrm`): `SqlBuilder` is a required non-null constructor parameter; the parameterless and three-argument constructors were replaced by `SqlBuildContext(ISqlBuilder)` and `SqlBuildContext(ISqlBuilder, SqlTable?, string, string[]?)`, and `ToSql` / `ToPreparedSql` / `RenderComputedExpression` / `BuildFunctionSql` no longer take an `ISqlBuilder` or a parameter collection, reading both from the context instead.

- **Simplified delegate signatures for function handlers and dynamic SQL** (`LiteOrm` / `LiteOrm.Common`): `FunctionSqlHandler` is now `(ref ValueStringBuilder, FunctionExpr, SqlBuildContext)` and `SqlGenerateHandler` is `(SqlBuildContext, object?)`; `RegisterFunctionSqlHandler(string, SimpleFunctionSqlHandler)` was renamed to `RegisterSimpleFunctionSqlHandler`.

- **`IExprStringBuildContext` drops the `SqlBuilder` property** (`LiteOrm.Common`): the builder is read from `SqlBuildContext` instead, and the explicit interface implementation on `DAOBase` plus the null fallback in `ExprString` are gone.

### Enhancements

- **Enum constants are inlined** (`LiteOrm.Common`): an enum value in `Expr.Const` is emitted as its underlying number directly in the SQL (for example `"State" = 1`) instead of a parameter, so slices take no parameter slot.

### Fixes

- **DAO key-based read/write paths now carry the fixed filter** (`LiteOrm`): `GetObject` / `ExistsKey` / `Update` / `Delete` / `DeleteByKeys` and the batch write paths previously filtered by primary key only; they now apply the `ConstFilter` derived from `Column.Constant`, so rows the model cannot see cannot be read back, updated or deleted. Tables with a fixed filter also no longer reuse the command cache.

- **Fixed cached commands being disposed right after setup** (`LiteOrm`): `GetOrAddPreparedCommand` released the command in a `finally` block right after assembling it for the cache, so the cache always held a disposed command and reusing it threw `ObjectDisposedException`. The command is now released only when setup fails or when a concurrent caller won the race.

- **Fixed `DAOContext.IsValid` ignoring disposal** (`LiteOrm`): the pool disposes a context on return when it is invalid or when the pool is full (releasing its cached commands), but `IsValid` only rejected `Broken` connections, so `SessionManager` kept handing out disposed contexts. `IsValid` now also rejects disposed contexts, which are dropped and replaced.

***

## v8.1.7 (2026-09-14)

### Breaking changes

- **`DataSourceConfig` / `ReadOnlyDataSourceConfig` `Provider` / `SqlBuilder` replaced with assignable `Type` properties `ProviderType` / `SqlBuilderType`** (`LiteOrm.Common`). JSON keys are unchanged; values are resolved to a `Type` on load and throw `TypeLoadException` on failure. Code-built configs can only assign a `Type`; a `DataSourceConfig(Type providerType, string? connectionString)` constructor is provided.

### New Features

- **Added `LiteOrmContext`** (`LiteOrm`): a fluent context that needs no DI container. `AddDataSource<TConnection>` registers a data source, `CreateSession()` returns a session, and `new ObjectDAO<User>(session)` is ready for reads and writes. Registers no services and never reads `IConfiguration`.

### Enhancements

- **`EntityService` resolves event subscribers lazily** (`LiteOrm`): `IEntityServiceEvent<T>` is no longer resolved in the constructor; the container is queried on the first event notification and the resolved set is cached and reused afterwards, so subscriber construction failures surface on the first entity operation instead.

### Fixes

- **Fixed built-in generic services not being registered under AOT** (`LiteOrm`): generic DAOs and services are now registered unconditionally; `AutoRegisterServices` only governs user-defined services and DAOs.

***

## v8.1.6 (2026-09-10)

### Breaking Changes

- **`DisableLiteOrmCodeGenAttribute` renamed to `LiteOrmCodeGenAttribute`** (`LiteOrm.Common`):  only the configured kind flags are generated, independent of AOT build properties; when not declared, generators fall back to auto-detecting from AOT build settings (full generation when AOT is on). Assemblies that used the old attribute name must switch to `[assembly: LiteOrmCodeGen(...)]`.

- **`DefaultServiceTypeResolver` renamed to `DefaultTypeResolver`** (`LiteOrm.Common`): `ServiceNamespace`/`ModelNamespace` were merged into a single `Namespaces` list, and type names are resolved by trying each namespace in order (`Namespace.TypeName`); generic service names and their type arguments share the same list. When no namespace is given the resolver falls back to a full-assembly short-name scan. Code that used the old class name or old properties must be migrated.

### Enhancements

- **Granular code-generation control**: `LiteOrmCodeGenAttribute` can selectively enable `TableInfo` / `DataReaderMappers` / `PropertyAccessors` / `AotTypeRegistration` / `AutoRegister`; declaring it generates exactly what is specified, otherwise AOT auto-detection applies.
- **Optimized generic service-type resolution on the remote server** (`LiteOrm.Remote.Server`): the generic services `IEntityService<T>`, `IEntityViewService<T>`, `IEntityServiceAsync<T>`, and `IEntityViewServiceAsync<T>` are registered by default, and the name suffix is auto-detected (e.g. `IEntityService` matches the generic form `` `IEntityService`1` ``).
- **The `LiteOrm` package no longer bundles the source generator**: the analyzer is now provided solely by `LiteOrm.Common`, so referencing both packages no longer loads the same analyzer twice and no longer produces duplicate generated definitions (`CS0101` / `CS0111`).
- **AOT type registration now uses a dedicated generation pipeline**: generation of `LiteOrmAotTypeRegistration` was split from entity-metadata generation and runs on its own compilation pipeline, emitting exactly one copy per compilation unit instead of duplicate same-named types from multiple generation paths.
- **Remote proxy registration switched to singleton** (`LiteOrm.Remote`): the proxy implementations of `IEntityService<T>` / `IEntityServiceAsync<T>` / `IEntityViewService<T>` / `IEntityViewServiceAsync<T>` changed from `Scoped` to `Singleton`.

### Fixes

- **Fixed factory overloads not registering core services**: `AddLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`, `RegisterLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`, and `AddLiteOrmRemote(Func<IServiceProvider, LiteOrmRemoteOptions>)` previously registered only the options factory and returned immediately, skipping core-service registration and leaving the container without the core services; the factory overloads now complete core registration after registering the factory.

- **Fixed mismatches between the column type and the actual value in `GetObject` / `GetObjects` and similar paths**: `ColumnDefinition.ToDbValue` gained an `IDbConverter` parameter — when a raw value (e.g. a key in `GetObject`, a timestamp in `Update`) does not match the column-level converter's value type, a write converter is resolved from the registry by (value type, column `DbValueType`) before binding instead of passing the raw value straight to the driver.

***

## v8.1.5 (2026-09-02)

### Breaking Changes

- **Removed** **`LiteOrmRemoteOptions.TransportFactory`** (`LiteOrm.Remote` client): custom transport layers are now configured uniformly via the `Transport` instance or the `AddLiteOrmRemote` factory overload.

- **Removed** **the config-section overloads of `AddLiteOrmRemote(string configSection, ...)`** **and** **`AddRemoteServer(string configSection, ...)`** (including the internal `BindFromConfiguration`): configuration sections are no longer bound via the `configSection` parameter; instead arguments are read from `IConfiguration` through injected factories.

- **`AddLiteOrmRemote` is now an `IServiceCollection` extension**: its signature changed from `IHostBuilder AddLiteOrmRemote(this IHostBuilder, ...)` to `IServiceCollection AddLiteOrmRemote(this IServiceCollection, ...)`, returning the service collection for chained registration. Usage changed from `Host.CreateDefaultBuilder(args).AddLiteOrmRemote(...)` to `Host.CreateApplicationBuilder(args).Services.AddLiteOrmRemote(...)`.

### Enhancements

- **Core** **`AddLiteOrm`** **supports an injected factory**: added the factory overload `AddLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`.

- **DI** **`RegisterLiteOrm`** **supports an injected factory**: added the factory overload `RegisterLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`.

- **Remote client registration supports the injected-factory pattern**: `AddLiteOrmRemote` gained a factory overload `AddLiteOrmRemote(Func<IServiceProvider, LiteOrmRemoteOptions>)`, where the factory receives `IServiceProvider` (can resolve parameters such as from `IConfiguration`).

- **Remote server options can be registered manually**: `AddRemoteServer` has no factory overload, but `RemoteServerOptions` is registered with `TryAddSingleton`, so calling `services.AddSingleton(sp => new RemoteServerOptions { ... })` first makes `AddRemoteServer` skip the already-registered instance (the registered instance wins over the configure callback).

> **Note**: factory-based configuration is provided as **overloads** — `AddLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`, `RegisterLiteOrm(Func<IServiceProvider, LiteOrmOptions>)`, and `AddLiteOrmRemote(Func<IServiceProvider, LiteOrmRemoteOptions>)`. There is **no** standalone `AddLiteOrmOptions()` method. At runtime the factory-built options win, overriding defaults set by the configure callback.

***

## v8.1.4 (2026-08-24)

### Breaking Changes

- Properties of complex types (arrays/collections, custom classes) are **no longer auto-mapped as table columns**; they require an explicit `[Column]` (and, as appropriate, `DbType = Array`). Known scalars (numerics, `string`/`char`, `byte[]`, `Guid`, dates, enums) and `Json`/`Jsonb` mapped types are still auto-mapped.

- `EntityService<T>` / `EntityService<T, TView>` / `EntityViewService<T>` constructors now take an `IServiceProvider`, resolving the required `ObjectDAO<T>` / `ObjectViewDAO<T>` from the container; derived service constructors were updated accordingly. No changes are needed under DI.

- `ServiceInvokeInterceptor` removed the **global static** **`ExceptionHandling`** **event** (and the `context.Handle(...)` suppress/convert-result mechanism), replaced by dependency-injected service-call events; exceptions are notified and then rethrown as-is.

- `EntityService<T>` / `EntityService<T, TView>` removed the `protected virtual` `*Core` methods (`InsertCore` / `UpdateCore` / `DeleteCore` / `DeleteIDCore` / `UpdateOrInsertCore` and their async variants); their logic is inlined into the public methods. Custom services that override these methods must be adjusted.

### Enhancements

- Both `ColumnAttribute` and `ForeignColumnAttribute` now expose `ConverterType` to declare a column-level converter. When reading a foreign projection column, `ForeignColumn` **prefers its own declared converter, otherwise falls back to the target column's**.

- Cross-numeric-type conversion is now registered by default (covering `decimal`/`float`/`double` and the integer family, e.g. `Decimal→Int32`), so no manual registration is needed.

- Value-conversion mechanism optimized: conversion now converges on a delegating converter, resolved with a fixed priority of column-level converter → registry keyed by (value type, database value type) → direct assignment; null/`DBNull`/empty-string values are short-circuited up front, and no generic fallback is applied when nothing is registered or no conversion is needed.

- Registered cross-dialect SQL functions for all database builders so that C# method names converted via `LambdaExprConverter` no longer produce invalid SQL due to name mismatch or dialect differences:

  | Function             | Base (SQLite/MySQL/SQLServer) | Oracle      | PostgreSQL | SQL Server     | <br /> | <br /> |
  | -------------------- | ----------------------------- | ----------- | ---------- | -------------- | :----- | :----- |
  | `ToLower`            | `LOWER`                       | —           | —          | —              | <br /> | <br /> |
  | `ToUpper`            | `UPPER`                       | —           | —          | —              | <br /> | <br /> |
  | `Pow`                | `POWER`                       | —           | —          | —              | <br /> | <br /> |
  | `Char`               | `CHAR`                        | `CHR`       | `CHR`      | —              | <br /> | <br /> |
  | `Ceiling`            | `CEILING`                     | `CEIL`      | `CEIL`     | —              | <br /> | <br /> |
  | `Truncate`           | `TRUNCATE(x,0)`               | `TRUNC`     | `TRUNC`    | `ROUND(x,0,1)` | <br /> | <br /> |
  | `Concat`             | `CONCAT`                      | \`          | <br />     | \`             | —      | —      |
  | `Log`                | `LOG`                         | `LN`        | `LN`       | —              | <br /> | <br /> |
  | `Log10`              | `LOG10`                       | `LOG(10,x)` | `LOG`      | —              | <br /> | <br /> |
  | `Atan2`              | `ATAN2`                       | —           | —          | `ATN2`         | <br /> | <br /> |
  | `Max` (scalar)       | `GREATEST`                    | —           | —          | —              | <br /> | <br /> |
  | `Min` (scalar)       | `LEAST`                       | —           | —          | —              | <br /> | <br /> |
  | `Max`/`Min` (SQLite) | —                             | —           | —          | `max`/`min`    | <br /> | <br /> |

  - `Max`/`Min` distinguish aggregate (`MAX`/`MIN`) from scalar (`GREATEST`/`LEAST`) via `IsAggregate`; SQLite's `max`/`min` support both.

  - Standard same-name functions (`Abs`, `Round`, `Floor`, `Sqrt`, `Exp`, `Sin`/`Cos`/`Tan`/`Asin`/`Acos`/`Atan`, `Sign`, `Replace`, `Coalesce`, `Upper`/`Lower` via ExprExtensions) need no registration — default rendering works across databases.

- `ISqlBuilder` gains `TryAppendSqlLiteral`: string constants (`Expr.Const(string)`) containing only regular characters (no backslash or control characters) are inlined directly as `'value'` (single quotes escaped via `''`); strings with special characters fall back to parameterization. String constants like `Expr.Const(" ")` can now be used in computed column expressions.

- Added Lambda-to-SQL-function mappings for `System.Text.RegularExpressions.Regex` methods, supporting static form `Regex.M(...)`, instance form `new Regex(pattern).M(...)`, and closure-variable form `regex.M(...)` (instance forms evaluate the Regex object and read `Pattern` via reflection):

  | C# Method/Member                             | SQL Function       | Description                                                           |
  | -------------------------------------------- | ------------------ | --------------------------------------------------------------------- |
  | `Regex.IsMatch(input, pattern)`              | `REGEXP_LIKE`      | Regex match predicate (WHERE)                                         |
  | `Regex.Replace(input, pattern, replacement)` | `REGEXP_REPLACE`   | Regex replace                                                         |
  | `Regex.Match(input, pattern).Value`          | `REGEXP_SUBSTR`    | Extract first match substring                                         |
  | `Regex.Match(input, pattern).Index`          | `REGEXP_INSTR - 1` | First match position (converted to 0-based to match C# `Match.Index`) |
  | `Regex.Match(input, pattern).Success`        | `REGEXP_LIKE`      | Whether matched (predicate)                                           |

  - Dialect registration: `REGEXP_LIKE` uses the `REGEXP` operator on MySQL and the `~` operator on PostgreSQL; `REGEXP_REPLACE`/`REGEXP_INSTR`/`REGEXP_SUBSTR`/`REGEXP_COUNT` default to rendering same-name functions (native on Oracle/MySQL 8.0+/PostgreSQL).

  - `SqlBuilder.DefaultFunctionSqlHandler` renders as `FunctionName(args)`; the `RegisterFunctionSqlHandler(functionName)` name-only overload directly reuses the default rendering.

- Oracle identifiers are no longer forced to uppercase, consistent with other databases.

- `EntityService` adds an observer-based entity event interface `IEntityServiceEvent<T>` (plus the convenience base class `EntityServiceEventBase<T>`) that fires `OnXxxing` / `OnXxxed` callbacks before/after insert, update, delete, `UpdateOrInsert`, `DeleteID`, `DeleteAll`, `UpdateAll`, etc.; returning `false` from a `Before` callback cancels the operation. Batch methods (`BatchInsert` / `BatchUpdate` / `BatchDelete`) raise single-entity events per item, supporting per-item filtering.

- `System.Text.Json.Nodes.JsonNode`-typed properties are now supported out of the box: they auto-map to a `DbValueType.Json` column (stored as a JSON string round-trip) and support JSON-path Lambda mapping via the indexer / `GetValue<T>()` (e.g. `JsonExtract`, `JsonValue` SQL functions).

- `ServiceInvokeInterceptor` adds three **DI-injected event interfaces** `IServiceInvokingEvent` / `IServiceInvokedEvent` / `IServiceExceptionEvent`, raised before a service method runs, after it returns successfully, and when it throws, respectively; `ServiceInvokeContext` carries raw (unmasked) arguments, duration, and return value. Each can be implemented and registered independently and does not affect the call flow.

### Fixes

- Fixed a bug in custom `SearchAs`/`SearchOneAs` queries where results could not be read correctly when a custom `SelectItem`'s column name differed from the result property name and no alias was given (an `AS` clause is now added automatically).

- Fixed an error in several call sites that bound the whole entity object as a raw value (`No mapping exists from object type ...`).

- `SortProperty` now excludes indexer properties, fixing a false circular-dependency error caused by a built-in `Item` (indexer) colliding with a custom `Item` property.

- `SearchAsAsync` / `SearchOneAsAsync` now include the `CancellationToken` parameter declared by the interface, fixing `EntityViewService<T>` / `RemoteViewServiceAsyncProxy<T>` not implementing the interface members.

***

## v8.1.3 (2026-08-18)

### Breaking Changes

- Unified use of `DbValueType` instead of `DbType` internally; conversion to `System.Data.DbType` only at database operation boundaries. Merged `DbTypeMap` into `DbValueTypeMap`.

- `IDbConverter.GetDbType(Type)` renamed to `GetDbValueType(Type)`; added `GetDefaultLength(DbValueType)`.

- `DbValueType.Array` is now a bitmask (value 128), composable with scalar types via bitwise OR (e.g., `DbValueType.Int32 | DbValueType.Array`).

- `Expr.Cast` / `SqlBuilder.GetSqlTypeName` / `GetDefaultLength` parameters changed to `DbValueType`.

### Improvements

- Computed column supports `ValueTypeExpr` form (`ColumnDefinition.ExpressionExpr`).

- `DataReaderConverter` infers dialect-specific reader type via the current `SqlBuilder` when `DbValueType.Default`.

***

## v8.1.2 (2026-08-17)

### AOT Compilation Improvements

- **Fixed AutoRegisterGenerator enum/property name mismatch**: corrected `AutoRegisterServiceTypes` to `RegisterPolicy` and named argument `ServiceTypes` to `Policy`.

- **Removed global trim warning suppression** (`SuppressTrimAnalysisWarnings`); added `DynamicallyAccessedMembers` annotation chains and `UnconditionalSuppressMessage` so trimming/AOT warnings are visible at compile time.

### New Features

- **Computed column supports** **`ValueTypeExpr`** **form**: the `ColumnDefinition.ExpressionExpr` property allows setting computed column expressions dynamically using Expr trees such as `Expr.Prop("Price") * Expr.Prop("Quantity")`; rendering is handled by `ExprSqlConverter` to produce SQL, only fixed SQL expressions (property references, constants, functions, arithmetic) that produce no parameters are allowed — a `NotSupportedException` is thrown if the rendered expression produces parameterized values. Takes precedence over the string-form `Expression` when both are set.

***

## v8.1.1 (2026-08-07)

### Breaking Changes

- `[AutoRegister]`'s `ServiceTypes` (previously `Type[]`) is now an enum `RegisterPolicy`: `All` (default, implementation type itself + interfaces), `Self` (itself only), `Interface` (interfaces only). Replace the old `[AutoRegister(Lifetime.Scoped, typeof(IFoo))]` syntax with `[AutoRegister(RegisterPolicy.Interface, Lifetime = Lifetime.Scoped)]`.

- The `DAOBase` and derived DAO constructors (`ObjectDAO<T>`, `ObjectViewDAO<T>`, `DataDAO<T>`, `DataViewDAO<T>`) now require a `SessionManager` parameter and no longer depend on the static `SessionManager.Current`. When constructing DAOs manually, pass the `SessionManager`; under DI the container resolves it automatically. `SessionManager.Current` is kept solely as an external entry point, and `AddLiteOrm()` binds it to the current scope instance automatically.

- `ColumnAttribute.DbType` and `ColumnDefinition.DbType` changed from `DbValueType?` to non-nullable `DbValueType`, defaulting to the new `DbValueType.Default` (meaning "not specified, infer from the property type at runtime"). The previous `DbType == null` checks are replaced by `DbType == DbValueType.Default`.

- `IDbConverter.ConvertToDbValue` parameter changed from `DbType` to `DbValueType` (default `DbValueType.Object`); it no longer accepts a `DbType` argument.

- `Param.DbType` type changed from `DbType?` to `DbValueType` (default `DbValueType.Default`).

- `DbValueType` gains `Default = -1`, `Jsonb = 29`, and `Array = 30`. Collection-typed properties without an explicit type are now inferred as `Array` (previously `Json`).

### New Features

- Added `AutoRegisterServices` option to `RegisterLiteOrm()`'s `LiteOrmOptions` (default `true`); set to `false` to skip automatic scan registration (`009d2c3`)

- `EntityService<T>`, `EntityViewService<T>`, `ObjectDAO<T>`, `ObjectViewDAO<T>`, `DataDAO<T>`, `DataViewDAO<T>` base classes now carry `[AutoRegister(RegisterPolicy.All, Lifetime = Lifetime.Scoped)]`, so derived classes inherit the registration behavior automatically.

- Array type support: collection properties are inferred as `DbValueType.Array`; PostgreSQL emits native array columns (`integer[]`, `text[]`, etc.), other dialects fall back to text-JSON storage.

- PostgreSQL array functions: parsing and SQL generation for `array_to_string`, `array_append`, `ANY`, etc.; `ANY` binds arrays as a single parameter.

- New `LiteOrm.Pgsql` namespace with PgSQL-specific `ValueTypeExpr` extensions (`ArrayToString`, `ArrayAppend`, `Any`, `Contains`, `JsonbExtractPath`, `JsonbExtractPathText`, `JsonbContains`, `JsonbBuildObject`, `JsonbBuildArray`).

- JSON/JSONB types: `DbValueType.Json`/`Jsonb` support; PostgreSQL emits `JSON`/`JSONB` columns, MySQL emits `JSON` columns.

- New `JsonExprExtensions` common JSON function extensions (`JsonExtract`, `JsonValue`, `JsonQuery`, `JsonContains`, `JsonObject`, `JsonArray`, `IsJson`), with per-dialect native JSON functions registered for MySQL / SQLite / SQL Server / Oracle / PostgreSQL.

- Added Lambda-style `SearchAs` / `SearchOneAs` / `SearchAsAsync` / `SearchOneAsAsync` extensions to the Service layer (`Expression<Func<IQueryable<T>, IQueryable<TResult>>>` projection form).

- Entities now support computed (non-actual) columns: `ColumnAttribute.Expression` + `ColumnMode.Computed` — no physical column is generated, and results / query conditions are rendered from the expression.

### Improvements

- Non-AOT builds now auto-register via runtime assembly scan (`LiteOrmAutoRegistration.Apply()`) instead of emitting source code; AOT builds still use the compile-time source generator, dispatched automatically by `RuntimeFeature.IsDynamicCodeSupported` (`009d2c3`)

- `AutoRegisterGenerator` AOT detection aligned with `TableInfoGenerator`, reading `build_property.enableaotanalyzer` / `enabletrimanalyzer` analyzer properties (`009d2c3`)

- In Autofac auto-registration (`RegisterLiteOrm()`), a type (or its interface) carrying `[Service]` (`IsService = true`) is automatically intercepted with `ServiceInvokeInterceptor` — no explicit `[Intercept]` needed.

- Removed the `LiteOrmOptions.RegisterScope` option from `RegisterLiteOrm()`; scope tracking is now always enabled automatically (`ScopeExtensions.RegisterScope` is called internally).

- `ConvertFromDbValue` now converts array/collection values into target collections such as `List<T>`.

- The `TableInfoGenerator` source generator adapted to the non-nullable `DbValueType`.

***

## v8.1.0 (2026-08-02)

### Breaking Changes

This release introduces several breaking changes. See the [8.1 Upgrade Guide](./upgrade-guides/upgrade-guide-8.1.en.md) for migration details.

- `RegisterLiteOrm()` moved from the `LiteOrm` base package to the new `LiteOrm.DependencyInjection` package; namespace changed from `LiteOrm` to `LiteOrm.DependencyInjection`

- Custom `IBulkProvider` implementations no longer use any attribute markers; `BulkProviderFactory` and `BulkProviderAttribute` were removed in favor of assigning directly to the `SqlBuilder.BulkProvider` property (`0f7fe25`)

### New Features

- Added core `AddLiteOrm()`: plain MS DI registration (no Autofac / AOP) that applies `[AutoRegister]` source-generated registrations (`f1b2ef1`, `464b044`, `afecea3`)

- Added AOT / NativeAOT support: the `LiteOrm.Generators` source generator emits entity / DAO / Service / type registration code at compile time; `ExprJsonConverter`, `LambdaExprConverter`, `DAOContextPoolFactory`, `SqlBuilderFactory` etc. are now AOT-safe (`90d75f1`, `1205f4f`, `1eb9dc0`, `0058f05`, `3ca894c`, `a5cfa31`)

- Added the `LiteOrm.DependencyInjection` package (renamed from the host-integration project); DI capabilities split out of the base library (`b45aeeb`, `0322465`, `b0b4177`)

### Improvements

- Moved `PreparedSql` to `LiteOrm.Common`; parameter type changed from `KeyValuePair` to custom `Param` (`f50c72e`)

- Lowered target dependency package versions to reduce conflicts (`ad695e6`)

- Host integration / Remote use a singleton `ProxyGenerator` for better performance (`8f8753d`)

- `AttributeTableInfoProvider` no longer depends on `SqlBuilderFactory`, `DataSourceProvider` (`b50b49a`)

- Optimized table creation locking to avoid deadlocks (`148f2ac`)

- DAO and Service now carry AOT-related attribute annotations (`36641fa`, `0599305`, `1737234`, `e68ded4`)

- `ColumnDefinition.DbType` is now nullable; DbType is inferred automatically at runtime (`09bd95d`)

***

## v8.0.20 (2026-07-28)

### New Features

- Added `RawSql` marker type to `ExprString` (`6f401b6`)

- Added CTE recursive keyword support (`81fade6`)

- Added table-level `SyncTable` config (`038e93b`)

- Added `ShortId` utility (digits + lowercase letters) (`18d70be`)

- Added `Id` property and consecutive-failure invalidation to `DAOContext` (`18d70be`, `4831a82`)

- Added Remote/Server authentication with `ClientId/Secret` mode and multi-session identity isolation (`285de8b`, `37e0d2b`, `47eb3f1`, `b2e354b`)

- Added `RequestID` to `RemoteInvoke` for request tracing (`e092218`)

### Improvements

- `DatabaseSync` appends UPDATE to fill defaults for non-nullable value-type columns (`8fd9662`)

- `SessionManager` lifecycle refactored; `Current` now resolves from current scope (`0698464`, `ce2435b`)

- `LiteOrmCoreInitializer` injects `IComponentContext` instead of `SessionManager`, eliminating captive dependency

- `HttpRemoteServiceTransport` disabled `HttpClient.UseCookies`; credentials now managed by `ICredentialsResolver` (`b456ab2`, `d322c04`, `37e0d2b`)

### Fixed

- Fixed `ParamCountLimit` configuration not taking effect; default adjusted to 1000 (`e4fa04b`)

***

## v8.0.19 (2026-07-06)

### New Features

- Removed `ExceptionHook` mechanism, added `ExceptionHandling` global event for exception handling (`f552b91`)

- Added `OnTableSyncing` hook to control table synchronization by `Type` (`5f17866`)

- Auto-increment column DDL supports start value and increment (`a0a7d93`)

- Added `Expression<Func<T, T>>` form of Update method (`6060360`)

***

## v8.0.18 (2026-06-30)

### New Features

- Added domestic database SqlBuilder support (`cd73fb7`)

- Added `JsonRemoteServiceTransport` transport implementation (`d8cddca`)

- Remote/Server unified support for `AutoRegisterEntityServices`, default `true` (`edc3ffb`)

### Improvements

- Expr `Delete`/`Update` renamed to `DeleteAll`/`UpdateAll` to avoid naming conflicts (`f71d27b`)

### Fixed

- Fixed Server-side method matching failure (`60b8e20`)

- Fixed Remote.Server generic service name matching bug (`2ea5e2c`)

***

## v8.0.17 (2026-06-18)

### New Features

- Added Remote module supporting remote proxy pattern (`e01a660`)

- Added `CycleDetector` to detect Expr circular references (`02df339`)

- Added ternary operator (`a ? b : c`) parsing to `CASE` statement (`eb0def4`)

### Refactored

- Refactored `ExprVisitor` and `ExprValidator` to support multiple traversal and validation modes (`0c0499c`)

### Fixed

- Fixed bug where Join conditions without priority failed to add parentheses (`ebc87e6`)

- Fixed default SqlBuilder matching to correctly identify PostgreSql and SqlServer (`e664272`)

***

## v8.0.16 (2026-05-27)

### New Features

- Added `Expr.Reduce` extension (`c206a6d`)

- Added `PropertyOrder` attribute sorting (`7f7dd7e`)

### Refactored

- `FromExpr` and `TableJoinExpr` refactored to support subqueries as source (`8ec2c1d`)

### Fixed

- Fixed Timestamp column not taking effect (`378759d`)

***

## v8.0.15 (2026-05-10)

### New Features

- Added CTE expression support (`cc4f8c2`)

***

## v8.0.14 (2026-04-28)

### New Features

- Added `StringExprConverter` with `Parse`/`ParsePagedQuery` methods by entity type (`b4d422f`)

### Fixed

- Fixed Insert method error with non-parameter return for auto-increment columns (`073b4f7`)

***

## v8.0.13 (2026-04-10)

### New Features

- Added property constant filter mechanism (`ad1148c`)

- `TableJoin` supports specifying foreign table primary key (`7cf1afc`)

- `ForeignType` can declare multiple (`35f4e47`)

### Refactored

- `LogicSet` split into `AndExpr` and `OrExpr` (`6dd1063`)

***

## v8.0.12 (2026-04-02)

### New Features

- Added `ExprValidator` validation mechanism (`2c9245e`)

- Added `TableExpr` and `TableJoinExpr` with serialization (`1ee64b3`, `5b2a116`)

- Added window function support (`b7245d1`)

- Added `ExistsRelated` method for auto-association (`6aa5ff2`)

- Added SqlGen ExprString parsing and `ExprInterpolatedStringHandler` (`6eac5d5`, `bf0f85d`)

- Added `DDLGenerator` for table DDL generation (`fc91353`)

- Added pre-generated entity `DataReaderConverter` (`8ac1ca6`)

- Added Lambda sharding (`b94ca29`)

- Added `ForeignExists` method (`2a5960b`)

- Added custom method handler and SQL builder (`31be232`)

- Added `IdentityIncreasement` configuration (`894cc61`)

- Added column default value support (`07b30b5`)

### Improvements

- Data reading optimized with dynamic compilation (`207fbe2`)

- Optimized session management; `SessionManager` lifecycle fully maintained by container Scope (`c3b52fc`)

### Fixed

- Fixed Sqlite `Now`/`Today` timezone issue (`8e6e0ed`)

- Fixed subquery SQL generation bug (`b25e120`)

***

## v8.0.10 / v8.0.11 (2026-03-11)

### New Features

- Custom `SqlBuilder` registration and configuration support (`60041c8`)

***

## v8.0.8 / v8.0.9 (2026-03-06)

### New Features

- Completed `ExprSqlConverter` ToSql implementation (`a41196e`)

- Implemented ExprString for `ObjectViewDAO` (`fd0f746`)

- Completed Expr API validation and tests (`5c5ba35`)

***

## v8.0.0 \~ v8.0.7 (2026-02-11)

### New Features

- Initial version; completed Expr API validation and tests (`5c5ba35`, `2948732`)

