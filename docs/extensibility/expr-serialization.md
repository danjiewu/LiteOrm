# Expr JSON 序列化格式

LiteOrm 的 `ExprJsonConverter` 默认输出**极简格式**：二元运算直接以操作符作为键，常量标量/数组裸写，变量用 `@`。

为了更容易学习，建议按这个顺序阅读：

1. 先看“核心标记说明”，认识 `# / @ / $query / $fn` 这些基础标记。
2. 再看“常见表达式示例”，理解属性、值、逻辑表达式和 SQL 片段如何拼接。
3. 最后看“完整查询示例”，把整条查询链路串起来。

## 1. 核心标记说明

### 1.1 极简格式标记

| 标记 | 含义 | 示例 |
|-----|------|------|
| `#` | 属性引用（Property） | `{"#": "Name"}` 或 `{"#": "u.Name"}` |
| `@` | 变量值 | `{"@": 42}` 或 `{"@": "hello"}` |
| 直接值 | 常量标量/数组裸写 | `42`、`"hello"`、`true`、`[1,2,3]` |
| `$datetime` 等 | CLR 类型标记（仅用于已映射的运行时类型） | `{"$datetime": "2024-01-15T10:30:45Z"}` |
| `$const` | 常量字典（仅字典类型常量使用） | `{"$const": {"a": 1}}` |
| `<op>` | 二元运算：`{"<op>": [Left, Right]}` | `{"==": [{"#": "Age"}, {"@": 18}]}`、`{"contains": [{"#": "Name"}, "a"]}` |
| `&` | 逻辑与（AND） | `{"&": [...]}` |
| `\|` | 逻辑或（OR） | `{"\|": [...]}` |
| `!` | 逻辑非（NOT） | `{"!": <expr>}` |
| `$fn` / `$agg` | 普通函数 / 聚合函数 | `{"$fn": ["SUM", {"#": "Price"}]}`、`{"$agg": ["COUNT", {"#": "Id"}]}` |
| `$query` / `$table` / `$join` / `$cte` 等 | 查询与数据源片段 | `{"$query": {"$table": "..."}, "where": {...}, "selects": [...]}` |
| `$` 标记的其他特殊表达式 | GenericSql、Unary、ValueSet 等（格式未变） | `{"$": "sql", "key": "DeptSubTree", "arg": {"@": 1001}}` |

> `$const` 仅用于字典类型常量，避免字典中的键被误识别为表达式标记；标量、数组常量直接裸写，`DateTime` 等类型使用 `$datetime` 等类型标记。

### 1.2 操作符映射

二元逻辑运算统一写作 `{"<op>": [Left, Right]}`，`Left` / `Right` 可以是属性引用、常量标量、变量或其他表达式。常量标量直接裸写（如 `18`、`"a"`），变量使用 `{"@": value}`（如 `{"@": 18}`）。比较操作符 `=` 输出为 `==`，`<>` 输出为 `!=`。

| Expr 比较操作符 | 极简格式操作符 `<op>` |
|-----------|-------------|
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

示例：

```json
{"==": [{"#": "Age"}, {"@": 18}]}
{"contains": [{"#": "Name"}, "a"]}
```

值二元运算同样写作 `{"<op>": [Left, Right]}`：

| Expr 值操作符 | 极简格式操作符 `<op>` |
|-----------|-------------|
| `Add` | `+` |
| `Subtract` | `-` |
| `Multiply` | `*` |
| `Divide` | `/` |
| `Modulo` | `%` |
| `Concat` | `\|\|` |

示例：

```json
{"+": [{"#": "X"}, {"@": 1}]}
```

### 1.3 ExprType 类型表格

