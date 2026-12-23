# LiteOrm 8.3.0 变更说明

## 版本信息

- 版本：8.3.0
- 日期：2026-12-23
- 性质：破坏性变更，不提供查询表达式旧 API、旧类型和旧 JSON 查询格式兼容
- 涉及项目：`LiteOrm`、`LiteOrm.Common`、`LiteOrm.DependencyInjection`、`LiteOrm.Remote`、`LiteOrm.Remote.Server`、`LiteOrm.Mcp`、`LiteOrm.Cli`

## 一、变更概览

8.3.0 将查询表达式从多节点包装链改为单个查询块节点 `QueryExpr`，并移除 `WhereExpr`。原 `SelectExpr`、`FromExpr`、`GroupByExpr`、`HavingExpr`、`OrderByExpr`、`SectionExpr` 承担的查询子句，全部成为 `QueryExpr` 的属性；`Source` 只表示数据源，不再串联查询子句。

同时统一命名：

- `SelectSetType` 改为 `SetOperator`
- `NextSelects` 改为 `SetBranches`
- `SetType` 改为 `SetOperator`
- `ISqlBuilder.BuildSelectSql` 改为 `BuildQuerySql`
- `ISqlBuilder.ToSelectSetTypeSql` 改为 `ToSetOperatorSql`
- `DAOBase.ToSelectExpr` 改为 `ToQueryExpr`

### 其他改进

- **Expr JSON 属性名默认为 camelCase**（`LiteOrm.Common`）：属性名与标记按 camelCase 输出，反序列化忽略大小写。
- **未匹配列不再自动补表别名**（`LiteOrm.Common`）：`PropertyExpr` 与计算列占位符未匹配到列时按原样输出列名，显式表别名仍保留。
- **MCP 支持在线获取技能**（`LiteOrm.Mcp`）：新增 `liteorm_list_skills` / `liteorm_get_skill` 工具及 `liteorm://skills`、`liteorm://skills/{name}` 资源，内置基础技能 `liteorm-basic`（覆盖只读查询与集合运算），并支持通过 `LiteOrmMcpOptions.AddSkill` 扩展或覆盖。
- **Expr JSON 支持集合运算**（`LiteOrm.Common`）：`QueryExpr.SetBranches` 与分支 `SetOperator` 支持极简 JSON 读写；MCP 动态查询支持集合运算并按整体结果分页截断。

## 二、目标模型

```text
QueryExpr : SourceExpr
├─ Source: SourceExpr?              TableExpr | QueryExpr | CommonTableExpr
├─ Joins: List<TableJoinExpr>
├─ Where: LogicExpr?
├─ GroupBys: List<ValueTypeExpr>
├─ Having: LogicExpr?
├─ Selects: List<SelectItemExpr>
├─ OrderBys: List<OrderByItemExpr>
├─ Skip: int
├─ Take: int
├─ SetBranches: List<QueryExpr>
├─ SetOperator: SetOperator
└─ Alias
```

```csharp
public enum SetOperator
{
    UnionAll,
    Union,
    Intersect,
    Except
}
```

`QueryExpr` 保留 `SourceExpr` 继承关系，可作为子查询、CTE 定义、连接表或集合分支的数据源。

## 三、破坏性变更明细

### 3.1 类型删除与新增

删除 `WhereExpr`、`SelectExpr`、`FromExpr`、`GroupByExpr`、`HavingExpr`、`OrderByExpr`、`SectionExpr` 及全部锚点接口；`Where` 统一为 `QueryExpr.Where`，JSON 使用 `where` 字段，不再有独立 `$where` 标记。

删除：

- `WhereExpr`
- `SelectExpr`
- `FromExpr`
- `GroupByExpr`
- `HavingExpr`
- `OrderByExpr`
- `SectionExpr`
- `ISelectAnchor`
- `ISectionAnchor`
- `IOrderByAnchor`
- `IHavingAnchor`
- `IGroupByAnchor`
- `ISourceAnchor`

新增：

- `QueryExpr`
- `SetOperator`

`ExprType` 删除 `Where`、`From`、`GroupBy`、`Having`、`OrderBy`、`Section`、`Select`，新增 `Query`。

### 3.2 扩展方法与签名

