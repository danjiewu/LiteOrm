# Security

LiteOrm incorporates multiple layers of SQL injection prevention at the architectural level. This document comprehensively covers the framework's security strategy, the principles behind each component, potential risk points, and best practices.

## 1. Defense Overview

LiteOrm's SQL injection prevention uses a **multi-layered defense-in-depth** strategy:

| Layer | Mechanism | Description |
|-------|-----------|-------------|
| Parameterized SQL | `context.OutputParams` + placeholders | User-controlled values travel as parameters; constant strings are inlined as escaped literals |
| LIKE escaping + parameterization | Wildcard escaping + conditional `ESCAPE` clause | Dual protection against LIKE injection |
| ExprString auto-parameterization | Non-Expr values auto-converted to named params | User values in interpolated strings are automatically parameterized |
| Expression type whitelist | `ExprTypeValidator` | Controls allowed expression types |
| Function policy control | `FunctionExprValidator` | Controls the range of executable SQL functions |
| Custom SQL pre-registration | `GenericSqlExpr` | Forbids dynamic creation of unregistered SQL fragments |

---

## 2. Parameterized SQL — Core Defense Line

### 2.1 Parameter Passing Mechanism

SQL values in LiteOrm travel through the `SqlBuildContext.OutputParams` collection by default:

```csharp
public static string ToSql(this Expr expr, SqlBuildContext context, bool isRoot = false)
```

The generated SQL uses parameter placeholders (e.g., `@0`, `@1`), and values are passed independently through `context.OutputParams`. Constant strings and primitive numerics are the exception: they are written into the SQL as literals, with escaping handled by `SqlBuilder.TryAppendSqlLiteral` (see 2.2).

**Example**:

```csharp
string name = request.Query["name"];
var users = await userService.SearchAsync(u => u.UserName == name);
// Generated SQL: SELECT * FROM Users WHERE UserName = @0
// Parameters: @0 = the value of name
```

### 2.2 Tiered Value Handling

| Value Type | Handling | Security Analysis |
|-----------|----------|-------------------|
| `null` | Output `NULL` literal | Safe, not injectable |
| `bool` | Output `1` / `0` | Safe |
| Primitive numerics (int/long/float etc.) | Inline `.ToString()` | Safe, numeric types cannot contain SQL special chars |
| Constant strings (`IsConst = true`) | Inlined as `'...'` where possible, with single quotes doubled; falls back to a parameter when the value contains a backslash or control character | Safe once escaped |
| String variables (`IsConst = false`) | Parameterized | Safe |
| Collections (IN clause) | Each element individually parameterized | Safe |
| `DateTime` and other types | Parameterized | Safe |

```csharp
// Numeric constants are inlined
var users1 = await userService.SearchAsync(u => u.Age >= 18);
// SQL: SELECT * FROM Users WHERE Age >= 18

// String literals are constants too, escaped and inlined
var users2 = await userService.SearchAsync(u => u.UserName == "O'Brien");
// SQL: SELECT * FROM Users WHERE UserName = 'O''Brien'

// A variable is not a constant, so it is parameterized
string userName = "O'Brien";
var users3 = await userService.SearchAsync(u => u.UserName == userName);
// SQL: SELECT * FROM Users WHERE UserName = @0
// Parameters: @0 = "O'Brien"
```

Literals written in the Lambda and values from `Expr.Const(...)` are constants; captured variables and plain interpolation items in `ExprString` are not. A dialect that overrides `TryAppendSqlLiteral` must handle single-quote escaping itself, otherwise the inlining path becomes an injection point.

### 2.3 Dual Protection for LIKE Queries

LIKE queries use both **parameterization** and **wildcard escaping**. The `ESCAPE` clause is added only when the input actually contains wildcard characters that must be escaped:

```csharp
var users1 = await userService.SearchAsync(u => u.UserName.Contains("john"));
// SQL: SELECT * FROM Users WHERE UserName LIKE @0
// Parameters: @0 = "%john%"

var users = await userService.SearchAsync(u => u.UserName.Contains("100%"));
// SQL: SELECT * FROM Users WHERE UserName LIKE @0 ESCAPE '/'
// Parameters: @0 = "%100/%%"  (% is escaped as /%)
```

Escaping rules: wildcards `_`, `%`, `[`, `]` are escaped with the `/` prefix (declared via `ESCAPE '/'`):

```
User input: "100%_test"
Escaped param value: "100/%/_test"  → LIKE @0 ESCAPE '/'
```

### 2.4 NULL Safety

`Column = NULL` is automatically converted to `IS NULL`, avoiding the semantic error of `= NULL` in standard SQL:

