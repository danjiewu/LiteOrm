# Associations

This page explains how LiteOrm models relationships with `ForeignType`, `TableJoin`, `ForeignColumn`, and `AutoExpand`.

Two terms to settle first: `ForeignType` goes on a single foreign key column, `TableJoin` goes on the class. Both declare a relationship, and the only difference is where you write it. If you cannot decide which one to use, check whether the foreign key is a single column.

## 1. Core Concepts

- `ForeignType`: property-level relationship metadata, best for a single foreign key column
- `TableJoin`: type-level relationship metadata, best for reusable joins and composite-key relationships
- `ForeignColumn`: fields projected from related tables into a view model
- `AutoExpand`: extends the available relationship path so deeper related fields can be resolved later
- `Expr.ExistsRelated(...)`: uses an existing relationship to build an `EXISTS` filter

---

## 2. Usage Examples

### 2.1 Minimal Working Example

The following example is suitable for first-time LiteOrm association query users to get started:

```csharp
[Table("Users")]
public class User
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("UserName")]
    public string? UserName { get; set; }
}

[Table("Orders")]
public class Order
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("UserId")]
    [ForeignType(typeof(User))]
    public int UserId { get; set; }
}

public class OrderView : Order
{
    [ForeignColumn(typeof(User), Property = nameof(User.UserName))]
    public string? UserName { get; set; }
}
```

```csharp
var orders = await orderService.SearchAsync<OrderView>();
```

If `OrderView.UserName` retrieves the correct value, the most basic `ForeignType + ForeignColumn` association chain is working.

### 2.2 ForeignType (Property-Level)

Use `ForeignType` for a normal single-column foreign key.

```csharp
[Table("Orders")]
public class Order
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    [Column("UserId")]
    [ForeignType(typeof(User), Alias = "U", JoinType = TableJoinType.Left, AutoExpand = false)]
    public int UserId { get; set; }

    [Column("Amount")]
    public decimal Amount { get; set; }
}
```

Explanation: `ForeignType` is used to annotate the foreign key column corresponding to the external entity. When querying a view, `ForeignColumn` in the view class can automatically generate JOINs and read external table columns.

#### 2.2.1 Multiple `ForeignType` Declarations on One Column

The same column can now declare multiple `ForeignType` entries. This is useful when one key needs to expose multiple readable relationship paths.

```csharp
[Table("Documents")]
public class Document
{
    [Column("OwnerId")]
    [ForeignType(typeof(User), Alias = "Owner")]
    [ForeignType(typeof(Department), Alias = "OwnerDept")]
    public int OwnerId { get; set; }
}

public class DocumentView : Document
{
    [ForeignColumn("Owner", Property = nameof(User.UserName))]
    public string? OwnerName { get; set; }

    [ForeignColumn("OwnerDept", Property = nameof(Department.Name))]
    public string? OwnerDeptName { get; set; }
}
```

Notes:

- Each `ForeignType` still represents a **single-column** relationship, and LiteOrm exposes them uniformly through `SqlColumn.ForeignTables`.
- If the same target type appears more than once, give each path an explicit `Alias` to avoid ambiguity.
- `ForeignColumn` should reference the alias when you need a specific path; type-based lookup is only suitable when there is a single unambiguous target.

### 2.3 TableJoin (Type-Level)

```csharp
[TableJoin(typeof(Department), "ParentId", Alias = "Parent", JoinType = TableJoinType.Left)]
[TableJoin(typeof(Department), "DeptId", Alias = "Dept", JoinType = TableJoinType.Left)]
public class User { /* ... */ }

public class OrderView : Order
{
    [ForeignColumn(typeof(User), Property = "UserName")]
    public string? UserName { get; set; }

    [ForeignColumn("Dept", Property = "Name")]
    public string? DeptName { get; set; } // references the Alias declared on TableJoin
}
```

`TableJoin` is suitable for expressing complex association relationships.

If the target table uses a **composite primary key**, you can use `ForeignKeys = "Key1,Key2"` to provide multiple foreign key columns in order; `ForeignType` does not support this multi-column association scenario.

If you have a compatibility-driven mapping that must join by non-primary target fields, you can explicitly override the target join keys with `PrimeKeys = "Code"` or `PrimeKeys = "Key1,Key2"`. This overrides the default "join by target primary key" behavior, but it is **not the recommended style** for normal models.

```csharp
[TableJoin(typeof(OrderItem), "OrderId,LineNo", Alias = "Item")]
public class Shipment
{
    [Column("OrderId")]
    public long OrderId { get; set; }

    [Column("LineNo")]
    public int LineNo { get; set; }
}
```

