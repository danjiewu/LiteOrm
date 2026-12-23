# Expr Guide

`Expr` is LiteOrm's core object-expression model, and this article mainly explains how to construct, compose, reuse, and understand its semantics.
For the choice between Lambda, `Expr`, or `ExprString`, start with the [Query Overview](./query-overview.en.md). For Lambda usage, see the [Lambda Guide](./lambda-guide.en.md); for handwritten SQL in the DAO, see the [ExprString Guide](./exprstring-guide.en.md).

> For everyday fixed conditions, prefer Lambda / `QuerySource<T>`; the `Expr` examples in this article target dynamic composition, cross-layer reuse, and scenarios that need Expr-only capabilities.

## 1. Creating basic expressions

### 1.1 Properties, values, and constants

```csharp
using static LiteOrm.Common.Expr;

var age = Prop("Age");
var userName = Prop("U", "UserName");

var paramValue = Value(18);         // parameterized
var constValue = Const("Enabled");  // inlined
```

- `Prop(name)`: create a property expression
- `Prop(alias, name)`: create a property expression with a table alias
- `Value(obj)`: parameterized runtime value
- `Const(obj)`: inline SQL constant

### 1.2 Comparison, strings, and sets

```csharp
using static LiteOrm.Common.Expr;

var expr1 = Prop("Age") >= 18;
var expr2 = Prop("DeptId").In(1, 2, 3);
var expr3 = Prop("Age").Between(18, 30);
var expr4 = Prop("UserName").Contains("admin");
var expr5 = Prop("UserName").Like("%root%");
```

All of these return `LogicExpr`, so they can keep composing.

### 1.3 Functions, aggregates, and dynamic SQL

```csharp
using static LiteOrm.Common.Expr;

var absAge = Func("ABS", Prop("Age"));
var countExpr = Aggregate("COUNT", Prop("Id"), isDistinct: true);
var currentUserFilter = Sql("CurrentUserFilter");
```

- `Func(name, args)`: regular SQL function
- `Aggregate(name, expr, isDistinct)`: aggregate wrapper
- `Sql(key, arg)`: registered dynamic SQL fragment for runtime-context filters

`Count`, `Sum`, `Average`, `Max`, and `Min` can be parsed from an IQueryable Lambda into aggregate SQL, or composed directly on `QuerySource<T>`:

```csharp
// Parse aggregate SQL directly from an IQueryable Lambda
var total = Expr.Query<Order, int>(q => q.Count());
var amountSum = Expr.Query<Order, decimal>(q => q.Sum(o => o.Amount));
var avgAmount = Expr.Query<Order, decimal>(q => q.Average(o => o.Amount));

// Or build the aggregate segment with a structural Select, no lambda needed
var countExpr = Expr.From(typeof(Order)).Select(Expr.Aggregate("COUNT", Expr.Const(1)));
var sumExpr = Expr.From(typeof(Order)).Select(Expr.Aggregate("SUM", Expr.Prop("Amount")));

// Scalar subquery; parentheses are added automatically when used in a comparison
var aboveAverage = Expr.From<Order>()
    .Where(o => o.Amount > Expr.From<Order>().Average(x => x.Amount))
    .GetQueryExpr();

// A query source with an executor can compute directly
var count = new QuerySource<Order>(dao).Where(o => o.Status == 1).Count();
```

Both `Expr.Query` and `Expr.From<T>()...GetQueryExpr()` are supported: the former fits shapes the lambda resolver must own, such as Join and root-level aggregates; the latter fits query composition across layers.

Without a selector, `Count()` renders `COUNT(1)`; with one, the whole selector expression becomes the aggregate argument, so arithmetic such as `x => x.Amount * x.Rate` works too. Both `Average` and `Avg` map to `AVG`. The resulting `QueryExpr` carries no column alias, so a scalar subquery does not emit a redundant `AS`.

### 1.4 Type conversion and conditional values

```csharp
using static LiteOrm.Common.Expr;
using System.Data;

var ageText = Prop("Age").Cast(DbType.String);
var levelExpr = If(Prop("Age") >= 18, Const("Adult"), Const("Minor"));
```