```csharp
var results = await viewService.SearchAsync(u => u.UserName == null);
// SQL: SELECT * FROM Users WHERE UserName IS NULL
```

### 2.5 Database-Specific Parameter Placeholders

| Database | Placeholder Format | Example |
|----------|-------------------|---------|
| SQL Server / MySQL / PostgreSQL / SQLite | `@n` | `@0`, `@1` |
| Oracle | `:n` | `:0`, `:1` |

Placeholder generation is abstracted by the `ISqlBuilder` interface, with each database dialect implementing `ToSqlParam(name)` and `ToParamName(name)`.

---

## 3. ExprString — Safe Interpolated String Parsing

### 3.1 Design Principle

`ExprString` is a `ref struct` marked with `[InterpolatedStringHandler]`, leveraging C# compiler support to parse interpolated strings at compile time and automatically distinguish between Expr and plain values:

```csharp
using static LiteOrm.Common.Expr;
dao.Search($"WHERE {Prop("Age")} > {minAge}");
// Prop("Age")  → goes through ToSql(), fully parameterized
// minAge (int)      → auto-generated parameter placeholder @0, value added to context.OutputParams
```

### 3.2 Processing Paths

```
Interpolated string $"..."
    │
    ├─ Format item is an Expr object → expr.ToSql() → full expression tree processing
    │
    ├─ Format item is a RawSql      → appended verbatim (bypasses parameterization; only for dynamic values unsuitable for params like LIMIT row counts, caller must validate)
    │
    ├─ Format item is a plain value  → auto-generate @N placeholder + add to param list
    │
    └─ Literal string                → appended directly (developer-hardcoded SQL keywords/structure)
```