| ExprType | 说明 | 极简格式 |
|----------|------|---------|
| `And` | 逻辑 AND 表达式组合 | `{"&": [...]}` |
| `Delete` | 删除片段，表示 DELETE 语句 | `$delete` |
| `Foreign` | 外键 EXISTS 表达式 | `{"$":"foreign",...}` |
| `Function` | 函数调用表达式 | 普通函数 `{"$fn":[FunctionName,args...]}`；聚合函数 `{"$agg":[FunctionName,args...]}` |
| `GenericSql` | 通过委托或注册生成的 SQL 片段 | `{"$":"sql","key":...,"arg":...}` |
| `Lambda` | Lambda 会被解析为内部表达式 | - |
| `LogicBinary` | 逻辑二元表达式（比较运算） | `{"==":[Left,Right]}`、`{"!=":[...]}`、`{">=":[...]}`、`{"in":[...]}`... |
| `Not` | 逻辑 NOT 表达式 | `{"!": <expr>}` |
| `Or` | 逻辑 OR 表达式组合 | `{"\|": [...]}` |
| `OrderByItem` | ORDER BY 项 | 内联 `{"field":...,"asc":bool}` |
| `Property` | 属性（列）引用表达式 | `{"#": "Name"}` |
| `Query` | 查询块，表示单个 SELECT 查询 | `$query` |
| `SelectItem` | Select 项，用于 SELECT 列定义 | 内联 `{"alias":...,"value":...}` |
| `Table` | 表片段，表示单表或子查询引用 | `$table` |
| `TableJoin` | 表连接片段，表示 JOIN 子句 | `$join` |
| `Unary` | 一元表达式（如 DISTINCT, -a 等） | `{"$":"unary",...}` |
| `Update` | 更新片段，表示 UPDATE 语句 | `$update` |
| `Value` | 值表达式 | 常量标量/数组裸写；变量 `{"@": value}`；字典常量 `{"$const": {...}}`；类型标记 `{"$datetime":...}` |
| `ValueBinary` | 值二元表达式（算术或串联） | `{"+":[Left,Right]}`、`{"-":[Left,Right]}`、`{"*":[Left,Right]}`、`{"/":[Left,Right]}`、`{"%":[Left,Right]}`、`{"\|\|":[Left,Right]}` |
| `ValueSet` | 值集合表达式（用于 IN 或 CONCAT） | `{"$":"set",...}` |

## 2. 常见表达式示例

### 2.1 属性引用（PropertyExpr）

```json
{"#": "Name"}
{"#": "u.Name"}
```

`"u.Name"` 中的点号会拆分为表别名 `u` 与属性名 `Name`。

### 2.2 值表达式（ValueExpr）

**常量值（`IsConst=true`）：**

常量标量直接裸写：

```json
42
"hello"
true
[1,2,3]
```

只有字典类型常量使用 `$const`：

```json
{"$const": {"a": 1}}
{"$const": {}}
```

已映射的非基础值类型会使用带类型标记的包装格式，以便反序列化时恢复原始 CLR 类型：

```json
{"$datetime": "2024-01-15T10:30:45Z"}
{"$datetimeoffset": "2024-01-15T10:30:45+08:00"}
{"$timespan": "01:00:00"}
{"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}
{"$bytes": "AQID/w=="}
```

**变量值（`IsConst=false`）：**

```json
{"@": 42}
{"@": "variableName"}
```

对于变量值，同样会在 `@` 内使用类型包装：

```json
{"@": {"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}}
{"@": {"$bytes": "AQID/w=="}}
```

当前仅对以下已映射运行时类型使用类型包装：

- `DateTime` -> `$datetime`
- `DateTimeOffset` -> `$datetimeoffset`
- `TimeSpan` -> `$timespan`
- `Guid` -> `$guid`
- `byte[]` -> `$bytes`

### 2.3 逻辑二元表达式（LogicBinaryExpr）

```json
{"==": [{"#": "Age"}, {"@": 18}]}
{"contains": [{"#": "Name"}, "a"]}
```

常量标量直接裸写（如 `{"==": [{"#": "Age"}, 18]}`），变量使用 `{"@": value}`（如 `{"@": 18}`）。

### 2.4 值二元表达式（ValueBinaryExpr）

```json
{"+": [{"#": "X"}, {"@": 1}]}
```

### 2.5 AND 表达式（AndExpr）