- `.Cast(DbValueType)`: converts a value expression to a target database type, rendered as SQL `CAST(...)`
- `Expr.If(condition, then, else = null)`: builds a simple conditional expression, equivalent to `CASE WHEN condition THEN then ELSE else END`. The `elseExpr` parameter is optional and defaults to `null`; when omitted, no `ELSE` branch is generated
- `Expr.Case(...)`: builds a multi-condition CASE expression with the following overloads:
  - `Case((LogicExpr, ValueTypeExpr)[] cases, ValueTypeExpr elseExpr)` - condition-result tuple array + ELSE
  - `Case(params (LogicExpr, ValueTypeExpr)[] cases)` - condition-result tuple array (no ELSE)
  - `Case(params Expr[] cases)` - alternating condition and result expressions; the last argument is ELSE when the count is odd
- In **Lambda** queries, the conditional operator `a ? b : c` is automatically parsed into `Expr.If(...)`, then rendered as `CASE WHEN ... THEN ... ELSE ... END`

Examples:

```csharp
using static LiteOrm.Common.Expr;

// Build CASE expression using tuple array (recommended)
var ageGroup = Case(
    new[] {
        (Prop("Age") < 18, (ValueTypeExpr)Const("Minor")),
        (Prop("Age") < 30, (ValueTypeExpr)Const("Young")),
        (Prop("Age") < 50, (ValueTypeExpr)Const("Adult"))
    },
    Const("Senior")  // ELSE clause
);

// Without ELSE clause
var ageGroupNoElse = Case(
    (Prop("Age") < 18, Const("Minor")),
    (Prop("Age") < 30, Const("Young"))
);

// Using alternating argument form
var levelExpr = Case(
    Prop("Score") >= 90, Const("A"),
    Prop("Score") >= 80, Const("B"),
    Prop("Score") >= 60, Const("C"),
    Const("D")  // ELSE clause (last argument is ELSE when count is odd)
);
```

## 2. Subqueries and relation filters

