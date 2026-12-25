# Entity Mapping and Data Sources

Entity classes are the mapping foundation between LiteOrm and database tables. This article introduces core rules for entity definition, table-column mapping, multiple data sources, and sharding parameters.

## Basic Entity Structure

```csharp
[Table("Users")]
public class User
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("UserName")]
    public string? UserName { get; set; }

    [Column("Age")]
    public int Age { get; set; }

    [Column("DeptId")]
    public int? DeptId { get; set; }

    [Column("CreateTime")]
    public DateTime CreateTime { get; set; }
}
```

> `ObjectBase` is an optional base class. You can use LiteOrm perfectly fine without inheriting from it.

## `[Table]` Attribute

```csharp
[Table("Users")]
[Table("Logs_{0}", DataSource = "LogDB")]
[Table("Logs", SyncTable = SyncTableMode.Always)]
```

| Parameter | Description |
|-----------|-------------|
| `Name` | Database table name, supports placeholder for sharding. |
| `DataSource` | Specifies the data source for the current entity. When unset, falls back to `DataSourceName` on the assembly-level `[assembly: DataSource]`, and then to the default data source; priority: `[Table]` > assembly > default data source. |
| `SyncTable` | Entity-level table-structure sync mode, enum `SyncTableMode` (`Default` / `Never` / `Always`), defaults to `Default`. When set to `Never` or `Always`, it overrides the data-source-level `SyncTable` config; with `Default`, it falls back to the assembly-level `[assembly: DataSource(SyncTable = ...)]`, and then to the data-source-level config. |
| `AutoGenerateColumns` | Whether to auto-generate columns for properties without a `[Column]`, defaults to `true`. When set to `false`, only properties explicitly marked with `[Column]` are mapped as columns, and unmarked ones are ignored. When not explicitly set, it falls back to the assembly-level `[assembly: DataSource(AutoGenerateColumns = ...)]`, and then to `true`. |

## `[Column]` Attribute

```csharp
[Column("Id", IsPrimaryKey = true, IsIdentity = true)]
[Column("Age", DbType = DbValueType.Int32)]
[Column("Tags", DbType = DbValueType.Array)]      // PostgreSQL text[]
[Column("Meta", DbType = DbValueType.Jsonb)]      // PostgreSQL jsonb
```

> `DbType` is of the `DbValueType` enum type, defaulting to `DbValueType.Default` (meaning "not specified — inferred from the property type").

> **Complex types require an explicit `[Column]`**: properties of complex types — arrays/collections and custom classes (mapped as `Object`) — are **no longer auto-recognized as table columns** when they lack a `[Column]`. You must mark them explicitly with `[Column]` (specifying `DbType = Array` as appropriate) to persist them. Known scalars (numerics, `string`/`char`, `byte[]` → `Binary`, `Guid`, dates, enums → `Int32`) and `Json`/`Jsonb` mapped types are still auto-mapped as columns. The runtime (`AttributeTableInfoProvider`) and the AOT source generator (`TableInfoGenerator`) behave consistently.

> **Explicit columns only**: with `[Table(AutoGenerateColumns = false)]`, properties without a `[Column]` are left out of the table definition entirely, so only explicitly declared properties become columns. Display-only, computed, or cached properties therefore never reach the SQL, and table-structure sync will not create physical columns for them.

```csharp
[Table("Users", AutoGenerateColumns = false)]
public class User
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("Name")]
    public string Name { get; set; } = string.Empty;

    public string DisplayLabel { get; set; } = string.Empty;   // no [Column], not mapped as a column
}
```

`[Column(false)]` still marks a property as not mapped, and `[ForeignColumn]` properties are unaffected by this switch, still joining as foreign columns.

### Array Columns (PostgreSQL)

Collection-typed properties (`int[]`, `string[]`, `List<T>`, etc.) are inferred as `DbValueType.Array` when no `DbType` is specified. Native-array dialects such as PostgreSQL emit array column types (`integer[]`, `text[]`); other dialects fall back to text-JSON storage:

```csharp
[Table("Products")]
public class Product
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("Tags")]
    public string[]? Tags { get; set; }   // inferred as DbValueType.Array → PostgreSQL text[]

    [Column("Scores")]
    public int[]? Scores { get; set; }    // → PostgreSQL integer[]
}
```