- `Select`、`SelectAll`、`SelectMore`、`OrderBy`、`OrderByDesc`、`Section`、`Join`、`Union`、`UnionAll`、`Intersect`、`Except`、`With`、`ToSource` 均围绕 `QueryExpr` 定义。
- `QuerySource.GetQueryExpr()` 与 `QuerySourceExtensions.GetQueryExpr<T>()` 返回 `QueryExpr`。
- `Expr.InitJoins` 参数与返回值改为 `QueryExpr`。
- `IEntityViewService`、`IEntityViewServiceAsync`、`IObjectViewDAO`、`IDataViewDAO` 及相关实现中的 `SelectExpr` 参数改为 `QueryExpr`。
- `Expr.Prop("Id").As("Name")` 仍返回 `SelectItemExpr`；`OrderByItemExpr`、`TableJoinExpr`、`TableExpr`、`CommonTableExpr`、`UpdateExpr`、`DeleteExpr` 保持不变。

### 3.3 SQL 构建接口

```csharp
// 旧
public override void BuildSelectSql(ref SqlValueStringBuilder subSelect, ref ValueStringBuilder result, int indent)

// 新
public override void BuildQuerySql(ref SqlValueStringBuilder subSelect, ref ValueStringBuilder result, int indent)
```

同步修改的方言实现与示例：

- `LiteOrm/SqlBuilder/SqlBuilder.cs`
- `LiteOrm/SqlBuilder/MySqlBuilder.cs`
- `LiteOrm/SqlBuilder/SQLiteBuilder.cs`
- `LiteOrm/SqlBuilder/OracleBuilder.cs`
- `LiteOrm.Demo/Demos/Oracle11gBuilder.cs`

### 3.4 Expr JSON 结构

查询表达式由分层包装改为单个 `$query` 对象。

旧格式示例：

```json
{
  "$select": {
    "$section": {
      "$orderBy": {
        "$from": null,
        "where": {"==": [{"#": "Status"}, {"@": "Pending"}]}
      },
      "orderBys": [{"field": {"#": "CreatedTime"}, "asc": false}],
      "take": 10
    }
  },
  "selects": [{"alias": "Name", "value": {"#": "Name"}}]
}
```

新格式示例：

```json
{
  "$query": null,
  "where": {"==": [{"#": "Status"}, {"@": "Pending"}]},
  "orderBys": [{"field": {"#": "CreatedTime"}, "asc": false}],
  "take": 10,
  "selects": [{"alias": "Name", "value": {"#": "Name"}}]
}
```

集合运算旧字段 `nextSelects`、`setType` 改为 `setBranches`、`setOperator`：

```json
{
  "$query": {"$table": "MyApp.Models.Order"},
  "take": 50,
  "selects": [{"alias": "Code", "value": {"#": "OrderNo"}}],
  "setBranches": [
    {
      "$query": {"$table": "MyApp.Models.Refund"},
      "selects": [{"alias": "Code", "value": {"#": "RefundNo"}}]
    },
    {
      "$query": {"$table": "MyApp.Models.Adjustment"},
      "selects": [{"alias": "Code", "value": {"#": "AdjustmentNo"}}],
      "setOperator": "Except"
    }
  ]
}
```

CTE 定义保持 `{"$cte": <QueryExpr>, "alias":"..."}`，其中 `<QueryExpr>` 使用 `$query` 标记；`$update` 保持 `{"$update": <TableExpr>, "sets":[...], "where":...}`，目标表使用 `$table` 标记。

查询片段只读取新的 `$query` 格式，旧的分层 `$from`、`$group`、`$having`、`$orderBy`、`$section`、`$select` 标记与 `nextSelects`、`setType` 不再兼容读取。标量表达式仍保留原有极简格式与历史兼容读取。

## 四、查询语义与行为变化

