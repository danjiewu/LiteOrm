# Expr JSON Serialization Format

LiteOrm's `ExprJsonConverter` emits the **minimal format** by default: binary operations use the operator as the key, constant scalars/arrays are written bare, and variables use `@`.

For learning, this order works well:

1. start with the core markers such as `#`, `@`, `$query`, and `$fn`
2. move to the common expression examples to see how properties, values, logic expressions, and SQL segments compose
3. finish with the complete query example so the whole chain becomes clear

## 1. Core Marker Reference

### 1.1 Minimal Format Markers

| Marker | Meaning | Example |
|-------|---------|---------|
| `#` | Property reference | `{"#": "Name"}` or `{"#": "u.Name"}` |
| `@` | Variable value | `{"@": 42}` or `{"@": "hello"}` |
| Plain value | Constant scalar/array written bare | `42`, `"hello"`, `true`, `[1,2,3]` |
| `$datetime` etc. | CLR type marker (only for mapped runtime types) | `{"$datetime": "2024-01-15T10:30:45Z"}` |
| `$const` | Constant dictionary (dictionary constants only) | `{"$const": {"a": 1}}` |
| `<op>` | Binary operation: `{"<op>": [Left, Right]}` | `{"==": [{"#": "Age"}, {"@": 18}]}`, `{"contains": [{"#": "Name"}, "a"]}` |
| `&` | Logical AND | `{"&": [...]}` |
| `\|` | Logical OR | `{"\|": [...]}` |
| `!` | Logical NOT | `{"!": <expr>}` |
| `$fn` / `$agg` | Regular function / aggregate function | `{"$fn": ["SUM", {"#": "Price"}]}`, `{"$agg": ["COUNT", {"#": "Id"}]}` |
| `$query` / `$table` / `$join` / `$cte` etc. | Query and data-source segments | `{"$query": {"$table": "..."}, "where": {...}, "selects": [...]}` |
| Other `$`-marked special expressions | GenericSql, Unary, ValueSet, etc. (shape unchanged) | `{"$": "sql", "key": "DeptSubTree", "arg": {"@": 1001}}` |

> `$const` is only for dictionary constants, so keys inside a dictionary are not mistaken for expression markers. Scalars and arrays are written bare, while typed values such as `DateTime` use `$datetime` and similar type markers.

### 1.2 Operator Mapping

Binary logic operations are written as `{"<op>": [Left, Right]}`, where `Left` / `Right` may be a property reference, a constant scalar, a variable, or another expression. Constant scalars are written bare (for example `18`, `"a"`), while variables use `{"@": value}` (for example `{"@": 18}`). The `=` comparison operator is emitted as `==`, and `<>` is emitted as `!=`.

| Expr Comparison Operator | Minimal Format Operator `<op>` |
|-------------------------|----------------|
| `.Contains()` | `contains` |
| `.EndsWith()` | `endswith` |
| `.In()` | `in` |
| `.Like()` | `like` |
| `.NotContains()` | `notcontains` |
| `.NotEndsWith()` | `notendswith` |
| `.NotIn()` | `notin` |
| `.NotLike()` | `notlike` |
| `.RegexpLike()` | `regexp` |
| `.NotRegexpLike()` | `notregexp` |
| `.NotStartsWith()` | `notstartswith` |
| `.StartsWith()` | `startswith` |
| `<` | `<` |
| `<=` | `<=` |
| `<>` | `!=` |
| `=` | `==` |
| `>` | `>` |
| `>=` | `>=` |

Examples:

```json
{"==": [{"#": "Age"}, {"@": 18}]}
{"contains": [{"#": "Name"}, "a"]}
```

Value binary operations use the same `{"<op>": [Left, Right]}` shape:

| Expr Value Operator | Minimal Format Operator `<op>` |
|-----------|-------------|
| `Add` | `+` |
| `Subtract` | `-` |
| `Multiply` | `*` |
| `Divide` | `/` |
| `Modulo` | `%` |
| `Concat` | `\|\|` |

Example:

```json
{"+": [{"#": "X"}, {"@": 1}]}
```

### 1.3 ExprType Type Reference