### JSON / JSONB Columns

```csharp
[Table("Products")]
public class Product
{
    [Column("Meta", DbType = DbValueType.Json)]     // text JSON (portable across databases)
    public string? Meta { get; set; }

    [Column("Attributes", DbType = DbValueType.Jsonb)]  // PostgreSQL jsonb
    public string? Attributes { get; set; }
}
```

> JSON columns serialize complex objects to JSON strings on write and deserialize them back to the property type on read.

Properties of type `System.Text.Json.Nodes.JsonNode` are supported out of the box: no explicit `DbType` is required, and they map to a `DbValueType.Json` column automatically, serializing to a JSON string on write and restoring to a `JsonNode` on read. Queries can also use the indexer or `GetValue<T>()` to take the JSON path (rendering the `JsonExtract` / `JsonValue` SQL functions):

```csharp
[Table("Products")]
public class Product
{
    [Column("Meta")]                 // JsonNode maps to DbValueType.Json automatically
    public JsonNode? Meta { get; set; }
}

// Query: Meta['price'] extracts a JSON property
Expr.Lambda<Product>(p => p.Meta!["price"] > 10);
// Query: Meta['name'].GetValue<string>() extracts a scalar
Expr.Lambda<Product>(p => p.Meta!["name"].GetValue<string>() == "Lite");
```

### Computed Columns (Non-Actual Columns)

A computed column does not create a physical database column and is excluded from inserts/updates; queries return the value via an expression, and references to the property in query conditions also render the expression. The expression supports two forms:

- **String form** (`ColumnAttribute.Expression`): use `{PropertyName}` to reference other properties of the same entity — placeholders are rendered as column names (with the required quoting and table qualification). You may also write a dialect-specific raw SQL fragment.
- **Expr tree form** (`ColumnDefinition.ExpressionExpr`): build with `Expr.Prop("Price") * Expr.Prop("Quantity")` etc., set dynamically at runtime; only fixed SQL expressions (property references, constants, functions, arithmetic) that produce no parameters are allowed — a `NotSupportedException` is thrown if the rendered expression produces parameterized values.

```csharp
[Table("Users")]
public class User
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("FirstName")]
    public string? FirstName { get; set; }

    [Column("LastName")]
    public string? LastName { get; set; }

    // Computed column (string form): no physical column; SELECT returns (FirstName || ' ' || LastName), WHERE renders the expression too
    [Column("FullName", Expression = "{FirstName} || ' ' || {LastName}")]
    public string? FullName { get; set; }
}
```

The Expr tree form must be set dynamically at runtime (`ColumnAttribute` does not support Expr trees):

```csharp
[Table("Orders")]
public class Order
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("Price")]
    public decimal Price { get; set; }

    [Column("Quantity")]
    public int Quantity { get; set; }

    // Computed column (Expr tree form): the expression is attached at runtime, so the declaration marks it as computed; the Read bit is required to read it back
    [Column("Total", ColumnMode = ColumnMode.Read | ColumnMode.Computed)]
    public decimal Total { get; set; }
}

// Set ExpressionExpr at runtime
var table = TableInfoProvider.Instance.GetTableDefinition(typeof(Order))!;
table.Columns.First(c => c.Name == "Total").ExpressionExpr = Expr.Prop("Price") * Expr.Prop("Quantity");
// Subsequent queries render SELECT as (T0."Price" * T0."Quantity") AS "Total"
```