1. **投影边界**：`Selects` 非空视为已投影。投影后的 `Where`、`GroupBy`、`Having`、`Select`、`Join`、`OrderBy` 会新建外层 `QueryExpr`，把当前查询块放入 `Source`；`Skip`、`Take` 仍写入当前块。
2. **原地修改**：`Where`、`GroupBy`、`Having`、`Select`、`OrderBy`、`Section`、`Join` 在投影前原地修改当前 `QueryExpr`。复用基础查询时需显式 `Clone()`，避免分支间相互污染。
3. **集合运算**：`Union`、`UnionAll`、`Intersect`、`Except` 将分支追加到 `SetBranches`，并设置分支 `SetOperator`。根集合查询直接渲染原生 `UNION` 等 SQL；集合结果的过滤、分组、排序、分页通过外层 `QueryExpr` 包装。
4. **分支排序分页**：分支自身带 `OrderBys`、`Skip`、`Take` 时，渲染器按需要加括号；不支持的方言在渲染阶段报错。
5. **HAVING 无 GROUP BY**：`GroupBys` 为空、`Having` 非空仍渲染 `HAVING`，支持原有 `From<T>().Having(...)` 场景。
6. **默认投影**：`Selects` 为空表示 `SELECT *`；DAO 的 `ToQueryExpr` 在需要实体列映射时补齐默认列。
7. **SQL 形态**：投影后 `Skip`/`Take` 写入当前查询块，部分原本产生外层 `SELECT * FROM (...) T LIMIT` 的 SQL 会变成单层查询；依赖 SQL 文本的缓存、审计与自定义重写逻辑需要同步检查。
8. **构造器扁平化**：`new QueryExpr(sourceQuery, selects)` 在 `sourceQuery` 未投影且无集合分支时，将 `sourceQuery` 的子句合并到当前块；需要强制嵌套子查询时直接设置 `QueryExpr.Source`。

## 五、调用方迁移示例

### 5.1 构造查询

```csharp
// 旧
var query = new SelectExpr(
    new FromExpr(typeof(User)) { Where = Expr.Prop("Age") > 18 },
    Expr.Prop("Name").As("Name"));

// 新
var query = new QueryExpr(typeof(User))
{
    Where = Expr.Prop("Age") > 18,
    Selects = { Expr.Prop("Name").As("Name") }
};
```

### 5.2 链式查询

```csharp
var query = Expr.From(typeof(User))
    .Where(Expr.Prop("Age") > 18)
    .GroupBy(Expr.Prop("DeptId"))
    .Having(Expr.Prop("Id").Count() > 1)
    .Select(Expr.Prop("DeptId"), Expr.Prop("Id").Count().As("Total"))
    .OrderBy(Expr.Prop("Total").Desc())
    .Section(0, 20);
```

### 5.3 集合运算

```csharp
// 旧
first.NextSelects.Add(second);
second.SetType = SelectSetType.UnionAll;

// 新
second.SetOperator = SetOperator.UnionAll;
first.SetBranches.Add(second);
```

或使用扩展方法：

```csharp
first.UnionAll(second);
```

### 5.4 复用基础查询

```csharp
var baseQuery = new QueryExpr(typeof(User))
{
    Selects = { Expr.Prop("Name").As("Name") }
};

var queryA = baseQuery.Clone().Where(Expr.Prop("Name") == "A");
var queryB = baseQuery.Clone().Where(Expr.Prop("Name") == "B");
```

### 5.5 自定义 SqlBuilder

将 `BuildSelectSql` 重命名为 `BuildQuerySql`，方法体保持不变；将 `ToSelectSetTypeSql` 重命名为 `ToSetOperatorSql`，参数类型改为 `SetOperator`。

## 六、受影响范围

- 表达式与 SQL：`LiteOrm.Common/SqlSegment`、`Expr`、`Converter`、`ExprVisitor`、`QuerySource`
- DAO 与服务：`DAOBase`、`ObjectViewDAO`、`DataViewDAO`、`EntityViewService`、相关接口
- 外围组件：`LiteOrm.Cli`、`LiteOrm.Remote`、`LiteOrm.Remote.Server`、`LiteOrm.Mcp`
- 示例与工具：`LiteOrm.Demo`、`LiteOrm.AotDemo`、`LiteOrm.Benchmark`
- 测试与文档：`LiteOrm.Tests`、`docs`、`skills/liteorm-mcp-cli`

## 七、验证结果

- 全量测试：`2464` 通过，`0` 失败。
- 全解决方案构建：`0` error；`netstandard2.0` 下 `ExprSqlConverter.Expressions.cs:303` 保留 1 条既有可空警告。
- 文档链接与锚点校验：`1296` 条相对链接全部通过。
- 文档更新：`docs/CHANGELOG.md`、`docs/CHANGELOG.en.md` 已添加 8.3.0 条目，相关中英文指南、MCP 技能与资源示例同步更新。