| ExprType | Description | Minimal Format |
|----------|-------------|--------------|
| `And` | Logic AND expression group | `{"&": [...]}` |
| `Delete` | Delete segment, represents DELETE | `$delete` |
| `Foreign` | Foreign-key EXISTS expression | `{"$":"foreign",...}` |
| `Function` | Function call expression | Regular function `{"$fn":[FunctionName,args...]}`; aggregate function `{"$agg":[FunctionName,args...]}` |
| `GenericSql` | SQL fragment generated via delegate or registration | `{"$":"sql","key":...,"arg":...}` |
| `Lambda` | Lambda will be parsed into internal expressions | - |
| `LogicBinary` | Logic binary expression (comparisons) | `{"==":[Left,Right]}`, `{"!=":[...]}`, `{">=":[...]}`, `{"in":[...]}`... |
| `Not` | Logic NOT expression | `{"!": <expr>}` |
| `Or` | Logic OR expression group | `{"\|": [...]}` |
| `OrderByItem` | ORDER BY item | Inline `{"field":...,"asc":bool}` |
| `Property` | Property (column) reference expression | `{"#": "Name"}` |
| `Query` | Query block, represents a single SELECT query | `$query` |
| `SelectItem` | Select item, for SELECT column definition | Inline `{"alias":...,"value":...}` |
| `Table` | Table segment, represents a single table or subquery | `$table` |
| `TableJoin` | Table join segment, represents a JOIN clause | `$join` |
| `Unary` | Unary expression (for example DISTINCT or -a) | `{"$":"unary",...}` |
| `Update` | Update segment, represents UPDATE | `$update` |
| `Value` | Value expression | Constant scalar/array written bare; variable `{"@": value}`; dictionary constant `{"$const": {...}}`; type marker `{"$datetime":...}` |
| `ValueBinary` | Value binary expression (arithmetic or concat) | `{"+":[Left,Right]}`, `{"-":[Left,Right]}`, `{"*":[Left,Right]}`, `{"/":[Left,Right]}`, `{"%":[Left,Right]}`, `{"\|\|":[Left,Right]}` |
| `ValueSet` | Value-set expression (for IN or CONCAT) | `{"$":"set",...}` |

## 2. Common Expression Examples

### 2.1 Property Reference (PropertyExpr)

```json
{"#": "Name"}
{"#": "u.Name"}
```

The dot in `"u.Name"` splits into table alias `u` and property name `Name`.

### 2.2 Value Expression (ValueExpr)

**Constant Value (`IsConst=true`):**

Constant scalars are written bare:

```json
42
"hello"
true
[1,2,3]
```

Only dictionary constants use `$const`:

```json
{"$const": {"a": 1}}
{"$const": {}}
```

Mapped non-primitive value types use a typed wrapper so the CLR type survives round-tripping:

```json
{"$datetime": "2024-01-15T10:30:45Z"}
{"$datetimeoffset": "2024-01-15T10:30:45+08:00"}
{"$timespan": "01:00:00"}
{"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}
{"$bytes": "AQID/w=="}
```

**Variable Value (`IsConst=false`):**

```json
{"@": 42}
{"@": "variableName"}
```

For variable values, the same typed wrapper is used inside `@`:

```json
{"@": {"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}}
{"@": {"$bytes": "AQID/w=="}}
```

Currently, typed wrappers are only used for these mapped runtime types:

- `DateTime` -> `$datetime`
- `DateTimeOffset` -> `$datetimeoffset`
- `TimeSpan` -> `$timespan`
- `Guid` -> `$guid`
- `byte[]` -> `$bytes`

### 2.3 Logic Binary Expression (LogicBinaryExpr)

```json
{"==": [{"#": "Age"}, {"@": 18}]}
{"contains": [{"#": "Name"}, "a"]}
```

Constant scalars are written bare (for example `{"==": [{"#": "Age"}, 18]}`), while variables use `{"@": value}` (for example `{"@": 18}`).

### 2.4 Value Binary Expression (ValueBinaryExpr)

```json
{"+": [{"#": "X"}, {"@": 1}]}
```

### 2.5 AND Expression (AndExpr)

```json
{
  "&": [
    {"==": [{"#": "Status"}, {"@": "Pending"}]},
    {">=": [{"#": "TotalAmount"}, {"@": 300}]}
  ]
}
```

### 2.6 OR Expression (OrExpr)

```json
{
  "|": [
    {"==": [{"#": "Status"}, {"@": "Pending"}]},
    {"==": [{"#": "Status"}, {"@": "Closed"}]}
  ]
}
```

### 2.7 NOT Expression (NotExpr)

```json
{
  "!": {"==": [{"#": "IsActive"}, {"@": false}]}
}
```

### 2.8 SQL Segment (SqlSegment)

`QueryExpr` is a single query block. All clauses sit at the same level as the `$query` marker, whose value is the data source (table, subquery, CTE, or `null`).

