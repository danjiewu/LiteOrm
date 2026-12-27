# Glossary

## `Expr`

LiteOrm's structured expression model for SQL-shaped queries, updates, functions, and segments.

## `QuerySource<T>`

A composable query source implementing `IQueryable<T>` / `IOrderedQueryable<T>`, created by `Expr.From<T>()`; an instance resolved from the container is bound to `IQuerySourceExecutor<T>` and can run async queries such as `ToListAsync` / `CountAsync` directly. After `Where` / `Select`, use `AsSource()` to narrow back to `QuerySource<T>`. Located in the `LiteOrm.Common` namespace.

## `LogicExpr`

The condition-oriented part of the expression system, used for comparisons, boolean composition, `IN`, `EXISTS`, and similar predicates.

## `UpdateExpr`

An expression structure for conditional updates, commonly built with `Expr.Update<T>()`.

## `ExprString`

An interpolated-string way to build small SQL fragments. Use it for localized custom SQL, not as a replacement for normal query composition.

## `RawSql`

An `ExprString` helper marker type (an independent `readonly struct`, not inheriting from `Expr`) used exclusively to splice **dynamic values unsuitable for parameterization** verbatim into interpolated strings. Typical scenarios: `LIMIT`/`OFFSET` integer values, `ASC`/`DESC` sort direction, dynamic column names. Its content **bypasses parameterization** — when inlining dynamic values, the caller must validate first: numeric values via range validation (e.g. non-negative integers), string/token values via whitelist; never splice unvalidated user input. Purely static SQL text can be written directly in the `ExprString` literal — no `RawSql` needed. It is not scanned by `ExprValidator` and does not support Expr JSON round-trip. For reusable fragments that need runtime parameterization, use `GenericSqlExpr` instead.

## `ObjectDAO<T>`

The write-oriented DAO for entity operations such as insert, update, delete, and batching.

## `ObjectViewDAO<T>`

The query-oriented DAO for typed search, projection, associations, and result shaping.

## `EntityService<T>` / `EntityService<T, TView>`

The service-layer entry point that typically hosts business workflows, transactions, and combinations of multiple DAO calls.

## `ForeignType`

Property-level relationship metadata that usually represents a single-column foreign-key path.

## `TableJoin`

Type-level relationship metadata for explicit or reusable joins, especially useful for composite keys or stable aliases.

## `ForeignColumn`

A projected field on a view model that reads a specific property from a related table.

## `AutoExpand`

A relationship-path extension mechanism that makes deeper related paths available for later resolution. It does not force joins by itself.

## `IArged` / `TableArgs`

The sharding mechanism used to fill placeholders in table names at runtime.

## `SqlBuilder`

The dialect builder that converts LiteOrm expressions into executable SQL for a specific database flavor.

## `ConstFilter` / `Column.Constant`

The `Constant` property of `ColumnAttribute`, used to declare fixed filter conditions. Resolved at metadata stage into `TableDefinition.ConstFilter`, and automatically injected during SQL generation into main-table `WHERE`, the `JOIN ... ON` of association queries, and the DAO key-based statements (`GetObject`, `ExistsKey`, `Update`, `DeleteByKeys`, batch update and delete). A joined table's condition only reaches association statements produced by expression queries; the model's own `From` fragment used by `GetObject` / `ExistsKey` does not carry it. Suited for model-level invariant rules such as enabled-state, fixed partitions, or fixed tenant types; not suited for runtime context like the current user or tenant. See [Permission Filtering](../advanced-topics/permission-filtering.en.md).

## `CommonTableExpr`

A common table expression (CTE) node, usually created by `QueryExpr.With(name)`. While rendering it hands itself to `SqlBuildContext.AddCommonTableExpr` for collection, and after the main query is rendered LiteOrm emits the `WITH` / `WITH RECURSIVE` clause; equal definitions under the same alias are deduplicated, while differing definitions throw. Located in the `LiteOrm.Common` namespace.

## `GenericSqlExpr`

A delegate-based dynamic SQL expression (`sealed class GenericSqlExpr : LogicExpr`) that lets you inject custom SQL generation logic without building a full Expr tree. Register a callback delegate via `GenericSqlExpr.Register` and reference it with `Expr.Sql(key, arg)`. It implements an implicit conversion to `ValueTypeExpr`, so once wrapped as a value expression it can be used directly in value positions such as SELECT columns, function arguments, and computed columns; when it takes part in operators or extension method chains, call `AsValue()` explicitly. Located in the `LiteOrm.Common` namespace.

## `ExprVisitor`

The expression visitor (`static class`) providing multi-mode traversal of `Expr` trees (delegates, `IExprNodeVisitor`, `ExprValidator`). Its static extension method `Validate(this ExprValidator, Expr)` drives whole-tree validation. Located in the `LiteOrm.Common` namespace.

## `ExprValidator`

The expression validator base class (`abstract class`); the `Validate(Expr node)` instance method validates a single node only. Whole-tree validation is driven by `ExprVisitor.Validate(validator, expr)`, which records the failed node to `FailedExpr` automatically. Located in the `LiteOrm.Common` namespace.

## `FunctionExprValidator`

A function-expression validator (`class FunctionExprValidator : ExprValidator`) that controls function-expression usage via the `FunctionPolicy` enum (`AllowAll` / `AllowRegisted` / `Disallow`). Located in the `LiteOrm` namespace.

## `IBulkProvider`

The bulk-write provider interface for database-native bulk imports (e.g. `MySqlBulkCopy`, `SqlBulkCopy`). Assign an implementation to the `BulkProvider` property of the matching `SqlBuilder` to enable it; when unset, batch inserts fall back to regular SQL. Located in the `LiteOrm` namespace.

## `CycleDetector`

An Expr cycle-reference detector (`static class`) exposing `HasCycle` / `FindCycle` / `Detect` methods. It detects circular references in Expr trees using reference equality (`ReferenceEquals`), preventing stack overflows during traversal and conversion. Located in the `LiteOrm.Common` namespace.

## `UserContext`

The default `IUserContext` implementation in the `LiteOrm.Service` namespace. It carries a single readable/writable `IPrincipal? UserPrincipal` and is intended for tests, manual construction, or simple scenarios; the framework does not register it automatically. User identity flows through `SessionManager` (read-only `UserContext`, passed to the constructor) into `SqlBuildContext.UserContext` and `SqlGen.UserContext`, where `GenericSqlExpr` callbacks and custom function handlers can read it during SQL generation; it stays `null` when nothing is registered. Located in the `LiteOrm.Common` assembly.

## `SqlBuildContext`

The SQL build context, carrying table aliases, scopes, table-name arguments, the CTEs collected during rendering (`CommonTableExprs`), and the current user context (`UserContext`, supplied by `SessionManager.UserContext` or `SqlGen.UserContext`, `null` by default) for use by `ISqlBuilder` and the Expr-to-SQL pipeline. DAOs can customize the context by overriding `CreateSqlBuildContext` (e.g. to inject sharding arguments); a root-level call `ToSql(context, true)` (or `ToPreparedSql`) calls `Init()` automatically to reset the scope, alias sequence and collected CTEs (`UserContext`, `OutputParams` and other caller configuration stay unchanged). Located in the `LiteOrm.Common` namespace.