- **No physical column**: skipped by `CREATE TABLE` / `ALTER TABLE ADD COLUMN`, and not written on insert/update.
- **Expression result**: a computed column carrying the `Read` bit renders `({expr}) AS "PropertyName"` in SELECT and the read result is mapped back to the property; a computed column with `Computed` but no `Read` stays out of SELECT and serves query conditions only.
- **Query conditions**: `SearchAsync(u => u.FullName == "John Smith")` produces `WHERE ("FirstName" || ' ' || "LastName") = @0`.
- **Placeholders can nest**: `{property}` may point at a physical column, at another computed column on the same entity, or at an association column (`[ForeignColumn]`); rendering unfolds them recursively into nested expressions, each level in its own parentheses. There is no cycle detection. See [Computed Columns in Practice](../typical-applications/computed-columns.en.md) for the patterns and caveats.
- Setting `Expression` / `ExpressionExpr` alone (without `ColumnMode.Computed`) is also treated as a computed column, and the mode is inferred from the property's accessibility: a writable property gets `Read | Computed` (the SELECT returns the expression result and reads it back), a read-only property gets `Computed` (query conditions only). To keep a writable computed column for query conditions only, declare `ColumnMode = ColumnMode.Computed` explicitly.
- The string form is dialect-specific (the example uses SQLite/PostgreSQL `||`; MySQL uses `CONCAT(...)`); the Expr tree form renders automatically per dialect.
- When both forms are set, the Expr tree form takes precedence; only fixed SQL (no parameters) is allowed. `Expr.Const(100)` works; regular string constants like `Expr.Const(" ")` are inlined as `' '` (single quotes escaped via `''`); strings with backslash or control characters are parameterized and throw; `Expr.Value("str")` is always parameterized and throws.

### Dynamically Modifying Column Definitions

After obtaining a table definition via `TableInfoProvider.Instance.GetTableDefinition`, you can modify `ColumnDefinition` properties at runtime, overriding the static `[Column]` attribute declarations:

```csharp
var table = TableInfoProvider.Instance.GetTableDefinition(typeof(Order))!;

// Dynamically set computed column expression
var totalCol = table.Columns.First(c => c.Name == "Total");
totalCol.ExpressionExpr = Expr.Prop("Price") * Expr.Prop("Quantity");

// Dynamically modify column length, nullable, DbType, etc.
var priceCol = table.Columns.First(c => c.Name == "Price");
priceCol.Length = 18;
priceCol.AllowNull = false;
priceCol.DbType = DbValueType.Decimal;
```

> **Note**: `TableDefinition` is globally cached by `TableInfoProvider`; modifications take effect for all subsequent queries. It is recommended to make all dynamic modifications at application startup (after `AddLiteOrm()`, before the first query) to avoid runtime contention.
>
> `GenerateTableView` reuses `ColumnDefinition` objects from `TableDefinition` (no duplication), so setting `ExpressionExpr` etc. on `TableDefinition` automatically applies to `TableView` (SELECT rendering) as well.

### `[Column]` Attribute Parameters

| Parameter | Type | Description |
|-----------|------|-------------|
| `ColumnName` | `string` | Database column name; defaults to the property name. |
| `IsColumn` | `bool` | Whether this is an actual column; default `true`. Set to `false` to exclude from all database operations. |
| `IsPrimaryKey` | `bool` | Whether this is a primary key. |
| `IsIdentity` | `bool` | Whether this is an auto-increment identity column. |
| `IsTimestamp` | `bool` | Whether this is a timestamp column (optimistic concurrency). |
| `IsIndex` | `bool` | Whether to create an index. |
| `IsUnique` | `bool` | Whether this has a unique constraint. |
| `AllowNull` | `bool` | Whether null values are allowed. |
| `Length` | `int` | Column length; 0 uses database default. |
| `DbType` | `DbValueType` | Column value type; `Default` infers from property type. |
| `Expression` | `string` | Computed column expression (string form); supports `{PropertyName}` placeholders. |
| `DefaultValue` | `string` | Column default value (SQL fragment). |
| `ColumnMode` | `ColumnMode` | Column operation mode (`Read`/`Insert`/`Update`/`Full`/`Computed`); default `None`, meaning unspecified and inferred from the property's readability/writability. |
| `IdentityExpression` | `string` | Identity column expression (e.g., Oracle sequence name). |
| `IdentityStart` | `long` | Auto-increment start value; default 1. |
| `IdentityIncreasement` | `int` | Auto-increment step; default 1. |

### Pre-registering Lambda Parsers for Computed Columns

In addition to setting computed columns via `Expression` (string) or `ExpressionExpr` (Expr tree), you can use pre-registered Lambda member handlers to enable read-only computed properties on entities to be used directly in Lambda queries:

