using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;

namespace LiteOrm.Common
{

    /// <summary>
    /// 表达式 JSON 转换器工厂
    /// </summary>
    public class ExprJsonConverterFactory : JsonConverterFactory
    {
        /// <summary>
        /// 类型名称解析器，用于 JSON 序列化/反序列化时 Type ↔ 名称 的双向转换。
        /// 默认使用 <see cref="DefaultTypeNameResolver"/>，可通过此属性替换为自定义实现。
        /// </summary>
        private static ITypeNameResolver _typeNameResolver = DefaultTypeNameResolver.Instance;

        /// <summary>
        /// 获取或设置类型名称解析器。设置为 null 时抛出 <see cref="ArgumentNullException"/>。
        /// </summary>
        internal static ITypeNameResolver TypeNameResolver
        {
            get => _typeNameResolver;
            set => _typeNameResolver = value ?? throw new ArgumentNullException(nameof(value));
        }

        // 预创建的泛型转换器实例，避免 Activator.CreateInstance + MakeGenericType（AOT 不兼容）
        private static readonly Dictionary<Type, JsonConverter> _converters = new()
        {
            [typeof(Expr)] = new ExprJsonConverter<Expr>(),
            [typeof(LogicExpr)] = new ExprJsonConverter<LogicExpr>(),
            [typeof(ValueTypeExpr)] = new ExprJsonConverter<ValueTypeExpr>(),
            [typeof(SqlSegment)] = new ExprJsonConverter<SqlSegment>(),
            [typeof(SourceExpr)] = new ExprJsonConverter<SourceExpr>(),
            [typeof(SelectExpr)] = new ExprJsonConverter<SelectExpr>(),
            [typeof(SelectItemExpr)] = new ExprJsonConverter<SelectItemExpr>(),
            [typeof(TableExpr)] = new ExprJsonConverter<TableExpr>(),
            [typeof(TableJoinExpr)] = new ExprJsonConverter<TableJoinExpr>(),
            [typeof(FromExpr)] = new ExprJsonConverter<FromExpr>(),
            [typeof(WhereExpr)] = new ExprJsonConverter<WhereExpr>(),
            [typeof(OrderByExpr)] = new ExprJsonConverter<OrderByExpr>(),
            [typeof(OrderByItemExpr)] = new ExprJsonConverter<OrderByItemExpr>(),
            [typeof(SectionExpr)] = new ExprJsonConverter<SectionExpr>(),
            [typeof(GroupByExpr)] = new ExprJsonConverter<GroupByExpr>(),
            [typeof(HavingExpr)] = new ExprJsonConverter<HavingExpr>(),
            [typeof(UpdateExpr)] = new ExprJsonConverter<UpdateExpr>(),
            [typeof(DeleteExpr)] = new ExprJsonConverter<DeleteExpr>(),
            [typeof(CommonTableExpr)] = new ExprJsonConverter<CommonTableExpr>(),
            [typeof(AndExpr)] = new ExprJsonConverter<AndExpr>(),
            [typeof(OrExpr)] = new ExprJsonConverter<OrExpr>(),
            [typeof(NotExpr)] = new ExprJsonConverter<NotExpr>(),
            [typeof(LogicBinaryExpr)] = new ExprJsonConverter<LogicBinaryExpr>(),
            [typeof(GenericSqlExpr)] = new ExprJsonConverter<GenericSqlExpr>(),
            [typeof(ForeignExpr)] = new ExprJsonConverter<ForeignExpr>(),
            [typeof(LambdaExpr)] = new ExprJsonConverter<LambdaExpr>(),
            [typeof(ValueExpr)] = new ExprJsonConverter<ValueExpr>(),
            [typeof(ValueBinaryExpr)] = new ExprJsonConverter<ValueBinaryExpr>(),
            [typeof(UnaryExpr)] = new ExprJsonConverter<UnaryExpr>(),
            [typeof(PropertyExpr)] = new ExprJsonConverter<PropertyExpr>(),
            [typeof(FunctionExpr)] = new ExprJsonConverter<FunctionExpr>()
        };

        /// <summary>
        /// 检查类型是否为 <see cref="Expr"/> 或其子类。
        /// </summary>
        public override bool CanConvert(Type typeToConvert)
        {
            return typeof(Expr).IsAssignableFrom(typeToConvert);
        }

        /// <summary>
        /// 创建针对特定 Expr 子类的泛型转换器。
        /// </summary>
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            // 优先返回预创建实例（AOT 兼容）
            if (_converters.TryGetValue(typeToConvert, out var converter)) return converter;

            // JIT 模式回退：使用反射创建未知类型的转换器
            if (System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
#pragma warning disable IL3050
                return (JsonConverter)Activator.CreateInstance(
                    typeof(ExprJsonConverter<>).MakeGenericType(typeToConvert))!;
#pragma warning restore IL3050
            }

            throw new NotSupportedException(
                $"Type '{typeToConvert}' is not supported for Expr JSON conversion in AOT mode. " +
                $"Register the type in ExprJsonSerializerContext and ExprJsonConverterFactory.");
        }

        /// <summary>
        /// 针对 Expr 及其子类的自定义 JSON 序列化器。
        /// 采用紧凑型设计，支持字面量直接序列化（ValueExpr）和带类型标识符（$）的复杂转换。
        /// </summary>
        private class ExprJsonConverter<T> : JsonConverter<T> where T : Expr
        {
            /// <summary>
            /// 从 <see cref="ExprJsonSerializerContext"/> 获取指定类型的 <see cref="JsonTypeInfo{T}"/>，
            /// 替代反射式 <c>JsonSerializer.Deserialize{T}(ref reader, options)</c> 调用以满足 AOT 兼容性。
            /// </summary>
            private static JsonTypeInfo<TValue> GetTypeInfo<TValue>()
            {
                return (JsonTypeInfo<TValue>)(ExprJsonSerializerContext.Instance.GetTypeInfo(typeof(TValue))
                    ?? throw new InvalidOperationException(
                        $"Type '{typeof(TValue)}' is not registered in ExprJsonSerializerContext."));
            }

            /// <summary>
            /// 从 <see cref="ExprJsonSerializerContext"/> 获取指定运行时类型的 <see cref="JsonTypeInfo"/>，
            /// 用于原生类型（DateTime、Guid 等）的动态反序列化。
            /// </summary>
            private static JsonTypeInfo GetTypeInfo(Type type)
            {
                return ExprJsonSerializerContext.Instance.GetTypeInfo(type)
                    ?? throw new InvalidOperationException(
                        $"Type '{type}' is not registered in ExprJsonSerializerContext.");
            }

            // 维护 C# 操作符与 JSON 短标识的映射
            private static readonly Dictionary<LogicOperator, string> _logicOperatorToJson = new()
            {
                { LogicOperator.Equal, "==" },
                { LogicOperator.NotEqual, "!=" },
                { LogicOperator.GreaterThan, ">" },
                { LogicOperator.GreaterThanOrEqual, ">=" },
                { LogicOperator.LessThan, "<" },
                { LogicOperator.LessThanOrEqual, "<=" },
                { LogicOperator.In, "in" },
                { LogicOperator.NotIn, "notin" },
                { LogicOperator.Like, "like" },
                { LogicOperator.NotLike, "notlike" },
                { LogicOperator.Contains, "contains" },
                { LogicOperator.NotContains, "notcontains" },
                { LogicOperator.StartsWith, "startswith" },
                { LogicOperator.NotStartsWith, "notstartswith" },
                { LogicOperator.EndsWith, "endswith" },
                { LogicOperator.NotEndsWith, "notendswith" },
                { LogicOperator.RegexpLike, "regexp" },
                { LogicOperator.NotRegexpLike, "notregexp" }
            };

