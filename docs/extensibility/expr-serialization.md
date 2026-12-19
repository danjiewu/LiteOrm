# Expr JSON 序列化格式

LiteOrm 的 `ExprJsonConverter` 默认输出**极简格式**：二元运算直接以操作符作为键，常量标量/数组裸写，变量用 `@`。

为了更容易学习，建议按这个顺序阅读：

1. 先看“核心标记说明”，认识 `# / @ / $where / $fn` 这些基础标记。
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
| `$where` / `$from` / `$orderby` / `$section` / `$table` / `$join` / `$group` / `$having` / `$select` 等 | SqlSegment 查询结构片段（格式未变） | `{"$where": {"$from": {"$table": "..."}}, "Where": {...}}` |
| `$` 标记的其他特殊表达式 | GenericSql、Unary、ValueSet 等（格式未变） | `{"$": "sql", "Key": "DeptSubTree", "Arg": {"@": 1001}}` |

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
| `From` | From 片段，表示数据源（表或视图） | `$from` |
| `Function` | 函数调用表达式 | 普通函数 `{"$fn":[FunctionName,args...]}`；聚合函数 `{"$agg":[FunctionName,args...]}` |
| `GenericSql` | 通过委托或注册生成的 SQL 片段 | `{"$":"sql","Key":...,"Arg":...}` |
| `GroupBy` | 分组片段，表示 GROUP BY 子句 | `$group` |
| `Having` | Having 片段，表示 HAVING 条件 | `$having` |
| `Lambda` | Lambda 会被解析为内部表达式 | - |
| `LogicBinary` | 逻辑二元表达式（比较运算） | `{"==":[Left,Right]}`、`{"!=":[...]}`、`{">=":[...]}`、`{"in":[...]}`... |
| `Not` | 逻辑 NOT 表达式 | `{"!": <expr>}` |
| `Or` | 逻辑 OR 表达式组合 | `{"\|": [...]}` |
| `OrderBy` | 排序片段，表示 ORDER BY 子句 | `$orderby` |
| `OrderByItem` | ORDER BY 项 | 内联 `{"Field":...,"Asc":bool}` |
| `Property` | 属性（列）引用表达式 | `{"#": "Name"}` |
| `Section` | 分页片段，表示 LIMIT/OFFSET 子句 | `$section` |
| `Select` | 选择片段，表示 SELECT 查询 | `$select` |
| `SelectItem` | Select 项，用于 SELECT 列定义 | 内联 `{"Alias":...,"Value":...}` |
| `Table` | 表片段，表示单表或子查询引用 | `$table` |
| `TableJoin` | 表连接片段，表示 JOIN 子句 | `$join` |
| `Unary` | 一元表达式（如 DISTINCT, -a 等） | `{"$":"unary",...}` |
| `Update` | 更新片段，表示 UPDATE 语句 | `$update` |
| `Value` | 值表达式 | 常量标量/数组裸写；变量 `{"@": value}`；字典常量 `{"$const": {...}}`；类型标记 `{"$datetime":...}` |
| `ValueBinary` | 值二元表达式（算术或串联） | `{"+":[Left,Right]}`、`{"-":[Left,Right]}`、`{"*":[Left,Right]}`、`{"/":[Left,Right]}`、`{"%":[Left,Right]}`、`{"\|\|":[Left,Right]}` |
| `ValueSet` | 值集合表达式（用于 IN 或 CONCAT） | `{"$":"set",...}` |
| `Where` | 筛选片段，表示 WHERE 条件 | `$where` |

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

这类表达式最容易看花，因为它们通常会一层层把 `From -> Where -> OrderBy -> Section` 串起来。阅读时建议先看最外层标记，再看其 `Source` 或同层属性。

`$where` / `$from` / `$orderby` / `$section` / `$table` / `$join` 等 SqlSegment 片段的外层格式保持不变。

**TableExpr：**

```json
{"$table": "LiteOrm.Tests.Models.TestUser"}
```

**TableExpr 带参数：**

```json
{
  "$table": "LiteOrm.Tests.Models.TestUser",
  "TableArgs": ["2024", "01"],
  "Alias": "u"
}
```

**说明：** `FromExpr` 使用 `$from` 作为标记，内部直接包含 `TableExpr`（`$table`）和 `Joins`。

**FromExpr：**

```json
{
  "$from": {
    "$table": "LiteOrm.Tests.Models.TestUser",
    "TableArgs": ["2024", "01"],
    "Alias": "u"
  },
  "Joins": []
}
```

### 2.9 WHERE 表达式（WhereExpr）

```json
{
  "$where": {"$from": {"$table": "LiteOrm.Tests.Models.TestUser"}},
  "Where": {
    "&": [
      {"==": [{"#": "Status"}, {"@": "Pending"}]},
      {">=": [{"#": "TotalAmount"}, {"@": 300}]}
    ]
  }
}
```

### 2.10 ORDER BY 表达式（OrderByExpr）

```json
{
  "$orderby": {
    "$where": {"$from": {"$table": "LiteOrm.Tests.Models.TestUser"}}
  },
  "OrderBys": [
    {"Field": {"#": "TotalAmount"}, "Asc": false},
    {"Field": {"#": "CreatedTime"}, "Asc": false}
  ]
}
```

### 2.11 分页表达式（SectionExpr）