In this model, `Shipment.OrderId + Shipment.LineNo` will associate with the composite primary key of `OrderItem` in order.

### 2.4 Multi-Level Relationships and AutoExpand

```csharp
// SalesRecord example: SalesUserId relates to User, and automatically expands User's relationships (such as Department)
[Column("SalesUserId")]
[ForeignType(typeof(User), AutoExpand = true)]
public int SalesUserId { get; set; }

public class SalesRecordView : SalesRecord
{
    [ForeignColumn(typeof(User))]
    public string? UserName { get; set; }

    [ForeignColumn(typeof(Department), Property = nameof(Department.Name))]
    public string? DepartmentName { get; set; }
}

// When querying SalesRecordView, LiteOrm can continue to resolve DepartmentName along the relationship path already defined in User.
```

Note: The core purpose of AutoExpand is to "make the next level of relationship path resolvable". Whether more JOINs are actually generated still depends on whether the query really references fields or conditions on those paths.

#### 2.4.1 AutoExpand Switch Comparison

| Scenario | `AutoExpand = false` | `AutoExpand = true` |
|----------|----------------------|---------------------|
| Only need first-level foreign table fields | Recommended | Works but usually unnecessary |
| Need to read across second-level relationships | Need to manually declare more joins | Recommended |
| Large tables, complex views, performance-sensitive | Safer | Evaluate carefully |
| Want to reduce view declaration complexity | Normal | More convenient |

### 2.5 Cascade Example

`LiteOrm.Demo\Models\SalesRecord.cs` provides a practical secondary relationship expansion model:

```csharp
[Table("Sales_{0}")]
public class SalesRecord : ObjectBase, IArged
{
    [Column("SalesUserId")]
    [ForeignType(typeof(User), AutoExpand = true)]
    public int SalesUserId { get; set; }
}

public class SalesRecordView : SalesRecord
{
    [ForeignColumn(typeof(User))]
    public string? UserName { get; set; }

    [ForeignColumn(typeof(Department), Property = nameof(Department.Name))]
    public string? DepartmentName { get; set; }
}
```

Key points:

- `SalesRecord` only directly relates to `User`
- But because `User` itself relates to `Department` through `ForeignType/TableJoin`
- `AutoExpand = true` allows `SalesRecordView` to directly read `Department.Name`

Without `AutoExpand` enabled, fields like `DepartmentName` at the secondary level typically require additional join path declarations. This is also the most common and worthwhile use case for `AutoExpand`: **filling in resolvable paths for multi-level relationships**.

### 2.6 Multi-Level Relationship Example

Demonstrates "Department + Parent Department" two-level relationship:

```csharp
[Table("Users")]
[TableJoin("Dept", typeof(Department), nameof(Department.ParentId), Alias = "Parent")]
public class User
{
    [Column("DeptId")]
    [ForeignType(typeof(Department), Alias = "Dept")]
    public int? DeptId { get; set; }
}

public class UserView : User
{
    [ForeignColumn("Dept", Property = "Name")]
    public string? DeptName { get; set; }

    [ForeignColumn("Parent", Property = "Name")]
    public string? ParentDeptName { get; set; }
}
```

This pattern is suitable for stable multi-level read scenarios like "User → Department → Parent Department".

### 2.7 Query Example

Verifying that multi-level relationship fields can be used for filtering:

```csharp
var usersByDept = await viewService.SearchAsync(u => u.DeptName == "Sub Dept");
var usersByParentDept = await viewService.SearchAsync(u => u.ParentDeptName == "Root Dept");

var combinedUsers = await viewService.SearchAsync(
    u => u.DeptName == "Sub Dept" && u.ParentDeptName == "Root Dept"
);
```

#### 2.7.1 Association Field Sorting and Pagination

LiteOrm first topologically sorts joined tables inside `TableView` by dependency before emitting JOINs.<br/>
That means when one related table depends on another, the generated join order is stabilized automatically, so sorting, paging, and deeper filters on related fields usually do not require manual JOIN reordering.

Association fields can directly participate in sorting and pagination:

```csharp
using static LiteOrm.Common.Expr;
var expr1 = From(typeof(TestUserView))
    .Where(Lambda<TestUserView>(u => u.DeptName != null))
    .OrderBy((nameof(TestUserView.DeptName), true))
    .OrderBy((nameof(TestUser.Age), false))
    .Section(0, 3);

var users1 = await viewService.SearchAsync(expr1);
```

And for deeper parent department fields:

