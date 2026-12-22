namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 技能目录：合并内置技能与自定义技能，按名称提供目录与内容读取。
    /// </summary>
    internal sealed class LiteOrmMcpSkills
    {
        private const string BasicSkillName = "liteorm-basic";

        private const string BasicSkillContent = """
            # LiteOrm MCP 查询技能（客户端只读）

            本技能面向通过 MCP 客户端查询 LiteOrm 数据的 AI，覆盖接入、元数据发现、Expr JSON、普通查询、动态查询、集合运算与错误排查。仅执行只读查询，不涉及 LiteOrm 类库开发、服务端配置、数据写入或自定义服务调用。

            ## 1. 接入与鉴权

            - Streamable HTTP：连接部署方提供的 MCP 端点（通常为 `http://host:5000/mcp` 或 HTTPS）。
            - 鉴权可选：按部署要求携带 `X-Api-Key: <api-key>` 或 `Authorization: Bearer <ticket>`。
            - 无法直接连接 HTTP 端点时，可用 `liteorm-cli mcp serve --remote <uri>` 启动本地 stdio 代理。
            - 默认只读：查询工具可用；写工具与 `liteorm_service_invoke` 通常不在工具列表中，不要尝试调用。

            ## 2. 推荐查询流程

            1. 发现实体：调用 `liteorm_list_entities`（可用 `keyword` / `dataSource` 过滤），获取 `entityType`、`viewType`、`tableName`、主键等。
            2. 查看结构：调用 `liteorm_describe_entity`（`entity` 传 `entityType` 或 `viewType`），获取 `columns[].propertyName`、主键、关联表、索引等；需要关系图时调用 `liteorm_describe_entity_relations`。
            3. 优先使用 `viewType`：查询类工具会自动优先使用对应视图类型，因此通常传基础实体 `entityType` 即可读取视图关联列；但属性名必须以 `liteorm_describe_entity` 返回的 `propertyName` 为准。
            4. 构造并校验表达式：先按本技能第 5 节的极简 Expr JSON 格式构造，再用 `liteorm_validate_expr` 校验语法与实体存在性（不校验列名）。
            5. 执行查询：普通查询用 `liteorm_query`，计数用 `liteorm_count`，按主键读取用 `liteorm_get`，自定义投影/聚合/分组/JOIN/CTE/集合运算用 `liteorm_query_dynamic`。
            6. 处理结果与错误：工具失败时 `isError=true`，按 `structuredContent` 中的 `errorCode`、`field`、`hint` 修正后重试；`output_too_large` 时减少列或行数。

            ## 3. 只读工具与资源

            ### 3.1 工具

            | 工具 | 必填参数 | 可选参数 | 返回 |
            |-|-|-|-|
            | `liteorm_list_entities` | 无 | `keyword`、`dataSource` | `entities[]`：`entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`columnCount`、`primaryKeyColumns`；元数据读取失败记录在 `skipped[]` |
            | `liteorm_describe_entity` | `entity` | 无 | `entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`syncTable`、`columns[]`（`propertyName`/`columnName`/`propertyType`/`description`/`dbType`/`mode`、主键/自增/计算列/时间戳/索引/唯一/可空/长度/默认值、`hasExpression`、`hasConstantFilter`）、`primaryKeyColumns`、`identityColumn`、`timestampColumn`、`insertableColumns`、`updatableColumns`、`joins[]`、`indexes[]` |
            | `liteorm_describe_entity_relations` | `entity` | 无 | `entityType`、`viewType`、`forward[]`、`reverse[]`；每条边含 `sourceEntity`、`targetEntity`、`keyPairs[]`（`sourcePropertyName`/`targetPropertyName`） |
            | `liteorm_validate_expr` | `expr` | `entity`、`mode` | `valid`、`exprType`、`error?` |
            | `liteorm_query` | `entity` | `filter`、`orderBy`、`skip`、`take`、`tableArgs`、`includeTotal` | `items`、`count`、`total?`、`skip`、`take` |
            | `liteorm_query_dynamic` | `entity`、`selectExpr` | `resultType`、`tableArgs`、`includeTotal` | `items`、`count`、`total?`、`skip`、`take` |
            | `liteorm_count` | `entity` | `filter`、`tableArgs` | `count` |
            | `liteorm_get` | `entity`、`id` | `tableArgs` | `found`、`entity?` |
            | `liteorm_list_skills` | 无 | 无 | `skills[]`：`name`、`title`、`description`、`mimeType` |
            | `liteorm_get_skill` | `name` | 无 | `name`、`title`、`description`、`mimeType`、`content` |

            `liteorm_validate_expr` 的 `mode`：
            - `query`（默认）：允许完整 SELECT 查询片段及函数；`expr` 可以是 LogicExpr，也可以是 `$select` 等完整查询片段。
            - `minimum`：仅基础值/逻辑/排序/分页，不允许函数。
            - `any`：仅反序列化校验，不校验节点类型。
            - 校验只检查语法/结构及可选实体是否存在，不检查列名；列名对照 `liteorm_describe_entity` 的 `columns[].propertyName`。

            `liteorm_query` 参数：
            - `entity`：实体或视图名；解析后优先使用对应 `viewType`。
            - `filter`：LogicExpr JSON（条件本身，不要包 `$from`/`Where`）；不传表示无过滤。
            - `orderBy`：字符串 `"CreatedAt:desc,CustomerName"`，或数组 `[{"field":"CreatedAt","descending":true}]`；字段名按实体/视图属性校验，未知字段报错并列出可用字段。
            - `skip`：默认 0。
            - `take`：默认并截断到服务端 `MaxRows`（默认 200）；返回的 `take` 为实际生效值。
            - `includeTotal`：为 `true` 时额外返回匹配筛选条件的 `total`（多一次 count 开销）。
            - `tableArgs`：分表表名参数数组。
            - 返回 `items` 为 camelCase 行对象数组，`count` 为当页行数。

            `liteorm_query_dynamic` 参数与约定：
            - `entity`：查询实体或视图；解析后优先使用 `viewType`。
            - `selectExpr`：完整 `SelectExpr` JSON（对象或 JSON 字符串），必须至少包含一个 `Selects` 投影项；列引用使用 `propertyName`。
            - `resultType`：省略、空白、自定义 DTO/实体名或未知类型时调用字典模式，`items` 为按列名/别名索引的对象数组；仅基础标量类型白名单（如 `string`/`int`/`decimal`/`bool`/`long`/`DateTime`/`Guid`，C# 别名、`System.*` 简单名或 CLR 全名，大小写不敏感）时返回标量数组，且 `Selects` 必须恰好一项，只读取结果集第 0 列。
            - `Section` 分页：根 `$select` 的源片段中设置 `$section`（`Skip`/`Take`）；未设置时自动附加 `Section(0, MaxRows)`，已有 `Section` 时 `take` 截断到 `MaxRows`。
            - `includeTotal`：按根查询 `Where` 条件统计 `total`；`count` 为当页行数。
            - 投影项总数（含所有 `NextSelects` 分支的 `Selects`）不能超过 `MaxSelectItems`（默认 64）。
            - 所有数据工具与资源读取输出序列化后不能超过 `MaxOutputCharacters`（默认 1,000,000），超限返回 `output_too_large` 而不截断。

            `liteorm_get`：`id` 单主键传标量（数字/字符串等），复合主键按 `primaryKeyColumns` 顺序传数组（如 `[1, "SKU001"]`）；返回 `found` 与 `entity`。

            `liteorm_count`：`entity` + 可选 `filter`/`tableArgs`，返回 `count`。

            ### 3.2 资源

            | URI | 内容 |
            |-|-|
            | `liteorm://entities` | 实体目录摘要（等同 `liteorm_list_entities`） |
            | `liteorm://entities/{entity}` | 实体结构（等同 `liteorm_describe_entity`） |
            | `liteorm://relations/{entity}` | 实体正向/反向关联关系（等同 `liteorm_describe_entity_relations`） |
            | `liteorm://expr-format` | Expr 极简格式示例（`text/plain`） |
            | `liteorm://skills` | 技能目录摘要（等同 `liteorm_list_skills`） |
            | `liteorm://skills/{name}` | 指定技能文本内容（`text/markdown`） |

            资源读取失败（实体或技能不存在）返回 MCP `Invalid params` 错误；读取输出超过 `MaxOutputCharacters` 返回 `output_too_large`。

            ## 4. 调用示例

            `liteorm_query`：

            ```json
            {
              "name": "liteorm_query",
              "arguments": {
                "entity": "Order",
                "filter": {
                  "&": [
                    {"==": [{"#": "Status"}, {"@": "Paid"}]},
                    {"contains": [{"#": "OrderNo"}, {"@": "A2026"}]}
                  ]
                },
                "orderBy": [{"field": "CreatedAt", "descending": true}],
                "skip": 0,
                "take": 10,
                "includeTotal": true
              }
            }
            ```

            `liteorm_query_dynamic`（动态投影，默认字典结果）：

            ```json
            {
              "name": "liteorm_query_dynamic",
              "arguments": {
                "entity": "Order",
                "selectExpr": {
                  "$select": {
                    "$section": {
                      "$orderBy": {
                        "$from": null,
                        "where": {"==": [{"#": "Status"}, {"@": "Paid"}]}
                      },
                      "orderBys": [{"field": {"#": "Amount"}, "asc": false}],
                      "skip": 0,
                      "take": 20
                    }
                  },
                  "selects": [
                    {"alias": "OrderNo", "value": {"#": "OrderNo"}},
                    {"alias": "Amount", "value": {"#": "Amount"}}
                  ]
                },
                "includeTotal": true
              }
            }
            ```

            指定基础标量 `resultType`（如 `"string"`）时只投影一列，`items` 为标量数组。

            ## 5. Expr JSON 极简格式完整参考

            ### 5.1 基本规则

            - 使用属性名，不使用数据库列名；先通过 `liteorm_describe_entity` 获取 `columns[].propertyName`。
            - 带表别名的属性写作 `{"#":"u.Name"}`（点号前为别名，后为属性名）。
            - 运行期外部值优先用 `{"@": value}` 参数化；常量可直接裸写 `42`、`"abc"`、`true`、`[1,2,3]`、`null`。
            - 字典常量写作 `{"$const": {...}}`。
            - 类型化值：`DateTime`、`DateTimeOffset`、`TimeSpan`、`Guid`、`byte[]` 使用类型标记，避免退化为字符串。
            - 二元运算固定为 `{"<op>":[Left,Right]}`，复杂运算通过嵌套表达。
            - `filter` 只放条件 LogicExpr，不要把排序/分页塞进 `filter`。
            - 只生成极简格式；历史格式仅兼容读取。

            ### 5.2 标记与值

            | 标记 | 含义 | 示例 |
            |-|-|-|
            | `#` | 属性引用 | `{"#":"Name"}`、`{"#":"u.Name"}` |
            | `@` | 变量值（参数化） | `{"@":42}`、`{"@":"alice"}`、`{"@":null}` |
            | 直接值 | 常量标量/数组/`null` | `42`、`"abc"`、`true`、`[1,2,3]`、`null` |
            | `$const` | 字典常量 | `{"$const":{"a":1}}` |
            | `$datetime` / `$datetimeoffset` | 日期时间常量 | `{"$datetime":"2024-01-15T10:30:45Z"}` |
            | `$timespan` / `$guid` / `$bytes` | 时长/GUID/Base64 字节常量 | `{"$guid":"6f9619ff-8b86-d011-b42d-00c04fc964ff"}` |
            | `&` / `\|` / `!` | 逻辑与/或/非 | `{"&":[...]}`、`{"\|":[...]}`、`{"!":<expr>}` |
            | `$fn` / `$agg` | 普通函数/聚合函数 | `{"$fn":["ToUpper",{"#":"Name"}]}`、`{"$agg":["COUNT",{"#":"Id"}]}` |
            | `$` | 特殊表达式标记 | `{"$":"unary","Distinct":...}`、`{"$":"set","list":[...]}`、`{"$":"orderbyitem",...}` |

            类型化值也可包裹在变量中：`{"@":{"$datetime":"2024-01-15T10:30:45Z"}}`、`{"@":{"$guid":"..."}}`、`{"@":{"$bytes":"AQID/w=="}}`。

            ### 5.3 操作符

            逻辑/比较操作符（`LogicBinaryExpr`）：

            | 操作符 | 含义 | 示例 |
            |-|-|-|
            | `==` / `!=` | 等于/不等于 | `{"==":[{"#":"Status"},{"@":"Pending"}]}` |
            | `>` / `>=` / `<` / `<=` | 比较 | `{">=":[{"#":"Age"},{"@":18}]}` |
            | `in` / `notin` | 属于/不属于集合或子查询 | `{"in":[{"#":"Status"},{"@":["Pending","Paid"]}]}` |
            | `like` / `notlike` | LIKE 模式匹配（模式自带通配符） | `{"like":[{"#":"Name"},{"@":"A%"}]}` |
            | `contains` / `notcontains` | 包含/不包含子串（自动加通配符并转义） | `{"contains":[{"#":"Name"},{"@":"adm"}]}` |
            | `startswith` / `endswith` | 前缀/后缀匹配 | `{"startswith":[{"#":"Code"},{"@":"SO"}]}` |
            | `notstartswith` / `notendswith` | 非前缀/非后缀匹配 | `{"notendswith":[{"#":"Code"},{"@":"X"}]}` |
            | `regexp` / `notregexp` | 正则匹配/不匹配 | `{"regexp":[{"#":"Code"},{"@":"^[A-Z]{2}[0-9]+$"}]}` |

            特殊写法：
            - `IS NULL` / `IS NOT NULL`：与 `null` 比较，如 `{"==":[{"#":"DeletedAt"},null]}`、`{"!=":[{"#":"DeletedAt"},null]}`。
            - `BETWEEN`：用 `>=` 和 `<=` 通过 `&` 组合。
            - `IN` 子查询：右侧可放完整 `$select` 片段，如 `{"in":[{"#":"DeptId"},{"$select":{"$from":{"$table":"MyApp.Models.Department"}},"selects":[{"value":{"#":"Id"}}]}]}`。

            值运算操作符（`ValueBinaryExpr`）：

            | 操作符 | 含义 | 示例 |
            |-|-|-|
            | `+` / `-` / `*` / `/` / `%` | 加减乘除取余 | `{"+":[{"#":"Age"},{"@":1}]}` |
            | `\|\|` | 字符串连接 | `{"\|\|":[{"#":"FirstName"}," ",{"#":"LastName"}]}` |

            字符串拼接推荐使用 `{"||":[...]}` 或 `{"$fn":["Concat",...]}`，不要依赖 `+`。

            ### 5.4 逻辑组合、函数与特殊表达式

            - 逻辑与：`{"&":[cond1, cond2, ...]}`；逻辑或：`{"|":[cond1, cond2, ...]}`；逻辑非：`{"!":cond}`。
            - 普通函数：`{"$fn":["函数名", arg1, arg2, ...]}`；聚合函数：`{"$agg":["函数名", arg1, ...]}`。
            - `DISTINCT` 参数：`{"$":"unary","Distinct":<expr>}`，如 `{"$agg":["COUNT",{"$":"unary","Distinct":{"#":"Id"}}]}`。
            - 集合/列表参数：`{"$":"set","list":[...]}` 或 `{"$":"set","concat":[...]}`。
            - 排序项：`{"field":<expr>,"asc":false}`（省略 `Asc` 表示升序）；窗口排序项可写 `{"$":"orderbyitem","field":<expr>,"asc":true}`。
            - 标量 `Max` / `Min` 用 `$fn`（生成 GREATEST/LEAST，SQLite 为 max/min）；聚合 `MAX` / `MIN` 用 `$agg`。
            - 动态 SQL 片段 `{"$":"sql","key":"...","arg":{...}}` 需服务端预先注册 key，MCP 不提供任意 SQL，未注册时不要使用。
            - 外键 EXISTS `{"$":"foreign",...}` 结构复杂，不建议手写。

            ### 5.5 查询片段

            查询片段节点（用于 `liteorm_query_dynamic` 的 `selectExpr` 及 `liteorm_validate_expr` 的 `query` 模式；`filter` 只接受 LogicExpr）：

            | 节点 | 极简 JSON 形状 |
            |-|-|
            | 表 `TableExpr` | `{"$table":"MyApp.Models.User","tableArgs":["202601"],"alias":"u"}`（`TableArgs`/`Alias` 可省略） |
            | FROM | `{"$from": <TableExpr 或 null>, "joins":[...], "where": <LogicExpr>}`（`Joins`、`Where` 可省略） |
            | JOIN 项 | `{"$join": <TableExpr>, "on": <LogicExpr>, "joinType":"Inner"}`；`JoinType` 默认 `Left`，可选 `Inner`/`Left`/`Right`/`Full`/`Cross` |
            | GROUP BY | `{"$group": <源片段>, "groupBys":[<ValueTypeExpr>, ...]}` |
            | HAVING | `{"$having": <源片段>, "having": <LogicExpr>}` |
            | SELECT | `{"$select": <源片段>, "selects":[{"alias":"...","value":<ValueTypeExpr>}, ...]}` |
            | ORDER BY | `{"$orderBy": <源片段>, "orderBys":[{"field":<ValueTypeExpr>,"asc":false}, ...]}` |
            | SECTION | `{"$section": <源片段>, "skip":0, "take":10}` |
            | CTE 定义 | `{"$cte": <SelectExpr>, "alias":"ActiveUsers"}`；后续引用写作 `{"$cte":"ActiveUsers"}` |

            约定：
            - `$select` 的值是源片段，`Selects` 与 `$select` 同级，不要把 `Selects` 放进 `$select` 内部。
            - 不指定表时 `$from` 的值写 `null`，或将 `$table` 省略；MCP 动态查询省略 `$table` 时默认使用 `entity` 解析出的查询类型（优先 `viewType`）。显式指定 `$table` 时使用 `liteorm_list_entities` 返回的基础实体 `fullName`。
            - `Where` 属于 `FromExpr`，与 `$from`、`Joins` 同级；不存在独立的 `$where` 节点。
            - 多层片段通过各层 `$标记` 的键值嵌套，外层自身属性与 `$标记` 同级。

            JOIN 示例（条件 → 排序 → 分页 + 关联表投影）：

            ```json
            {
              "$select": {
                "$section": {
                  "$orderBy": {
                    "$from": {
                      "$table": "MyApp.Models.Order",
                      "alias": "o"
                    },
                    "joins": [
                      {
                        "$join": {"$table": "MyApp.Models.Customer", "alias": "c"},
                        "on": {"==": [{"#":"o.CustomerId"}, {"#":"c.Id"}]},
                        "joinType": "Left"
                      }
                    ],
                    "where": {"==": [{"#":"o.Status"}, {"@":"Paid"}]}
                  },
                  "orderBys": [{"field": {"#":"o.CreatedAt"}, "asc": false}],
                  "skip": 0,
                  "take": 20
                }
              },
              "selects": [
                {"alias": "OrderNo", "value": {"#":"o.OrderNo"}},
                {"alias": "CustomerName", "value": {"#":"c.Name"}}
              ]
            }
            ```

            分组与 HAVING 示例：

            ```json
            {
                "$select": {
                  "$having": {
                    "$group": {
                      "$from": null,
                      "where": {"==": [{"#":"Status"}, {"@":"Paid"}]}
                    },
                    "groupBys": [{"#":"CustomerId"}]
                  },
                  "having": {">": [{"$agg": ["COUNT", {"#":"Id"}]}, {"@": 1}]}
                },
              "selects": [
                {"alias": "CustomerId", "value": {"#":"CustomerId"}},
                {"alias": "OrderCount", "value": {"$agg": ["COUNT", {"#":"Id"}]}}
              ]
            }
            ```

            窗口函数示例：

            ```json
            {
              "$select": {"$from": null, "where": {"==": [{"#":"Status"}, {"@":"Paid"}]}},
              "selects": [
                {"alias": "OrderNo", "value": {"#":"OrderNo"}},
                {
                  "alias": "RunningAmount",
                  "value": {
                    "$fn": [
                      "Over",
                      {"$agg": ["SUM", {"#":"Amount"}]},
                      {"$": "set", "list": [{"#":"CustomerId"}]},
                      {"$": "set", "list": [{"$":"orderbyitem","field":{"#":"CreatedAt"},"asc":true}]}
                    ]
                  }
                }
              ]
            }
            ```

            CTE 示例（`$cte` 首次完整定义并带 `Alias`，后续用 `{"$cte":"ActiveUsers"}` 仅按别名引用）：

            ```json
            {
              "$select": {
                "$from": {
                  "$cte": {
                    "$select": {
                      "$from": null,
                      "where": {"==": [{"#":"Status"}, {"@":1}]}
                    },
                    "selects": [
                      {"alias":"Id", "value":{"#":"Id"}},
                      {"alias":"Name", "value":{"#":"Name"}}
                    ]
                  },
                  "alias": "ActiveUsers"
                }
              },
              "selects": [{"alias":"Name", "value":{"#":"Name"}}]
            }
            ```
            CTE 完整定义可放在 `$from` 或 `$join` 的源片段位置；后续引用写 `{"$from":{"$cte":"ActiveUsers"}}` 或在子查询/`$join` 中使用 `{"$cte":"ActiveUsers"}`。同别名且定义相等时自动去重，同别名但定义不同会报错。

            ### 5.6 NextSelects 集合运算

            `SelectExpr.NextSelects` 用于在同一个动态查询中追加集合运算分支，支持 `UNION ALL`、`UNION`、`INTERSECT`、`EXCEPT`（Oracle 的 `EXCEPT` 映射为 `MINUS`）。

            JSON 形状：
            - 根 `SelectExpr` 包含 `$select`、`Selects`，以及可选的 `NextSelects` 数组。
            - `NextSelects` 每个元素都是一个完整的 `SelectExpr`（包含自己的 `$select` 源片段和 `Selects`），并带 `SetType` 属性。
            - `SetType` 取值（字符串，大小写不敏感）：`UnionAll`（默认值，省略时为 `UnionAll`）、`Union`、`Intersect`、`Except`；表示当前分支与前一个查询之间的集合运算符。
            - 各分支的投影列数量、顺序和类型必须兼容；分支的 `$table` 使用完整实体类型名，并显式指定 `$from`。
            - 分页 `Section` 放在根查询源片段中；每个分支不要单独设置 `Section`。
            - 所有分支的 `Selects` 投影项总数计入 `MaxSelectItems`；输出仍受 `MaxOutputCharacters` 限制。
            - `liteorm_validate_expr` 的 `query` 模式可校验包含 `NextSelects` 的完整 `SelectExpr`；`includeTotal` 只按根查询的 `Where` 统计。

            示例：订单编号与退款编号合并（`UNION ALL`），再排除调整单编号（`EXCEPT`）：

            ```json
            {
              "name": "liteorm_query_dynamic",
              "arguments": {
                "entity": "Order",
                "selectExpr": {
                  "$select": {
                    "$section": {
                      "$from": {"$table": "MyApp.Models.Order"},
                      "skip": 0,
                      "take": 50
                    }
                  },
                  "selects": [
                    {"alias": "Code", "value": {"#": "OrderNo"}}
                  ],
                  "nextSelects": [
                    {
                      "$select": {
                        "$from": {"$table": "MyApp.Models.Refund"}
                      },
                      "selects": [
                        {"alias": "Code", "value": {"#": "RefundNo"}}
                      ],
                      "setType": "UnionAll"
                    },
                    {
                      "$select": {
                        "$from": {"$table": "MyApp.Models.Adjustment"}
                      },
                      "selects": [
                        {"alias": "Code", "value": {"#": "AdjustmentNo"}}
                      ],
                      "setType": "Except"
                    }
                  ]
                }
              }
            }
            ```

            多分支链按数组顺序依次组合：`第一分支 + SetType1 + 第二分支 + SetType2 + 第三分支 ...`。分页 `$section` 放在根查询源片段中，MCP 会按整体结果截断；当前 SQL 生成不支持在集合运算根/分支中设置 `OrderBy`（会生成在 UNION 之前），如需排序请在客户端处理或改用单查询。

            ### 5.7 内置函数参考

            函数名大小写不敏感；未注册函数透传为 `函数名(参数)`，需目标数据库支持。

            聚合函数（`$agg`）：

            | 函数名 | 参数 | 说明 |
            |-|-|-|
            | `COUNT` | `expr`（如 `{"#":"Id"}` 或常量 `1`） | 计数；`DISTINCT` 用 `{"$":"unary","Distinct":<expr>}` 包裹 |
            | `SUM` / `AVG` | `expr` | 求和/平均值 |
            | `MAX` / `MIN` | `expr` | 聚合最大值/最小值（标量 `Max`/`Min` 用 `$fn`） |
            | `StringAgg` | `expr, separator, [orderBy]` | 字符串聚合（LISTAGG/GROUP_CONCAT/STRING_AGG） |

            日期时间函数（`$fn`）：

            | 函数名 | 参数 | 说明 |
            |-|-|-|
            | `Now` / `Today` | 无 | 当前时间戳/当前日期 |
            | `AddSeconds` / `AddMinutes` / `AddHours` / `AddDays` / `AddMonths` / `AddYears` | `dateExpr, amount` | 日期加减；负数表示减 |
            | `DateDiffSeconds` / `DateDiffMinutes` / `DateDiffHours` / `DateDiffDays` / `DateDiffMilliseconds` | `endExpr, startExpr` | 返回 `end - start` 的时间差 |
            | `TotalSeconds` / `TotalMinutes` / `TotalHours` / `TotalDays` / `TotalMilliseconds` | `timeSpanExpr` | TimeSpan 转总时长 |
            | `Format` | `value, format` | 按 .NET/C# 格式字符串格式化 |

            字符串、正则与数学函数（`$fn`）：

            | 函数名 | 说明 |
            |-|-|
            | `ToLower` / `ToUpper` / `Trim` / `TrimStart` / `TrimEnd` | 大小写转换与去空白/字符 |
            | `IndexOf` / `Substring` / `Remove` / `Length` / `Char` / `Concat` | 子串位置、截取、取左侧、长度、字符编码、拼接 |
            | `REGEXP_LIKE` / `REGEXP_REPLACE` / `REGEXP_SUBSTR` / `REGEXP_INSTR` / `REGEXP_COUNT` | 正则匹配/替换/提取/位置/计数；跨方言优先用 `regexp` 操作符 |
            | `Pow` / `Ceiling` / `Truncate` / `Log` / `Log10` / `Atan2` | 幂、向上取整、截断、对数、反正切 |
            | `Max` / `Min`（标量） | GREATEST / LEAST（SQLite 为 max/min） |
            | `Abs` / `Round` / `Floor` / `Sqrt` / `Sin` / `Cos` / `Tan` / `Exp` / `Sign` 等 | 标准 SQL 同名函数透传 |
            | `CASE` | 条件分支：`条件1, 结果1, [条件2, 结果2, ...], [ELSE结果]` |

            JSON 函数（`$fn`）：

            | 函数名 | 说明 |
            |-|-|
            | `JsonExtract` / `JsonValue` / `JsonQuery` | 提取 JSON 节点/标量/子文档 |
            | `JsonContains` | 判断 JSON 是否包含候选（MySQL/PostgreSQL） |
            | `JsonObject` / `JsonArray` | 构造 JSON 对象/数组 |
            | `IsJson` | 校验合法 JSON |

            PostgreSQL 专用函数：`ANY(array)`、`array_to_string`、`array_append`、`jsonb_contains`、`jsonb_extract_path`、`jsonb_extract_path_text`、`jsonb_build_object`、`jsonb_build_array`（数组参数用 `{"@":[...]}` 绑定）。

            窗口函数（`$fn` + `Over`）：

            - 统一格式：`{"$fn":["Over", 窗口函数, 分区列表, 排序列表?, frame?]}`；分区/排序列表使用 `{"$":"set","list":[...]}`。
            - `RowsBetween` / `RangeBetween`：`begin [, end]`；`null` 为无边界，负数 `-n` 为 `n PRECEDING`，`0` 为 `CURRENT ROW`，正数 `n` 为 `n FOLLOWING`；两参数生成 `BETWEEN begin AND end`。
            - `ROW_NUMBER` / `RANK` / `DENSE_RANK` / `LAG` / `LEAD` / `NTILE` / `FIRST_VALUE` / `LAST_VALUE` 等作为普通 `$fn` 配合 `Over` 使用。
            - 窗口/聚合函数通常用于 `$select` 投影或 `HAVING`；`liteorm_query.filter` 是 WHERE 行级条件，不能直接放聚合函数。

            ## 6. 限制、错误与排查

            - `MaxRows`：`liteorm_query` 的 `take` 与 `liteorm_query_dynamic` 的 `Section.Take` 默认/上限为服务端 `MaxRows`（默认 200）。
            - `MaxSelectItems`：动态查询投影项总数（含 `NextSelects` 所有分支）上限，默认 64。
            - `MaxOutputCharacters`：所有数据工具与资源读取输出字符上限，默认 1,000,000；超限返回 `output_too_large`，应减少列或行数，不要截断后继续。
            - 工具错误返回 `isError=true`，`structuredContent` 为 `McpToolError { errorCode, message, hint?, field? }`：
              - `invalid_argument`：参数缺失/类型错/JSON 解析失败；检查 `field` 与 `hint`。
              - `not_found`：实体/服务/方法/技能不存在；先用 `liteorm_list_entities` 等确认名称。
              - `forbidden`：权限不足；不要盲目重试。
              - `tool_disabled`：服务端 `ToolFilter` 未允许该工具；只读场景不要调用写工具。
              - `output_too_large`：输出超限；减少投影列、收窄查询或降低 `take`。
              - `ambiguous` / `operation_not_allowed` / `internal_error`：按消息与 `hint` 修正。
            - 字段非法或列不存在：确认使用 `propertyName` 而非 `columnName`，核对 `liteorm_describe_entity`，别名引用写成 `{"#":"u.Name"}`。
            - `liteorm_validate_expr` 通过但仍报字段错误：校验只检查语法/结构，不校验列名；需对照实体元数据核对属性名。
            - `liteorm_query_dynamic` 报投影项超限：减少 `Selects`（包括 `NextSelects` 分支）的投影项。
            - `includeTotal` 开销较大：仅在需要总数时设为 `true`，大表可改用 `liteorm_count` 单独计数。
            - 分表实体查询需传 `tableArgs`（或动态查询在 `$table` 中设置 `TableArgs`）。
            - 只读场景不要调用 `liteorm_insert`、`liteorm_update`、`liteorm_delete`、`liteorm_update_where`、`liteorm_service_invoke`；技能目录可通过 `liteorm_list_skills` 获取。
            """;

        private readonly IReadOnlyList<LiteOrmMcpSkillDefinition> _skills;
        private readonly Dictionary<string, LiteOrmMcpSkillDefinition> _skillsByName;

        public LiteOrmMcpSkills(LiteOrmMcpOptions options)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            var merged = new Dictionary<string, LiteOrmMcpSkillDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var skill in CreateBuiltInSkills())
                merged[skill.Name] = skill;
            foreach (var skill in options.Skills)
            {
                if (string.IsNullOrWhiteSpace(skill.Name))
                    throw new ArgumentException("Custom MCP skill name is required.", nameof(options));
                if (skill.Name.Contains('/', StringComparison.Ordinal))
                    throw new ArgumentException($"Custom MCP skill name '{skill.Name}' cannot contain '/'.", nameof(options));
                if (skill.Handler is null && skill.Content is null)
                    throw new ArgumentException($"Custom MCP skill '{skill.Name}' must specify Content or Handler.", nameof(options));
                merged[skill.Name] = skill;
            }

            _skills = merged.Values.ToList();
            _skillsByName = _skills.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        }

        public SkillListResponse List()
        {
            return new SkillListResponse
            {
                Skills = _skills.Select(skill => new SkillSummaryDto
                {
                    Name = skill.Name,
                    Title = skill.Title,
                    Description = skill.Description,
                    MimeType = skill.MimeType,
                }).ToList(),
            };
        }

        public LiteOrmMcpSkillDefinition Get(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new McpToolException("invalid_argument", "Argument 'name' is required.", "Provide a skill name from liteorm_list_skills.", "name");
            if (!_skillsByName.TryGetValue(name, out var skill))
                throw new McpToolException("not_found", $"Unknown skill: {name}", "Use liteorm_list_skills to discover available skills.", "name");
            return skill;
        }

        public async ValueTask<string> GetContentAsync(LiteOrmMcpSkillDefinition skill, IServiceProvider? services, CancellationToken cancellationToken)
        {
            if (skill.Handler is not null)
            {
                return await skill.Handler(new LiteOrmMcpSkillContext(skill.Name, services), cancellationToken).ConfigureAwait(false)
                    ?? string.Empty;
            }
            return skill.Content ?? string.Empty;
        }

        private static IEnumerable<LiteOrmMcpSkillDefinition> CreateBuiltInSkills()
        {
            yield return new LiteOrmMcpSkillDefinition
            {
                Name = BasicSkillName,
                Title = "LiteOrm MCP Basic Usage",
                Description = "Basic workflow for schema discovery, Expr validation, querying, and safely using write or service tools.",
                Content = BasicSkillContent,
            };
        }
    }
}