```json
{
  "$section": {
    "$orderby": {...},
    "OrderBys": [
      {"Field": {"#": "CreatedTime"}, "Asc": false}
    ]
  },
  "Skip": 0,
  "Take": 10
}
```

## 3. 完整查询示例

```json
{
  "$section": {
    "$orderby": {
      "$where": {"$from": {"$table": "LiteOrm.Tests.Models.TestUser"}},
      "Where": {
        "&": [
          {"==": [{"#": "Status"}, {"@": "Pending"}]},
          {">=": [{"#": "TotalAmount"}, {"@": 300}]},
          {"contains": [{"#": "DepartmentName"}, {"@": "Operations"}]}
        ]
      },
      "OrderBys": [
        {"Field": {"#": "TotalAmount"}, "Asc": false},
        {"Field": {"#": "CreatedTime"}, "Asc": false}
      ]
    }
  },
  "Skip": 0,
  "Take": 5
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
| `And` | `{"&":[...]}` | `{"$and":[...]}`、`{"$":"and","Items":[...]}` |
| `Or` | `{"\|":[...]}` | `{"$or":[...]}`、`{"$":"or","Items":[...]}` |
| `Not` | `{"!": <expr>}` | 同左；`{"$":"not","Operand": <expr>}` |
| `LogicBinary` | `{"<op>":[Left,Right]}` | `{"$":"<op>","Left":Left,"Right":Right}`、`{"$":"logic","Operator":"Equal","Left":Left,"Right":Right}`（`Operator` 也可为枚举数字） |
| `ValueBinary` | `{"<op>":[Left,Right]}`（`+` `-` `*` `/` `%` `\|\|`） | `{"$":"<op>","Left":Left,"Right":Right}`、`{"$":"bin","Operator":"Add","Left":Left,"Right":Right}` |
| `Function` | 普通 `{"$fn":[FunctionName,args...]}`；聚合 `{"$agg":[FunctionName,args...]}` | `{"$":"func","<Name>":[args],"IsAggregate":true}`、`{"$":"func","FunctionName":Name,"Args":[args],"IsAggregate":bool}` |
| `Property` | `{"#":"u.Name"}` | `{"$":"prop","PropertyName":"Name"}` |
| `Value` | 常量标量/数组裸写；变量 `{"@":value}`；字典常量 `{"$const":{...}}`；CLR 类型标记 `{"$datetime":...}` 等 | `{"$":"value","Value":value,"IsConst":true}`（或 `false`）、`{"$":"const","Value":value}` |
| `Unary` | `{"$":"unary",...}` | 同左（格式未变更） |
| `GenericSql` | `{"$":"sql","Key":...,"Arg":...}` | 同左（格式未变更） |
| `ValueSet` | `{"$":"set","List":[...]}` | `{"$":"set","JoinType":"List","Items":[...]}` |
| `Foreign` | `{"$":"foreign",...}` | 同左（格式未变更） |
| `From` | `{"$from": <Source>, "Joins":[...]}` | `{"$":"from","Source": <Source>, "Joins":[...]}` |
| `Table` | `{"$table":"Type.Name","Alias":...,"TableArgs":[...]}` | `{"$":"table","Type":"Type.Name","Alias":...}` |
| `TableJoin` | `{"$join": <Table>, "On":..., "JoinType":...}` | `{"$":"join","Source":...,"On":...,"JoinType":...}` |
| `Where` | `{"$where": <Source>, "Where":...}` | `{"$":"where","Source":...,"Where":...}` |
| `OrderBy` | `{"$orderby": <Source>, "OrderBys":[{"Field":...,"Asc":bool}]}` | `{"$":"orderby","Source":...,"OrderBys":[...]}` |
| `OrderByItem` | 内联 `{"Field":...,"Asc":bool}` | `{"$":"orderbyitem","Field":...,"Asc":bool}` |
| `GroupBy` | `{"$group": <Source>, "GroupBys":[...]}` | `{"$":"group","Source":...,"GroupBys":[...]}` |
| `Having` | `{"$having": <Source>, "Having":...}` | `{"$":"having","Source":...,"Having":...}` |
| `Section` | `{"$section": <Source>, "Skip":0, "Take":10}` | `{"$":"section","Source":...,"Skip":0,"Take":10}` |
| `Select` | `{"$select": <Source>, "Selects":[...]}` | `{"$":"select","Source":...,"Selects":[...]}` |
| `SelectItem` | 内联 `{"Alias":...,"Value":...}` | `{"$":"selectitem","Alias":...,"Value":...}` |
| `Delete` | `{"$delete": <Table>, "Where":...}` | `{"$":"delete",...}` |
| `Update` | `{"$update": <Table>, "Sets":[...], "Where":...}` | `{"$":"update",...}` |
| `CommonTable` | `{"$cte": <Source>, "Alias":...}`；别名引用 `{"$cte":"Alias"}` | `{"$":"cte","Alias":...,"Source":...}` |
| `Lambda` | 解析为内部表达式，不直接输出 | `-` |

> 兼容读取还接受 `$<op>`、`$prop`、`$not`、`$func`、`$value`、`$const` 等 `$` 标记直接跟对象体的写法（语义同上表对应“兼容格式”）；这些写法用于兼容历史版本，仅兼容读取。

## 相关链接

- [返回目录](../README.md)
- [表达式扩展](./expression-extension.md)