```csharp
using static LiteOrm.Common.Expr;
var expr2 = From(typeof(TestUserView))
    .Where(Lambda<TestUserView>(u => u.ParentDeptName == "Parent Dept"))
    .OrderBy(nameof(TestUserView.ParentDeptName))
    .OrderBy(nameof(TestUserView.DeptName))
    .OrderBy(nameof(TestUser.Age))
    .Section(0, 5);

var users2 = await viewService.SearchAsync(expr2);
```

This shows that `ForeignColumn` can not only display data, but also directly participate in:

- Filtering
- Sorting
- Pagination window calculations

---

## 3. ExistsRelated

When you don't want to explicitly expose association fields in the view model but just want to "filter the main table by association table conditions", you can use `ExistsRelated`.

### 3.1 Matching Rules

`ExistsRelated` follows these priority rules when constructing relationship paths:

**Association matching order:**
1. **Forward association first**: First try foreign key associations from the main table (e.g., `Order.UserId -> User.Id`)
2. **Reverse association fallback**: If the main table has no forward association to the target type, try reverse inference from the target table (e.g., `User.DeptId -> Department.Id`)

This "matching" is not based on hard-coded property-name guessing. It uses relationship metadata already declared in the model:

- First iterate through the current main table's `JoinedTables`
- Find entries whose declared `DefinitionType` in `ForeignType` / `TableJoin` can accept the target type in `ExistsRelated<T>`, meaning it matches **the declared type itself and its subclasses only**
- Only if no forward match is found, iterate through the target table's own `JoinedTables` and try to infer the relationship back to the current main table

In other words, `ExistsRelated<TestDepartment>(...)` depends on declared metadata such as `ForeignType` and `TableJoin`. It does not try to infer a relationship just because a field name "looks like" a foreign key at runtime.

That also means:

- If the model declares a base type and you pass one of its derived types, the match can still succeed.
- If the model declares a derived type and you pass its parent type, it will **no longer match**.

In other words, `ForeignExpr` / `ExistsRelated<T>` now follows inheritance only in the "declared type -> subclass" direction. Parent-type fallback is no longer part of the matching rule.

**Multi-path merge logic:**
- If there are multiple association paths from the main table to the target table, they are connected with `OR` conditions
- Any one path matching returns success
- If one association path uses a composite key, the key columns inside that single path are connected with `AND`, so all key pairs in that path must match together.

You can think of it as:

```text
(path1.key1 = key1 AND path1.key2 = key2 ...)
OR
(path2.key1 = key1 AND path2.key2 = key2 ...)
```

```csharp
using static LiteOrm.Common.Expr;
// Query departments that "have users named ERRev_User1"
var expr = ExistsRelated<TestUser>(Prop("Name") == "ERRev_User1");
var results = await objectViewDAO.Search(expr).ToListAsync();
```

Even if `TestDepartment` itself does not have a directly declared `ForeignType` to `TestUser`, the framework can still complete reverse inference through the known association `TestUser.DeptId -> TestDepartment.Id`.

**Usage guidance:**

- If you want `ExistsRelated` to generate an `EXISTS` subquery correlated to the current main table, at least one side must already declare relationship metadata.
- If neither side defines a usable relationship, do not expect `ExistsRelated` to invent the correlation condition for you. In that case, use explicit `Expr.Exists(...)` and write the correlation yourself, or add `ForeignType` / `TableJoin` metadata first.
- If the target table itself has a `ConstFilter`, the `EXISTS` subquery generated by `ExistsRelated` will also carry that fixed rule automatically. `InnerExpr` only needs to express the additional condition for the current query.

### 3.2 Combination Filtering

```csharp
using static LiteOrm.Common.Expr;
// 1. Forward: filter users by associated department
var expr = ExistsRelated<TestDepartment>(Prop("Name") == "ER_IT");
var users = await objectViewDAO.Search(expr).ToListAsync();

// 2. Negation: exclude users belonging to the target department
var notInIT = await objectViewDAO.Search(
    !ExistsRelated<TestDepartment>(Prop("Name") == "ERNot_IT")
).ToListAsync();

// 3. Combine with regular field conditions
var matureItUsers = await objectViewDAO.Search(
    ExistsRelated<TestDepartment>(Prop("Name") == "ERCombo_IT")
    & (Prop("Age") >= 30)
).ToListAsync();
```

Usage recommendations:

- Only filtering, no need to project association fields to results: prefer `ExistsRelated`
- Both filtering and displaying `DeptName / ParentDeptName`: prefer `ForeignColumn` view

---

## 4. API Key Points