```csharp
public class User
{
    public DateTime BirthDate { get; set; }

    // Age is a read-only computed property, not stored in the database
    public int Age => DateTime.Now.Year - BirthDate.Year;
}

// Register a member handler to convert Lambda access to Age into a SQL expression
LambdaExprConverter.RegisterMemberHandler(typeof(User), "Age", (node, converter) =>
{
    return new FunctionExpr("YEAR", new FunctionExpr("CURRENT_DATE"))
         - new FunctionExpr("YEAR", new PropertyExpr("BirthDate"));
});

// Now usable in Lambda queries
var adults = await userService.SearchAsync(u => u.Age >= 18);
```

This approach is suitable for dynamic computation logic that cannot be statically declared via the `[Column]` attribute. For the complete steps (including SQL function handler registration), see [Expression Extension — Example 2: Computed Properties](../extensibility/expression-extension.en.md#5-example-2-computed-properties).

## `[PropertyOrder]` Attribute

Controls the ordering of entity properties in database operations (e.g., table creation, SQL column list generation).

```csharp
[Table("Users")]
public class User
{
    [PropertyOrder(1)]
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [PropertyOrder(2)]
    [Column("UserName")]
    public string? UserName { get; set; }

    [PropertyOrder(After = nameof(DeptId))]
    [Column("Age")]
    public int Age { get; set; }

    [PropertyOrder(0)]
    [Column("DeptId")]
    public int? DeptId { get; set; }
}
```

| Parameter | Description |
|-----------|-------------|
| `Order` | Sort priority. Lower values come first. Default is 0. Within the same topological level, properties with smaller Order values are placed first. |
| `After` | Specifies a property name; indicates the current property should be placed after it. |
| `Before` | Specifies a property name; indicates the current property should be placed before it. |

> **Sorting Rule**: Properties are first sorted by Before/After topological dependencies, then within the same level by Order value ascending, and finally by original declaration order. An `InvalidOperationException` is thrown when circular dependencies are detected.

## Multi-DataSource Mapping

If there are multiple data sources in the project, you can explicitly mark them on the entity:

```csharp
[Table("Orders", DataSource = "OrderDb")]
public class Order
{
}
```

This way, all default read/write operations for this entity will use the `OrderDb` data source.

You can also declare a default data source at the assembly level, used when entities in that assembly do not explicitly set `DataSource`:

```csharp
[assembly: DataSource("OrderDb")]
```

The assembly-level `DataSourceAttribute` can also provide defaults for `SyncTable` and `AutoGenerateColumns`. It only overrides the corresponding `TableAttribute` properties and does not define connection strings, providers, pooling, or other data-source configuration:

```csharp
[assembly: DataSource("OrderDb", SyncTable = SyncTableMode.Never, AutoGenerateColumns = false)]
```

Resolution priority:

- `DataSource`: `[Table(DataSource = ...)]` > `[assembly: DataSource("...")]` > default data source.
- `SyncTable`: `[Table(SyncTable = ...)]` (not `Default`) > `[assembly: DataSource(SyncTable = ...)]` (not `Default`) > data-source-level `SyncTable`.
- `AutoGenerateColumns`: `[Table(AutoGenerateColumns = ...)]` (explicitly set) > `[assembly: DataSource(AutoGenerateColumns = ...)]` > `true`.

## Sharding Parameters and `IArged`

When the table name contains placeholders, you can provide dynamic sharding parameters via `IArged`:

```csharp
[Table("Logs_{0}")]
public class Log : IArged
{
    [Column("CreateTime")]
    public DateTime CreateTime { get; set; }

    string[] IArged.TableArgs => new[] { CreateTime.ToString("yyyyMM") };
}
```

For more details, see [Sharding and TableArgs](../advanced-topics/sharding-and-tableargs.en.md).

## Modeling Recommendations

- Keep entities simple; avoid cramming too much business logic into entities.
- Metadata like primary keys, identity columns, and data sources should be clearly defined at the model layer from the start.
- For fields that need association queries, prefer using view models; don't pollute basic entities.
- When dealing with cross-database or legacy database compatibility, confirm the corresponding dialect behavior in advance.

## Related Links

- [Back to docs hub](../README.en.md)
- [View Models and Services](./view-models-and-services.en.md)
- [Associations](./associations.en.md)
- [Glossary](../reference/glossary.en.md)

