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
    public partial class ExprJsonConverterFactory
    {
        private partial class ExprJsonConverter<T> : JsonConverter<T> where T : Expr
        {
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
                return ExprMetadata.NativeTypeMarks.TryGetValue(valueType, out typeMark);
            }

            private static bool TryResolveNativeType(string typeMark, out Type? type)
            {
                return ExprMetadata.MarkToNativeType.TryGetValue(typeMark, out type);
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

                    if (NameEquals(reader.GetString(), "Left"))
                    {
                        reader.Read();
                        left = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else if (NameEquals(reader.GetString(), "Operator"))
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
                    else if (NameEquals(reader.GetString(), "Right"))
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

                    if (NameEquals(reader.GetString(), "Left"))
                    {
                        reader.Read();
                        left = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else if (NameEquals(reader.GetString(), "Operator"))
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
                    else if (NameEquals(reader.GetString(), "Right"))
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
                    if (NameEquals(prop, "Items"))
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
                    if (NameEquals(prop, "Items"))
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
                    if (NameEquals(prop, "JoinType"))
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
                    else if (NameEquals(prop, "Items"))
                    {
                        reader.Read();
                        items = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>())?.Cast<ValueTypeExpr>().ToList();
                    }
                    else
                    {
                        if (!success && Enum.TryParse<ValueJoinType>(prop, true, out var vjt))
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
                    if (NameEquals(prop, "FunctionName"))
                    {
                        reader.Read();
                        fe.FunctionName = reader.GetString();
                        continue;
                    }
                    else if (NameEquals(prop, "Args"))
                    {
                        reader.Read();
                        var parameters = JsonSerializer.Deserialize(ref reader, GetTypeInfo<List<Expr>>());
                        if (parameters != null) fe.Args.AddRange(parameters.Cast<ValueTypeExpr>());
                    }
                    else if (NameEquals(prop, "IsAggregate"))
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
                    if (NameEquals(reader.GetString(), "PropertyName"))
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
                    else if (NameEquals(prop, "Alias"))
                    {
                        reader.Read();
                        foreignExpr.Alias = reader.GetString();
                    }
                    else if (NameEquals(prop, "AutoRelated"))
                    {
                        reader.Read();
                        foreignExpr.AutoRelated = reader.GetBoolean();
                    }
                    else if (NameEquals(prop, "InnerExpr"))
                    {
                        reader.Read();
                        foreignExpr.InnerExpr = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()) as LogicExpr;
                    }
                    else if (NameEquals(prop, "TableArgs"))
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
                    if (NameEquals(prop, "Operand"))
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
                    if (NameEquals(prop, "Operator"))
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
                    else if (NameEquals(prop, "Operand"))
                    {
                        reader.Read();
                        operand = JsonSerializer.Deserialize(ref reader, GetTypeInfo<Expr>()).AsValue();
                    }
                    else
                    {
                        if (!success && Enum.TryParse<UnaryOperator>(prop, true, out var parsedOp))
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
                    if (NameEquals(reader.GetString(), "Key"))
                    {
                        reader.Read();
                        ge.Key = reader.GetString();
                    }
                    else if (NameEquals(reader.GetString(), "Arg"))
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
                    if (NameEquals(reader.GetString(), "Value"))
                    {
                        reader.Read();
                        val = ReadNative(ref reader, options);
                    }
                    else if (NameEquals(reader.GetString(), "IsConst"))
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