For the Lambda forms of `Exists` / `ExistsRelated`, see [Lambda Query Guide](./lambda-guide.en.md#5-exists-and-existsrelated). This section shows the equivalent `Expr` forms.

### 2.1 Explicit `Exists`

Expr style:

```csharp
using static LiteOrm.Common.Expr;

var expr = Exists<Department>(
    Prop("Id") == Prop("T0", "DeptId")
    & Prop("Name") == "R&D"
);
```

Use this when you want to **write the correlation condition explicitly**.

### 2.2 Auto-related `ExistsRelated`

Expr style:

```csharp
using static LiteOrm.Common.Expr;

var expr = ExistsRelated<DepartmentView>(
    Prop("Name") == "R&D"
);
```

`ExistsRelated` fills in the relation condition from metadata such as `ForeignType` and `TableJoin`.<br/>
For the detailed matching rules, see [Associations](./associations.en.md).

## 3. Building Expr dynamically

### 3.1 Accumulate conditions by parameters

```csharp
using static LiteOrm.Common.Expr;

LogicExpr condition = null;

if (minAge.HasValue)
    condition &= Prop("Age") >= minAge.Value;

if (deptId.HasValue)
    condition &= Prop("DeptId") == deptId.Value;

if (!string.IsNullOrWhiteSpace(keyword))
    condition &= Prop("UserName").Contains(keyword);
```

`&` and `|` are null-friendly, which makes them ideal for admin search filters.

> The old `AndIf`, `OrIf`, `WhereIf`, and `SetIf` helpers have been removed. Prefer normal `if` statements together with the null-friendly `&` / `|` composition rules, or conditionally append chained clauses.

### 3.2 Build from QueryString / Dictionary

```csharp
using static LiteOrm.Common.Expr;

public static LogicExpr BuildUserSearch(IReadOnlyDictionary<string, string?> query)
{
    LogicExpr condition = null;

    if (query.TryGetValue("minAge", out var minAgeText) && int.TryParse(minAgeText, out var minAge))
        condition &= Prop("Age") >= minAge;

    if (query.TryGetValue("keyword", out var keyword) && !string.IsNullOrWhiteSpace(keyword))
        condition &= Prop("UserName").Contains(keyword);

    return condition;
}
```

This works well for open query endpoints, gateway forwarding, and frontend query builders.

Additional note: in string-based entry points like these, property names and `orderby` field names are typically matched **case-insensitively** against the model.

### 3.3 Mix with Lambda

In a Lambda you can embed a dynamic `Expr` with `expr.To<bool>()`. For the full approach and trade-offs, see [Mixing Lambda and Expr](./lambda-expr-mixing.en.md).

## 4. Build chained queries with `Expr.From(type)`

```csharp
using static LiteOrm.Common.Expr;

var query = From(typeof(User))
    .Where(Prop("Age") > 18)
    .GroupBy(Prop("DeptId"))
    .Having(Prop("Id").Count() > 5)
    .Select(
        Prop("DeptId"),
        Prop("Id").Count().As("UserCount")
    )
    .OrderBy(Prop("UserCount").Desc())
    .Section(0, 20);
```

This is the most complete `Expr` style: start from `FROM`, then build `WHERE / GROUP BY / HAVING / SELECT / ORDER BY / paging`.

`From` has two overloads with different roles:

- `Expr.From(type, tableArgs)` takes a `Type` and returns `TableExpr`. It is the only factory that can be called directly.
- `Expr.From<T>(tableArgs)` returns `QuerySource<T>`, which implements `IQueryable<T>`. Inside a lambda the resolver takes it over; outside a lambda you can keep composing `Where` / `Select` and finish the chain with `GetQueryExpr()`. Without an executor it cannot fetch data and enumeration throws `InvalidOperationException`.
- `Expr.FromRelated<T>(tableArgs)` also returns `QuerySource<T>`; the difference is that inside a lambda it adds the automatic relation condition.

## 5. Expr type map

You can think of LiteOrm's `Expr` model as four layers:

| Layer | Representative types | Purpose |
|------|----------|------|
| Root | `Expr` | The common base type for all expression objects |
| Value expressions | `ValueTypeExpr` | Values that can appear in columns, functions, comparisons, and `SELECT` items |
| Logical expressions | `LogicExpr` | Boolean expressions that can appear in `WHERE`, `HAVING`, or `EXISTS` |
| SQL segments | `SqlSegment` | Chainable SQL nodes such as `FROM / SELECT / WHERE / ORDER BY` |

Getting an expression into SQL takes three stages: `Expr` → `SqlSegment` → `PreparedSql`. No reflection anywhere in that path, and string building uses pooled buffers.

Concretely, `Expr.Prop("Age") > 18` produces a SQL string with a placeholder plus one parameter whose value is 18. The 18 never appears as a literal in the SQL text. That is where injection gets cut off.

The exit point is `ExprSqlConverter`: `Expr.ToSql(SqlBuildContext, bool isRoot = false)` (`ExprSqlConverter.cs:126`) dispatches by expression type and adds parentheses where they are required; `Expr.ToPreparedSql(SqlBuildContext)` (`:279`) packages the SQL text and the parameter list into a `PreparedSql`.

`ValueStringBuilder` is the framework's own string builder: a `ref struct` that rents a buffer from `ArrayPool<char>` and returns it afterwards. `SqlValueStringBuilder` keeps a few of them, one per clause such as SELECT, FROM and WHERE. Most of the GC savings come from here.

### 5.1 ValueTypeExpr family

- `ValueExpr`: literal or parameter value
- `PropertyExpr`: column reference
- `FunctionExpr`: function call
- `ValueBinaryExpr`: value arithmetic such as `a + b`
- `UnaryExpr`: unary operations such as `-a` or `DISTINCT a`
- `ValueSet`: a value set such as `IN (...)`
- `SelectItemExpr`: `SELECT xxx AS Alias`
- `OrderByItemExpr`: `ORDER BY xxx ASC/DESC`

### 5.2 LogicExpr family

- `LogicBinaryExpr`: comparisons such as `Age >= 18`
- `AndExpr`: AND composition
- `OrExpr`: OR composition
- `NotExpr`: NOT composition
- `ForeignExpr`: the EXISTS expression used by `Exists` and `ExistsRelated`
- `LambdaExpr`: a wrapper used during Lambda conversion; usually not written by hand

### 5.3 SqlSegment family

- `SourceExpr`: abstract base for SQL segments that can act as a data source
- `TableExpr`: table
- `CommonTableExpr`: CTE
- `TableJoinExpr`: JOIN
- `QueryExpr`: a single SELECT query block holding `Source`, `Joins`, `Where`, `GroupBys`, `Having`, `Selects`, `OrderBys`, `Skip`/`Take`, `SetBranches`, `SetOperator`, and `Alias`
- `SelectItemExpr`: SELECT projection item
- `OrderByItemExpr`: ORDER BY item

### 5.4 Statement expressions directly under Expr

- `UpdateExpr`: UPDATE
- `DeleteExpr`: DELETE

In day-to-day query code, the most common ones are usually:

- `PropertyExpr` / `ValueExpr`
- `LogicBinaryExpr` / `AndExpr` / `OrExpr`
- `ForeignExpr`
- `QueryExpr` / `SelectItemExpr` / `TableExpr`

## 6. Expr static method quick reference

| Method | Description | Example |
|------|------|------|
| `Expr.Prop(name)` | Create a property expression | `Expr.Prop("Age")` |
| `Expr.Prop(alias, name)` | Create a property expression with alias | `Expr.Prop("U", "UserName")` |
| `Expr.Value(value)` | Create a parameterized value | `Expr.Value(18)` |
| `Expr.Const(value)` | Create an inline constant | `Expr.Const("Enabled")` |
| `Expr.Null` | SQL NULL | `Expr.Null` |
| `Expr.From(type)` | Create a chained-query starting point (callable directly) | `Expr.From(typeof(User))` |
| `Expr.From<T>()` | Builds a `QuerySource<T>`: a lambda placeholder, or a composable IQueryable chain that cannot fetch data without an executor | `Expr.From<User>()` |
| `Expr.FromRelated<T>()` | Same as `Expr.From<T>()` but adds the relation condition inside a lambda | `Expr.FromRelated<Department>()` |
| `Expr.Update<T>()` | Create an UPDATE expression | `Expr.Update<User>()` |
| `Expr.Delete<T>()` | Create a DELETE expression | `Expr.Delete<User>()` |
| `Expr.Exists(type, innerExpr)` | Create an EXISTS subquery | `Expr.Exists(typeof(Department), ...)` |
| `Expr.ExistsRelated(type, innerExpr)` | Create an auto-related EXISTS subquery | `Expr.ExistsRelated(typeof(DepartmentView), ...)` |
| `Expr.Lambda<T>(expr)` | Convert Lambda into `LogicExpr` | `Expr.Lambda<User>(u => u.Age > 18)` |
| `Expr.Func(name, args)` | Create a function expression | `Expr.Func("COUNT", Expr.Prop("Id"))` |
| `Expr.Aggregate(name, expr, isDistinct)` | Create an aggregate expression | `Expr.Aggregate("COUNT", Expr.Prop("Id"), true)` |
| `Expr.If(condition, then, else = null)` | IF / CASE WHEN form (`elseExpr` optional, defaults to `null`) | `Expr.If(... )` |
| `Expr.Case(cases, elseExpr)` | CASE expression | `Expr.Case(... )` |
| `Expr.Now()` | Current timestamp | `Expr.Now()` |
| `Expr.Today()` | Current date | `Expr.Today()` |
| `Expr.Sql(key, arg)` | Dynamic SQL fragment; the result implicitly converts to `ValueTypeExpr` | `Expr.Sql("CurrentUserFilter")` |
| `QuerySource<T>.GetQueryExpr()` | Convert a composed IQueryable chain to `Expr`, no executor needed | `Expr.From<User>().Where(u => u.Age > 18).GetQueryExpr()` |
| `Expr.Query<T>(expression)` | Converts an IQueryable Lambda to Expr | `Expr.Query<User>(...)` |
| `Expr.Query<T, TResult>(expression)` | Converts an IQueryable Lambda with a return value to Expr | `Expr.Query<User, int>(...)` |

## 7. Operator overloads and implicit conversions

### 7.1 Operator overload quick view

LiteOrm overloads common C# operators on `ValueTypeExpr` and `LogicExpr`, so many expressions read very close to ordinary code:

| Operator | Applies to | Returns | Example |
|------|------|------|------|
| `==` `!=` `>` `<` `>=` `<=` | `ValueTypeExpr` | `LogicExpr` | `Prop("Age") >= 18` |
| `+` `-` `*` `/` `%` | `ValueTypeExpr` | `ValueTypeExpr` | `Prop("Amount") * 0.9m` |
| unary `-` / `~` | `ValueTypeExpr` | `ValueTypeExpr` | `-Prop("Balance")`, `~Prop("Flags")` |
| `&` `\|` | `LogicExpr` | `LogicExpr` | `(Prop("Age") >= 18) & (Prop("Status") == 1)` |
| `!` | `LogicExpr` | `LogicExpr` | `!(Prop("IsDeleted") == true)` |

For example:

```csharp
using static LiteOrm.Common.Expr;

var scoreExpr = (Prop("MathScore") + Prop("ExtraScore")) / 2;
var filter = (Prop("Age") >= 18 & Prop("Status") == 1)
           | Prop("UserName").Contains("admin");
```

#### String concatenation: do NOT use `+`, use `.Concat(...)`

When hand-writing `Expr`, `ValueTypeExpr`'s `+` operator has **arithmetic-add** semantics, and may render SQL `+`, which is not portable for string concatenation across databases.

Use concat explicitly:

```csharp
using static LiteOrm.Common.Expr;

var fullName = Prop("FirstName")
    .Concat(" ")
    .Concat(Prop("LastName"));
```

`Concat(...)` is rendered via `SqlBuilder.BuildConcatSql`, so providers can output `CONCAT(a,b,...)` or `a || b` as appropriate.

> Note: In **Lambda** expressions (e.g. `SearchAsync(u => u.FirstName + " " + u.LastName == "..." )`), C# string `+` is typically converted to concat during parsing; but when hand-writing `Expr`, always use `.Concat(...)` explicitly.

### 7.2 Null-friendly composition on `LogicExpr`

`&` and `|` on `LogicExpr` are especially useful for dynamic filters because they are null-friendly:

```csharp
using static LiteOrm.Common.Expr;

LogicExpr condition = null;
condition &= Prop("Age") >= 18;
condition &= Prop("Status") == 1;
condition |= Prop("IsVip") == true;
```

The rules are:

- `null & expr` => `expr`
- `expr & null` => `expr`
- `null | expr` => `expr`
- `expr | null` => `expr`

This removes the need to manually guard every composition step with a null check.

### 7.3 Implicit conversion for scalar values

`ValueTypeExpr` / `ValueExpr` support implicit conversion from:

- `string`
- `int`
- `long`
- `bool`
- `DateTime`
- `double`
- `decimal`

So you can write:

```csharp
using static LiteOrm.Common.Expr;

var expr1 = Prop("Age") >= 18;
var expr2 = Prop("CreateTime") >= DateTime.Today;
var expr3 = Prop("IsEnabled") == true;
var expr4 = Prop("Amount") + 12.5m;
```

Those literals are automatically wrapped as `ValueExpr`, which usually means the same as:

```csharp
Prop("Age") >= Value(18)
Prop("CreateTime") >= Value(DateTime.Today)
```

### 7.4 These implicit values are parameterized by default

Ordinary literals used through operator overloads follow `Expr.Value(...)` semantics, not `Expr.Const(...)` semantics:

```csharp
using static LiteOrm.Common.Expr;

var expr = Prop("Status") == 1;            // parameterized
var constExpr = Prop("Status") == Const(1); // inlined constant
```

Rule of thumb:

- **Runtime value**: prefer a normal literal, or explicitly use `Value(...)`
- **Must be inlined into SQL text**: explicitly use `Const(...)`

The Lambda entry follows different rules: a literal inside `u => u.Name == "abc"` is treated as a compile-time constant (`IsConst = true`) and rendered as `'abc'` rather than `@0`; only a reference to an outer variable is parameterized. Each entry decides for itself, so mixing them invites wrong assumptions. To pin a value onto the parameter path, put it in a variable or wrap it as `Value(...)`.

### 7.5 Comparing with `null`

`ValueTypeExpr` is a reference type, so `null` can be passed directly as the right operand of `operator ==` / `!=`. `Prop("DeletedTime") == null` is therefore valid — it produces a `LogicBinaryExpr` whose right operand is a `null` reference.

The SQL conversion layer special-cases `Equal`/`NotEqual` against `null`: when either side is a `null` reference, or a `ValueExpr` whose `Value` is `null`, it emits `IS NULL` / `IS NOT NULL` instead of `= NULL` (the latter is always false in SQL). The following three forms are equivalent in generated output:

```csharp
using static LiteOrm.Common.Expr;

var expr1 = Prop("DeletedTime") == null;        // produces [DeletedTime] IS NULL
var expr2 = Prop("DeletedTime") == Expr.Null;   // same
var expr3 = Prop("DeletedTime").IsNull();       // same, clearest intent
```

> **Recommendation**: prefer `.IsNull()` / `.IsNotNull()` for null checks — the intent is the most direct. `== null` / `== Expr.Null` work, but readers need to know about the conversion-layer special case.

### 7.6 Other convenient implicit conversions

LiteOrm also includes a few ergonomic conversions for chained APIs:

```csharp
using static LiteOrm.Common.Expr;

var query = From(typeof(User))
    .OrderBy(("Age", false)); // (string property, bool ascending) -> OrderByItemExpr

var update = Update<User>()
    .Set((Prop("Age"), Prop("Age") + 1)); // (PropertyExpr, ValueTypeExpr) -> SetItem

var item = new SelectItemExpr(Sql("UserLevelDiscount"), "DiscountAmount"); // GenericSqlExpr -> ValueTypeExpr
```

`GenericSqlExpr` also implements an implicit conversion to `ValueTypeExpr`, so the result of `Expr.Sql(...)` can be used directly in value positions such as SELECT columns, function arguments, `Expr.If(...)`, and a computed column's `ExpressionExpr`. Operators and extension method chains are not covered: `Sql(...) + 1`, `Sql(...).As("x")`, and `Sql(...).Asc()` all need `AsValue()` first.

These are mainly about reducing ceremony so `OrderBy(...)`, `Set(...)`, and similar APIs stay concise.

> **Tip**: when mixing comparison, arithmetic, and logical operators, add parentheses instead of relying on C# operator precedence to make the final expression obvious.

### 7.7 Lambda conditional operator

The C# conditional operator `a ? b : c` in a Lambda is parsed into `Expr.If(...)` and rendered as SQL `CASE`; see [Lambda Query Guide](./lambda-guide.en.md#4-the-conditional-operator-becomes-case).

## 8. ExprExtensions quick reference

### 8.1 Logic composition

| Method | Description | Example |
|------|------|------|
| `&` / `.And(right)` | AND | `Prop("Age") > 18 & Prop("DeptId") == 2` |
| \| / `.Or(right)` | OR | `cond1.Or(cond2)` |
| `!` / `.Not()` | NOT | `!Prop("IsDeleted").Equal(true)` |

> All three operators have both a symbolic and a method form. For composition, prefer `.And(...)` / `.Or(...)` / `.Not()` — they read better and avoid escaping `|` in docs/strings.

### 8.2 Comparison and set operations

| Method | Description |
|------|------|
| `.Equal(v)` `.NotEqual(v)` | equals / not equals |
| `.GreaterThan(v)` `.LessThan(v)` | greater / less |
| `.GreaterThanOrEqual(v)` `.LessThanOrEqual(v)` | greater-or-equal / less-or-equal |
| `.In(params items)` `.In(IEnumerable)` `.In(Expr)` | IN set / subquery |
| `.Between(low, high)` | BETWEEN |

### 8.3 String and NULL helpers

| Method | Description |
|------|------|
| `.Like(pattern)` | LIKE |
| `.Contains(text)` `.StartsWith(text)` `.EndsWith(text)` | common string predicates |
| `.RegexpLike(pattern)` | regex predicate |
| `.IsNull()` `.IsNotNull()` | NULL checks |
| `.IfNull(defaultValue)` | null replacement |
| `.Cast(DbValueType)` | convert to a target database type |

Additional note: `Contains` / `StartsWith` / `EndsWith` / `Like` still use parameterization and wildcard escaping, but the `ESCAPE` fragment is emitted only when the pattern actually contains characters that need escaping.

#### Regular Expressions (Lambda)

`System.Text.RegularExpressions.Regex` can be used directly in Lambda expressions, automatically mapped to database regex functions:

```csharp
// WHERE REGEXP_LIKE(Name, '\d+') (MySQL: REGEXP, PostgreSQL: ~)
await dao.Search(u => Regex.IsMatch(u.Name!, @"\d+"));

// SELECT REGEXP_REPLACE(Name, '\d+', '#')
await dao.Search(Expr.From<TestUser>()
    .Select(u => new { Replaced = Regex.Replace(u.Name!, @"\d+", "#") })
    .GetQueryExpr());

// SELECT REGEXP_SUBSTR(Name, '\d+')  -- extract first match
// SELECT REGEXP_INSTR(Name, '\d+') - 1  -- match position (0-based)
// WHERE REGEXP_LIKE(Name, '\d+')  -- .Success predicate
```

Supports static form `Regex.IsMatch(...)`, instance form `new Regex(pattern).IsMatch(...)`, and closure-variable form `regex.IsMatch(...)`.

### 8.4 Alias, aggregate, and ordering helpers

| Method | Description |
|------|------|
| `.As(name)` | create `SelectItemExpr` |
| `.Distinct()` | DISTINCT |
| `.Count()` `.Sum()` `.Avg()` `.Max()` `.Min()` `.StringAgg(separator, orderBy)` | aggregates |
| `.Asc()` `.Desc()` | ordering |
| `.Over(partitionBy)` | window function |

### 8.5 Chained SQL building

| Method | Description |
|------|------|
| `.Where(condition)` | WHERE |
| `.SelectAll()` | SELECT * |
| `.GroupBy(props)` | GROUP BY |
| `.Having(condition)` | HAVING |
| `.Select(props)` | SELECT |
| `.OrderBy(props)` | ORDER BY |
| `.Section(skip, take)` | paging |
| `.Set(assignments)` | UPDATE SET |

> Before projection, repeating a clause keeps editing the same `QueryExpr`:
> - `.Where(a).Where(b)` → the same `QueryExpr`, conditions combined with AND in its `Where` property
> - `.GroupBy(a).GroupBy(b)` → the same `QueryExpr`, group fields appended
> - `.Having(a).Having(b)` → the same `QueryExpr`, conditions combined with AND
> - `.OrderBy(a).OrderBy(b)` → the same `QueryExpr`, ordering items appended
> - `.Section(0, 10).Section(5, 20)` → the same `QueryExpr`, `Skip` / `Take` updated in place
>
> A non-empty `Selects` means the query is projected. `Where`, `GroupBy`, `Having`, `Select`, `Join`, and `OrderBy` after projection create a new outer `QueryExpr` and place the current block in its `Source`; `Skip` / `Take` still update the current block. Call `Clone()` explicitly when branching a reusable base query because fluent calls mutate in place.
>
> `.Select(...)` marks a projection boundary; repeating it creates a subquery. Use `.SelectMore(...)` to append select items.

## 9. Equals and composition semantics

### 9.1 Names and aliases are case-insensitive

Expression objects such as `PropertyExpr`, `TableExpr`, `ForeignExpr`, `FunctionExpr`, `QueryExpr`, `SelectItemExpr`, `CommonTableExpr`, and `GenericSqlExpr` treat **names and aliases as case-insensitive** in `Equals` / `GetHashCode`.

For example:

```csharp
Expr.Prop("User", "Name")
Expr.Prop("user", "name")
```

are treated as equal expressions.

### 9.2 `AndExpr` / `OrExpr` use set semantics

`AndExpr.Items` and `OrExpr.Items` now use set semantics:

- duplicate conditions are removed
- `Equals` / `GetHashCode` no longer depend on duplicate distribution
- insertion order is still preserved internally for iteration, output, and serialization

So:

```csharp
new AndExpr(a, a, b)
new AndExpr(a, b)
```

are equivalent in composition semantics.

## 10. Detecting circular references

When dynamically building `Expr` trees, accidentally setting a node's `Source` property to itself or forming a loop can cause stack overflows during traversal/conversion. `CycleDetector` uses `ExprVisitor` to detect such circular references.

### 10.1 Basic usage

```csharp
using LiteOrm.Common;

var expr = Expr.Prop("Age") > 18;
bool hasCycle = CycleDetector.HasCycle(expr);   // false
```

### 10.2 API

| Method | Return type | Description |
|--------|-------------|-------------|
| `CycleDetector.HasCycle(Expr root)` | `bool` | Whether a circular reference exists |
| `CycleDetector.FindCycle(Expr root)` | `Expr` | Returns the node causing the cycle, or `null` |
| `CycleDetector.Detect(Expr root)` | `CycleResult` | Returns detailed result including `CycleNode` and `Path` |

### 10.3 Using Detect for detailed path information

```csharp
var result = CycleDetector.Detect(someExpr);
if (result.HasCycle)
{
    Console.WriteLine($"Circular reference detected, trigger node: {result.CycleNode.ExprType}");
    Console.WriteLine("Path from root to cycle node:");
    foreach (var node in result.Path)
    {
        Console.WriteLine($"  → {node.ExprType}");
    }
}
```

`CycleResult.Path` records the complete path from the root node to the cycle node (second occurrence), with the duplicate node at the end, making it easy to locate the cycle.

### 10.4 Common cycle scenarios

```csharp
// Scenario 1: Direct self-reference (Source points to itself)
var select = new QueryExpr();
select.Source = select;               // self-reference
// CycleDetector.HasCycle(select) → true

// Scenario 2: Indirect loop (A → B → A)
var selectA = new QueryExpr();
var selectB = new QueryExpr();
selectA.Source = selectB;
selectB.Source = selectA;
// CycleDetector.HasCycle(selectA) → true

// Scenario 3: Normal chain structure (no cycle)
var query = Expr.From(typeof(User))
    .Where(Expr.Prop("Age") > 18)
    .OrderBy(Expr.Prop("Name").Asc());
// CycleDetector.HasCycle(query) → false
```

### 10.5 Implementation principle

`CycleDetector` implements the `IExprNodeVisitor` interface. During `BeginVisit`, it adds nodes to a path set (using reference equality). During `EndVisit`, it removes them from the path. When the same node appears in the path set again, a circular reference is detected and traversal is interrupted via `CancellationTokenSource.Cancel()`.

> **Note**: Detection uses reference equality (`ReferenceEquals`) rather than value equality. Two nodes with identical content but different references will not be falsely reported as a cycle.

## 11. Related links

- [Query Overview](./query-overview.en.md)
- [Lambda Guide](./lambda-guide.en.md)
- [ExprString Guide](./exprstring-guide.en.md)
- [CRUD Guide](./crud-guide.en.md)
- [Associations](./associations.en.md)
- [Mixing Lambda and Expr](./lambda-expr-mixing.en.md)
- [CTE Guide](./cte-guide.en.md)
- [Expression Extension](../extensibility/expression-extension.en.md)