            private static readonly Dictionary<ValueOperator, string> _valueOperatorToJson = new()
            {
                { ValueOperator.Add, "+" },
                { ValueOperator.Subtract, "-" },
                { ValueOperator.Multiply, "*" },
                { ValueOperator.Divide, "/" },
                { ValueOperator.Modulo, "%" },
                { ValueOperator.Concat, "||" }
            };

            private static readonly Dictionary<string, LogicOperator> _jsonToLogicOperator = new(StringComparer.OrdinalIgnoreCase);
            private static readonly Dictionary<string, ValueOperator> _jsonToValueOperator = new(StringComparer.OrdinalIgnoreCase);
            private static readonly Dictionary<Type, string> _nativeTypeToJson = new()
            {
                { typeof(DateTime), "datetime" },
                { typeof(DateTimeOffset), "datetimeoffset" },
                { typeof(TimeSpan), "timespan" },
                { typeof(Guid), "guid" },
                { typeof(byte[]), "bytes" }
            };
            private static readonly Dictionary<string, Type> _jsonToNativeType = new(StringComparer.OrdinalIgnoreCase)
            {
                { "datetime", typeof(DateTime) },
                { "datetimeoffset", typeof(DateTimeOffset) },
                { "timespan", typeof(TimeSpan) },
                { "guid", typeof(Guid) },
                { "bytes", typeof(byte[]) }
            };
            // 同一次序列化/反序列化过程中需要跨递归层共享 CTE 定义表，才能实现“首个完整定义 + 后续别名引用”。
            private static readonly AsyncLocal<CommonTableWriteContext?> _writeContext = new();
            private static readonly AsyncLocal<CommonTableReadContext?> _readContext = new();

            static ExprJsonConverter()
            {
                foreach (var kvp in _logicOperatorToJson)
                {
                    _jsonToLogicOperator[kvp.Value] = kvp.Key;
                }
                foreach (var kvp in _valueOperatorToJson)
                {
                    _jsonToValueOperator[kvp.Value] = kvp.Key;
                }
                // 兼容性符号
                _jsonToLogicOperator["="] = LogicOperator.Equal;
                _jsonToLogicOperator["<>"] = LogicOperator.NotEqual;
            }

            public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var context = EnterReadContext();
                try
                {
                    if (reader.TokenType == JsonTokenType.Null) return null;

                    // 非对象直接视为常量值
                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        var constantExpr = new ValueExpr(ReadNative(ref reader, options)) { IsConst = true };
                        return CastResult(constantExpr, typeToConvert);
                    }

                    Expr? result = null;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        string propName = reader.GetString() ?? string.Empty;