**TableExpr:**

```json
{"$table": "LiteOrm.Tests.Models.TestUser"}
```

**TableExpr with Parameters:**

```json
{
  "$table": "LiteOrm.Tests.Models.TestUser",
  "tableArgs": ["2024", "01"],
  "alias": "u"
}
```

**Note:** `QueryExpr` uses `$query` as its marker; the value of `$query` is the data source (`TableExpr`, subquery, or CTE), and query clauses sit at the same level. Query fragments emit only non-default values: empty `Joins`, `GroupBys`, `OrderBys`, `Selects`, `SetBranches` are omitted, null or empty `Where`, `Having`, `Alias` are omitted, zero `Skip` and `Take` are omitted, and `SetOperator` is omitted when it is `UnionAll`; the `$query` marker is always kept and `Source` is written as `"$query": null` when null.

**QueryExpr:**

```json
{
  "$query": {
    "$table": "LiteOrm.Tests.Models.TestUser",
    "tableArgs": ["2024", "01"],
    "alias": "u"
  },
  "where": {
    "&": [
      {"==": [{"#": "Status"}, {"@": "Pending"}]},
      {">=": [{"#": "TotalAmount"}, {"@": 300}]}
    ]
  },
  "orderBys": [{"field": {"#": "CreatedTime"}, "asc": false}],
  "take": 10,
  "selects": [{"alias": "Name", "value": {"#": "Name"}}]
}
```


### 2.9 WHERE Condition

`where` is a property of `QueryExpr`, at the same level as `$query` and `joins`; there is no separate `$where` segment:

```json
{
  "$query": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "where": {
    "&": [
      {"==": [{"#": "Status"}, {"@": "Pending"}]},
      {">=": [{"#": "TotalAmount"}, {"@": 300}]}
    ]
  }
}
```

When no table is specified, write `$query` as `null` and it is filled from the entity type.

### 2.10 ORDER BY Expression (QueryExpr)

```json
{
  "$query": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "orderBys": [
    {"field": {"#": "TotalAmount"}, "asc": false},
    {"field": {"#": "CreatedTime"}, "asc": false}
  ]
}
```

### 2.11 Section Expression (QueryExpr)

```json
{
  "$query": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "where": {"==": [{"#": "Status"}, {"@": "Pending"}]},
  "orderBys": [
    {"field": {"#": "CreatedTime"}, "asc": false}
  ],
  "take": 10
}
```

### 2.12 CTE Expression (CommonTableExpr)

The value of `$cte` is the CTE definition query block using the `$query` marker; `alias` sits at the same level as `$cte`. Later references with the same alias compress to `{"$cte":"Alias"}`:

```json
{
  "$query": {
    "$cte": {
      "$query": null,
      "where": {"==": [{"#": "Status"}, {"@": 1}]},
      "selects": [
        {"alias": "Id", "value": {"#": "Id"}},
        {"alias": "Name", "value": {"#": "Name"}}
      ]
    },
    "alias": "ActiveUsers"
  },
  "selects": [{"alias": "Name", "value": {"#": "Name"}}]
}
```

### 2.13 Update Expression (UpdateExpr)

The value of `$update` is the target table `TableExpr` (using the `$table` marker); `sets` and `where` sit at the same level as `$update`:

```json
{
  "$update": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "sets": [{"Name": {"@": "newName"}}],
  "where": {"==": [{"#": "Id"}, {"@": 1}]}
}
```

## 3. Complete Query Example

```json
{
  "$query": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "where": {
    "&": [
      {"==": [{"#": "Status"}, {"@": "Pending"}]},
      {">=": [{"#": "TotalAmount"}, {"@": 300}]},
      {"contains": [{"#": "DepartmentName"}, {"@": "Operations"}]}
    ]
  },
  "orderBys": [
    {"field": {"#": "TotalAmount"}, "asc": false},
    {"field": {"#": "CreatedTime"}, "asc": false}
  ],
  "take": 5
}
```

**Note:**

- Serialization emits the minimal format by default.
- Deserialization reads the minimal format described in this document.

## 4. Extra note on `FunctionExpr`

`FunctionExpr` uses `{"$fn": [FunctionName, arg1, ...]}` for regular functions or `{"$agg": [FunctionName, arg1, ...]}` for aggregate functions. The first array element is the function name and the remaining elements are its arguments; a zero-argument function contains only the function name.

### Examples