```json
{
  "&": [
    {"==": [{"#": "Status"}, {"@": "Pending"}]},
    {">=": [{"#": "TotalAmount"}, {"@": 300}]}
  ]
}
```

### 2.6 OR 表达式（OrExpr）

```json
{
  "|": [
    {"==": [{"#": "Status"}, {"@": "Pending"}]},
    {"==": [{"#": "Status"}, {"@": "Closed"}]}
  ]
}
```

### 2.7 NOT 表达式（NotExpr）

```json
{
  "!": {"==": [{"#": "IsActive"}, {"@": false}]}
}
```

### 2.8 SQL 片段（SqlSegment）

`QueryExpr` 是单个查询块，所有子句与 `$query` 标记同级，`$query` 的值表示数据源（表、子查询、CTE 或 `null`）。

**TableExpr：**

```json
{"$table": "LiteOrm.Tests.Models.TestUser"}
```

**TableExpr 带参数：**

```json
{
  "$table": "LiteOrm.Tests.Models.TestUser",
  "tableArgs": ["2024", "01"],
  "alias": "u"
}
```

**说明：** `QueryExpr` 使用 `$query` 作为标记，`$query` 的值是数据源（`TableExpr`、子查询或 CTE），查询子句与 `$query` 同级。查询片段只输出非默认值：`Joins`、`GroupBys`、`OrderBys`、`Selects`、`SetBranches` 为空时不输出，`Where`、`Having`、`Alias` 为 `null` 或空字符串时不输出，`Skip`、`Take` 为 `0` 时不输出，`SetOperator` 为 `UnionAll` 时不输出；`$query` 节点标记始终保留，`Source` 为 `null` 时写作 `"$query": null`。

**QueryExpr：**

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


### 2.9 WHERE 条件

筛选条件 `where` 是 `QueryExpr` 的属性，与 `$query`、`joins` 同级，没有独立的 `$where` 片段：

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

不指定表时 `$query` 写成 `null`，由实体类型回填。

### 2.10 ORDER BY 表达式（QueryExpr）

```json
{
  "$query": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "orderBys": [
    {"field": {"#": "TotalAmount"}, "asc": false},
    {"field": {"#": "CreatedTime"}, "asc": false}
  ]
}
```

### 2.11 分页表达式（QueryExpr）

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

### 2.12 CTE 表达式（CommonTableExpr）

`$cte` 的值是 CTE 定义查询块，使用 `$query` 标记；`alias` 与 `$cte` 同级。后续同别名引用压缩为 `{"$cte":"Alias"}`：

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

### 2.13 更新表达式（UpdateExpr）

`$update` 的值是目标表 `TableExpr`（使用 `$table` 标记），`sets` 与 `where` 与 `$update` 同级：

```json
{
  "$update": {"$table": "LiteOrm.Tests.Models.TestUser"},
  "sets": [{"Name": {"@": "newName"}}],
  "where": {"==": [{"#": "Id"}, {"@": 1}]}
}
```

## 3. 完整查询示例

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

**说明：**

- 序列化默认输出极简格式。
- 反序列化按照本文描述的极简格式读取。

## 4. FunctionExpr 额外说明

`FunctionExpr` 统一使用 `{"$fn": [FunctionName, arg1, ...]}`（普通函数）或 `{"$agg": [FunctionName, arg1, ...]}`（聚合函数）：数组第一个元素是函数名，后续元素依次是参数；零参数函数只写函数名。

### 示例

```json
{"$fn": ["SUM", {"#": "Price"}]}
{"$agg": ["COUNT", {"#": "Id"}]}
{"$fn": ["NOW"]}
{"$fn": ["COALESCE", {"#": "Name"}, "N/A"]}
```

`IsAggregate` 由标记表达：聚合函数使用 `$agg`，普通函数使用 `$fn`。

### 阅读提示

- **数组第一个元素是函数名**，其余元素是参数。
- 零参数函数写成 `{"$fn": ["NOW"]}`。
- 聚合函数使用 `$agg`，普通函数使用 `$fn`。

## 5. 兼容格式说明