                        if (propName == "@")
                        {
                            reader.Read();
                            result = new ValueExpr(ReadNative(ref reader, options)) { IsConst = false };
                        }
                        else if (propName == "#")
                        {
                            reader.Read();
                            string stringValue = reader.GetString() ?? string.Empty;
                            string[] parts = stringValue.Split(['.'], 2, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length == 2)
                                result = Expr.Prop(parts[0], parts[1]);
                            else
                                result = Expr.Prop(stringValue);
                        }
                        else if (propName == "!")
                        {
                            reader.Read();
                            result = new NotExpr(JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>()));
                        }
                        else if (propName == "$const")
                        {
                            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                            {
                                throw new JsonException($"Expected a JSON object for '$const'.");
                            }
                            result = new ValueExpr(ReadNative(ref reader, options)) { IsConst = true };
                        }
                        else if (propName == "$fn" || propName == "$agg")
                        {
                            result = ReadCompactFunction(ref reader, options, propName == "$agg");
                        }
                        else if (propName.StartsWith("$"))
                        {
                            // 读取标识（可能是 "$": "like" 或 "$like": {...}）
                            string? mark = propName == "$" ? null : propName.Substring(1);
                            if (mark is not null && TryResolveNativeType(mark, out var nativeType))
                            {
                                reader.Read();
                                result = new ValueExpr(JsonSerializer.Deserialize(ref reader, GetTypeInfo(nativeType!))) { IsConst = true };
                                continue;
                            }

                            if (mark == null)
                            {
                                reader.Read();
                                mark = reader.GetString()?.ToLower();
                            }

                            if (mark is not null && _jsonToLogicOperator.TryGetValue(mark, out var lbop))
                            {
                                result = ReadLogicBinary(ref reader, options, lbop);
                                break;
                            }
                            else if (mark is not null && _jsonToValueOperator.TryGetValue(mark, out var vbop))
                            {
                                result = ReadValueBinary(ref reader, options, vbop);
                                break;
                            }
                            else if (mark is not null && Enum.TryParse<LogicOperator>(mark, true, out var lbop2))
                            {
                                result = ReadLogicBinary(ref reader, options, lbop2);
                                break;
                            }
                            else if (mark is not null && Enum.TryParse<ValueOperator>(mark, true, out var vbop2))
                            {
                                result = ReadValueBinary(ref reader, options, vbop2);
                                break;
                            }
                            else
                            {
                                // 特殊标识映射
                                if (mark == "bin") { result = ReadValueBinary(ref reader, options); break; }
                                if (mark == "logic") { result = ReadLogicBinary(ref reader, options); break; }
                                if (mark == "and") { result = ReadAndExpr(ref reader, options); break; }
                                if (mark == "or") { result = ReadOrExpr(ref reader, options); break; }
                                if (mark == "set") { result = ReadValueSet(ref reader, options); break; }
                                if (mark == "func") { result = ReadFunction(ref reader, options); break; }
                                if (mark == "prop") { result = ReadProperty(ref reader, options); break; }
                                if (mark == "not") { result = ReadNot(ref reader, options); break; }
                                if (mark == "unary") { result = ReadValueUnary(ref reader, options); break; }
                                if (mark == "sql") { result = ReadSql(ref reader, options); break; }
                                if (mark == "value") { result = ReadValueBody(ref reader, options); break; }
                                if (mark == "const") { result = ReadValueBody(ref reader, options, true); break; }
                                if (mark == "foreign") { result = ReadForeign(ref reader, options); break; }
                                if (mark == "delete") { result = propName != "$" ? new DeleteExpr() { Table = JsonSerializer.Deserialize(ref reader, GetTypeInfo<TableExpr>()) } : new DeleteExpr(); }
                                if (mark == "update") { result = propName != "$" ? new UpdateExpr() { Table = JsonSerializer.Deserialize(ref reader, GetTypeInfo<TableExpr>()) } : new UpdateExpr(); }
                                if (mark == "from") { result = new FromExpr(); }
                                if (mark == "table") { result = new TableExpr(); }
                                if (mark == "join") { result = new TableJoinExpr(); }
                                if (mark == "where") { result = new WhereExpr(); }
                                if (mark == "orderby") { result = new OrderByExpr(); }
                                if (mark == "orderbyitem") { result = new OrderByItemExpr(); }
                                if (mark == "group") { result = new GroupByExpr(); }
                                if (mark == "having") { result = new HavingExpr(); }
                                if (mark == "section") { result = new SectionExpr(); }
                                if (mark == "select") { result = new SelectExpr(); }
                                if (mark == "selectitem") { result = new SelectItemExpr(); }
                                if (mark == "cte") { result = new CommonTableExpr(); }
                                // 对于 SQL 片段类型且是通过简写形式传值（例如 "$table": "Full.Type.Name" 或 "$from": {...}）
                                if (result is SqlSegment segment && propName != "$")
                                {
                                    // 需要先读取属性值的位置
                                    reader.Read();
                                    ReadSqlSegmentProperty(ref reader, segment, propName, options);
                                }
                            }
                        }
                        else if (result is not null)
                        {
                            ReadResultProperty(ref reader, result, propName, options);
                        }
                        else
                        {
                            Expr? compact = TryReadCompactOperator(ref reader, propName, options);
                            if (compact is not null)
                            {
                                result = compact;
                            }
                            else
                            {
                                // 未识别的属性，跳过
                                reader.Read();
                                reader.Skip();
                            }
                        }
                    }

                    return CastResult(ResolveCommonTableReference(result), typeToConvert);
                }
                finally
                {
                    ExitReadContext(context);
                }
            }

            private static T CastResult(Expr? expr, Type typeToConvert)
            {
                if (expr is null) return default!;
                if (expr is T typed) return typed;
                throw new JsonException(
                    $"JSON expression of type '{expr.GetType().Name}' cannot be deserialized to '{typeToConvert.Name}'.");
            }

            private void ReadResultProperty(ref Utf8JsonReader reader, Expr result, string propName, JsonSerializerOptions options)
            {
                reader.Read();
                switch (result)
                {
                    case SqlSegment ss when propName == "Source":
                        ss.Source = JsonSerializer.Deserialize(ref reader, GetTypeInfo<SqlSegment>());
                        break;
                    case WhereExpr we when propName == "Where":
                        we.Where = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                        break;
                    case OrderByExpr obe when propName == "OrderBys":
                        obe.OrderBys.Clear();
                        if (reader.TokenType == JsonTokenType.StartArray)
                        {
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                                ValueTypeExpr? expr = null; bool asc = true;
                                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                                {
                                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                                    if (reader.ValueTextEquals("Field")) { reader.Read(); expr = JsonSerializer.Deserialize(ref reader, GetTypeInfo<ValueTypeExpr>()); }
                                    else if (reader.ValueTextEquals("Asc")) { reader.Read(); asc = reader.GetBoolean(); }
                                    else { reader.Read(); reader.Skip(); }
                                }
                                if (expr is not null) obe.OrderBys.Add(new OrderByItemExpr(expr, asc));
                            }
                        }
                        break;
                    case OrderByItemExpr obi when propName == "Field":
                        obi.Field = JsonSerializer.Deserialize(ref reader, GetTypeInfo<ValueTypeExpr>());
                        break;
                    case OrderByItemExpr obi when propName == "Asc":
                        obi.Ascending = reader.GetBoolean();
                        break;
                    case GroupByExpr gbe when propName == "GroupBys":
                        gbe.GroupBys.Clear();
                        var gList = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<ValueTypeExpr>>());
                        if (gList != null) gbe.GroupBys.AddRange(gList);
                        break;
                    case HavingExpr he when propName == "Having":
                        he.Having = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                        break;
                    case SectionExpr se when propName == "Skip":
                        se.Skip = reader.GetInt32();
                        break;
                    case SectionExpr se when propName == "Take":
                        se.Take = reader.GetInt32();
                        break;
                    case SelectExpr sele when propName == "Selects":
                        ReadSelectItems(ref reader, sele, options);
                        break;
                    case SelectItemExpr sie when propName == "Value":
                        sie.Value = JsonSerializer.Deserialize(ref reader, GetTypeInfo<ValueTypeExpr>());
                        break;
                    case SelectItemExpr sie when propName == "Alias":
                        sie.Alias = reader.GetString();
                        break;
                    case UpdateExpr ue when propName == "Sets":
                        ReadUpdateSets(ref reader, ue, options);
                        break;
                    case UpdateExpr ue when propName == "Where":
                        ue.Where = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                        break;
                    case DeleteExpr de when propName == "Where":
                        de.Where = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                        break;
                    case CommonTableExpr cte when propName == "Alias":
                        cte.Alias = reader.GetString();
                        break;
                    case FromExpr fe when propName == "Joins":
                        if (reader.TokenType == JsonTokenType.StartArray)
                        {
                            fe.Joins.Clear();
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                                var join = JsonSerializer.Deserialize(ref reader, GetTypeInfo<TableJoinExpr>());
                                if (join != null) fe.Joins.Add(join);
                            }
                        }
                        break;
                    case TableExpr te when propName == "Type":
                        te.Type = ExprJsonConverterFactory.TypeNameResolver.GetType(reader.GetString()!);
                        break;
                    case TableExpr te when propName == "Alias":
                        te.Alias = reader.GetString();
                        break;
                    case TableExpr te when propName == "TableArgs":
                        te.TableArgs = JsonSerializer.Deserialize(ref reader, GetTypeInfo<string[]>());
                        break;
                    case TableJoinExpr tje when propName == "Source":
                        tje.Source = JsonSerializer.Deserialize(ref reader, GetTypeInfo<SourceExpr>());
                        break;
                    case TableJoinExpr tje when propName == "JoinType":
                        if (reader.TokenType == JsonTokenType.String && Enum.TryParse<TableJoinType>(reader.GetString(), true, out var jt))
                            tje.JoinType = jt;
                        break;
                    case TableJoinExpr tje when propName == "On":
                        tje.On = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            /// <summary>
            /// 读取 SelectExpr 的 Selects 属性
            /// </summary>
            private void ReadSelectItems(ref Utf8JsonReader reader, SelectExpr sele, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            // 按属性方式反序列化：读取 Name 和 Value 属性
                            string? name = null;
                            ValueTypeExpr? value = null;
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                            {
                                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                                string prop = reader.GetString() ?? string.Empty;
                                reader.Read();
                                if (prop == "Alias")
                                {
                                    name = reader.GetString();
                                }
                                else if (prop == "Value")
                                {
                                    value = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                                }
                                else
                                {
                                    reader.Skip();
                                }
                            }
                            if (value is not null) sele.Selects.Add(new SelectItemExpr(value) { Alias = name });
                        }
                        else
                        {
                            var v = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                            if (v is not null) sele.Selects.Add(new SelectItemExpr(v));
                        }
                    }
                }
            }

            /// <summary>
            /// 读取 UpdateExpr 的 Sets 属性
            /// </summary>
            private void ReadUpdateSets(ref Utf8JsonReader reader, UpdateExpr ue, JsonSerializerOptions options)
            {
                ue.Sets.Clear();
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                        string? prop = null;
                        ValueTypeExpr? val = null;
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                        {
                            if (reader.TokenType != JsonTokenType.PropertyName) continue;
                            prop = reader.GetString();
                            reader.Read();
                            val = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                        }
                        if (prop is not null && val is not null) ue.Sets.Add(new(Expr.Prop(prop), val));
                    }
                }
            }

            /// <summary>
            /// 读取 SQL 片段属性（如 FromExpr 的类型和别名）
            /// </summary>
            private void ReadSqlSegmentProperty(ref Utf8JsonReader reader, SqlSegment ss, string propName, JsonSerializerOptions options)
            {
                // reader 已经在属性值的位置，直接处理
                if (ss is TableExpr te && propName == "$table")
                {
                    string? typeName = reader.GetString();
                    if (!string.IsNullOrEmpty(typeName))
                    {
                        Type? type = ExprJsonConverterFactory.TypeNameResolver.GetType(typeName!);
                        if (type != null) te.Type = type;
                    }
                }
                else if (ss is SqlSegment segment)
                {
                    if (ss is CommonTableExpr cte && propName == "$cte")
                    {
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            cte.Alias = reader.GetString();
                        }
                        else
                        {
                            cte.Source = JsonSerializer.Deserialize(ref reader, GetTypeInfo<SelectExpr>());
                        }
                    }
                    else
                    {
                        segment.Source = JsonSerializer.Deserialize(ref reader, GetTypeInfo<SqlSegment>());
                    }
                }
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            {
                // 顶层和递归层共用同一个上下文，避免嵌套对象重复重置 CTE 已定义状态。
                var context = EnterWriteContext();
                try
                {
                    WriteExpr(writer, value, options);
                }
                finally
                {
                    ExitWriteContext(context);
                }
            }

            private void WriteCompactBinary(Utf8JsonWriter writer, string opMarker, Expr? left, Expr? right, JsonSerializerOptions options)
            {
                writer.WriteStartObject();
                writer.WritePropertyName(opMarker);
                writer.WriteStartArray();
                WriteExpr(writer, left, options);
                WriteExpr(writer, right, options);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            private void WriteExpr(Utf8JsonWriter writer, Expr? value, JsonSerializerOptions options)
            {
                if (value is LambdaExpr lambda)
                {
                    value = lambda.InnerExpr;
                }

                // 优化序列化格式，使用简洁表示法
                switch (value)
                {
                    case null:
                        writer.WriteNullValue();
                        return;
                    case SqlSegment segment:
                        WriteSqlSegment(writer, segment, options);
                        return;
                    case AndExpr andExpr:
                        writer.WriteStartObject();
                        writer.WritePropertyName("&");
                        writer.WriteStartArray();
                        foreach (var item in andExpr) WriteExpr(writer, item, options);
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                        return;
                    case OrExpr orExpr:
                        writer.WriteStartObject();
                        writer.WritePropertyName("|");
                        writer.WriteStartArray();
                        foreach (var item in orExpr) WriteExpr(writer, item, options);
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                        return;
                    case LogicBinaryExpr lb:
                        if (_logicOperatorToJson.TryGetValue(lb.Operator, out var logicOpMark))
                        {
                            WriteCompactBinary(writer, logicOpMark, lb.Left, lb.Right, options);
                            return;
                        }
                        break;
                    case ValueBinaryExpr vb:
                        if (_valueOperatorToJson.TryGetValue(vb.Operator, out var valueOpMark))
                        {
                            WriteCompactBinary(writer, valueOpMark, vb.Left, vb.Right, options);
                            return;
                        }
                        break;
                    case FunctionExpr fe:
                        writer.WriteStartObject();
                        writer.WritePropertyName(fe.IsAggregate ? "$agg" : "$fn");
                        writer.WriteStartArray();
                        if (fe.FunctionName is null) writer.WriteNullValue();
                        else writer.WriteStringValue(fe.FunctionName);
                        foreach (var param in fe.Args) WriteExpr(writer, param, options);
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                        return;
                    case ValueExpr ve:
                        if (ve.Value is Expr innerExpr)
                        {
                            while (innerExpr is ValueExpr veInner && veInner.Value is Expr nestedExpr)
                            {
                                innerExpr = nestedExpr;
                            }
                            JsonSerializer.Serialize(writer, innerExpr, GetTypeInfo<Expr>());
                        }
                        else if (ve.IsConst)
                        {
                            if (ve.Value is IDictionary)
                            {
                                writer.WriteStartObject();
                                writer.WritePropertyName("$const");
                                WriteNative(writer, ve.Value, options);
                                writer.WriteEndObject();
                            }
                            else
                            {
                                // 常量值直接序列化
                                WriteNative(writer, ve.Value, options);
                            }
                        }
                        else
                        {
                            // 变量值使用快捷方式 {"@": value}
                            writer.WriteStartObject();
                            writer.WritePropertyName("@");
                            WriteNative(writer, ve.Value, options);
                            writer.WriteEndObject();
                        }
                        return;
                    case PropertyExpr pe:
                        writer.WriteStartObject();
                        writer.WriteString("#", String.IsNullOrEmpty(pe.TableAlias) ? pe.PropertyName : pe.TableAlias + "." + pe.PropertyName);
                        writer.WriteEndObject();
                        return;
                    case NotExpr ne:
                        writer.WriteStartObject();
                        writer.WritePropertyName("!");
                        WriteExpr(writer, ne.Operand, options);
                        writer.WriteEndObject();
                        return;
                    case UpdateExpr ue:
                        writer.WriteStartObject();
                        writer.WritePropertyName("$update");
                        WriteExpr(writer, ue.Table, options);
                        if (ue.Sets?.Count > 0)
                        {
                            writer.WritePropertyName("Sets");
                            writer.WriteStartArray();
                            foreach (var set in ue.Sets)
                            {
                                writer.WriteStartObject();
                                writer.WritePropertyName(set.Property?.PropertyName ?? string.Empty);
                                JsonSerializer.Serialize(writer, set.Value, GetTypeInfo<ValueTypeExpr?>());
                                writer.WriteEndObject();
                            }
                            writer.WriteEndArray();
                        }
                        if (ue.Where is not null) { writer.WritePropertyName("Where"); WriteExpr(writer, ue.Where, options); }
                        writer.WriteEndObject();
                        return;
                    case DeleteExpr de:
                        writer.WriteStartObject();
                        writer.WritePropertyName("$delete");
                        WriteExpr(writer, de.Table, options);
                        if (de.Where is not null) { writer.WritePropertyName("Where"); WriteExpr(writer, de.Where, options); }
                        writer.WriteEndObject();
                        return;
                }

                // 复杂表达式使用 $标识符
                writer.WriteStartObject();
                string mark = value switch
                {
                    LogicBinaryExpr be => _logicOperatorToJson.TryGetValue(be.Operator, out var symbol) ? symbol : "logic",
                    ValueBinaryExpr be => _valueOperatorToJson.TryGetValue(be.Operator, out var symbol) ? symbol : "bin",
                    ValueSet => "set",
                    NotExpr => "not",
                    UnaryExpr => "unary",
                    GenericSqlExpr => "sql",
                    ForeignExpr => "foreign",
                    TableExpr => "table",
                    TableJoinExpr => "join",
                    FromExpr => "from",
                    WhereExpr => "where",
                    OrderByExpr => "orderby",
                    OrderByItemExpr => "orderbyitem",
                    GroupByExpr => "group",
                    HavingExpr => "having",
                    SectionExpr => "section",
                    SelectExpr => "select",
                    SelectItemExpr => "selectitem",
                    DeleteExpr => "delete",
                    UpdateExpr => "update",
                    _ => value.GetType().Name.Replace("Expr", "").ToLower()
                };
                writer.WritePropertyName("$");
                writer.WriteStringValue(mark);

                switch (value)
                {
                    case LogicBinaryExpr be:
                        writer.WritePropertyName("Operator");
                        writer.WriteStringValue(be.Operator.ToString());
                        writer.WritePropertyName("Left");
                        WriteExpr(writer, be.Left, options);
                        writer.WritePropertyName("Right");
                        WriteExpr(writer, be.Right, options);
                        break;
                    case ValueBinaryExpr be:
                        writer.WritePropertyName("Operator");
                        writer.WriteStringValue(be.Operator.ToString());
                        writer.WritePropertyName("Left");
                        WriteExpr(writer, be.Left, options);
                        writer.WritePropertyName("Right");
                        WriteExpr(writer, be.Right, options);
                        break;
                    case ValueSet set:
                        writer.WritePropertyName(set.JoinType.ToString());
                        writer.WriteStartArray();
                        foreach (var item in set.Items) WriteExpr(writer, item, options);
                        writer.WriteEndArray();
                        break;
                    case NotExpr ne2:
                        if (ne2.Operand is not null)
                        {
                            writer.WritePropertyName("Operand");
                            WriteExpr(writer, ne2.Operand, options);
                        }
                        break;
                    case UnaryExpr ue:
                        writer.WritePropertyName(ue.Operator.ToString());
                        WriteExpr(writer, ue.Operand, options);
                        break;
                    case GenericSqlExpr ge:
                        if (ge.Key is not null) writer.WriteString("Key", ge.Key);
                        if (ge.Arg is not null)
                        {
                            writer.WritePropertyName("Arg");
                            WriteExpr(writer, ge.Arg, options);
                        }
                        break;
                    case ForeignExpr fe:
                        if (fe.Foreign is not null)
                        {
                            writer.WritePropertyName("$");
                            writer.WriteStringValue(ExprJsonConverterFactory.TypeNameResolver.GetName(fe.Foreign));
                        }
                        if (!string.IsNullOrEmpty(fe.Alias))
                        {
                            writer.WritePropertyName("Alias");
                            writer.WriteStringValue(fe.Alias);
                        }
                        if (fe.AutoRelated)
                        {
                            writer.WriteBoolean("AutoRelated", true);
                        }
                        if (fe.InnerExpr is not null)
                        {
                            writer.WritePropertyName("InnerExpr");
                            WriteExpr(writer, fe.InnerExpr, options);
                        }
                        if (fe.TableArgs != null && fe.TableArgs.Length > 0)
                        {
                            writer.WritePropertyName("TableArgs");
                            JsonSerializer.Serialize(writer, fe.TableArgs, GetTypeInfo<string[]>());
                        }
                        break;
                    case OrderByItemExpr oie:
                        writer.WritePropertyName("Field");
                        JsonSerializer.Serialize(writer, oie.Field, GetTypeInfo<ValueTypeExpr?>());
                        writer.WriteBoolean("Asc", oie.Ascending);
                        break;
                    case SelectItemExpr sie:
                        if (!string.IsNullOrEmpty(sie.Alias))
                        {
                            writer.WritePropertyName("Alias");
                            writer.WriteStringValue(sie.Alias);
                        }
                        writer.WritePropertyName("Value");
                        WriteExpr(writer, sie.Value, options);
                        break;
                    case TableJoinExpr tje:
                        if (tje.Source != null)
                        {
                            writer.WritePropertyName("Source");
                            WriteExpr(writer, tje.Source, options);
                        }
                        if (tje.On != null)
                        {
                            writer.WritePropertyName("On");
                            WriteExpr(writer, tje.On, options);
                        }
                        if (tje.JoinType != TableJoinType.Left)
                        {
                            writer.WritePropertyName("JoinType");
                            writer.WriteStringValue(tje.JoinType.ToString());
                        }
                        break;
                }
                writer.WriteEndObject();
            }

            private static readonly Dictionary<Type, string> _typeToMark = new Dictionary<Type, string>
            {
                { typeof(FromExpr), "from" },
                { typeof(TableExpr), "table" },
                { typeof(TableJoinExpr), "join" },
                { typeof(WhereExpr), "where" },
                { typeof(OrderByExpr), "orderby" },
                { typeof(GroupByExpr), "group" },
                { typeof(HavingExpr), "having" },
                { typeof(SectionExpr), "section" },
                { typeof(SelectExpr), "select" },
                { typeof(DeleteExpr), "delete" },
                { typeof(UpdateExpr), "update" },
                { typeof(CommonTableExpr), "cte" }
            };

            /// <summary>
            /// 写入 SQL 片段
            /// </summary>
            private void WriteSqlSegment(Utf8JsonWriter writer, SqlSegment value, JsonSerializerOptions options)
            {
                if (value == null) { writer.WriteNullValue(); return; }

                if (value is CommonTableExpr cte && TryWriteCommonTableAliasOnly(writer, cte))
                {
                    return;
                }

                writer.WriteStartObject();

                string mark = _typeToMark.TryGetValue(value.GetType(), out string? m) ? (m ?? string.Empty) : value.GetType().Name.Replace("Expr", "").ToLower();
                writer.WritePropertyName("$" + mark);
                if (value is TableExpr te)
                {
                    writer.WriteStringValue(te.Type is not null ? ExprJsonConverterFactory.TypeNameResolver.GetName(te.Type) : null);
                }
                else
                {
                    JsonSerializer.Serialize(writer, value.Source, GetTypeInfo<SqlSegment?>());
                }

                switch (value)
                {
                    case SelectExpr sele:
                        if (sele.Selects?.Count > 0)
                        {
                            writer.WritePropertyName("Selects");
                            writer.WriteStartArray();
                            foreach (var item in sele.Selects)
                            {
                                // 优化序列化格式：SelectItemExpr 使用属性方式序列化 Alias 和 Value
                                writer.WriteStartObject();
                                if (!string.IsNullOrEmpty(item.Alias))
                                {
                                    writer.WritePropertyName("Alias");
                                    writer.WriteStringValue(item.Alias);
                                }
                                writer.WritePropertyName("Value");
                                WriteExpr(writer, item.Value, options);
                                writer.WriteEndObject();
                            }
                            writer.WriteEndArray();
                        }
                        break;
                    case TableExpr te2:
                        if (te2.TableArgs != null && te2.TableArgs.Length > 0)
                        {
                            writer.WritePropertyName("TableArgs");
                            JsonSerializer.Serialize(writer, te2.TableArgs, GetTypeInfo<string[]>());
                        }
                        if (!String.IsNullOrEmpty(te2.Alias))
                        {
                            writer.WritePropertyName("Alias");
                            writer.WriteStringValue(te2.Alias);
                        }
                        break;
                    case TableJoinExpr tje:
                        if (tje.On != null)
                        {
                            writer.WritePropertyName("On");
                            WriteExpr(writer, tje.On, options);
                        }
                        if (tje.JoinType != TableJoinType.Left)
                        {
                            writer.WritePropertyName("JoinType");
                            writer.WriteStringValue(tje.JoinType.ToString());
                        }
                        break;
                    case WhereExpr we:
                        if (we.Where is not null) { writer.WritePropertyName("Where"); WriteExpr(writer, we.Where, options); }
                        break;
                    case OrderByExpr obe:
                        if (obe.OrderBys?.Count > 0)
                        {
                            writer.WritePropertyName("OrderBys");
                            writer.WriteStartArray();
                            foreach (var ob in obe.OrderBys)
                            {
                                writer.WriteStartObject();
                                writer.WritePropertyName("Field");
                                WriteExpr(writer, ob.Field, options);
                                if (ob.Ascending != true)
                                {
                                    writer.WritePropertyName("Asc");
                                    writer.WriteBooleanValue(ob.Ascending);
                                }
                                writer.WriteEndObject();
                            }
                            writer.WriteEndArray();
                        }
                        break;
                    case GroupByExpr gbe:
                        if (gbe.GroupBys?.Count > 0)
                        {
                            writer.WritePropertyName("GroupBys");
                            writer.WriteStartArray();
                            foreach (var gb in gbe.GroupBys)
                            {
                                WriteExpr(writer, gb, options);
                            }
                            writer.WriteEndArray();
                        }
                        break;
                    case HavingExpr he:
                        if (he.Having is not null) { writer.WritePropertyName("Having"); WriteExpr(writer, he.Having, options); }
                        break;
                    case SectionExpr se:
                        if (se.Skip != 0) writer.WriteNumber("Skip", se.Skip);
                        if (se.Take != 0) writer.WriteNumber("Take", se.Take);
                        break;
                    case FromExpr fe:
                        if (fe.Joins?.Count > 0)
                        {
                            writer.WritePropertyName("Joins");
                            writer.WriteStartArray();
                            foreach (var join in fe.Joins) JsonSerializer.Serialize(writer, join, GetTypeInfo<TableJoinExpr>());
                            writer.WriteEndArray();
                        }
                        break;
                    case CommonTableExpr commonTable:
                        if (!string.IsNullOrEmpty(commonTable.Alias))
                        {
                            writer.WritePropertyName("Alias");
                            writer.WriteStringValue(commonTable.Alias);
                        }
                        break;
                }
                writer.WriteEndObject();
            }

            private bool TryWriteCommonTableAliasOnly(Utf8JsonWriter writer, CommonTableExpr cte)
            {
                if (string.IsNullOrEmpty(cte.Alias))
                {
                    return false;
                }

                string alias = cte.Alias ?? string.Empty;
                var context = _writeContext.Value;
                if (context == null)
                {
                    return false;
                }

                if (!context.Definitions.TryGetValue(alias, out var existing))
                {
                    if (cte.Source == null)
                    {
                        throw new InvalidOperationException($"CTE '{cte.Alias}' is referenced before its definition is serialized.");
                    }

                    // 首次出现必须输出完整定义，并登记下来供后续同名引用压缩成 alias-only。
                    context.Definitions.Add(alias, cte.Source);
                    return false;
                }

                if (cte.Source != null && !Equals(existing, cte.Source))
                {
                    throw new InvalidOperationException($"CTE '{cte.Alias}' has multiple different definitions.");
                }

                writer.WriteStartObject();
                writer.WritePropertyName("$cte");
                writer.WriteStringValue(cte.Alias);
                writer.WriteEndObject();
                return true;
            }

            private Expr? ResolveCommonTableReference(Expr? result)
            {
                if (result is not CommonTableExpr cte || string.IsNullOrEmpty(cte.Alias))
                {
                    return result;
                }

                var context = _readContext.Value;
                if (context == null)
                {
                    return result;
                }

                string alias = cte.Alias ?? string.Empty;
                if (!context.Definitions.TryGetValue(alias, out var existing))
                {
                    if (cte.Source == null)
                    {
                        throw new JsonException($"CTE '{cte.Alias}' is referenced before its definition is deserialized.");
                    }

                    // 第一次读到完整定义时登记原始 SelectExpr，后续 alias-only 节点再按它克隆恢复。
                    context.Definitions.Add(cte.Alias ?? string.Empty, cte.Source);
                    return cte;
                }

                if (cte.Source == null)
                {
                    // alias-only JSON 只带别名；这里补回一份克隆后的定义，避免多个节点共享同一实例。
                    cte.Source = (SelectExpr)existing.Clone();
                    return cte;
                }

                if (!Equals(existing, cte.Source))
                {
                    throw new JsonException($"CTE '{cte.Alias}' has multiple different definitions.");
                }

                return cte;
            }

            private static CommonTableWriteContext EnterWriteContext()
            {
                var context = _writeContext.Value ?? new CommonTableWriteContext();
                context.Depth++;
                _writeContext.Value = context;
                return context;
            }

            private static void ExitWriteContext(CommonTableWriteContext context)
            {
                context.Depth--;
                if (context.Depth == 0)
                {
                    _writeContext.Value = null;
                }
            }

            private static CommonTableReadContext EnterReadContext()
            {
                var context = _readContext.Value ?? new CommonTableReadContext();
                context.Depth++;
                _readContext.Value = context;
                return context;
            }

            private static void ExitReadContext(CommonTableReadContext context)
            {
                context.Depth--;
                if (context.Depth == 0)
                {
                    _readContext.Value = null;
                }
            }

            private sealed class CommonTableWriteContext
            {
                public int Depth { get; set; }

                public Dictionary<string, SelectExpr> Definitions { get; } = new(StringComparer.Ordinal);
            }

            private sealed class CommonTableReadContext
            {
                public int Depth { get; set; }

                public Dictionary<string, SelectExpr> Definitions { get; } = new(StringComparer.Ordinal);
            }

            private object? ReadNative(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.String:
                        return reader.GetString();
                    case JsonTokenType.Number:
                        if (reader.TryGetInt32(out int i)) return i;
                        else if (reader.TryGetInt64(out long l)) return l;
                        else if (reader.TryGetDecimal(out decimal d)) return d;
                        else return reader.GetDouble();
                    case JsonTokenType.True:
                        return true;
                    case JsonTokenType.False:
                        return false;
                    case JsonTokenType.Null:
                        return null;
                    case JsonTokenType.StartObject:
                        return ReadObjectNative(ref reader, options);
                    case JsonTokenType.StartArray:
                        return ReadArrayNative(ref reader, options);
                    default:
                        return JsonSerializer.Deserialize(ref reader, GetTypeInfo<object>());
                }
            }

            private object? ReadObjectNative(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                var dict = new Dictionary<string, object?>();
                if (!reader.Read()) return dict;
                if (reader.TokenType == JsonTokenType.EndObject) return dict;

                while (reader.TokenType == JsonTokenType.PropertyName)
                {
                    string propName = reader.GetString() ?? string.Empty;
                    Type? nativeType = null;
                    bool isTypedValue = propName.Length > 1 && propName[0] == '$' && TryResolveNativeType(propName.Substring(1), out nativeType);

                    reader.Read();
                    object? value;
                    if (isTypedValue && nativeType is not null)
                    {
                        value = JsonSerializer.Deserialize(ref reader, GetTypeInfo(nativeType));
                    }
                    else
                    {
                        value = ReadNative(ref reader, options);
                    }

                    if (!reader.Read()) break;
                    if (isTypedValue && dict.Count == 0 && reader.TokenType == JsonTokenType.EndObject)
                    {
                        return value;
                    }

                    dict[propName] = value;
                    if (reader.TokenType == JsonTokenType.EndObject)
                    {
                        break;
                    }
                }

                return dict;
            }

            private object ReadArrayNative(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                var list = new List<object>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    list.Add(ReadNative(ref reader, options)!);
                }
                return list;
            }

            private void WriteNative(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value is null)
                {
                    writer.WriteNullValue();
                    return;
                }

                Type valueType = value.GetType();
                if (TryWriteSimpleNative(writer, value, valueType)) return;

                if (TryGetNativeTypeMark(valueType, out string? typeMark))
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("$" + typeMark);
                    JsonSerializer.Serialize(writer, value, GetTypeInfo(valueType));
                    writer.WriteEndObject();
                    return;
                }

                if (value is IDictionary dictionary)
                {
                    writer.WriteStartObject();
                    foreach (DictionaryEntry item in dictionary)
                    {
                        writer.WritePropertyName(item.Key?.ToString() ?? string.Empty);
                        WriteNative(writer, item.Value, options);
                    }
                    writer.WriteEndObject();
                    return;
                }

                if (value is IEnumerable enumerable && value is not string)
                {
                    writer.WriteStartArray();
                    foreach (var item in enumerable)
                    {
                        WriteNative(writer, item, options);
                    }
                    writer.WriteEndArray();
                    return;
                }

                JsonSerializer.Serialize(writer, value, GetTypeInfo(valueType));
            }

            private static bool TryWriteSimpleNative(Utf8JsonWriter writer, object value, Type valueType)
            {
                switch (Type.GetTypeCode(valueType))
                {
                    case TypeCode.Boolean:
                        writer.WriteBooleanValue((bool)value);
                        return true;
                    case TypeCode.Byte:
                        writer.WriteNumberValue((byte)value);
                        return true;
                    case TypeCode.SByte:
                        writer.WriteNumberValue((sbyte)value);
                        return true;
                    case TypeCode.Int16:
                        writer.WriteNumberValue((short)value);
                        return true;
                    case TypeCode.UInt16:
                        writer.WriteNumberValue((ushort)value);
                        return true;
                    case TypeCode.Int32:
                        writer.WriteNumberValue((int)value);
                        return true;
                    case TypeCode.UInt32:
                        writer.WriteNumberValue((uint)value);
                        return true;
                    case TypeCode.Int64:
                        writer.WriteNumberValue((long)value);
                        return true;
                    case TypeCode.UInt64:
                        writer.WriteNumberValue((ulong)value);
                        return true;
                    case TypeCode.Single:
                        writer.WriteNumberValue((float)value);
                        return true;
                    case TypeCode.Double:
                        writer.WriteNumberValue((double)value);
                        return true;
                    case TypeCode.Decimal:
                        writer.WriteNumberValue((decimal)value);
                        return true;
                    case TypeCode.Char:
                        writer.WriteStringValue(value.ToString());
                        return true;
                    case TypeCode.String:
                        writer.WriteStringValue((string)value);
                        return true;
                    default:
                        return false;
                }
            }

            private static bool TryGetNativeTypeMark(Type valueType, out string? typeMark)
            {
                return _nativeTypeToJson.TryGetValue(valueType, out typeMark);
            }

            private static bool TryResolveNativeType(string typeMark, out Type? type)
            {
                return _jsonToNativeType.TryGetValue(typeMark, out type);
            }

            private Expr? TryReadCompactOperator(ref Utf8JsonReader reader, string propName, JsonSerializerOptions options)
            {
                if (propName == "&")
                {
                    return new AndExpr(ReadCompactLogicItems(ref reader, options));
                }
                if (propName == "|")
                {
                    return new OrExpr(ReadCompactLogicItems(ref reader, options));
                }
                if (_jsonToLogicOperator.TryGetValue(propName, out var logicOp) || Enum.TryParse<LogicOperator>(propName, true, out logicOp))
                {
                    ReadCompactBinaryOperands(ref reader, options, out var left, out var right);
                    return new LogicBinaryExpr(left, logicOp, right);
                }
                if (_jsonToValueOperator.TryGetValue(propName, out var valueOp) || Enum.TryParse<ValueOperator>(propName, true, out valueOp))
                {
                    ReadCompactBinaryOperands(ref reader, options, out var left, out var right);
                    return new ValueBinaryExpr(left, valueOp, right);
                }
                return null;
            }

            private List<LogicExpr> ReadCompactLogicItems(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                {
                    throw new JsonException($"Expected an array of logic expressions.");
                }
                var items = new List<LogicExpr>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    var item = JsonSerializer.Deserialize(ref reader, GetTypeInfo<LogicExpr>());
                    if (item is not null) items.Add(item);
                }
                return items;
            }

            private void ReadCompactBinaryOperands(ref Utf8JsonReader reader, JsonSerializerOptions options, out ValueTypeExpr? left, out ValueTypeExpr? right)
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                {
                    throw new JsonException($"Expected an array of two operands.");
                }
                if (!reader.Read() || reader.TokenType == JsonTokenType.EndArray)
                {
                    throw new JsonException($"Expected two operands.");
                }
                left = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                if (!reader.Read() || reader.TokenType == JsonTokenType.EndArray)
                {
                    throw new JsonException($"Expected two operands.");
                }
                right = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
                {
                    throw new JsonException($"Expected exactly two operands.");
                }
            }

            private FunctionExpr ReadCompactFunction(ref Utf8JsonReader reader, JsonSerializerOptions options, bool isAggregate)
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                {
                    throw new JsonException($"Expected an array for function definition.");
                }
                if (!reader.Read())
                {
                    throw new JsonException($"Unexpected end of JSON while reading function definition.");
                }
                if (reader.TokenType != JsonTokenType.String && reader.TokenType != JsonTokenType.Null)
                {
                    throw new JsonException($"The first element of a function array must be a string or null.");
                }
                var fe = new FunctionExpr();
                if (reader.TokenType == JsonTokenType.String)
                {
                    fe.FunctionName = reader.GetString();
                }
                fe.IsAggregate = isAggregate;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    fe.Args.Add(JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue());
                }
                return fe;
            }

            private LogicBinaryExpr ReadLogicBinary(ref Utf8JsonReader reader, JsonSerializerOptions options, LogicOperator op = default)
            {
                LogicOperator finalOp = op == default ? LogicOperator.Equal : op;
                ValueTypeExpr? left = null;
                ValueTypeExpr? right = null;

                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;

                    if (reader.ValueTextEquals("Left"))
                    {
                        reader.Read();
                        left = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else if (reader.ValueTextEquals("Operator"))
                    {
                        reader.Read();
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string? opStr = reader.GetString();
                            if (Enum.TryParse<LogicOperator>(opStr, true, out var lbop)) finalOp = lbop;
                        }
                        else
                        {
                            finalOp = (LogicOperator)reader.GetInt32();
                        }
                    }
                    else if (reader.ValueTextEquals("Right"))
                    {
                        reader.Read();
                        right = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }

                return new LogicBinaryExpr(left, finalOp, right);
            }

            private ValueBinaryExpr ReadValueBinary(ref Utf8JsonReader reader, JsonSerializerOptions options, ValueOperator op = default)
            {
                ValueOperator finalOp = op == default ? ValueOperator.Add : op;
                ValueTypeExpr? left = null;
                ValueTypeExpr? right = null;

                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;

                    if (reader.ValueTextEquals("Left"))
                    {
                        reader.Read();
                        left = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else if (reader.ValueTextEquals("Operator"))
                    {
                        reader.Read();
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string? opStr = reader.GetString();
                            if (Enum.TryParse<ValueOperator>(opStr, true, out var vbop)) finalOp = vbop;
                        }
                        else
                        {
                            finalOp = (ValueOperator)reader.GetInt32();
                        }
                    }
                    else if (reader.ValueTextEquals("Right"))
                    {
                        reader.Read();
                        right = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }

                return new ValueBinaryExpr(left, finalOp, right);
            }

            private AndExpr ReadAndExpr(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                List<LogicExpr>? items = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<LogicExpr>>());
                    }
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;

                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "Items")
                    {
                        reader.Read();
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<LogicExpr>>());
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                return new AndExpr(items);
            }

            private OrExpr ReadOrExpr(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                List<LogicExpr>? items = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<LogicExpr>>());
                    }
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;

                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "Items")
                    {
                        reader.Read();
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<LogicExpr>>());
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                return new OrExpr(items);
            }

            private ValueSet ReadValueSet(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                ValueJoinType joinType = ValueJoinType.List;
                List<ValueTypeExpr>? items = null;

                bool success = false;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;

                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "JoinType")
                    {
                        reader.Read();
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string? jtStr = reader.GetString();
                            if (Enum.TryParse<ValueJoinType>(jtStr, true, out var vjt)) joinType = vjt;
                        }
                        else
                        {
                            joinType = (ValueJoinType)reader.GetInt32();
                        }
                        success = true;
                    }
                    else if (prop == "Items")
                    {
                        reader.Read();
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>())?.Cast<ValueTypeExpr>().ToList();
                    }
                    else
                    {
                        if (!success && Enum.TryParse<ValueJoinType>(prop, out var vjt))
                        {
                            success = true;
                            joinType = vjt;
                            reader.Read();
                            items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>())?.Cast<ValueTypeExpr>().ToList();
                        }
                        else
                        {
                            reader.Read();
                            reader.Skip();
                        }
                    }
                }

                return new ValueSet(joinType, items);
            }

            private FunctionExpr ReadFunction(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                var fe = new FunctionExpr();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "FunctionName")
                    {
                        reader.Read();
                        fe.FunctionName = reader.GetString();
                        continue;
                    }
                    else if (prop == "Args")
                    {
                        reader.Read();
                        var parameters = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>());
                        if (parameters != null) fe.Args.AddRange(parameters.Cast<ValueTypeExpr>());
                    }
                    else if (prop == "IsAggregate")
                    {
                        reader.Read();
                        fe.IsAggregate = reader.GetBoolean();
                    }
                    else
                    {
                        if (fe.FunctionName == null)
                        {
                            fe.FunctionName = prop;
                            reader.Read();
                            var parameters = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>());
                            if (parameters != null) fe.Args.AddRange(parameters.Cast<ValueTypeExpr>());
                        }
                        else
                        {
                            reader.Read();
                            reader.Skip();
                        }
                    }
                }
                return fe;
            }

            private PropertyExpr ReadProperty(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                string? name = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    if (reader.ValueTextEquals("PropertyName"))
                    {
                        reader.Read();
                        name = reader.GetString();
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }
                return new PropertyExpr(name);
            }

            private ForeignExpr ReadForeign(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                ForeignExpr foreignExpr = new ForeignExpr();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "$")
                    {
                        reader.Read();
                        string? typeName = reader.GetString();
                        if (!string.IsNullOrEmpty(typeName))
                        {
                            foreignExpr.Foreign = ExprJsonConverterFactory.TypeNameResolver.GetType(typeName!);
                        }
                    }
                    else if (prop == "Alias")
                    {
                        reader.Read();
                        foreignExpr.Alias = reader.GetString();
                    }
                    else if (prop == "AutoRelated")
                    {
                        reader.Read();
                        foreignExpr.AutoRelated = reader.GetBoolean();
                    }
                    else if (prop == "InnerExpr")
                    {
                        reader.Read();
                        foreignExpr.InnerExpr = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()) as LogicExpr;
                    }
                    else if (prop == "TableArgs")
                    {
                        reader.Read();
                        foreignExpr.TableArgs = JsonSerializer.Deserialize(ref reader, GetTypeInfo<string[]>());
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }
                return foreignExpr;
            }

            private NotExpr ReadNot(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                LogicExpr? operand = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "Operand")
                    {
                        reader.Read();
                        operand = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()) as LogicExpr;
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }
                return new NotExpr(operand);
            }

            private UnaryExpr ReadValueUnary(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                UnaryOperator op = UnaryOperator.Nagive;
                ValueTypeExpr? operand = null;
                bool success = false;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    string prop = reader.GetString() ?? string.Empty;
                    if (prop == "Operator")
                    {
                        reader.Read();
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string? opStr = reader.GetString();
                            if (Enum.TryParse<UnaryOperator>(opStr, true, out var vop)) op = vop;
                        }
                        else
                        {
                            op = (UnaryOperator)reader.GetInt32();
                        }
                        success = true;
                    }
                    else if (prop == "Operand")
                    {
                        reader.Read();
                        operand = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else
                    {
                        if (!success && Enum.TryParse<UnaryOperator>(prop, out var parsedOp))
                        {
                            success = true;
                            op = parsedOp;
                            reader.Read();
                            operand = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                        }
                        else
                        {
                            reader.Read();
                            reader.Skip();
                        }
                    }
                }
                return new UnaryExpr(op, operand);
            }

            private GenericSqlExpr ReadSql(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                var ge = new GenericSqlExpr();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    if (reader.ValueTextEquals("Key"))
                    {
                        reader.Read();
                        ge.Key = reader.GetString();
                    }
                    else if (reader.ValueTextEquals("Arg"))
                    {
                        reader.Read();
                        ge.Arg = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>());
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }
                return ge;
            }

            private ValueExpr ReadValueBody(ref Utf8JsonReader reader, JsonSerializerOptions options, bool isConst = false)
            {
                object? val = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                    if (reader.ValueTextEquals("Value"))
                    {
                        reader.Read();
                        val = ReadNative(ref reader, options);
                    }
                    else if (reader.ValueTextEquals("IsConst"))
                    {
                        reader.Read();
                        if (reader.TokenType == JsonTokenType.True || reader.TokenType == JsonTokenType.False)
                        {
                            isConst = reader.GetBoolean();
                        }
                        else if (reader.TokenType == JsonTokenType.String && bool.TryParse(reader.GetString(), out var parsedConst))
                        {
                            isConst = parsedConst;
                        }
                    }
                    else
                    {
                        reader.Read();
                        reader.Skip();
                    }
                }
                return new ValueExpr(val) { IsConst = isConst };
            }
        }
    }
}