```json
{"$fn": ["SUM", {"#": "Price"}]}
{"$agg": ["COUNT", {"#": "Id"}]}
{"$fn": ["NOW"]}
{"$fn": ["COALESCE", {"#": "Name"}, "N/A"]}
```

`IsAggregate` is expressed by the marker: aggregate functions use `$agg`, while regular functions use `$fn`.

### Reading Tip

- The **first array element is the function name** and the remaining elements are the arguments.
- A zero-argument function is written as `{"$fn": ["NOW"]}`.
- Aggregate functions use `$agg` and regular functions use `$fn`.

## 5. Compatibility Format Reference

Formats from earlier versions are supported for compatibility with historical data or JSON submitted by old clients, and are only accepted when deserializing; serialization only emits the minimal format described in this document, and new code should use the minimal format exclusively. The complete format comparison for all expression types is below ("same" means the format is unchanged):

| ExprType | Minimal format (current) | Compatible format (historical version compatibility, read only) |
|----------|--------------------------|---------------------------------------------------------|
| `And` | `{"&":[...]}` | `{"$and":[...]}` , `{"$":"and","items":[...]}` |
| `Or` | `{"\|":[...]}` | `{"$or":[...]}` , `{"$":"or","items":[...]}` |
| `Not` | `{"!": <expr>}` | Same; `{"$":"not","operand": <expr>}` |
| `LogicBinary` | `{"<op>":[Left,Right]}` | `{"$":"<op>","left":Left,"right":Right}` , `{"$":"logic","operator":"Equal","left":Left,"right":Right}` (`Operator` may also be a numeric enum value) |
| `ValueBinary` | `{"<op>":[Left,Right]}` (`+` `-` `*` `/` `%` `\|\|`) | `{"$":"<op>","left":Left,"right":Right}` , `{"$":"bin","operator":"Add","left":Left,"right":Right}` |
| `Function` | Regular `{"$fn":[FunctionName,args...]}`; aggregate `{"$agg":[FunctionName,args...]}` | `{"$":"func","<Name>":[args],"isAggregate":true}` , `{"$":"func","functionName":Name,"args":[args],"isAggregate":bool}` |
| `Property` | `{"#":"u.Name"}` | `{"$":"prop","propertyName":"Name"}` |
| `Value` | Constant scalar/array written bare; variable `{"@":value}`; dictionary constant `{"$const":{...}}`; CLR type markers such as `{"$datetime":...}` | `{"$":"value","value":value,"isConst":true}` (or `false`), `{"$":"const","value":value}` |
| `Unary` | `{"$":"unary",...}` | Same (format unchanged) |
| `GenericSql` | `{"$":"sql","key":...,"arg":...}` | Same (format unchanged) |
| `ValueSet` | `{"$":"set","list":[...]}` | `{"$":"set","joinType":"List","items":[...]}` |
| `Foreign` | `{"$":"foreign",...}` | Same (format unchanged) |
| `Table` | `{"$table":"Type.Name","alias":...,"tableArgs":[...]}` | `{"$":"table","type":"Type.Name","alias":...}` |
| `TableJoin` | `{"$join": <Table>, "on":..., "joinType":...}` | `{"$":"join","source":...,"on":...,"joinType":...}` |
| `OrderByItem` | Inline `{"field":...,"asc":bool}` | `{"$":"orderbyitem","field":...,"asc":bool}` |
| `Query` | `{"$query": <Source>, "joins":[...], "where":..., "groupBys":[...], "having":..., "orderBys":[...], "skip":0, "take":10, "selects":[...], "setBranches":[...], "setOperator":"UnionAll", "alias":...}` | Current format only |
| `SelectItem` | Inline `{"alias":...,"value":...}` | `{"$":"selectitem","alias":...,"value":...}` |
| `Delete` | `{"$delete": <Table>, "where":...}` | `{"$":"delete",...}` |
| `Update` | `{"$update": {"$table":"..."}, "sets":[{"Name":<Value>}], "where":...}` | Current format only |
| `CommonTable` | `{"$cte": {"$query": ...}, "alias":"..."}`; alias reference `{"$cte":"Alias"}` | Current format only |
| `Lambda` | Parsed to its inner expression; not emitted directly | `-` |

> Compatible reading also accepts `$<op>`, `$prop`, `$not`, `$func`, `$value`, `$const` and similar forms where a `$` marker directly precedes the object body (same semantics as the corresponding compatible format above); these forms are kept for historical version compatibility and are compatibility read only.

## Related Links

- [Back to docs hub](../README.en.md)
- [Expression Extension](./expression-extension.en.md)