历史版本格式用于兼容历史数据或旧客户端提交的 JSON，仅在反序列化时兼容读取；序列化只输出本文描述的极简格式，新代码统一使用极简格式。全部表达式类型的完整格式对比如下（“同左”表示该类型格式未变更）：

| ExprType | 极简格式（当前） | 兼容格式（兼容历史版本，仅兼容读取） |
|----------|------------------|--------------------------------|
| `And` | `{"&":[...]}` | `{"$and":[...]}`、`{"$":"and","items":[...]}` |
| `Or` | `{"\|":[...]}` | `{"$or":[...]}`、`{"$":"or","items":[...]}` |
| `Not` | `{"!": <expr>}` | 同左；`{"$":"not","operand": <expr>}` |
| `LogicBinary` | `{"<op>":[Left,Right]}` | `{"$":"<op>","left":Left,"right":Right}`、`{"$":"logic","operator":"Equal","left":Left,"right":Right}`（`Operator` 也可为枚举数字） |
| `ValueBinary` | `{"<op>":[Left,Right]}`（`+` `-` `*` `/` `%` `\|\|`） | `{"$":"<op>","left":Left,"right":Right}`、`{"$":"bin","operator":"Add","left":Left,"right":Right}` |
| `Function` | 普通 `{"$fn":[FunctionName,args...]}`；聚合 `{"$agg":[FunctionName,args...]}` | `{"$":"func","<Name>":[args],"isAggregate":true}`、`{"$":"func","functionName":Name,"args":[args],"isAggregate":bool}` |
| `Property` | `{"#":"u.Name"}` | `{"$":"prop","propertyName":"Name"}` |
| `Value` | 常量标量/数组裸写；变量 `{"@":value}`；字典常量 `{"$const":{...}}`；CLR 类型标记 `{"$datetime":...}` 等 | `{"$":"value","value":value,"isConst":true}`（或 `false`）、`{"$":"const","value":value}` |
| `Unary` | `{"$":"unary",...}` | 同左（格式未变更） |
| `GenericSql` | `{"$":"sql","key":...,"arg":...}` | 同左（格式未变更） |
| `ValueSet` | `{"$":"set","list":[...]}` | `{"$":"set","joinType":"List","items":[...]}` |
| `Foreign` | `{"$":"foreign",...}` | 同左（格式未变更） |
| `Table` | `{"$table":"Type.Name","alias":...,"tableArgs":[...]}` | `{"$":"table","type":"Type.Name","alias":...}` |
| `TableJoin` | `{"$join": <Table>, "on":..., "joinType":...}` | `{"$":"join","source":...,"on":...,"joinType":...}` |
| `OrderByItem` | 内联 `{"field":...,"asc":bool}` | `{"$":"orderbyitem","field":...,"asc":bool}` |
| `Query` | `{"$query": <Source>, "joins":[...], "where":..., "groupBys":[...], "having":..., "orderBys":[...], "skip":0, "take":10, "selects":[...], "setBranches":[...], "setOperator":"UnionAll", "alias":...}` | 仅支持当前格式 |
| `SelectItem` | 内联 `{"alias":...,"value":...}` | `{"$":"selectitem","alias":...,"value":...}` |
| `Delete` | `{"$delete": <Table>, "where":...}` | `{"$":"delete",...}` |
| `Update` | `{"$update": {"$table":"..."}, "sets":[{"Name":<Value>}], "where":...}` | 仅支持当前格式 |
| `CommonTable` | `{"$cte": {"$query": ...}, "alias":"..."}`；别名引用 `{"$cte":"Alias"}` | 仅支持当前格式 |
| `Lambda` | 解析为内部表达式，不直接输出 | `-` |

> 8.3.0 起查询片段只支持 `$query` 单节点格式，旧的分层 `$from`/`$group`/`$having`/`$orderBy`/`$section`/`$select` 与 `nextSelects`/`setType` 不再读取；标量表达式仍保留上表列出的历史兼容读取。

## 相关链接

- [返回目录](../README.md)
- [表达式扩展](./expression-extension.md)