- `ForeignTypeAttribute`: ObjectType, Alias, JoinType, AutoExpand
- `TableJoinAttribute`: Source, TargetType, ForeignKeys, AliasName, JoinType, AutoExpand
- `ForeignColumnAttribute`: Foreign (Type or AliasName), Property (column to retrieve), ConverterType (optional, a column-level converter that takes precedence over the target column)
- `ColumnAttribute`: Constant (fixed filter; see the permission filtering guide)

> `ForeignColumnAttribute.ConverterType` declares this foreign projection column's own column-level converter. When reading, **it prefers its own declared converter and otherwise falls back to the target column's converter** (the target column may itself be another `ForeignColumn`, enabling stepwise fallback). Its usage matches `ColumnAttribute.ConverterType` — provide a type implementing `IDbValueConverter`.

This metadata does not only serve `ExistsRelated`; it also drives the behavior of three related-query entry points:

| Entry point | Location | Where the relation condition lands |
|------|------|----------------|
| `ExistsRelated` | WHERE condition | Inside the generated `EXISTS(...)` subquery |
| `FromRelated<T>` | Lambda query source | Resolves to a `QueryExpr` with `Where` filtering that table |
| `JoinRelated<T2>` | Lambda join (`From<T1>().JoinRelated<T2>()`) | Resolves to `TableJoinExpr.On` |

All three share the same inference, implemented as `Expr.BuildRelatedLogic(rootType, rootAlias, foreignType, foreignAlias)`: first look for the target type among the main table's `JoinedTables`, then search the target table's `JoinedTables` in reverse. When no relation is found, `ExistsRelated` and `FromRelated` degrade to a version without a relation condition, while `JoinRelated` throws and asks you to use `Join` with an explicit condition. You can call the method directly when you need to build the relation condition yourself; it returns a `LogicExpr` with both table aliases applied.

When appending a table to an existing join chain, `JoinRelated` picks the inference starting point **from back to front** in association order: it tries the most recently joined table first, falls back one level at a time, and only uses the main table last. So `From<Order>().JoinRelated<User>().JoinRelated<Dept>()` uses the `User` to `Dept` relation instead of requiring `Order` to relate to `Dept` directly.

In implementation, LiteOrm merges ForeignType and TableJoin information during the metadata phase to generate JoinedTable / ForeignTable structures. For fixed-filter metadata and SQL injection details, see [Permission Filtering and User Scope Control](../advanced-topics/permission-filtering.en.md).

---

## 5. Best Practices

- Regular single-column foreign keys: prefer ForeignType + ForeignColumn, clear semantics, low maintenance cost.
- Composite keys, joint primary keys, or joins that need to be reused: use TableJoin to pre-define at the type level, avoiding repeated declarations across multiple views.
- AutoExpand: only enable for stable, clear, and predictable cascade paths. If the same target table has multiple relationships, prefer explicit modeling and use cautiously.
- Alias: use Alias/AliasName to avoid column name conflicts, only declare necessary foreign columns in views to reduce network transmission.
- Do not mix Join and View: a view's `[ForeignColumn]` already handles association JOINs, so do not use a view as the query source or the right table of `Join` / `JoinRelated`; use entity types for explicit multi-table joins and `ExistsRelated` for related-table filtering.
- Performance verification: review generated SQL for complex views before production and use database execution plans (EXPLAIN) to check indexes and join order.

---

## 6. FAQ

- Q: Can ForeignColumn's Foreign be a TableJoin's Alias?
  A: Yes. ForeignColumn's Foreign parameter can be either an external type (Type) or an AliasName defined in TableJoin.

- Q: Does AutoExpand expand infinitely?
  A: AutoExpand expands level by level according to defined associations, but the actual expansion depth depends on registered TableJoin/ForeignType configurations. Control carefully to avoid circular or explosive expansion.

- Q: How to choose between ForeignType and TableJoin?
  A: Prefer ForeignType for single-column foreign keys; prefer TableJoin for joint primary keys or multi-column associations.

- Q: When should I use `Column.Constant`?
  A: Use it when the model itself always represents one fixed slice. For the full boundary, `ConstFilter` pipeline, and multi-tenant guidance, see [Permission Filtering and User Scope Control](../advanced-topics/permission-filtering.en.md).

---

## 7. Related Links

- [Back to English docs hub](../README.en.md)
- [Entity Mapping](./entity-mapping.en.md)
- [Query Overview](./query-overview.en.md)
- [Lambda Guide](./lambda-guide.en.md)
- [Expr Guide](./expr-guide.en.md)
- [CRUD Guide](./crud-guide.en.md)
- [Performance](../advanced-topics/performance.en.md)
- [API Index](../reference/api-index.en.md)
