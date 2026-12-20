using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace LiteOrm.Remote
{
    /// <summary>
    /// <see cref="RemoteInvocationRequest"/> 的自定义 JSON 转换器。
    /// 仅负责序列化（Write），将 <see cref="RemoteInvocationRequest.Method"/>（<see cref="MethodInfo"/>）
    /// 按名称序列化为 JSON 字符串属性 <c>"Method"</c>，并使用方法参数类型对 <see cref="RemoteInvocationRequest.Arguments"/> 进行类型感知序列化。
    /// <para>
    /// 反序列化（Read）不在此处完成 <see cref="MethodInfo"/> 的解析——转换器仅读取
    /// <see cref="RemoteInvocationRequest.ServiceName"/> 与 <see cref="RemoteInvocationRequest.Arguments"/>（元素为 <see cref="JsonElement"/>）。
    /// 完整的反序列化由 RemoteServiceDispatcher.ParseRequest 完成：
    /// 先根据 <see cref="RemoteInvocationRequest.ServiceName"/> 匹配服务类型，再按方法名查找 <see cref="MethodInfo"/>，
    /// 最后按方法参数类型反序列化 <see cref="RemoteInvocationRequest.Arguments"/>。
    /// </para>
    /// <para>
    /// 序列化规则（<see cref="RemoteInvocationRequest.Arguments"/>）：
    /// 1. 实参运行时类型与参数声明类型相同，或参数声明类型为 <see cref="Common.Expr"/> 派生类 → 直接使用实参类型序列化，无额外类型信息；
    /// 2. 类型不一致 → 以 <c>{"$type":"实际类型名","$value":&lt;值&gt;}</c> 结构包装。
    /// </para>
    /// </summary>
    [RequiresDynamicCode("RemoteInvocationRequest JSON conversion relies on reflection-based System.Text.Json serialization and runtime Type resolution; not supported under NativeAOT.")]
    [RequiresUnreferencedCode("RemoteInvocationRequest JSON conversion relies on reflection-based System.Text.Json serialization and runtime Type resolution.")]
    public sealed class RemoteInvocationRequestConverter : JsonConverter<RemoteInvocationRequest>
    {
        private static readonly Type ExprType = typeof(Common.Expr);
        private readonly ITypeNameResolver? _typeNameResolver;

        /// <summary>
        /// 初始化 <see cref="RemoteInvocationRequestConverter"/> 类的新实例，使用静态
        /// <see cref="TypeNameResolver"/>（兼容旧行为）。
        /// </summary>
        public RemoteInvocationRequestConverter()
        {
        }

        /// <summary>
        /// 初始化 <see cref="RemoteInvocationRequestConverter"/> 类的新实例，注入指定类型名称解析器。
        /// 推荐通过此构造函数或 <c>JsonSerializerOptions.Converters</c> 注入每宿主解析器，避免依赖全局静态状态。
        /// </summary>
        /// <param name="typeNameResolver">类型名称解析器。</param>
        public RemoteInvocationRequestConverter(ITypeNameResolver typeNameResolver)
        {
            _typeNameResolver = typeNameResolver ?? throw new ArgumentNullException(nameof(typeNameResolver));
        }

        /// <summary>
        /// 类型名称解析器，用于序列化/反序列化时 Type ↔ 名称 的双向转换。
        /// 默认使用 <see cref="DefaultTypeResolver.Instance"/>。
        /// 仅为兼容旧代码保留；新代码请使用构造函数注入解析器或将转换器实例加入 <see cref="JsonSerializerOptions.Converters"/>。
        /// </summary>
        [Obsolete("Use constructor injection (RemoteInvocationRequestConverter(ITypeNameResolver)) instead of the global static resolver.")]
        public static ITypeNameResolver TypeNameResolver { get; set; } = DefaultTypeResolver.Instance;

#pragma warning disable CS0618
        private static ITypeNameResolver LegacyTypeNameResolver => TypeNameResolver;
#pragma warning restore CS0618

        private ITypeNameResolver Resolver => _typeNameResolver ?? LegacyTypeNameResolver;

        /// <summary>
        /// 解析类型名称：使用指定解析器。
        /// </summary>
        private static string ResolveTypeName(Type type, ITypeNameResolver resolver)
            => resolver.GetName(type);

        /// <summary>
        /// 解析类型：typeMark 缩写（datetime/guid 等）和 enum: 前缀优先；
        /// 否则使用指定解析器。
        /// </summary>
        private static Type? ResolveType(string? typeName, ITypeNameResolver resolver)
        {
            if (string.IsNullOrEmpty(typeName))
                return null;

            // typeMark 缩写（datetime/datetimeoffset/timespan/guid/bytes）
            if (ExprMetadata.MarkToNativeType.TryGetValue(typeName!, out var marked))
                return marked;

            // enum: 前缀 → 解析枚举类型名
            if (typeName!.StartsWith(EnumMarkPrefix, StringComparison.Ordinal))
            {
                var enumTypeName = typeName.Substring(EnumMarkPrefix.Length);
                var enumType = resolver.GetType(enumTypeName);
                return enumType?.IsEnum == true ? enumType : null;
            }

            return resolver.GetType(typeName);
        }

        /// <inheritdoc />
        public override RemoteInvocationRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("Expected StartObject for RemoteInvocationRequest");

            var request = new RemoteInvocationRequest();
            var argumentsRaw = default(JsonElement?);

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    break;

                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                var propName = reader.GetString();
                reader.Read();

                switch (propName)
                {
                    case RemoteEnvelope.ServiceNameProperty:
                        request.ServiceName = reader.GetString();
                        break;
                    case RemoteEnvelope.RequestIdProperty:
                        request.RequestID = reader.GetString();
                        break;
                    case RemoteEnvelope.MethodProperty:
                        // Method (MethodInfo) 按名称序列化，反序列化时由 dispatcher.ParseRequest 解析
                        // 此处仅跳过值（不赋值给 Method，因为无法在此解析 MethodInfo）
                        JsonDocument.ParseValue(ref reader).Dispose();
                        break;
                    case RemoteEnvelope.ArgumentsProperty:
                        argumentsRaw = JsonDocument.ParseValue(ref reader).RootElement.Clone();
                        break;
                }
            }

            // Arguments 元素以 JsonElement 形式保存，
            // 由服务端 dispatcher.ParseRequest 在查找方法后按参数类型二次反序列化
            if (argumentsRaw.HasValue && argumentsRaw.Value.ValueKind == JsonValueKind.Array)
            {
                var argList = new System.Collections.Generic.List<object?>();
                foreach (var element in argumentsRaw.Value.EnumerateArray())
                    argList.Add(DeserializeTypedValueCore(element, null, options, Resolver));
                request.Arguments = argList.ToArray();
            }

            return request;
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, RemoteInvocationRequest value, JsonSerializerOptions options)
        {
            // 参数声明类型从 Method（MethodInfo）提取（过滤 CancellationToken）
            var paramTypes = ResolveParameterTypes(value.Method);
            var arguments = value.Arguments ?? Array.Empty<object>();
            var resolver = Resolver;

            // Method (MethodInfo) 按名称序列化。优先使用 [ServiceMethod(MethodName=...)] 配置名；
            // 泛型方法在方法名后拼接实际类型参数，形如 GetConfig<string>。
            RemoteEnvelope.WriteRequest(
                writer,
                value.RequestID,
                value.ServiceName,
                GetMethodName(value.Method, resolver),
                w =>
                {
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        var arg = arguments[i];
                        Type? declaredType = i < paramTypes.Length ? paramTypes[i] : null;
                        WriteTypedValueCore(w, arg, declaredType, options, resolver);
                    }
                });
        }

        /// <summary>
        /// 从 <see cref="MethodInfo"/> 提取参数类型（不含 <see cref="CancellationToken"/>）。
        /// </summary>
        private static Type[] ResolveParameterTypes(MethodInfo? method)
        {
            if (method is null) return Array.Empty<Type>();
            return method.GetParameters()
                .Where(p => p.ParameterType != typeof(CancellationToken))
                .Select(p => p.ParameterType)
                .ToArray();
        }

        /// <summary>
        /// 生成方法名。优先使用 <see cref="ServiceMethodAttribute.MethodName"/> 配置名，否则用实际方法名；
        /// 泛型方法在方法名后拼接实际类型参数名称，形如 <c>GetConfig&lt;string&gt;</c>，
        /// 供服务端解析后调用 <see cref="MethodInfo.MakeGenericMethod"/> 构造封闭泛型方法。
        /// </summary>
        private static string? GetMethodName(MethodInfo? method, ITypeNameResolver resolver)
        {
            if (method is null) return null;

            var attr = GetServiceMethodAttribute(method);
            var name = !string.IsNullOrEmpty(attr?.MethodName) ? attr!.MethodName : method.Name;

            if (method.IsGenericMethod && !method.ContainsGenericParameters)
            {
                var argNames = method.GetGenericArguments().Select(t => ResolveTypeName(t, resolver));
                return name + "<" + string.Join(",", argNames) + ">";
            }
            return name;
        }

        /// <summary>
        /// 获取方法的 <see cref="ServiceMethodAttribute"/>。封闭泛型方法（<see cref="MethodInfo.MakeGenericMethod"/> 构造）
        /// 上直接取特性可能取不到，需回退到泛型方法定义上读取。
        /// </summary>
        private static ServiceMethodAttribute? GetServiceMethodAttribute(MethodInfo method)
        {
            var attr = method.GetCustomAttribute<ServiceMethodAttribute>(true);
            if (attr is not null) return attr;
            return method.IsGenericMethod
                ? method.GetGenericMethodDefinition().GetCustomAttribute<ServiceMethodAttribute>(true)
                : null;
        }

        /// <summary>
        /// 序列化单个对象。类型一致或 Expr 参数 → 直接序列化；类型不一致 → 包装为 $type/$value。
        /// </summary>
        [RequiresDynamicCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types.")]
        public static void WriteTypedValue(Utf8JsonWriter writer, object? arg, Type? declaredType, JsonSerializerOptions options)
            => WriteTypedValueCore(writer, arg, declaredType, options, LegacyTypeNameResolver);

        /// <summary>
        /// 使用指定类型名称解析器序列化单个对象。
        /// </summary>
        /// <param name="writer">JSON 写入器。</param>
        /// <param name="arg">参数值。</param>
        /// <param name="declaredType">参数声明类型。</param>
        /// <param name="options">JSON 序列化选项。</param>
        /// <param name="typeNameResolver">用于生成 <c>$type</c> 类型名的解析器。</param>
        [RequiresDynamicCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types.")]
        public static void WriteTypedValue(Utf8JsonWriter writer, object? arg, Type? declaredType, JsonSerializerOptions options, ITypeNameResolver typeNameResolver)
        {
            if (typeNameResolver is null) throw new ArgumentNullException(nameof(typeNameResolver));
            WriteTypedValueCore(writer, arg, declaredType, options, typeNameResolver);
        }

        [RequiresDynamicCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("WriteTypedValue uses reflection-based System.Text.Json serialization with runtime types.")]
        private static void WriteTypedValueCore(Utf8JsonWriter writer, object? arg, Type? declaredType, JsonSerializerOptions options, ITypeNameResolver resolver)
        {
            if (arg is null)
            {
                writer.WriteNullValue();
                return;
            }

            var actualType = arg.GetType();

            // 类型一致，或声明类型为 Expr 派生类 → 直接序列化，无额外类型信息
            if (declaredType != null && (declaredType == actualType || ExprType.IsAssignableFrom(declaredType)))
            {
                JsonSerializer.Serialize(writer, arg, actualType, options);
                return;
            }

            // 基础类型且声明类型也是基础类型 → 直接序列化。
            // 反序列化端 TryReadPrimitive 按声明类型（基础类型）兼容转换，无需 $type。
            if (declaredType != null && IsPrimitiveLike(actualType))
            {
                JsonSerializer.Serialize(writer, arg, actualType, options);
                return;
            }

            // 声明类型为泛型集合接口且实参为 List/Array → 直接序列化。
            // 反序列化端 ResolveCollectionConcreteType 会将接口还原为 List<T>，无需额外类型名称
            if (declaredType != null && IsCollectionInterface(declaredType) && IsListOrArray(actualType))
            {
                JsonSerializer.Serialize(writer, arg, actualType, options);
                return;
            }

            // 需要类型标记的基础类型（DateTime/DateTimeOffset/TimeSpan/Guid/byte[]/枚举）：
            // 声明类型无法推断实际类型（如 object）时，用缩写 typeMark 输出 $type，避免冗长完整类型名。
            if (TryGetTypeMark(actualType, resolver, out var typeMark))
            {
                writer.WriteStartObject();
                writer.WriteString(RemoteEnvelope.TypeMarkProperty, typeMark);
                writer.WritePropertyName(RemoteEnvelope.ValueProperty);
                JsonSerializer.Serialize(writer, arg, actualType, options);
                writer.WriteEndObject();
                return;
            }

            // 类型不一致 → 包装。使用 ResolveTypeName 生成名称（委托优先），反序列化端通过 ResolveType 解析
            writer.WriteStartObject();
            writer.WriteString(RemoteEnvelope.TypeMarkProperty, ResolveTypeName(actualType, resolver));
            writer.WritePropertyName(RemoteEnvelope.ValueProperty);
            JsonSerializer.Serialize(writer, arg, actualType, options);
            writer.WriteEndObject();
        }

        /// <summary>
        /// 枚举类型标记前缀，后接枚举类型名（通过 <see cref="ResolveTypeName(Type, ITypeNameResolver)"/> 生成）。
        /// </summary>
        private const string EnumMarkPrefix = "enum:";

        /// <summary>
        /// 尝试获取类型的名称缩写标记。DateTime/DateTimeOffset/TimeSpan/Guid/byte[] 返回固定缩写；
        /// 枚举返回 <c>"enum:" + 类型名</c>；其他类型返回 false。
        /// </summary>
        private static bool TryGetTypeMark(Type type, ITypeNameResolver resolver, out string? mark)
        {
            if (ExprMetadata.NativeTypeMarks.TryGetValue(type, out mark))
                return true;
            if (type.IsEnum)
            {
                mark = EnumMarkPrefix + ResolveTypeName(type, resolver);
                return true;
            }
            mark = null;
            return false;
        }

        /// <summary>
        /// 判断类型是否为泛型集合接口（<c>IEnumerable&lt;&gt;</c>/<c>ICollection&lt;&gt;</c>/<c>IList&lt;&gt;</c>/
        /// <c>IReadOnlyList&lt;&gt;</c>/<c>IReadOnlyCollection&lt;&gt;</c>）。
        /// </summary>
        public static bool IsCollectionInterface(Type type)
        {
            if (!type.IsGenericType) return false;
            var def = type.GetGenericTypeDefinition();
            return def == typeof(IEnumerable<>) ||
                   def == typeof(ICollection<>) ||
                   def == typeof(IList<>) ||
                   def == typeof(IReadOnlyList<>) ||
                   def == typeof(IReadOnlyCollection<>) ||
                   def == typeof(ISet<>) ||
#if NET5_0_OR_GREATER
                   def == typeof(IReadOnlySet<>) ||
#endif
                   def == typeof(IDictionary<,>) ||
                   def == typeof(IReadOnlyDictionary<,>);
        }

        /// <summary>
        /// 判断类型是否为 <see cref="List{T}"/> 或数组。
        /// </summary>
        public static bool IsListOrArray(Type type)
            => type.IsArray || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>));

        /// <summary>
        /// 判断类型是否为"基础类型"——可由 JSON 直接无损表示、无需 <c>$type</c> 包装的类型。
        /// <para>
        /// 包含：基元类型（int/bool/double 等）、<see cref="string"/>、<see cref="decimal"/>、
        /// <see cref="DateTime"/>/<see cref="DateTimeOffset"/>/<see cref="TimeSpan"/>/<see cref="Guid"/>、
        /// 枚举，以及上述类型的可空（<see cref="Nullable{T}"/>）版本。
        /// </para>
        /// </summary>
        public static bool IsPrimitiveLike(Type type)
        {
            if (type.IsPrimitive || type.IsEnum) return true;
            if (type == typeof(string) || type == typeof(decimal)) return true;

            // 可空基础类型：Nullable<T>，T 为基础类型
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return IsPrimitiveLike(type.GetGenericArguments()[0]);

            return false;
        }

        /// <summary>
        /// 反序列化单个参数。含 $type → 按实际类型反序列化；否则返回原始 <see cref="JsonElement"/>，
        /// 由服务端 dispatcher 按方法参数声明类型二次反序列化。
        /// <para>
        /// 若存在 <c>$type</c> 包装但类型无法解析或缺少 <c>$value</c>，抛出 <see cref="JsonException"/>，
        /// 不再静默退化为按声明类型反序列化（否则会得到空实体，造成数据无声丢失）。
        /// </para>
        /// </summary>
        [RequiresDynamicCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types.")]
        public static object? DeserializeTypedValue(JsonElement element, Type? declaredType, JsonSerializerOptions options)
            => DeserializeTypedValueCore(element, declaredType, options, LegacyTypeNameResolver);

        /// <summary>
        /// 使用指定类型名称解析器反序列化单个参数。
        /// </summary>
        /// <param name="element">参数 JSON 元素。</param>
        /// <param name="declaredType">参数声明类型。</param>
        /// <param name="options">JSON 序列化选项。</param>
        /// <param name="typeNameResolver">用于解析 <c>$type</c> 类型名的解析器。</param>
        /// <returns>反序列化后的参数值。</returns>
        [RequiresDynamicCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types.")]
        public static object? DeserializeTypedValue(JsonElement element, Type? declaredType, JsonSerializerOptions options, ITypeNameResolver typeNameResolver)
        {
            if (typeNameResolver is null) throw new ArgumentNullException(nameof(typeNameResolver));
            return DeserializeTypedValueCore(element, declaredType, options, typeNameResolver);
        }

        [RequiresDynamicCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types; not supported under NativeAOT.")]
        [RequiresUnreferencedCode("DeserializeTypedValue uses reflection-based System.Text.Json deserialization with runtime types.")]
        private static object? DeserializeTypedValueCore(JsonElement element, Type? declaredType, JsonSerializerOptions options, ITypeNameResolver resolver)
        {
            if (element.ValueKind == JsonValueKind.Null)
                return declaredType != null && declaredType.IsValueType
                    ? Activator.CreateInstance(declaredType)
                    : null;

            // 检查是否为 $type 包装
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(RemoteEnvelope.TypeMarkProperty, out var typeProp))
            {
                var typeName = typeProp.GetString();
                // 使用 ResolveType 解析类型名（委托优先，否则 TypeResolverHelper.FindType）
                var actualType = ResolveType(typeName, resolver);
                if (actualType is null)
                    throw new JsonException($"Unable to resolve the type '{typeName}' specified by $type. Deserialization was aborted to avoid silently returning null.");
                if (!element.TryGetProperty(RemoteEnvelope.ValueProperty, out var valueProp))
                    throw new JsonException($"The $type-wrapped value is missing the $value property (type '{typeName}').");
                return JsonSerializer.Deserialize(valueProp.GetRawText(), actualType, options);
            }

            // 按声明类型反序列化（若有）；否则返回原始 JsonElement
            if (declaredType != null)
            {
                // 声明类型为基础类型时，灵活读取 JSON 值并按声明类型转换，
                // 兼容值与目标类型不完全匹配的场景（如 int 参数收到 long 数值、double 参数收到 int）
                var underlying = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
                if ((underlying == typeof(object) || IsPrimitiveLike(underlying)) && TryReadPrimitive(element, underlying, out var primitiveValue))
                    return primitiveValue;

                // 声明类型为 IEnumerable/ICollection/IList（含泛型）时改用 List<T> 反序列化，
                // 避免直接反序列化为接口或抽象集合类型失败
                var concreteType = ResolveCollectionConcreteType(declaredType);
                return JsonSerializer.Deserialize(element.GetRawText(), concreteType, options);
            }

            return element.Clone();
        }

        /// <summary>
        /// 尝试从 <see cref="JsonElement"/> 读取基础类型值，并通过 <see cref="Convert.ChangeType(object, Type)"/> 转换为目标类型。
        /// <para>
        /// 参考 <c>ExprJsonConverter.ReadNative</c> 的逐级数值尝试策略，兼容 JSON 数值与目标数值类型不完全匹配的场景。
        /// 支持基元、string、decimal、DateTime、DateTimeOffset、TimeSpan、Guid、枚举。
        /// </para>
        /// </summary>
        /// <param name="element">JSON 元素。</param>
        /// <param name="targetType">目标基础类型（已去除 Nullable 包装）。</param>
        /// <param name="value">转换后的值。</param>
        /// <returns>是否成功读取并转换。</returns>
        private static bool TryReadPrimitive(JsonElement element, Type targetType, out object? value)
        {
            value = null;
            switch (element.ValueKind)
            {
                case JsonValueKind.Number:
                    // 逐级尝试：int → long → decimal → double，取最贴近的值再 ChangeType 到目标类型
                    object number;
                    if (element.TryGetInt32(out int i)) number = i;
                    else if (element.TryGetInt64(out long l)) number = l;
                    else if (element.TryGetDecimal(out decimal d)) number = d;
                    else if (element.TryGetDouble(out double dbl)) number = dbl;
                    else return false;
                    value = number;
                    return true;
                case JsonValueKind.String:
                    var s = element.GetString();
                    if (s is null) return false;
                    // string 目标直接返回
                    if (targetType == typeof(string)) { value = s; return true; }
                    // char 目标
                    if (targetType == typeof(char))
                    {
                        if (s.Length == 1) { value = s[0]; return true; }
                        return false;
                    }
                    // 枚举：按名称或数值解析
                    if (targetType.IsEnum)
                    {
#if NETSTANDARD2_0
                        try
                        {
                            value = Enum.Parse(targetType, s, true);
                            return true;
                        }
                        catch { }
#else
                        if (Enum.TryParse(targetType, s, true, out var enumValue)) { value = enumValue; return true; }
#endif
                        // 数值字符串 → 枚举
                        if (long.TryParse(s, out var enumNum))
                        {
                            try { value = Enum.ToObject(targetType, enumNum); return true; } catch { return false; }
                        }
                        return false;
                    }
                    // Guid / TimeSpan / DateTime / DateTimeOffset：JSON 字符串 → 对应类型
                    if (targetType == typeof(Guid) && Guid.TryParse(s, out var guid)) { value = guid; return true; }
                    if (targetType == typeof(TimeSpan) && TimeSpan.TryParse(s, out var ts)) { value = ts; return true; }
                    if (targetType == typeof(DateTime) && DateTime.TryParse(s, out var dt)) { value = dt; return true; }
                    if (targetType == typeof(DateTimeOffset) && DateTimeOffset.TryParse(s, out var dto)) { value = dto; return true; }
                    value = s;
                    return true;

                case JsonValueKind.True:
                    value = true;
                    return true;

                case JsonValueKind.False:
                    value = false;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 解析集合声明类型对应的可实例化具体类型。
        /// <para>
        /// 声明类型为 <see cref="IEnumerable"/>/<see cref="ICollection"/>/<see cref="IList"/>
        /// 或其泛型版本（<c>IEnumerable&lt;T&gt;</c>/<c>ICollection&lt;T&gt;</c>/<c>IList&lt;T&gt;</c>）时，
        /// 返回 <see cref="List{T}"/>；其他类型原样返回。
        /// </para>
        /// </summary>
        /// <param name="declaredType">参数声明类型。</param>
        /// <returns>可用于反序列化的具体类型。</returns>
        private static Type ResolveCollectionConcreteType(Type declaredType)
        {
            if (declaredType.IsInterface)
            {
                if (declaredType.IsGenericType)
                {
                    var def = declaredType.GetGenericTypeDefinition();
                    var elementType = declaredType.GetGenericArguments();
                    if (def == typeof(IEnumerable<>) ||
                        def == typeof(ICollection<>) ||
                        def == typeof(IList<>) ||
                        def == typeof(IReadOnlyList<>) ||
                        def == typeof(IReadOnlyCollection<>))
                    {
                        return typeof(List<>).MakeGenericType(elementType);
                    }
                    else if (def == typeof(ISet<>)
#if NET5_0_OR_GREATER
                        || def == typeof(IReadOnlySet<>)
#endif
                        )
                    {
                        return typeof(HashSet<>).MakeGenericType(elementType);
                    }
                    else if (def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
                    {
                        return typeof(Dictionary<,>).MakeGenericType(elementType);
                    }
                }
                else if (declaredType == typeof(IList) || declaredType == typeof(ICollection) || declaredType == typeof(IEnumerable))
                {
                    return typeof(List<object>);
                }
            }
            return declaredType;
        }
    }
}
