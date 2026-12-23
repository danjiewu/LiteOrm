# Frontend Native Expr Query

This document is part of the **Extension Integration Guide**: when the frontend no longer needs "just a few fixed filter options" but needs to dynamically combine fields, operators, sorting, and pagination, you can submit LiteOrm's native `Expr` JSON directly.

The recommended approach is: **the frontend constructs JSON according to the actual output shape of `JsonSerializer.Serialize<Expr>(...)`**, rather than inventing a separate DSL just for frontend use.

## Choosing the Right Approach

| Scenario | Recommended Approach | Reason |
|----------|---------------------|--------|
| Dynamic multi-condition query | Native Expr | Fields, operators, and values can all be combined at runtime |
| Switchable AND / OR | Native Expr | Easier to express complex logic |
| Multi-column sorting | Native Expr | `orderBys` directly supports multiple columns |
| Custom pagination | Native Expr | `skip` / `take` natively available |

## 1. Integration Principles

When submitting Expr directly from the frontend, it is recommended to establish these three conventions first:

- Frontend and backend share LiteOrm's expression semantics
- Frontend constructs JSON according to LiteOrm's actual serialization output
- Backend must still supplement permission and security validation after receiving

## 2. Current Actual JSON Shape

When LiteOrm serializes a `QueryExpr`, the output is a single query block shaped approximately as follows:

```json
{
  "$query": null,
  "where": {
    "&": [
      { "==": [{ "#": "Status" }, { "@": "Pending" }] },
      { ">=": [{ "#": "TotalAmount" }, { "@": 300 }] }
    ]
  },
  "orderBys": [
    {
      "field": { "#": "CreatedTime" },
      "asc": false
    }
  ],
  "skip": 0,
  "take": 5
}
```

Key points:

1. The value of `$query` represents `QueryExpr.Source`; write `null` when no table is specified
2. `where`, `orderBys`, `skip`, `take`, `selects`, and all other clauses sit at the same level as `$query`
3. Subqueries after projection and set branches are nested `QueryExpr` nodes
4. The old layered markers `$from`, `$group`, `$having`, `$orderBy`, `$section`, `$select` are no longer used

## 3. Frontend Construction Steps

### 3.1 First Generate Logic Expression

```javascript
const logicExpr = {
    "&": [
        { "==": [{ "#": "Status" }, { "@": "Pending" }] },
        { ">=": [{ "#": "TotalAmount" }, { "@": 300 }] }
    ]
};
```

### 3.2 Construct `QueryExpr` Serialization Result

```javascript
let expr = {
    "$query": null,
    "where": logicExpr
};
```

### 3.3 Construct `QueryExpr` Serialization Result

```javascript
expr.orderBys = [
    { "field": { "#": "CreatedTime" }, "asc": false },
    { "field": { "#": "TotalAmount" }, "asc": true }
];
```

### 3.4 Wrap as `QueryExpr` Serialization Result

```javascript
expr.skip = 0;
expr.take = 5;
```

## 4. JavaScript Call Example

```javascript
const payload = {
    "$query": null,
    "where": {
        "contains": [{ "#": "CustomerName" }, { "@": "Contoso" }]
    },
    "orderBys": [
        { "field": { "#": "CreatedTime" }, "asc": false }
    ],
    "skip": 0,
    "take": 5
};

const result = await demoApp.apiFetch("/api/orders/query/expr", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
});
```

## 5. What the Backend Does

The backend typically receives this JSON as `Expr`, then parses out:

- Filter conditions
- Sort items
- Pagination parameters

Then supplements permission filtering. For non-`Admin` users, the backend automatically appends:

```csharp
using static LiteOrm.Common.Expr;
Prop(nameof(DemoOrder.CreatedByUserId)) == currentUser.Id
```

### 5.1 Count Caching

Native Expr queries also frequently need to return `total`, so it's also suitable for adding short-term caching to `Count`.

A suitable approach for the demo project:

- First organize the final effective filter conditions into `Expr`
- Use that `Expr` directly as the count cache key
- Include the converged filter conditions after user permission into the cache key semantics
- After successful create, update, or delete, uniformly invalidate old caches by bumping the cache version number

LiteOrm's `Expr` already implements structured `Equals/GetHashCode`, so native Expr filter conditions with the same structure can reuse the same count result during continuous pagination without needing to convert to JSON first for key generation.

### 5.2 Caveats

- `OrderBy`, `Skip`, `Take` do not affect the total count, so you can cache count based only on the final filter conditions
- If your native Expr allows injecting user scope, be sure to generate the cache key only after supplementing permission filtering
- This type of cache is more suitable for reducing database pressure during repeated pagination, not for replacing real statistical aggregation caching
- In-memory cache is sufficient for the demo; production environments with multiple instances need to switch to a shared caching solution

## 6. Common Mistakes

### 6.1 Use the Single-Node `$query` Format

Stay consistent with LiteOrm's current serialization output and use a single `$query` query block, rather than an extra custom wrapper or the old layered markers.

### 6.2 Putting `skip` / `take` in a Child Object

`skip` / `take` belong at the same level as `$query`, directly on the query object.

### 6.3 Putting `orderBys` in a Wrapper Object

`orderBys` belongs at the same level as `$query`, directly on the query object.

## 7. Related Links

- [Back to docs hub](../README.en.md)
- [Permission Filtering](../advanced-topics/permission-filtering.en.md)
- [Query Overview](../core-usage/query-overview.en.md)