> `RawSql` is an `ExprString` helper marker type (an independent `readonly struct`, not inheriting from `Expr`) used exclusively to splice **dynamic values unsuitable for parameterization** (e.g. integer values for `LIMIT`/`OFFSET`, page sizes). It **bypasses parameterization**; when inlining dynamic values, the caller must strictly validate them first (e.g. non-negative integers) and never splice unvalidated user input. Purely static SQL text can be written directly in the `ExprString` literal — no `RawSql` needed. See [ExprString Guide - Section 8 Inserting raw SQL](../core-usage/exprstring-guide.en.md#8-inserting-raw-sql-rawsql).

**Code example**:

```csharp
using static LiteOrm.Common.Expr;
string keyword = "John";
int minAge = 18;

// ExprString auto-handles:
// - "WHERE " is a literal, appended directly
// - {Prop("UserName")} is an Expr, goes through ToSql parameterization
// - " LIKE " is a literal
// - {'%' + keyword + '%'} is a plain value, auto-parameterized
// - " AND " is a literal
// - {Prop("Age")} is an Expr, goes through ToSql parameterization
// - " >= " is a literal
// - {minAge} is a plain value, auto-parameterized
dao.Search($"WHERE {Prop("UserName")} LIKE {'%' + keyword + '%'} AND {Prop("Age")} >= {minAge}");
```

### 3.3 Key Points

- **Literal strings** (`AppendLiteral`) are developer-hardcoded SQL keywords and structure, **must not be controllable by users**
- **Plain values in format items** (non-Expr, non-RawSql) are **automatically parameterized**, no manual handling needed
- **`RawSql`** bypasses the parameterization mechanism, used exclusively for dynamic values unsuitable for params (e.g. `LIMIT` row counts, `ASC`/`DESC` sort direction, dynamic column names); **the caller must validate** dynamic values before inlining — numeric values via range validation (e.g. non-negative integers), string/token values via whitelist; purely static text can just be written in the literal. It is not scanned by `ExprValidator` and does not support Expr JSON round-trip

---

## 4. ExprValidator — Expression Validator

### 4.1 Architecture

LiteOrm uses the **Visitor pattern** + **Strategy pattern** for expression validation:

```
ExprValidator (abstract base)
├── ExprTypeValidator      ── expression type whitelist
├── FunctionExprValidator  ── function policy
└── ExprValidatorGroup     ── composite validators
```

### 4.2 Type Whitelist Validation (ExprTypeValidator)

Controls allowed expression types via an `ExprType` whitelist:

```csharp
// Minimum: allows basic query conditions (12 types)
// Value, Property, Unary, ValueSet, LogicBinary, And, Or, Not,
// Where, OrderBy, OrderByItem, Section
// Forbidden: SelectItem, From, Table, Function, Update, Delete

// QueryOnly: allows full SELECT queries (21 types, including CommonTable/CTE)
// Includes all Minimum types + SelectItem, From, GroupBy, TableJoin, CommonTable
// Explicitly forbidden: Update, Delete
```

```csharp
var validator = ExprValidator.CreateQueryOnly();

if (ExprVisitor.Validate(validator, expr))
{
    var results = await userService.SearchAsync(expr);
}
else
{
    // validator.FailedExpr contains the rejected node
    throw new UnauthorizedAccessException("Query contains disallowed expressions");
}
```

### 4.3 Function Policy Validation (FunctionExprValidator)

Controls the execution scope of `FunctionExpr`:

| Policy | Value | Description | Use Case |
|--------|-------|-------------|----------|
| `AllowAll` | 0 | Allow all functions | Local dev / internal tools |
| `AllowRegisted` | 1 | Only allow registered functions | **Recommended for production** |
| `Disallow` | 2 | Forbid all functions | Fully restricted environments |

```csharp
// Production recommendation: only allow registered functions
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),
    FunctionExprValidator.AllowRegisted
);

// Validate before Search
if (!ExprVisitor.Validate(validator, expr))
{
    throw new UnauthorizedAccessException(
        $"Blacklisted expression found: {validator.FailedExpr}"
    );
}
```

`AllowRegisted` checks whether the function has been registered in `SqlBuilder`:

```csharp
using static LiteOrm.Common.Expr;
case FunctionPolicy.AllowRegisted:
    return SqlBuilder.Instance.TryGetFunctionSqlHandler<SqlBuilder>(
        funcExpr.FunctionName, out _);
```

### 4.4 Composite Validators

```csharp
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),      // only allow query types
    FunctionExprValidator.AllowRegisted   // only allow registered functions
);

if (!ExprVisitor.Validate(validator, expr))
{
    // validator.FailedExpr     — node that failed
    // validator.FailedValidator  — validator that failed
}
```

Validator groups use **short-circuit evaluation**: execution stops at the first failed validator, and the failing validator is recorded.

---

## 5. GenericSqlExpr — Custom SQL Fragments

### 5.1 Design Purpose

`GenericSqlExpr` provides a safe mechanism for embedding custom SQL fragments, controlling SQL generation through **pre-registration + callback delegate**:

```csharp
public delegate string? SqlGenerateHandler(
    SqlBuildContext context, Expr? arg);

public sealed class GenericSqlExpr : LogicExpr
{
    public string? Key { get; set; }   // unique key for registry lookup
    public Expr? Arg { get; set; }     // argument expression passed to callback
}
```

`Arg` is an `Expr`: pass plain values via `Expr.Value(...)` (`Expr.Sql(key, value)` / `GenericSqlExpr.Get(key, value)` wraps them into a `ValueExpr` automatically); inside the callback render it with `arg.ToSql(context)` and let the rendering pipeline decide between parameterizing and escaping (nested calls keep `isRoot` at its default `false` and do not reset the context; a root call must pass `true` explicitly or use `ToPreparedSql`).

`GenericSqlExpr` also implements an implicit conversion to `ValueTypeExpr`, so the dynamic fragment can be used directly in value positions such as SELECT columns, function arguments, and computed columns; when it takes part in operators or extension method chains, call `AsValue()` explicitly.

### 5.2 Registration Mechanism

```csharp
using static LiteOrm.Common.Expr;
// Register a custom SQL generator
GenericSqlExpr.Register("CustomCheck", (context, arg) =>
{
    // Parameterize: Arg is an Expr; ValueExpr writes into context.OutputParams when rendered
    if (arg is null) return "dbo.CustomCheck(NULL)";
    return $"dbo.CustomCheck({arg.ToSql(context)})";
});

// Use in queries
var expr = Prop("IsActive") == true
    & new GenericSqlExpr("CustomCheck") { Arg = Expr.Value("someValue") };
var users = await userService.SearchAsync(expr);
```

### 5.3 Security Features

1. **Must be pre-registered**: Maintains a global registry via `ConcurrentDictionary`; unregistered keys throw exceptions
2. **Supports parameterization**: `Arg` is rendered as an expression (`arg.ToSql(context)`); a non-constant `ValueExpr` writes into `context.OutputParams`, while a constant string is escaped and inlined as a literal
3. **Parameter passing**: Business parameters are passed to `Arg` as an `Expr` (e.g. `Expr.Value(...)`) and parameterized during rendering
4. **Identity source**: callbacks can read the current user from `context.UserContext` (supplied by the scoped `IUserContext` through `SessionManager.UserContext`; `null` when nothing is registered). Do not treat `null` as "unrestricted" silently — fail closed for security filters, and parameterize user values through `context.OutputParams` instead of concatenating them into SQL text

If you want to use it for business scenarios such as "current-user scope filtering" or "multi-tenant filtering", read this together with [Permission Filtering](../advanced-topics/permission-filtering.en.md), which focuses on **when to use runtime Expr / GenericSqlExpr versus `ConstFilter` or table routing**.

---

## 6. Expr Risk Points and Precautions

### 6.1 ExprString Usage Limitations

`ExprString` is a `ref struct` marked with `[InterpolatedStringHandler]`. It is **only generated by the compiler when calling methods that accept `ExprString` type parameters** (e.g., `dao.Search(...)`, `SqlGen.ToSql(...)`, etc.). **Regular interpolated strings produce plain `string` values and do NOT auto-parameterize**:

```csharp
using static LiteOrm.Common.Expr;
string userInput = request.Query["name"];

// ❌ Wrong: regular interpolated strings produce plain string, not ExprString, no auto-parameterization
var badSql1 = $"SELECT * FROM Users WHERE Name = '{userInput}'";  // Dangerous: value inlined as literal
var badSql2 = $"SELECT * FROM Users WHERE Name = {userInput}";    // Wrong: still just a plain string, not parameterized

// ✅ Correct: use ExprString in DAO methods (method accepts ExprString type parameter)
var result = await dao.Search($"WHERE {Prop("Name")} == {userInput}").ToListAsync();
// Generated SQL: WHERE Name = @0
// Parameters: @0 = value of userInput

// ✅ Correct: use Expr expressions to build queries
var expr = Prop("Name") == userInput;
var users = await userService.SearchAsync(expr);
```

Within `ExprString`, **literal strings** (`AppendLiteral`) are developer-hardcoded SQL keywords and structure, **must not be controllable by users**; plain values in format items (non-Expr) are automatically parameterized.

### 6.2 GenericSqlExpr Freedom

The `SqlGenerateHandler` delegate can return any string, and that string is concatenated into the SQL verbatim. `Arg` is an `Expr`, and `ValueExpr.ToString()` only turns the value into text, without quotes or escaping. Concatenating it directly into SQL introduces an injection point:

```csharp
using static LiteOrm.Common.Expr;
// ❌ Dangerous: expression text concatenated straight into SQL
GenericSqlExpr.Register("UnsafeLookup", (ctx, arg) =>
{
    return $"SELECT * FROM Users WHERE Code = '{arg?.ToString()}'";
});

// ✅ Safe: hand it to the rendering pipeline, so the value is either parameterized or escaped and inlined
GenericSqlExpr.Register("SafeLookup", (ctx, arg) =>
{
    string value = arg is null ? "NULL" : arg.ToSql(ctx);
    return $"SELECT * FROM Users WHERE Code = {value}";
});
```

`ToSql` does not imply parameterization. A `ValueExpr` with `IsConst = false` produces `@n`; a constant string goes through `SqlBuilder.TryAppendSqlLiteral`, which doubles single quotes and inlines it, falling back to a parameter only when the value contains a backslash or control character. To force a value onto the parameter path, wrap it as `new ValueExpr(value)` without `IsConst` and render that.

### 6.3 Expr.Prop Property Name Source

`Expr.Prop` already validates property names and table aliases internally (rejecting special characters like `@`, `-`, spaces, etc.). Passing an invalid name will throw an `ArgumentException`, so additional validation is generally unnecessary:

```csharp
using static LiteOrm.Common.Expr;
// ✅ Safe: Prop internally validates names
var propName = request.Query["field"];  // user-controllable
// new PropertyExpr("Name@123")  → throws ArgumentException
// new PropertyExpr("Name-Column") → throws ArgumentException
var expr = Prop(propName) == "value";
```

If you need to restrict the allowed field range (e.g., only allow querying specific columns), use a whitelist for **business-level restrictions**:

```csharp
using static LiteOrm.Common.Expr;
// ✅ Recommended: use a whitelist when field range restrictions are needed
var allowedFields = new HashSet<string> { "UserName", "Age", "Email" };
if (!allowedFields.Contains(propName))
    throw new ArgumentException("Invalid field");
var expr = Prop(propName) == "value";
```

### 6.4 Risk of Frontend-Submitted Expr JSON

When allowing frontends to construct Expr via JSON (see [Frontend Native Expr](../extensibility/frontend-native-expr.en.md)), always use validators. The `Expr` base class is already annotated with the `[JsonConverter(typeof(ExprJsonConverterFactory))]` attribute, which auto-registers the serialization converter — just use `JsonSerializer.Deserialize<Expr>(json)` directly, no manual converter registration needed:

```csharp
var expr = JsonSerializer.Deserialize<Expr>(json);
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),
    FunctionExprValidator.AllowRegisted
);

if (!ExprVisitor.Validate(validator, expr))
{
    throw new UnauthorizedAccessException("Query rejected by security validator");
}
```

It is also recommended to additionally restrict access to specific tables and columns. LiteOrm does not ship a built-in property-name whitelist validator; `PropertyNameValidator` must be implemented by yourself (inherit from `ExprValidator`, override `Validate` to check `PropertyExpr.PropertyName`):

```csharp
// PropertyNameValidator must be implemented by yourself; LiteOrm has no built-in property-name whitelist validator
public class PropertyNameValidator : ExprValidator
{
    private readonly HashSet<string> _allowed;
    public PropertyNameValidator(IEnumerable<string> allowedProperties)
        => _allowed = new HashSet<string>(allowedProperties, StringComparer.OrdinalIgnoreCase);
    public override bool Validate(Expr node)
        => node is not PropertyExpr prop || _allowed.Contains(prop.PropertyName);
}

var propValidator = new PropertyNameValidator(new[] { "UserName", "Age", "CreateTime" });
if (!ExprVisitor.Validate(propValidator, expr))
{
    throw new UnauthorizedAccessException("Field access denied");
}
```

### 6.5 Coordination with Permission Filtering

Security filtering should be used in conjunction with [Permission Filtering](../advanced-topics/permission-filtering.en.md):

```csharp
// Before entering Search, append user scope conditions
LogicExpr permissionFilter = GetCurrentUserPermissionExpr();
LogicExpr finalExpr = expr & permissionFilter;

// Then pass through security validator
if (!ExprVisitor.Validate(securityValidator, finalExpr))
    throw new UnauthorizedAccessException();

var results = await userService.SearchAsync(finalExpr);
```

### 6.6 Expr Flexibility and Precautions

While the Expr expression system can eliminate SQL injection at the architectural level, it is very powerful and flexible — use with care:

- **Powerful expression capabilities**: Expr supports subqueries, function calls, cross-table joins, and other complex operations. Improper use may lead to performance issues or unexpected behavior
- **Validators are not enabled by default**: `ExprValidator` is optional. Without configuring validators, Expr can generate arbitrary SQL structures (including UPDATE, DELETE, etc.)
- **Always configure validators in production**: Use `ExprValidator.CreateQueryOnly()` + `FunctionExprValidator.AllowRegisted` to limit expression capabilities
- **Always validate frontend-submitted Expr**: If allowing frontends to construct Expr JSON, always use `ExprValidator` for dual validation; if you need to restrict field access, implement your own property-name whitelist validator (`PropertyNameValidator` must be implemented by yourself; LiteOrm has no built-in one)
- **Avoid excessive dynamism**: Try to avoid dynamically constructing overly complex expression trees based on user input; keep business logic predictable

---

## 7. Security Checklist

When using LiteOrm in production, confirm each item:

| Check Item | Description |
|------------|-------------|
| ✅ Enable `AllowRegisted` function policy | Prevent execution of unregistered SQL functions |
| ✅ Use validators before frontend Expr queries | Restrict expression types and field access |
| ✅ Use `context.OutputParams` in custom SQL | Parameterize within GenericSqlExpr callbacks |
| ✅ Expr.Prop has built-in name validation | Invalid names throw exceptions; use whitelist only for field range restrictions |
| ✅ Use ExprString through DAO methods | Regular interpolated strings do not produce ExprString; use `dao.Search(...)` etc. |
| ✅ Validate RawSql dynamic values first | `RawSql` is exclusively for dynamic values unsuitable for params (e.g. `LIMIT` counts, `ASC`/`DESC`, dynamic column names); validate numeric values via range (e.g. non-negative integers), string/token values via whitelist; never splice unvalidated input; write purely static text directly in the literal; frontend Expr JSON cannot carry RawSql |
| ✅ Coordinate with permission filtering | Layer user scope filtering on top of validators |
| ✅ Don't accept raw wildcards in LIKE | Consider escaping/forbidding wildcards in frontend LIKE values |
| ✅ Be aware of Expr flexibility | Expr is powerful; always configure validators in production to limit capabilities |

---

## 8. Related Links

- [Back to docs hub](../README.en.md)
- [Function Validator](../extensibility/function-validator.en.md)
- [Permission Filtering](../advanced-topics/permission-filtering.en.md)
- [Frontend Native Expr](../extensibility/frontend-native-expr.en.md)
- [Expression Extension](../extensibility/expression-extension.en.md)
