using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LiteOrm.Generators
{
    /// <summary>
    /// 增量源生成器：扫描带 [Table] 特性的实体类型，在编译期生成
    /// TableDefinition / DataReader 映射委托 / 属性访问器委托 / AOT 类型注册，
    /// 以替代运行时反射与 Expression.Compile()，支持 NativeAOT。
    /// <para>
    /// 仅在 AOT/裁剪模式下生成代码（如 <c>PublishAot=true</c>、<c>IsAotCompatible=true</c>、
    /// <c>PublishTrimmed=true</c> 或 <c>IsTrimmable=true</c>，经 SDK 的
    /// <c>enableaotanalyzer</c>/<c>enabletrimanalyzer</c> 等属性传递给分析器）；
    /// 非 AOT 模式下运行时回退到反射与 <see cref="System.Linq.Expressions.Expression.Compile()"/>，
    /// 不生成任何多余代码，避免额外的编译开销与程序集膨胀。
    /// </para>
    /// </summary>
    [Generator]
    public class TableInfoGenerator : IIncrementalGenerator
    {
        private const string TableAttributeFullTypeName = "LiteOrm.Common.TableAttribute";
        private const string DataSourceAttributeFullTypeName = "LiteOrm.Common.DataSourceAttribute";
        private const string CodeGenAttributeFullTypeName = "LiteOrm.Common.LiteOrmCodeGenAttribute";

        // 与 LiteOrm.Common.LiteOrmCodeGenKind 的位值一一对应（按位比较，避免反射依赖）。
        private const int Kind_TableInfo = 1 << 0;            // TableInfo = 1
        private const int Kind_DataReaderMappers = 1 << 1;    // DataReaderMappers = 2
        private const int Kind_PropertyAccessors = 1 << 2;    // PropertyAccessors = 4
        private const int Kind_AotTypeRegistration = 1 << 3;  // AotTypeRegistration = 8
        private const int Kind_Never = 1 << 5;                 // Never = 32（显式关闭全部生成）
        // AutoRegister = 1 << 4 (16) 由 AutoRegisterGenerator 处理，实体管道不涉及。
        // AotTypeRegistration = 1 << 3 (8) 由独立管道（CompilationProvider + aotMode）处理，
        // 实体管道仅关心 TableInfo | DataReaderMappers | PropertyAccessors 三个实体相关位。
        private const int EntityGeneratorRelevantKinds =
            Kind_TableInfo | Kind_DataReaderMappers | Kind_PropertyAccessors;

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // 1) 收集 class/record 声明，类型自身或基类链上带 [Table] 特性即视为实体/视图。
            //    视图模型自身没有 [Table]，通过继承基类实体的 [Table] 捕获（与运行时
            //    GetCustomAttribute<TableAttribute>(true) 的继承语义一致）。
            var entityTypes = context.SyntaxProvider
                .CreateSyntaxProvider(
                    predicate: static (node, _) => node is TypeDeclarationSyntax,
                    transform: static (ctx, _) =>
                    {
                        if (ctx.Node is not TypeDeclarationSyntax tds) return null;
                        if (ctx.SemanticModel.GetDeclaredSymbol(tds) is not INamedTypeSymbol symbol || symbol.IsStatic || symbol.IsAbstract)
                            return null;
                        for (var current = symbol;
                             current != null && current.SpecialType != SpecialType.System_Object;
                             current = current.BaseType)
                        {
                            if (current.GetAttributes().Any(a =>
                                    a.AttributeClass != null &&
                                    a.AttributeClass.ToDisplayString() == TableAttributeFullTypeName))
                                return symbol;
                        }
                        return null;
                    })
                .Where(static t => t is not null);

            // 2) 检测 AOT/裁剪模式：仅当构建面向 NativeAOT（或启用裁剪分析）时才生成源码。
            //    使用 SDK 提供给分析器可见的属性（build_property.* 小写）：
            //    - enableaotanalyzer=true：PublishAot=true 或 IsAotCompatible=true
            //    - enabletrimanalyzer=true：PublishTrimmed=true 或 IsTrimmable=true
            var aotMode = context.AnalyzerConfigOptionsProvider.Select(static (provider, _) =>
            {
                bool IsTrue(string key) => provider.GlobalOptions.TryGetValue(key, out string? v) && v == "true";
                return IsTrue("build_property.enableaotanalyzer")
                    || IsTrue("build_property.enabletrimanalyzer")
                    || IsTrue("build_property.publishaot")
                    || IsTrue("build_property.isaotcompatible")
                    || IsTrue("build_property.publishtrimmed")
                    || IsTrue("build_property.istrimmable");
            });

            // 3) AOT 类型注册与是否有 [Table] 实体无关，独立成一条管道，保证每编译单元
            //    恰好生成一份 LiteOrmAotTypeRegistration，避免因多条生成路径重复产出同名类型
            //    而触发 CS0101/CS0111 编译错误。
            context.RegisterSourceOutput(
                context.CompilationProvider.Combine(aotMode),
                static (spc, source) =>
                {
                    var (compilation, isAot) = source;
                    // 定义优先：声明了 LiteOrmCodeGen 时以定义为准（不依赖 AOT）；否则 AOT 开启时自动生成。
                    if (!ShouldGenerateKind(compilation, Kind_AotTypeRegistration, isAot))
                    {
                        return;
                    }
                    GenerateAotTypeRegistration(spc, compilation);
                });

            // 4) 收集所有实体类型符号，与当前 Compilation 组合
            var compilationAndEntities = entityTypes.Collect().Combine(context.CompilationProvider);

            var pipeline = compilationAndEntities.Combine(aotMode);

            // 5) 生成实体相关代码（仅 AOT 模式）
            context.RegisterSourceOutput(pipeline, static (spc, source) =>
            {
                var ((entities, compilation), isAot) = source;
                // 定义优先：声明了 LiteOrmCodeGen 时以定义为唯一依据（不依赖 AOT），按定义位逐项生成；
                // 未声明时 AOT 开启则自动全量生成实体代码，非 AOT 不生成（回退运行时反射路径）。
                int enabledKinds = GetEnabledKinds(compilation, EntityGeneratorRelevantKinds, isAot);
                if (enabledKinds == 0)
                {
                    return;
                }
                if (entities.IsEmpty)
                {
                    return;
                }

                GenerateAll(spc, compilation, entities, enabledKinds);
            });
        }

        // ──────────────────────────────────────────────────────────────
        // 辅助：从 NamedArguments (ImmutableArray<KeyValuePair>) 中按名查找
        // ──────────────────────────────────────────────────────────────
        private static bool TryGetNamedArg(ImmutableArray<KeyValuePair<string, TypedConstant>> namedArgs, string name, out TypedConstant value)
        {
            foreach (var pair in namedArgs)
            {
                if (pair.Key == name)
                {
                    value = pair.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        // ──────────────────────────────────────────────────────────────
        // 主入口：生成三个文件 + 模块初始化器
        // ──────────────────────────────────────────────────────────────
        private static void GenerateAll(SourceProductionContext spc, Compilation compilation, IReadOnlyList<INamedTypeSymbol> entities, int enabledKinds)
        {
            // AOT 类型注册已由独立管道（CompilationProvider.Combine(aotMode)）统一生成，
            // 此处仅生成与实体相关的元数据与映射代码。
            var distinctEntities = entities.Distinct(SymbolEqualityComparer.Default).Cast<INamedTypeSymbol>().ToList();
            distinctEntities.Sort((a, b) => string.Compare(a.ToDisplayString(), b.ToDisplayString(), StringComparison.Ordinal));

            // 解析符号引用
            var symbols = ResolveSymbols(compilation);
            if (symbols == null)
            {
                return;
            }
            var resolved = symbols.Value;

            // 仅引用 LiteOrm.Common（未引用核心库）时，跳过依赖核心库类型的 DataReaderMappers，
            // 保证公共库也能使用源生成且生成代码不引用核心库。
            if (!resolved.HasReaderCore)
                enabledKinds &= ~Kind_DataReaderMappers;
            if (enabledKinds == 0)
                return;

            // 收集每个实体的元数据描述
            var entityInfos = new List<EntityInfo>(distinctEntities.Count);
            foreach (var entity in distinctEntities)
            {
                // 跳过不可访问的类型（如嵌套私有类），源生成器无法访问它们
                if (entity.DeclaredAccessibility == Accessibility.Private ||
                    entity.DeclaredAccessibility == Accessibility.Protected ||
                    entity.DeclaredAccessibility == Accessibility.ProtectedOrInternal ||
                    entity.DeclaredAccessibility == Accessibility.ProtectedAndInternal)
                    continue;
                // 跳过抽象基类（如 ObjectBase），抽象类不是可映射的实体表
                if (entity.IsAbstract)
                    continue;

                var info = BuildEntityInfo(entity, compilation, resolved);
                if (info != null)
                    entityInfos.Add(info);
            }

            if (entityInfos.Count == 0)
                return;

            // 1. 生成 TableInfo.g.cs（仅当未关闭 TableInfo）
            if ((enabledKinds & Kind_TableInfo) != 0)
            {
                var tableInfoCode = GenerateTableInfoRegistration(entityInfos, resolved);
                spc.AddSource("TableInfo.g.cs", tableInfoCode);
            }

            // 2. 生成 DataReaderMappers.g.cs（仅当未关闭 DataReaderMappers）
            if ((enabledKinds & Kind_DataReaderMappers) != 0)
            {
                var mapperCode = GenerateDataReaderMappers(entityInfos, resolved, compilation);
                spc.AddSource("DataReaderMappers.g.cs", mapperCode);
            }

            // 3. 生成 PropertyAccessors.g.cs（仅当未关闭 PropertyAccessors）
            if ((enabledKinds & Kind_PropertyAccessors) != 0)
            {
                var accessorCode = GeneratePropertyAccessors(entityInfos, resolved);
                spc.AddSource("PropertyAccessors.g.cs", accessorCode);
            }

            // 4. 生成模块初始化器（其内部按 enabledKinds 选择调用哪些已生成的 RegisterAll）
            var initCode = GenerateModuleInitializer(entityInfos, resolved, enabledKinds);
            spc.AddSource("ModuleInitializer.g.cs", initCode);
        }

        // ──────────────────────────────────────────────────────────────
        // 符号解析
        // ──────────────────────────────────────────────────────────────
        private record struct ResolvedSymbols(
            INamedTypeSymbol TableAttribute,
            INamedTypeSymbol ColumnAttribute,
            INamedTypeSymbol? ForeignColumnAttribute,
            INamedTypeSymbol? TableJoinAttribute,
            INamedTypeSymbol? ForeignTypeAttribute,
            INamedTypeSymbol? TableIndexAttribute,
            INamedTypeSymbol TableDefinition,
            INamedTypeSymbol ColumnDefinition,
            INamedTypeSymbol TableView,
            INamedTypeSymbol TableInfoProvider,
            INamedTypeSymbol? DataReaderConverter,
            INamedTypeSymbol? AutoLockDataReader,
            INamedTypeSymbol PropertyAccessorExtension,
            INamedTypeSymbol SqlColumn,
            INamedTypeSymbol? JoinedTable,
            INamedTypeSymbol? ColumnRef,
            INamedTypeSymbol? ForeignTable,
            INamedTypeSymbol DbType,
            INamedTypeSymbol ColumnMode,
              INamedTypeSymbol CommonTableInfoProvider,
              INamedTypeSymbol TableInfo,
              INamedTypeSymbol ColumnInfo,
            INamedTypeSymbol? EnumUtil,
            INamedTypeSymbol? TypeResolverHelper,
            INamedTypeSymbol? DisplayNameAttribute,
            INamedTypeSymbol? DescriptionAttribute
        )
        {
            /// <summary>
            /// 核心库（LiteOrm）是否可用：DataReader 映射同时依赖 DataReaderConverter 与 AutoLockDataReader。
            /// </summary>
            public bool HasReaderCore => DataReaderConverter != null && AutoLockDataReader != null;
        }

        private static ResolvedSymbols? ResolveSymbols(Compilation compilation)
        {
            var tableAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.TableAttribute");
            var columnAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.ColumnAttribute");
            var foreignColumnAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.ForeignColumnAttribute");
            var tableJoinAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.TableJoinAttribute");
            var foreignTypeAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.ForeignTypeAttribute");
            var tableIndexAttr = compilation.GetTypeByMetadataName("LiteOrm.Common.TableIndexAttribute");
            var tableDef = compilation.GetTypeByMetadataName("LiteOrm.Common.TableDefinition");
            var colDef = compilation.GetTypeByMetadataName("LiteOrm.Common.ColumnDefinition");
            var tableView = compilation.GetTypeByMetadataName("LiteOrm.Common.TableView");
            var provider = compilation.GetTypeByMetadataName("LiteOrm.Common.TableInfoProvider");
            var drConverter = compilation.GetTypeByMetadataName("LiteOrm.DataReaderConverter");
            var autoLockReader = compilation.GetTypeByMetadataName("LiteOrm.AutoLockDataReader");
            var propExt = compilation.GetTypeByMetadataName("PropertyAccessorExtension");
            var sqlColumn = compilation.GetTypeByMetadataName("LiteOrm.Common.SqlColumn");
            var joinedTable = compilation.GetTypeByMetadataName("LiteOrm.Common.JoinedTable");
            var columnRef = compilation.GetTypeByMetadataName("LiteOrm.Common.ColumnRef");
            var foreignTable = compilation.GetTypeByMetadataName("LiteOrm.Common.ForeignTable");
            var dbType = compilation.GetTypeByMetadataName("LiteOrm.Common.DbValueType");
            var columnMode = compilation.GetTypeByMetadataName("LiteOrm.Common.ColumnMode");
            var commonTableInfoProvider = compilation.GetTypeByMetadataName("LiteOrm.Common.CommonTableInfoProvider");
            var tableInfo = compilation.GetTypeByMetadataName("LiteOrm.Common.TableInfo");
            var columnInfo = compilation.GetTypeByMetadataName("LiteOrm.Common.ColumnInfo");
            var enumUtil = compilation.GetTypeByMetadataName("LiteOrm.EnumUtil");
            var typeResolverHelper = compilation.GetTypeByMetadataName("LiteOrm.Common.TypeResolverHelper");
            var displayNameAttr = compilation.GetTypeByMetadataName("System.ComponentModel.DisplayNameAttribute");
            var descriptionAttr = compilation.GetTypeByMetadataName("System.ComponentModel.DescriptionAttribute");

            if (tableAttr == null || tableDef == null || colDef == null || tableView == null || provider == null
                || propExt == null || sqlColumn == null || dbType == null || columnMode == null
                || commonTableInfoProvider == null || tableInfo == null || columnInfo == null)
                return null;

            return new ResolvedSymbols(
                tableAttr, columnAttr!, foreignColumnAttr, tableJoinAttr, foreignTypeAttr, tableIndexAttr, tableDef, colDef, tableView, provider,
                drConverter, autoLockReader, propExt, sqlColumn, joinedTable, columnRef, foreignTable,
                dbType, columnMode, commonTableInfoProvider, tableInfo, columnInfo,
                enumUtil, typeResolverHelper, displayNameAttr, descriptionAttr
            );
        }

        // ──────────────────────────────────────────────────────────────
        // 实体信息收集
        // ──────────────────────────────────────────────────────────────
        internal sealed class EntityInfo
        {
            public INamedTypeSymbol Type { get; set; } = null!;
            public string FullName { get; set; } = null!;
            public string SafeName { get; set; } = null!;
            public string? TableName { get; set; }
            public string? DataSource { get; set; }
            public int SyncTableInt { get; set; } = 0;
            public bool IsView { get; set; } = false;
            public List<ColumnInfo> Columns { get; set; } = new();
            public List<JoinedTableInfo> JoinedTables { get; set; } = new();
            public List<TableIndexInfo> Indexes { get; set; } = new();
        }

        /// <summary>
        /// [TableIndex] 的编译期描述，对应运行时 <c>IndexInfo</c>。
        /// </summary>
        internal sealed class TableIndexInfo
        {
            public string? Name { get; set; }
            public List<string> PropertyNames { get; } = new();
            public bool IsUnique { get; set; }
        }

        internal sealed class ColumnInfo
        {
            public string PropertyName { get; set; } = null!;
            public string ColumnName { get; set; } = null!;
            public string PropertyType { get; set; } = null!;
            public bool IsForeign { get; set; } // 是否为 [ForeignColumn] 投影列（非真实表列）
            public bool IsPrimaryKey { get; set; }
            public bool IsIdentity { get; set; }
            public bool IsTimestamp { get; set; }
            public bool IsIndex { get; set; }
            public bool IsUnique { get; set; }
            public bool AllowNull { get; set; }
            public int Length { get; set; }
            public string? DbType { get; set; }
            public string? Expression { get; set; }
            public string ColumnMode { get; set; } = "7"; // ColumnMode.Full = Read|Update|Insert = 1|2|4 = 7
            public string? DefaultValue { get; set; }

            /// <summary><c>[Column(Constant = ...)]</c> 的值，已渲染成 C# 字面量表达式；null 表示未声明。</summary>
            public string? Constant { get; set; }
            public string? IdentityExpression { get; set; }
            public long IdentityStart { get; set; } = 1;
            public int IdentityIncreasement { get; set; } = 1;
            public string? ConverterType { get; set; }
            public bool CanRead { get; set; }
            public bool CanWrite { get; set; }
            public IPropertySymbol Symbol { get; set; } = null!;

            /// <summary>属性上的 [ForeignType] 关联外表（可多个）。</summary>
            public List<ForeignTableDesc> ForeignTables { get; } = new();

            /// <summary>非空表示该属性是 [ForeignColumn] 投影列。</summary>
            public ForeignColumnDesc? Foreign { get; set; }
        }

        /// <summary>
        /// [ForeignType] 的编译期描述，对应运行时 <c>ForeignTable</c>。
        /// </summary>
        internal sealed class ForeignTableDesc
        {
            public string? ForeignTypeRef { get; set; }
            public string? Alias { get; set; }
            public int JoinType { get; set; } = 1; // TableJoinType.Left
            public bool AutoExpand { get; set; }
        }

        /// <summary>
        /// [ForeignColumn] 的编译期描述，对应运行时 <c>ForeignColumnInfo</c>。
        /// </summary>
        internal sealed class ForeignColumnDesc
        {
            public string? ForeignTypeRef { get; set; }
            public string? ForeignAlias { get; set; }
            public string? Property { get; set; }
        }

        /// <summary>
        /// [TableJoin] 的编译期描述，对应运行时 <c>JoinedTableInfo</c>。
        /// </summary>
        internal sealed class JoinedTableInfo
        {
            public string TargetTypeRef { get; set; } = null!;
            public string? Alias { get; set; }
            public string? SourceAlias { get; set; }
            public string? SourceTypeRef { get; set; }
            public int JoinType { get; set; } = 1; // TableJoinType.Left
            public bool AutoExpand { get; set; }
            public string ForeignKeys { get; set; } = "";
            public string? PrimeKeys { get; set; }
        }


        private struct AssemblyDataSourceDefaults
        {
            public string? DataSourceName;
            public int SyncTable;
            public bool? AutoGenerateColumns;
        }

        /// <summary>
        /// 读取当前编译程序集上的 <c>[assembly: DataSource]</c>，作为实体 <see cref="TableAttribute"/> 未显式设置时的默认值。
        /// </summary>
        private static AssemblyDataSourceDefaults GetAssemblyDataSourceDefaults(Compilation compilation)
        {
            var defaults = new AssemblyDataSourceDefaults();
            AttributeData? dataSourceAttr = null;
            foreach (var attr in compilation.Assembly.GetAttributes())
            {
                if (attr.AttributeClass != null &&
                    attr.AttributeClass.ToDisplayString() == DataSourceAttributeFullTypeName)
                {
                    dataSourceAttr = attr;
                    break;
                }
            }
            if (dataSourceAttr == null) return defaults;

            string? dataSourceName = null;
            if (dataSourceAttr.ConstructorArguments.Length > 0 &&
                dataSourceAttr.ConstructorArguments[0].Value is string ctorName)
            {
                dataSourceName = ctorName;
            }
            if (TryGetNamedArg(dataSourceAttr.NamedArguments, "DataSourceName", out var dsn) && !dsn.IsNull)
                dataSourceName = dsn.Value?.ToString();
            if (!string.IsNullOrWhiteSpace(dataSourceName))
                defaults.DataSourceName = dataSourceName;

            if (TryGetNamedArg(dataSourceAttr.NamedArguments, "SyncTable", out var st) && !st.IsNull)
                defaults.SyncTable = Convert.ToInt32(st.Value);

            if (TryGetNamedArg(dataSourceAttr.NamedArguments, "AutoGenerateColumns", out var agc) && !agc.IsNull && agc.Value is bool agcValue)
                defaults.AutoGenerateColumns = agcValue;

            return defaults;
        }

        // ──────────────────────────────────────────────────────────────
        // 获取类型及基类的所有实例属性（含继承层次）
        // ──────────────────────────────────────────────────────────────
        private static IEnumerable<IPropertySymbol> GetAllInstanceProperties(INamedTypeSymbol type)
        {
            var current = type;
            while (current != null && current.SpecialType != SpecialType.System_Object)
            {
                foreach (var member in current.GetMembers())
                {
                    if (member is IPropertySymbol prop && !prop.IsStatic && !prop.IsIndexer)
                        yield return prop;
                }
                current = current.BaseType;
            }
        }

        private static EntityInfo? BuildEntityInfo(INamedTypeSymbol type, Compilation compilation, ResolvedSymbols symbols)
        {
            var info = new EntityInfo
            {
                Type = type,
                FullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                SafeName = CodeGenHelper.SafeName(type.ToDisplayString().Replace("global::", "").Replace(".", "_").Replace(":", "_"))
            };

            // 读取 TableAttribute：视图模型本身没有 [Table]，通过基类链继承（与运行时
            // GetCustomAttribute<TableAttribute>(true) 的继承语义一致）。
            var tableAttr = FindTableAttribute(type, symbols);
            if (tableAttr == null)
                return null;

            // TableName
            string? tableName = null;
            if (TryGetNamedArg(tableAttr.NamedArguments, "TableName", out var tn) && !tn.IsNull)
                tableName = tn.Value?.ToString();
            if (tableAttr.ConstructorArguments.Length == 1 && !tableAttr.ConstructorArguments[0].IsNull)
                tableName = tableAttr.ConstructorArguments[0].Value?.ToString();
            info.TableName = string.IsNullOrEmpty(tableName) ? type.Name : tableName;

            var assemblyDefaults = GetAssemblyDataSourceDefaults(compilation);

            // DataSource：Table > Assembly > Default
            if (TryGetNamedArg(tableAttr.NamedArguments, "DataSource", out var ds) && !ds.IsNull)
                info.DataSource = ds.Value?.ToString();
            if (string.IsNullOrWhiteSpace(info.DataSource))
                info.DataSource = assemblyDefaults.DataSourceName;

            // SyncTable：Table（非 Default） > Assembly（非 Default） > Default
            int syncTable = 0;
            if (TryGetNamedArg(tableAttr.NamedArguments, "SyncTable", out var st) && !st.IsNull)
                syncTable = Convert.ToInt32(st.Value);
            if (syncTable == 0)
                syncTable = assemblyDefaults.SyncTable;
            info.SyncTableInt = syncTable;

            // AutoGenerateColumns：控制未标注 [Column] 的属性是否自动映射为列；Table（显式） > Assembly > true。
            bool autoGenerateColumns;
            if (TryGetNamedArg(tableAttr.NamedArguments, "AutoGenerateColumns", out var agc) && !agc.IsNull && agc.Value is bool autoGenerateColumnsValue)
                autoGenerateColumns = autoGenerateColumnsValue;
            else
                autoGenerateColumns = assemblyDefaults.AutoGenerateColumns ?? true;

            // 收集列
            foreach (var prop in GetAllInstanceProperties(type))
            {
                if (symbols.ForeignColumnAttribute != null &&
                    prop.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.ForeignColumnAttribute)) is { } foreignAttr)
                {
                    info.Columns.Add(BuildForeignColumnInfo(prop, foreignAttr, symbols));
                    continue;
                }

                var colAttr = prop.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.ColumnAttribute));
                if (colAttr != null)
                {
                    // 检查 IsColumn
                    bool isColumn = true;
                    if (TryGetNamedArg(colAttr.NamedArguments, "IsColumn", out var ic) && !ic.IsNull && ic.Value is bool b)
                        isColumn = b;
                    else if (colAttr.ConstructorArguments.Length == 1 && colAttr.ConstructorArguments[0].Value is bool b2)
                        isColumn = b2;

                    if (!isColumn)
                        continue;

                    info.Columns.Add(BuildColumnInfo(prop, colAttr, symbols));
                }
                else
                {
                    // 无 ColumnAttribute 的属性：受 [Table(AutoGenerateColumns = false)] 控制，关闭时一律跳过。
                    if (!autoGenerateColumns)
                        continue;

                    // 复杂类型（数组/集合 → null、Json/Jsonb/自定义类 → "Object"）不自动生成列元信息，
                    // 必须显式加 [Column] 特性（可含 DbType）才会生成列。
                    var dbType = InferDbTypeFull(prop.Type);
                    if (dbType is null or "Object")
                        continue;

                    var inferredColumn = new ColumnInfo
                    {
                        PropertyName = prop.Name,
                        ColumnName = prop.Name,
                        PropertyType = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        DbType = dbType,
                        CanRead = prop.GetMethod != null,
                        CanWrite = prop.SetMethod != null,
                        Symbol = prop,
                        AllowNull = !prop.Type.IsValueType || (prop.Type is INamedTypeSymbol nts && nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T),
                        ColumnMode = ComputeDefaultColumnMode(prop.GetMethod != null, prop.SetMethod != null).ToString()
                    };
                    CollectForeignTables(prop, symbols, inferredColumn.ForeignTables);
                    info.Columns.Add(inferredColumn);
                }
            }

            CollectJoinedTables(type, symbols, info.JoinedTables);

            CollectTableIndexes(type, symbols, info.Indexes);

            return info;
        }

        /// <summary>
        /// 收集类型（含基类链）上的 <c>[TableIndex]</c> 声明，顺序与运行时
        /// <c>GetCustomAttributes(typeof(TableIndexAttribute), inherit: true)</c> 一致：派生类型在前，基类在后。
        /// </summary>
        private static void CollectTableIndexes(INamedTypeSymbol type, ResolvedSymbols symbols, List<TableIndexInfo> target)
        {
            if (symbols.TableIndexAttribute == null) return;

            for (var current = type;
                 current != null && current.SpecialType != SpecialType.System_Object;
                 current = current.BaseType)
            {
                foreach (var attr in current.GetAttributes())
                {
                    if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.TableIndexAttribute)) continue;

                    var index = new TableIndexInfo();
                    if (attr.ConstructorArguments.Length >= 1)
                    {
                        var arg = attr.ConstructorArguments[0];
                        if (arg.Kind == TypedConstantKind.Array)
                        {
                            foreach (var item in arg.Values)
                            {
                                if (item.Value is string propertyName)
                                    index.PropertyNames.Add(propertyName);
                            }
                        }
                        else if (arg.Value is string singleName)
                        {
                            index.PropertyNames.Add(singleName);
                        }
                    }
                    if (TryGetNamedArg(attr.NamedArguments, "Name", out var nameTc) && !nameTc.IsNull)
                        index.Name = nameTc.Value as string;
                    if (TryGetNamedArg(attr.NamedArguments, "IsUnique", out var uniqueTc) && uniqueTc.Value is bool isUnique)
                        index.IsUnique = isUnique;

                    target.Add(index);
                }
            }
        }

        /// <summary>
        /// 收集类型（含基类链）上的 <c>[TableJoin]</c> 声明，与运行时
        /// <c>GetCustomAttributes(typeof(TableJoinAttribute), inherit: true)</c> 的语义一致：
        /// 派生类型上声明的排在前，基类上的排在后。
        /// </summary>
        private static void CollectJoinedTables(INamedTypeSymbol type, ResolvedSymbols symbols, List<JoinedTableInfo> target)
        {
            if (symbols.TableJoinAttribute == null) return;

            for (var current = type;
                 current != null && current.SpecialType != SpecialType.System_Object;
                 current = current.BaseType)
            {
                foreach (var attr in current.GetAttributes())
                {
                    if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.TableJoinAttribute)) continue;
                    var joined = BuildJoinedTableInfo(attr);
                    if (joined != null) target.Add(joined);
                }
            }
        }

        /// <summary>
        /// 解析单个 <c>[TableJoin]</c>。两种构造形式：
        /// <c>(targetType, foreignKeys)</c> 与 <c>(sourceTable, targetType, foreignKeys)</c>，
        /// 其中 sourceTable 可为表别名字符串或源表类型。
        /// </summary>
        private static JoinedTableInfo? BuildJoinedTableInfo(AttributeData attr)
        {
            ITypeSymbol? targetType = null;
            string? foreignKeys = null;
            string? sourceAlias = null;
            string? sourceTypeRef = null;

            var args = attr.ConstructorArguments;
            if (args.Length == 3)
            {
                // source 可以是 string（别名）或 Type（源表类型）
                var sourceArg = args[0];
                if (sourceArg.Kind == TypedConstantKind.Type && sourceArg.Value is ITypeSymbol sourceType)
                    sourceTypeRef = RenderTypeRef(sourceType);
                else if (sourceArg.Value is string aliasName)
                    sourceAlias = aliasName;

                targetType = args[1].Value as ITypeSymbol;
                foreignKeys = args[2].Value as string;
            }
            else if (args.Length == 2)
            {
                targetType = args[0].Value as ITypeSymbol;
                foreignKeys = args[1].Value as string;
            }

            if (targetType == null || string.IsNullOrEmpty(foreignKeys)) return null;

            var info = new JoinedTableInfo
            {
                TargetTypeRef = RenderTypeRef(targetType),
                ForeignKeys = foreignKeys!,
                SourceAlias = sourceAlias,
                SourceTypeRef = sourceTypeRef
            };

            if (TryGetNamedArg(attr.NamedArguments, "Alias", out var aliasTc) && !aliasTc.IsNull)
                info.Alias = aliasTc.Value as string;
            if (TryGetNamedArg(attr.NamedArguments, "JoinType", out var joinTypeTc) && !joinTypeTc.IsNull && joinTypeTc.Value is int joinType)
                info.JoinType = joinType;
            if (TryGetNamedArg(attr.NamedArguments, "AutoExpand", out var autoExpandTc) && autoExpandTc.Value is bool autoExpand)
                info.AutoExpand = autoExpand;
            if (TryGetNamedArg(attr.NamedArguments, "PrimeKeys", out var primeKeysTc) && !primeKeysTc.IsNull)
                info.PrimeKeys = primeKeysTc.Value as string;

            return info;
        }

        /// <summary>
        /// 收集属性上的 <c>[ForeignType]</c> 声明（AllowMultiple），用于在构建视图时扩展关联表。
        /// </summary>
        private static void CollectForeignTables(IPropertySymbol prop, ResolvedSymbols symbols, List<ForeignTableDesc> target)
        {
            if (symbols.ForeignTypeAttribute == null) return;

            foreach (var attr in prop.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.ForeignTypeAttribute)) continue;
                if (attr.ConstructorArguments.Length != 1 || attr.ConstructorArguments[0].Value is not ITypeSymbol foreignType)
                    continue;

                var desc = new ForeignTableDesc { ForeignTypeRef = RenderTypeRef(foreignType) };
                if (TryGetNamedArg(attr.NamedArguments, "Alias", out var aliasTc) && !aliasTc.IsNull)
                    desc.Alias = aliasTc.Value as string;
                if (TryGetNamedArg(attr.NamedArguments, "JoinType", out var joinTypeTc) && !joinTypeTc.IsNull && joinTypeTc.Value is int joinType)
                    desc.JoinType = joinType;
                if (TryGetNamedArg(attr.NamedArguments, "AutoExpand", out var autoExpandTc) && autoExpandTc.Value is bool autoExpand)
                    desc.AutoExpand = autoExpand;

                target.Add(desc);
            }
        }

        /// <summary>
        /// 在类型自身及其基类链上查找 [Table] 特性，与运行时
        /// <c>GetCustomAttribute&lt;TableAttribute&gt;(true)</c> 的继承语义一致。
        /// </summary>
        private static AttributeData? FindTableAttribute(INamedTypeSymbol type, ResolvedSymbols symbols)
        {
            var current = type;
            while (current != null && current.SpecialType != SpecialType.System_Object)
            {
                var attr = current.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.TableAttribute));
                if (attr != null)
                    return attr;
                current = current.BaseType;
            }
            return null;
        }

        private static ColumnInfo BuildForeignColumnInfo(IPropertySymbol prop, AttributeData foreignAttr, ResolvedSymbols symbols)
        {
            var info = new ColumnInfo
            {
                PropertyName = prop.Name,
                ColumnName = prop.Name,
                PropertyType = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                CanRead = prop.GetMethod != null,
                CanWrite = prop.SetMethod != null,
                Symbol = prop,
                IsForeign = true,
                AllowNull = !prop.Type.IsValueType || (prop.Type is INamedTypeSymbol nts && nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T),
                ColumnMode = ComputeDefaultColumnMode(prop.GetMethod != null, prop.SetMethod != null).ToString()
            };
            // ConverterType: typeof(X) 形式的命名参数，值为 INamedTypeSymbol
            if (TryGetNamedArg(foreignAttr.NamedArguments, "ConverterType", out var ct) && !ct.IsNull && ct.Value is INamedTypeSymbol converterSymbol)
                info.ConverterType = converterSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            // 关联目标：构造参数可以是外部类型（typeof(X)）或 TableJoin 的别名（"Alias"）
            var foreignDesc = new ForeignColumnDesc();
            if (foreignAttr.ConstructorArguments.Length == 1)
            {
                var foreignArg = foreignAttr.ConstructorArguments[0];
                if (foreignArg.Kind == TypedConstantKind.Type && foreignArg.Value is ITypeSymbol foreignType)
                    foreignDesc.ForeignTypeRef = RenderTypeRef(foreignType);
                else if (foreignArg.Value is string foreignAlias)
                    foreignDesc.ForeignAlias = foreignAlias;
            }
            if (TryGetNamedArg(foreignAttr.NamedArguments, "Property", out var propTc) && !propTc.IsNull)
                foreignDesc.Property = propTc.Value as string;
            info.Foreign = foreignDesc;

            // 投影列自身也可以声明 [ForeignType]，与运行时 ForeignColumn.ForeignTables 的取值一致
            CollectForeignTables(prop, symbols, info.ForeignTables);

            return info;
        }

        private static ColumnInfo BuildColumnInfo(IPropertySymbol prop, AttributeData colAttr, ResolvedSymbols symbols)
        {
            var info = new ColumnInfo
            {
                PropertyName = prop.Name,
                ColumnName = prop.Name,
                PropertyType = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                CanRead = prop.GetMethod != null,
                CanWrite = prop.SetMethod != null,
                Symbol = prop
            };

            // ColumnName
            if (TryGetNamedArg(colAttr.NamedArguments, "ColumnName", out var cn) && !cn.IsNull)
                info.ColumnName = cn.Value?.ToString() ?? prop.Name;
            else if (colAttr.ConstructorArguments.Length == 1 && !colAttr.ConstructorArguments[0].IsNull && colAttr.ConstructorArguments[0].Value is string colName)
                info.ColumnName = colName;

            if (TryGetNamedArg(colAttr.NamedArguments, "IsPrimaryKey", out var pk) && pk.Value is bool bPk) info.IsPrimaryKey = bPk;
            if (TryGetNamedArg(colAttr.NamedArguments, "IsIdentity", out var ii) && ii.Value is bool bIi) info.IsIdentity = bIi;
            if (TryGetNamedArg(colAttr.NamedArguments, "IsTimestamp", out var ts) && ts.Value is bool bTs) info.IsTimestamp = bTs;
            if (TryGetNamedArg(colAttr.NamedArguments, "IsIndex", out var idx) && idx.Value is bool bIdx) info.IsIndex = bIdx;
            if (TryGetNamedArg(colAttr.NamedArguments, "IsUnique", out var uq) && uq.Value is bool bUq) info.IsUnique = bUq;
            if (TryGetNamedArg(colAttr.NamedArguments, "AllowNull", out var an) && an.Value is bool bAn)
            {
                info.AllowNull = bAn;
            }
            else
            {
                // 未显式指定 AllowNull 时，按属性类型推断：值类型（非 Nullable<T>）为 false，引用类型或 Nullable<T> 为 true
                info.AllowNull = !prop.Type.IsValueType || (prop.Type is INamedTypeSymbol nts && nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T);
            }
            if (TryGetNamedArg(colAttr.NamedArguments, "Length", out var len) && len.Value is int iLen) info.Length = iLen;
            if (TryGetNamedArg(colAttr.NamedArguments, "DefaultValue", out var dv) && !dv.IsNull) info.DefaultValue = dv.Value?.ToString();
            if (TryGetNamedArg(colAttr.NamedArguments, "Constant", out var cst) && !cst.IsNull) info.Constant = RenderConstantLiteral(cst);
            if (TryGetNamedArg(colAttr.NamedArguments, "IdentityExpression", out var ie) && !ie.IsNull) info.IdentityExpression = ie.Value?.ToString();
            if (TryGetNamedArg(colAttr.NamedArguments, "IdentityStart", out var ist) && ist.Value is long lIst) info.IdentityStart = lIst;
            if (TryGetNamedArg(colAttr.NamedArguments, "IdentityIncreasement", out var iic) && iic.Value is int iIic) info.IdentityIncreasement = iIic;

            // DbType: 空表示未显式指定，运行时由 SqlBuilder 推断
            if (TryGetNamedArg(colAttr.NamedArguments, "DbType", out var dt) && !dt.IsNull && dt.Value is int dbTypeInt)
                info.DbType = GetEnumMemberName(symbols.DbType, dbTypeInt) ?? dbTypeInt.ToString();
            else
                info.DbType = null;

            // ConverterType: typeof(X) 形式的命名参数，值为 INamedTypeSymbol
            if (TryGetNamedArg(colAttr.NamedArguments, "ConverterType", out var cvt) && !cvt.IsNull && cvt.Value is INamedTypeSymbol converterSymbol)
                info.ConverterType = converterSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            // 计算列表达式（非实际列）
            if (TryGetNamedArg(colAttr.NamedArguments, "Expression", out var ex) && !ex.IsNull)
                info.Expression = ex.Value?.ToString();

            int modeMask = ComputeDefaultColumnMode(info.CanRead, info.CanWrite);
            const int computedBit = 8; // ColumnMode.Computed
            if (TryGetNamedArg(colAttr.NamedArguments, "ColumnMode", out var cm) && !cm.IsNull)
            {
                // Roslyn 在处理枚举命名参数时可能返回装箱的枚举值（底层类型为 int）
                // 需要统一转换为整数字符串
                int rawMode;
                if (cm.Value is int cmInt)
                    rawMode = cmInt;
                else if (cm.Value is Enum cmEnum)
                    rawMode = (int)(object)cmEnum;
                else if (cm.Value != null)
                {
                    // 尝试通过 Convert.ToInt32 处理其他可能的数值类型
                    try { rawMode = Convert.ToInt32(cm.Value); }
                    catch { rawMode = 0; }
                }
                else
                    rawMode = 0;
                // 计算列位与读写掩码正交，需单独保留；Read 位只按声明值生效，计算列不自动可读
                info.ColumnMode = ((rawMode & modeMask) | (rawMode & computedBit)).ToString();
            }
            else if (!string.IsNullOrEmpty(info.Expression))
            {
                // 未显式声明列模式且设置了表达式：视为计算列，
                // 可写属性推导为 Read | Computed（9，按表达式取值并回填），只读属性推导为 Computed（8）
                const int readBit = 1; // ColumnMode.Read
                info.ColumnMode = (info.CanWrite ? (readBit | computedBit) : computedBit).ToString();
            }
            else
                info.ColumnMode = modeMask.ToString();

            CollectForeignTables(prop, symbols, info.ForeignTables);

            return info;
        }

        /// <summary>
        /// 计算默认列操作模式，与运行时 <c>AttributeTableInfoProvider</c> 保持一致：
        /// <c>Full &amp; ((CanRead ? Write : None) | (CanWrite ? Read : None))</c>。
        /// Write = Insert|Update = 6，Read = 1；可读可写属性默认即为 Full(7)。
        /// 未显式声明列模式且设置了表达式时不用本方法，改按计算列推导（可写 9 = Read | Computed，只读 8 = Computed）。
        /// </summary>
        private static int ComputeDefaultColumnMode(bool canRead, bool canWrite)
        {
            const int Write = 6; // ColumnMode.Insert | ColumnMode.Update
            const int Read = 1;  // ColumnMode.Read
            return (canRead ? Write : 0) | (canWrite ? Read : 0);
        }

        /// <summary>
        /// 根据枚举成员的整数值获取成员名，供内部 DbType 名称转换使用。
        /// </summary>
        private static string? GetEnumMemberName(INamedTypeSymbol enumSymbol, int value)
        {
            foreach (var member in enumSymbol.GetMembers())
            {
                if (member is IFieldSymbol field && field.HasConstantValue && field.ConstantValue is int v && v == value)
                    return field.Name;
            }
            return null;
        }

        /// <summary>
        /// 根据枚举成员名获取其整数值，供内部 DbType 生成使用。
        /// 找不到时返回 -1，表示不生成 DbType。
        /// </summary>
        private static int GetEnumMemberValue(INamedTypeSymbol enumSymbol, string name)
        {
            foreach (var member in enumSymbol.GetMembers())
            {
                if (member is IFieldSymbol field && field.HasConstantValue && field.Name == name && field.ConstantValue is int v)
                    return v;
            }
            return -1;
        }

        /// <summary>
        /// 转义生成到 C# 字符串字面量中的文本（反斜杠与双引号）。
        /// </summary>
        private static string EscapeCSharpString(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string InferDbType(ITypeSymbol type)
        {
            var t = type;
            if (t is INamedTypeSymbol nts && nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T && nts.IsGenericType)
                t = nts.TypeArguments[0];

            return t.SpecialType switch
            {
                SpecialType.System_Boolean => "Boolean",
                SpecialType.System_Byte => "Byte",
                SpecialType.System_SByte => "SByte",
                SpecialType.System_Int16 => "Int16",
                SpecialType.System_UInt16 => "UInt16",
                SpecialType.System_Int32 => "Int32",
                SpecialType.System_UInt32 => "UInt32",
                SpecialType.System_Int64 => "Int64",
                SpecialType.System_UInt64 => "UInt64",
                SpecialType.System_Single => "Single",
                SpecialType.System_Double => "Double",
                SpecialType.System_Decimal => "Decimal",
                SpecialType.System_String => "String",
                SpecialType.System_DateTime => "DateTime",
                SpecialType.System_Char => "String",
                SpecialType.System_Object => "Object",
                _ => t.TypeKind == TypeKind.Enum ? "Int32" : "Object"
            };
        }

        /// <summary>
        /// 与运行时 <see cref="DbValueTypeMap.InferFromPropertyType"/> 对齐的完整类型推断，
        /// 补齐 Guid、byte[]、DateTimeOffset、TimeSpan 以及数组/集合类型的 AOT 推断。
        /// </summary>
        private static string? InferDbTypeFull(ITypeSymbol type)
        {
            var t = type;
            if (t is INamedTypeSymbol nts && nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T && nts.IsGenericType)
                t = nts.TypeArguments[0];

            // 数组：byte[] 映射 Binary，其他数组返回 null（运行时按元素类型 | Array 掩码推断）
            if (t is IArrayTypeSymbol arrayType)
                return arrayType.ElementType.SpecialType == SpecialType.System_Byte ? "Binary" : null;

            if (t is INamedTypeSymbol named)
            {
                var fullName = (named.ContainingNamespace != null && !named.ContainingNamespace.IsGlobalNamespace
                    ? named.ContainingNamespace.ToDisplayString() + "."
                    : string.Empty) + named.Name;

                if (fullName == "System.Guid") return "Guid";
                if (fullName == "System.DateTimeOffset") return "DateTimeOffset";
                if (fullName == "System.TimeSpan") return "Time";
            }

            switch (t.SpecialType)
            {
                case SpecialType.System_Boolean: return "Boolean";
                case SpecialType.System_Byte: return "Byte";
                case SpecialType.System_SByte: return "SByte";
                case SpecialType.System_Int16: return "Int16";
                case SpecialType.System_UInt16: return "UInt16";
                case SpecialType.System_Int32: return "Int32";
                case SpecialType.System_UInt32: return "UInt32";
                case SpecialType.System_Int64: return "Int64";
                case SpecialType.System_UInt64: return "UInt64";
                case SpecialType.System_Single: return "Single";
                case SpecialType.System_Double: return "Double";
                case SpecialType.System_Decimal: return "Decimal";
                case SpecialType.System_String: return "String";
                case SpecialType.System_DateTime: return "DateTime";
                case SpecialType.System_Char: return "String";
                case SpecialType.System_Object: return "Object";
                default:
                    if (t.TypeKind == TypeKind.Enum) return "Int32";
                    // 集合类型返回 null，运行时按元素类型 | Array 掩码推断
                    if (t is INamedTypeSymbol namedType && IsCollectionType(namedType)) return null;
                    return "Object";
            }
        }

        /// <summary>
        /// 判断类型是否为集合类型（排除 string 与 byte[]；byte[] 在调用方已按数组特判）。
        /// </summary>
        private static bool IsCollectionType(INamedTypeSymbol type)
        {
            if (type.SpecialType == SpecialType.System_String) return false;
            if (type.SpecialType == SpecialType.System_Array) return true;
            if (type.SpecialType == SpecialType.System_Collections_IEnumerable) return true;
            if (type.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T) return true;

            foreach (var iface in type.AllInterfaces)
            {
                if (iface.SpecialType == SpecialType.System_Collections_IEnumerable)
                    return true;
            }
            return false;
        }

        // ──────────────────────────────────────────────────────────────
        // 1. 注册表信息到 CommonTableInfoProvider
        // ──────────────────────────────────────────────────────────────
        private static string GenerateTableInfoRegistration(List<EntityInfo> entities, ResolvedSymbols symbols)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using System;");
            sb.AppendLine();
            sb.AppendLine($"namespace {CodeGenHelper.ProviderFullNamespace}");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// 源生成的表信息注册器，将编译期收集的 TableInfo/ColumnInfo 动态注册到 CommonTableInfoProvider。");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    internal static class LiteOrmGeneratedTableInfo");
            sb.AppendLine("    {");
            sb.AppendLine("        public static void RegisterAll()");
            sb.AppendLine("        {");
            foreach (var e in entities)
            {
                sb.AppendLine("            global::LiteOrm.Common.CommonTableInfoProvider.Instance.Register(");
                sb.AppendLine("                new global::LiteOrm.Common.TableInfo(");
                sb.AppendLine($"                    typeof({e.FullName}),");
                sb.AppendLine($"                    \"{EscapeCSharpString(e.TableName!)}\",");
                sb.AppendLine($"                    {(string.IsNullOrEmpty(e.DataSource) ? "null" : $"\"{EscapeCSharpString(e.DataSource!)}\"")},");
                sb.AppendLine($"                    (global::LiteOrm.Common.SyncTableMode)({e.SyncTableInt}),");
                sb.AppendLine("                    new global::LiteOrm.Common.ColumnInfo[]");
                sb.AppendLine("                    {");
                foreach (var c in e.Columns)
                {
                    AppendColumnInfo(sb, c, symbols);
                }
                sb.AppendLine("                    })");

                // 关联表/索引元数据：均为空时不生成初始化器，避免无关联实体产生多余代码
                if (e.JoinedTables.Count > 0 || e.Indexes.Count > 0)
                {
                    sb.AppendLine("                {");
                    if (e.Indexes.Count > 0)
                    {
                        sb.AppendLine("                    Indexes = new global::LiteOrm.Common.IndexInfo[]");
                        sb.AppendLine("                    {");
                        foreach (var index in e.Indexes)
                        {
                            string propertyNames = string.Join(", ", index.PropertyNames.Select(p => $"\"{EscapeCSharpString(p)}\""));
                            sb.AppendLine("                        new global::LiteOrm.Common.IndexInfo");
                            sb.AppendLine("                        {");
                            sb.AppendLine($"                            Name = {RenderNullableString(index.Name)},");
                            sb.AppendLine($"                            PropertyNames = new string[] {{ {propertyNames} }},");
                            sb.AppendLine($"                            IsUnique = {index.IsUnique.ToString().ToLowerInvariant()}");
                            sb.AppendLine("                        },");
                        }
                        sb.AppendLine(e.JoinedTables.Count > 0 ? "                    }," : "                    }");
                    }
                    if (e.JoinedTables.Count > 0)
                    {
                        sb.AppendLine("                    JoinedTables = new global::LiteOrm.Common.JoinedTableInfo[]");
                        sb.AppendLine("                    {");
                        foreach (var jt in e.JoinedTables)
                        {
                            sb.AppendLine("                        new global::LiteOrm.Common.JoinedTableInfo");
                            sb.AppendLine("                        {");
                            sb.AppendLine($"                            TargetType = typeof({jt.TargetTypeRef}),");
                            sb.AppendLine($"                            Alias = {RenderNullableString(jt.Alias)},");
                            sb.AppendLine($"                            SourceAlias = {RenderNullableString(jt.SourceAlias)},");
                            sb.AppendLine($"                            SourceType = {(jt.SourceTypeRef is null ? "null" : $"typeof({jt.SourceTypeRef})")},");
                            sb.AppendLine($"                            JoinType = (global::LiteOrm.Common.TableJoinType)({jt.JoinType}),");
                            sb.AppendLine($"                            AutoExpand = {jt.AutoExpand.ToString().ToLowerInvariant()},");
                            sb.AppendLine($"                            ForeignKeys = \"{EscapeCSharpString(jt.ForeignKeys)}\",");
                            sb.AppendLine($"                            PrimeKeys = {RenderNullableString(jt.PrimeKeys)}");
                            sb.AppendLine("                        },");
                        }
                        sb.AppendLine("                    }");
                    }
                    sb.AppendLine("                });");
                }
                else
                {
                    sb.AppendLine("                );");
                }
            }
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// 生成单个 <c>ColumnInfo</c> 的初始化代码，包含关联外表与 [ForeignColumn] 投影列的描述。
        /// </summary>
        private static void AppendColumnInfo(StringBuilder sb, ColumnInfo c, ResolvedSymbols symbols)
        {
            int dbTypeInt = -1;
            if (!c.IsForeign)
            {
                string dbType = c.DbType ?? InferDbType(c.Symbol.Type);
                if (!string.IsNullOrEmpty(dbType) && dbType != "Object" && dbType != "Default")
                    dbTypeInt = GetEnumMemberValue(symbols.DbType, dbType!);
                if (dbTypeInt < 0) dbTypeInt = -1;
            }

            sb.AppendLine("                        new global::LiteOrm.Common.ColumnInfo");
            sb.AppendLine("                        {");
            sb.AppendLine($"                            PropertyName = \"{EscapeCSharpString(c.PropertyName)}\",");
            sb.AppendLine($"                            ColumnName = \"{EscapeCSharpString(c.ColumnName)}\",");
            sb.AppendLine($"                            DbType = (global::LiteOrm.Common.DbValueType)({dbTypeInt}),");
            sb.AppendLine($"                            Mode = (global::LiteOrm.Common.ColumnMode)({c.ColumnMode}),");
            sb.AppendLine($"                            IsPrimaryKey = {c.IsPrimaryKey.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            IsIdentity = {c.IsIdentity.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            IsTimestamp = {c.IsTimestamp.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            IsIndex = {c.IsIndex.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            IsUnique = {c.IsUnique.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            AllowNull = {c.AllowNull.ToString().ToLowerInvariant()},");
            sb.AppendLine($"                            Length = {c.Length},");
            sb.AppendLine($"                            Expression = {RenderNullableString(c.Expression)},");
            sb.AppendLine($"                            DefaultValue = {RenderNullableString(c.DefaultValue)},");
            if (!string.IsNullOrEmpty(c.Constant))
                sb.AppendLine($"                            Constant = {c.Constant},");
            sb.AppendLine($"                            IdentityExpression = {RenderNullableString(c.IdentityExpression)},");
            sb.AppendLine($"                            IdentityStart = {c.IdentityStart}L,");
            sb.AppendLine($"                            IdentityIncreasement = {c.IdentityIncreasement},");
            if (!string.IsNullOrEmpty(c.ConverterType))
                sb.AppendLine($"                            ValueConverter = new {c.ConverterType}(),");

            if (c.ForeignTables.Count > 0)
            {
                sb.AppendLine("                            ForeignTables = new global::LiteOrm.Common.ForeignTable[]");
                sb.AppendLine("                            {");
                foreach (var ft in c.ForeignTables)
                {
                    sb.AppendLine("                                new global::LiteOrm.Common.ForeignTable");
                    sb.AppendLine("                                {");
                    sb.AppendLine($"                                    ForeignType = {(ft.ForeignTypeRef is null ? "null" : $"typeof({ft.ForeignTypeRef})")},");
                    sb.AppendLine($"                                    Alias = {RenderNullableString(ft.Alias)},");
                    sb.AppendLine($"                                    JoinType = (global::LiteOrm.Common.TableJoinType)({ft.JoinType}),");
                    sb.AppendLine($"                                    AutoExpand = {ft.AutoExpand.ToString().ToLowerInvariant()}");
                    sb.AppendLine("                                },");
                }
                sb.AppendLine("                            },");
            }

            if (c.Foreign != null)
            {
                sb.AppendLine("                            ForeignColumn = new global::LiteOrm.Common.ForeignColumnInfo");
                sb.AppendLine("                            {");
                sb.AppendLine($"                                ForeignType = {(c.Foreign.ForeignTypeRef is null ? "null" : $"typeof({c.Foreign.ForeignTypeRef})")},");
                sb.AppendLine($"                                ForeignAlias = {RenderNullableString(c.Foreign.ForeignAlias)},");
                sb.AppendLine($"                                Property = {RenderNullableString(c.Foreign.Property)}");
                sb.AppendLine("                            },");
            }

            sb.AppendLine("                        },");
        }

        /// <summary>
        /// 将类型符号渲染为 <c>typeof(...)</c> 内部可用的完全限定引用。
        /// </summary>
        private static string RenderTypeRef(ITypeSymbol type)
        {
            // typeof(...) 不接受可空引用注解，统一去掉
            return type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
                .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        /// <summary>
        /// 渲染字符串字面量，null 输出 <c>null</c>。
        /// </summary>
        private static string RenderNullableString(string? value)
        {
            return value is null ? "null" : $"\"{EscapeCSharpString(value)}\"";
        }

        /// <summary>
        /// 把 <c>[Column(Constant = ...)]</c> 的特性实参渲染成 <c>(object)</c> 装箱后的 C# 字面量表达式。
        /// 常量与属性类型之间的对齐（字符串枚举名解析、整数转枚举、其余数值转换）仍由运行期的
        /// <c>MetaDataHelper.ParseConstant</c> 完成，这里只保证值与声明类型不丢。
        /// </summary>
        /// <param name="constant">特性上声明的命名参数值。</param>
        /// <returns>可直接写进生成代码的表达式；无法表达时返回 null。</returns>
        private static string? RenderConstantLiteral(TypedConstant constant)
        {
            if (constant.IsNull) return null;

            if (constant.Kind == TypedConstantKind.Array)
            {
                var items = new List<string>();
                foreach (var item in constant.Values)
                {
                    string? rendered = RenderConstantLiteral(item);
                    if (rendered is null) return null;
                    items.Add(rendered);
                }
                return $"new object[] {{ {string.Join(", ", items)} }}";
            }

            if (constant.Kind == TypedConstantKind.Type && constant.Value is ITypeSymbol typeSymbol)
                return $"(object)typeof({RenderTypeRef(typeSymbol)})";

            object? value = constant.Value;
            if (value is null) return null;

            // 枚举实参在 TypedConstant 里以底层整型出现，需显式转回枚举类型，避免运行期按整数比较。
            if (constant.Type is INamedTypeSymbol enumType && enumType.TypeKind == TypeKind.Enum)
            {
                object underlying = value is Enum enumValue ? Convert.ChangeType(enumValue, Enum.GetUnderlyingType(enumValue.GetType()))! : value;
                string enumLiteral = SymbolDisplay.FormatPrimitive(underlying, quoteStrings: true, useHexadecimalNumbers: false);
                return $"(object)({RenderTypeRef(enumType)}){enumLiteral}";
            }

            return $"(object){SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false)}";
        }

        // ──────────────────────────────────────────────────────────────
        // 2. 生成 DataReader Mappers
        // ──────────────────────────────────────────────────────────────
        private static string GenerateDataReaderMappers(List<EntityInfo> entities, ResolvedSymbols symbols, Compilation compilation)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using System;");
            sb.AppendLine("using LiteOrm;");
            sb.AppendLine();
            sb.AppendLine($"namespace {CodeGenHelper.ProviderFullNamespace}");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// 源生成的 DataReader 映射委托，替代运行时 Expression.Compile()。");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    internal static class SourceGeneratedDataReaderMappers");
            sb.AppendLine("    {");
            sb.AppendLine("        public static void RegisterAll()");
            sb.AppendLine("        {");

            foreach (var e in entities)
            {
                if (e.Columns.Count == 0) continue;
                // 核心库可用性已由 GenerateAll 的掩码保证（HasReaderCore）。
                sb.AppendLine($"            DataReaderConverter.RegisterMapper<{e.FullName}>({e.SafeName}_Mapper);");
            }

            sb.AppendLine("        }");
            sb.AppendLine();

            // 为每个实体生成映射委托
            // resolver：类型→实体信息，用于把继承列解析到基类定义转换器的实体；
            // fullColumnIndexMap：声明类型→(属性符号→在声明类型 Columns 中的下标)，用于拼接基类转换器字段名。
            var resolver = BuildTypeResolver(entities);
            var fullColumnIndexMap = BuildColumnIndexMap(entities);

            foreach (var e in entities)
            {
                if (e.Columns.Count == 0) continue;
                GenerateMapperMethod(sb, e, symbols, compilation, resolver, fullColumnIndexMap);
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// 构建 类型→EntityInfo 的查找表（符号相等比较），用于解析继承列的转换器归属与基类初始化链。
        /// </summary>
        private static Dictionary<INamedTypeSymbol, EntityInfo> BuildTypeResolver(List<EntityInfo> entities)
        {
            var map = new Dictionary<INamedTypeSymbol, EntityInfo>(SymbolEqualityComparer.Default);
            foreach (var e in entities) map[e.Type] = e;
            return map;
        }

        /// <summary>
        /// 构建 声明类型→(属性符号→该属性在声明类型 Columns 中的下标) 的查找表。
        /// 子类引用基类列转换器时，用该下标拼出基类已有的 {SafeName}_conv_{i} 字段名。
        /// </summary>
        private static Dictionary<INamedTypeSymbol, Dictionary<IPropertySymbol, int>> BuildColumnIndexMap(List<EntityInfo> entities)
        {
            var map = new Dictionary<INamedTypeSymbol, Dictionary<IPropertySymbol, int>>(SymbolEqualityComparer.Default);
            foreach (var e in entities)
            {
                var indexes = new Dictionary<IPropertySymbol, int>(SymbolEqualityComparer.Default);
                for (int i = 0; i < e.Columns.Count; i++)
                    indexes[e.Columns[i].Symbol] = i;
                map[e.Type] = indexes;
            }
            return map;
        }

        /// <summary>
        /// 判断列 <paramref name="c"/> 是否继承自已生成映射器的基类（该列转换器应由基类负责，而非本实体）。
        /// </summary>
        private static bool InheritedFromMapperBase(EntityInfo e, ColumnInfo c, Dictionary<INamedTypeSymbol, EntityInfo> resolver)
        {
            var declaring = c.Symbol?.ContainingType;
            return declaring != null
                && !SymbolEqualityComparer.Default.Equals(declaring, e.Type)
                && resolver.TryGetValue(declaring, out var declaredInfo)
                && declaredInfo.Columns.Count > 0;
        }

        /// <summary>
        /// 解析列 <paramref name="c"/> 的转换器字段名。
        /// <para>
        /// 1. 继承自已生成映射器的基类：直接复用基类既有字段 {BaseSafeName}_conv_{baseIndex}，
        ///    不再为子类重复生成转换器；
        /// 2. 自身声明、或声明类型无映射器（如抽象基类/非实体）：使用本实体字段 {SafeName}_conv_{columnIndex}。
        /// </para>
        /// </summary>
        private static string ResolveConverterField(EntityInfo e, ColumnInfo c, int columnIndex,
            Dictionary<INamedTypeSymbol, EntityInfo> resolver,
            Dictionary<INamedTypeSymbol, Dictionary<IPropertySymbol, int>> fullColumnIndexMap)
        {
            if (InheritedFromMapperBase(e, c, resolver))
            {
                var declaring = c.Symbol!.ContainingType;
                var baseInfo = resolver[declaring];
                string baseIndex = fullColumnIndexMap[declaring][c.Symbol].ToString();
                return $"{baseInfo.SafeName}_conv_{baseIndex}";
            }
            return $"{e.SafeName}_conv_{columnIndex}";
        }

        /// <summary>
        /// 判断列 <paramref name="c"/> 的转换器是否需要由实体 <paramref name="e"/> 负责初始化。
        /// 仅自身声明、或声明类型在本次生成中没有映射器的继承列才需要；继承自有映射器基类的列由基类初始化。
        /// </summary>
        private static bool IsResponsibleForConverter(EntityInfo e, ColumnInfo c, Dictionary<INamedTypeSymbol, EntityInfo> resolver)
        {
            return !InheritedFromMapperBase(e, c, resolver);
        }

        /// <summary>
        /// 查找实体 <paramref name="e"/> 沿继承链向上的最近一个已生成映射器的实体
        /// （其 SafeName 用于生成 Initialize{BaseSafeName}Converter(converter) 调用，保证“先初始化基类”）。
        /// </summary>
        private static string? FindNearestMapperBaseInit(EntityInfo e, Dictionary<INamedTypeSymbol, EntityInfo> resolver)
        {
            for (var current = e.Type.BaseType; current != null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
            {
                if (resolver.TryGetValue(current, out var baseInfo) && baseInfo.Columns.Count > 0)
                    return baseInfo.SafeName;
            }
            return null;
        }

        private static void GenerateMapperMethod(StringBuilder sb, EntityInfo e, ResolvedSymbols symbols, Compilation compilation,
            Dictionary<INamedTypeSymbol, EntityInfo> resolver,
            Dictionary<INamedTypeSymbol, Dictionary<IPropertySymbol, int>> fullColumnIndexMap)
        {
            sb.AppendLine();
            // 每列一个非泛型转换器字段 IDbValueConverter（AOT 走 GetValue 方式，非泛型解析）。
            // 仅为本实体自身负责的列生成字段；继承自有映射器基类的列直接复用基类字段，避免重复生成。
            for (int i = 0; i < e.Columns.Count; i++)
            {
                var c = e.Columns[i];
                if (!c.CanWrite) continue;
                if (IsComplexColumn(c) && string.IsNullOrEmpty(c.ConverterType)) continue;
                if (!IsResponsibleForConverter(e, c, resolver)) continue;
                sb.AppendLine($"        private static global::LiteOrm.Common.IDbValueConverter? {e.SafeName}_conv_{i};");
            }
            // 一次性初始化本类型负责的转换器：先初始化基类映射器（使继承列转换器就绪），再初始化自身的。
            sb.AppendLine($"        private static bool {e.SafeName}ConvInitialized;");
            sb.AppendLine($"        private static void Initialize{e.SafeName}Converter(global::LiteOrm.Common.IDbConverter converter)");
            sb.AppendLine("        {");
            sb.AppendLine($"            if ({e.SafeName}ConvInitialized) return;");
            sb.AppendLine($"            {e.SafeName}ConvInitialized = true;");
            string? baseInit = FindNearestMapperBaseInit(e, resolver);
            if (baseInit != null)
                sb.AppendLine($"            Initialize{baseInit}Converter(converter);");
            for (int i = 0; i < e.Columns.Count; i++)
            {
                var c = e.Columns[i];
                if (!c.CanWrite) continue;
                if (IsComplexColumn(c) && string.IsNullOrEmpty(c.ConverterType)) continue;
                if (!IsResponsibleForConverter(e, c, resolver)) continue;
                string tw = StripNullable(c.PropertyType.Replace("global::", ""));
                string field = $"{e.SafeName}_conv_{i}";
                if (!string.IsNullOrEmpty(c.ConverterType))
                {
                    // 列级转换器（ConverterType）：直接使用其实例
                    sb.AppendLine($"            {field} ??= new {c.ConverterType}();");
                }
                else
                {
                    // 注册表解析并缓存到非泛型 IDbValueConverter 字段（一次性初始化，逐行复用）
                    string? dbTypeExpr = GetReadDbValueTypeExpr(c, symbols);
                    string dbValueType = dbTypeExpr ?? $"converter.GetDbValueType(typeof({tw}))";
                    sb.AppendLine($"            {field} ??= converter.GetDbValueConverter(typeof({tw}), {dbValueType});");
                }
            }
            sb.AppendLine("        }");
            sb.AppendLine($"        private static {e.FullName} {e.SafeName}_Mapper(global::LiteOrm.AutoLockDataReader reader)");
            sb.AppendLine("        {");
            sb.AppendLine($"            var entity = new {e.FullName}();");
            // 先取 AutoLockDataReader 的 DbConverter 并一次性初始化本类型所有列转换器
            sb.AppendLine("            var converter = reader.DbConverter;");
            sb.AppendLine($"            Initialize{e.SafeName}Converter(converter);");
            for (int i = 0; i < e.Columns.Count; i++)
            {
                var c = e.Columns[i];
                if (!c.CanWrite) continue;
                if (IsComplexColumn(c) && string.IsNullOrEmpty(c.ConverterType)) continue;

                string type = c.PropertyType.Replace("global::", "");
                string tw = StripNullable(type);
                string readLocal = $"d_{i}";
                string dbType = c.DbType ?? InferDbType(c.Symbol.Type);
                // 非泛型读取委托（object→object），以 GetValue 为输入；分支内各自强转/类型化读取，无外层包裹
                // 继承自有映射器基类的列复用其 {BaseSafeName}_conv_{baseIndex} 字段，不再为子类重复生成。
                string convField = ResolveConverterField(e, c, i, resolver, fullColumnIndexMap);
                sb.AppendLine($"            var {readLocal} = {convField}?.DbReadConverter;");
                // 选择类型化读取方法：列显式声明 DbType 时优先按 DbType 推断（与运行时 _dbTypeReaderMethods 一致），否则按属性 CLR 类型推断
                string? typedRead = GetTypedReadMethodNameFromDbType(dbType) ?? GetTypedReadMethodName(tw);
                string fallback;
                if (typedRead != null)
                    // 统一强转为属性类型，避免 DbType 推断出的读取类型与属性类型不一致导致生成代码编译失败
                    fallback = $"({type})reader.{typedRead}({i})";
                else if (type.Contains("[]"))
                    // 数组（如 byte[]）：Convert.ChangeType 无法转换，保持直接强转
                    fallback = $"({type})reader.GetValue({i})!";
                else if (IsJsonNode(c.Symbol.Type, compilation))
                    // JsonNode 类型列：使用专门的读取方法
                    fallback = $"(System.Text.Json.Nodes.JsonNode.Parse(reader.GetString({i})))";
                else
                    // 无类型化读取方法：用 Convert.ChangeType 将 GetValue 结果转换为目标类型（更宽容，兼容 DB 返回兼容但不同 CLR 类型）
                    fallback = $"({type})Convert.ChangeType(reader.GetValue({i}), typeof({tw}))";
                string readExpr = $"{readLocal} != null ? ({type}){readLocal}(reader.GetValue({i})!) : {fallback}";
                // default({type}) 使用完整属性类型：可空属性（如 Guid?/string）的默认值即为 null
                sb.AppendLine($"            entity.{c.PropertyName} = reader.IsDBNull({i}) ? default({type})! : {readExpr};");
            }
            sb.AppendLine("            return entity;");
            sb.AppendLine("        }");
        }


        /// <summary>
        /// 判断列是否为JsonNode类型列：属性类型为 System.Text.Json.Nodes.JsonNode 或其派生类。
        /// </summary>
        private static bool IsJsonNode(ITypeSymbol typeSymbol, Compilation compilation)
        {
            var jsonNodeSymbol = compilation.GetTypeByMetadataName("System.Text.Json.Nodes.JsonNode");
            if (jsonNodeSymbol is null)
            {
                // 处理 JsonNode 类型在当前编译中不存在的情况
                return false;
            }

            // 使用 SymbolEqualityComparer 进行准确比较
            return SymbolEqualityComparer.Default.Equals(typeSymbol, jsonNodeSymbol);
        }

        /// <summary>
        /// 判断列是否为数组等复杂类型列：集合/数组（非 byte[]，byte[] 视为 Binary）或 DbType 为
        /// Object/Array 的列。这类列默认不生成静态列信息，需预注册转换器处理。
        /// </summary>
        private static bool IsComplexColumn(ColumnInfo c)
        {
            if (c.DbType is "Object" or "Array")
                return true;

            var type = c.Symbol.Type;
            if (type is IArrayTypeSymbol arrayType)
                return arrayType.ElementType.SpecialType != SpecialType.System_Byte; // byte[] → Binary，非复杂
            return type is INamedTypeSymbol named && IsCollectionType(named);
        }

        /// <summary>
        /// 计算读取该列用于转换器查找的 <see cref="DbValueType"/> 表达式。
        /// 列显式声明了 DbType 时返回编译期常量；否则经 <c>converter.GetDbValueType(typeof(属性类型))</c> 运行时推断
        /// （与运行时 <c>GetColumnReadDbType</c> 默认分支一致，支持方言推断）。
        /// </summary>
        private static string? GetReadDbValueTypeExpr(ColumnInfo c, ResolvedSymbols symbols)
        {
            string dbType = c.DbType ?? InferDbType(c.Symbol.Type);
            if (string.IsNullOrEmpty(dbType) || dbType == "Object" || dbType == "Default")
                return null;
            int dbTypeInt = GetEnumMemberValue(symbols.DbType, dbType!);
            if (dbTypeInt < 0) return null;
            return $"(global::LiteOrm.Common.DbValueType)({dbTypeInt})";
        }

        /// <summary>
        /// 剥离可空值类型标记（<c>System.Nullable&lt;T&gt;</c> 或 <c>T?</c>），返回用于转换器查找的核心类型。
        /// </summary>
        private static string StripNullable(string type)
        {
            if (type.StartsWith("System.Nullable<"))
                return type.Substring("System.Nullable<".Length).TrimEnd('>');
            if (type.EndsWith("?") && !type.EndsWith("??"))
                return type.Substring(0, type.Length - 1);
            return type;
        }

        /// <summary>
        /// 根据列声明的 <see cref="DbValueType"/>（枚举名）推断类型化读取方法名，与运行时
        /// <c>DataReaderConverter._dbTypeReaderMethods</c> 的 DbType 映射保持一致；
        /// 无对应方法（Object/Json/Array/Binary/Time/DateTimeOffset/SByte/UInt* 等）返回 null。
        /// </summary>
        private static string? GetTypedReadMethodNameFromDbType(string? dbType)
        {
            if (string.IsNullOrEmpty(dbType)) return null;
            return dbType switch
            {
                "AnsiString" or "AnsiStringFixedLength" or "String" or "StringFixedLength" or "Xml" or "Char" => "GetString",
                "Boolean" => "GetBoolean",
                "Byte" => "GetByte",
                "Int16" => "GetInt16",
                "Int32" => "GetInt32",
                "Int64" => "GetInt64",
                "Single" => "GetFloat",
                "Double" => "GetDouble",
                "Decimal" or "Currency" or "VarNumeric" => "GetDecimal",
                "Date" or "DateTime" or "DateTime2" => "GetDateTime",
                "Guid" => "GetGuid",
                _ => null,
            };
        }

        /// <summary>
        /// 返回核心 CLR 类型对应的类型化读取方法名（与运行时 <c>_dbTypeReaderMethods</c> 选取一致）；无对应方法（复杂/未知类型）返回 null。
        /// </summary>
        private static string? GetTypedReadMethodName(string core) => core switch
        {
            "System.Boolean" or "bool" => "GetBoolean",
            "System.Byte" or "byte" => "GetByte",
            "System.Int16" or "short" => "GetInt16",
            "System.Int32" or "int" => "GetInt32",
            "System.Int64" or "long" => "GetInt64",
            "System.Single" or "float" => "GetFloat",
            "System.Double" or "double" => "GetDouble",
            "System.Decimal" or "decimal" => "GetDecimal",
            "System.String" or "string" => "GetString",
            "System.DateTime" => "GetDateTime",
            "System.Guid" => "GetGuid",
            _ => null,
        };

        // ──────────────────────────────────────────────────────────────
        // 3. 生成 Property Accessors
        // ──────────────────────────────────────────────────────────────
        private static string GeneratePropertyAccessors(List<EntityInfo> entities, ResolvedSymbols symbols)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Reflection;");
            sb.AppendLine("using LiteOrm.Common;");
            sb.AppendLine();
            sb.AppendLine($"namespace {CodeGenHelper.ProviderFullNamespace}");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// 源生成的属性访问器委托，替代运行时 Expression.Compile()。");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    internal static class SourceGeneratedPropertyAccessors");
            sb.AppendLine("    {");
            sb.AppendLine("        public static void RegisterAll()");
            sb.AppendLine("        {");

            foreach (var e in entities)
            {
                foreach (var c in e.Columns)
                {
                    if (!c.CanRead) continue;
                    if (!IsDeclaredOnEntity(c, e.Type)) continue;
                    sb.AppendLine($"            PropertyAccessorExtension.RegisterAccessor(");
                    sb.AppendLine($"                typeof({e.FullName}).Find(\"{c.PropertyName}\")!,");
                    sb.AppendLine($"                {e.SafeName}_{c.PropertyName}_Getter,");
                    if (c.CanWrite)
                        sb.AppendLine($"                {e.SafeName}_{c.PropertyName}_Setter);");
                    else
                        sb.AppendLine($"                null);");
                }
            }

            sb.AppendLine("        }");
            sb.AppendLine();

            // 为每个属性生成 getter/setter
            foreach (var e in entities)
            {
                foreach (var c in e.Columns)
                {
                    if (!IsDeclaredOnEntity(c, e.Type)) continue;
                    GenerateAccessorMethods(sb, e, c);
                }
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void GenerateAccessorMethods(StringBuilder sb, EntityInfo e, ColumnInfo c)
        {
            var entityType = e.FullName;
            var propType = c.PropertyType;

            // Getter
            if (c.CanRead)
            {
                sb.AppendLine();
                sb.AppendLine($"        private static object {e.SafeName}_{c.PropertyName}_Getter(object obj)");
                sb.AppendLine("        {");
                sb.AppendLine($"            return (({entityType})obj).{c.PropertyName}!;");
                sb.AppendLine("        }");
            }

            // Setter
            if (c.CanWrite)
            {
                sb.AppendLine();
                sb.AppendLine($"        private static void {e.SafeName}_{c.PropertyName}_Setter(object obj, object value)");
                sb.AppendLine("        {");
                sb.AppendLine($"            (({entityType})obj).{c.PropertyName} = ({propType})value;");
                sb.AppendLine("        }");
            }
        }

        /// <summary>
        /// 判断列对应的属性是否由当前实体类型自身声明（而非继承自基类）。
        /// 视图类型仅注册自身声明属性的访问器，继承属性的访问器由基类实体注册。
        /// </summary>
        private static bool IsDeclaredOnEntity(ColumnInfo c, INamedTypeSymbol entityType)
            => c.Symbol != null && SymbolEqualityComparer.Default.Equals(c.Symbol.ContainingType, entityType);

        // ──────────────────────────────────────────────────────────────
        // 4. 生成模块初始化器
        // ──────────────────────────────────────────────────────────────
        private static string GenerateModuleInitializer(List<EntityInfo> entities, ResolvedSymbols symbols, int enabledKinds)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using System.Diagnostics.CodeAnalysis;");
            sb.AppendLine("using System.Runtime.CompilerServices;");
            sb.AppendLine("using LiteOrm.Common;");
            sb.AppendLine();
            sb.AppendLine($"namespace {CodeGenHelper.ProviderFullNamespace}");
            sb.AppendLine("{");
            sb.AppendLine("    internal static class LiteOrmGeneratedInitializer");
            sb.AppendLine("    {");
            sb.AppendLine("        [ModuleInitializer]");
            sb.AppendLine("        internal static void Initialize()");
            sb.AppendLine("        {");
            sb.AppendLine("            global::LiteOrm.Common.CommonTableInfoProvider.Install();");
            if ((enabledKinds & Kind_TableInfo) != 0)
                sb.AppendLine("            LiteOrmGeneratedTableInfo.RegisterAll();");
            if ((enabledKinds & Kind_DataReaderMappers) != 0)
                sb.AppendLine("            SourceGeneratedDataReaderMappers.RegisterAll();");
            if ((enabledKinds & Kind_PropertyAccessors) != 0)
                sb.AppendLine("            SourceGeneratedPropertyAccessors.RegisterAll();");
            // 类型名/枚举映射属于表元数据，随 TableInfo 一起开关。
            if ((enabledKinds & Kind_TableInfo) != 0)
            {
                sb.AppendLine("            RegisterTypeResolverNames();");
                sb.AppendLine("            RegisterEnums();");
            }
            sb.AppendLine("        }");
            sb.AppendLine();

            // 类型名/枚举映射方法随 TableInfo 一起开关：关闭时既不调用也不生成方法体，避免死代码。
            if ((enabledKinds & Kind_TableInfo) != 0)
            {
                sb.AppendLine("        /// <summary>");
                sb.AppendLine("        /// 注册所有实体/视图类型到 TypeResolverHelper，使 Expr JSON 反序列化在 NativeAOT 下");
                sb.AppendLine("        /// 无需 Type.GetType / 程序集扫描即可按名称解析类型。");
                sb.AppendLine("        /// </summary>");
                sb.AppendLine("        [UnconditionalSuppressMessage(\"Trimming\", \"IL2110\", Justification = \"Only registers entity type-name mappings; entity members are preserved via DynamicallyAccessedMembers(All), and annotated methods on entity base types are never invoked via reflection.\")]");
                sb.AppendLine("        [UnconditionalSuppressMessage(\"Trimming\", \"IL2111\", Justification = \"Only registers entity type-name mappings; entity members are preserved via DynamicallyAccessedMembers(All), and annotated methods on entity base types are never invoked via reflection.\")]");
                sb.AppendLine("        private static void RegisterTypeResolverNames()");
                sb.AppendLine("        {");

                foreach (var e in entities)
                {
                    if (symbols.TypeResolverHelper == null) break;
                    // 先注册全名（Expr JSON 使用 DefaultTypeNameResolver.GetName = FullName），
                    // 再注册短名（保持 TypeResolverHelper.GetName 返回短名的原有行为）。
                    sb.AppendLine($"            TypeResolverHelper.Register(typeof({e.FullName}).FullName!, typeof({e.FullName}));");
                    sb.AppendLine($"            TypeResolverHelper.Register(typeof({e.FullName}).Name, typeof({e.FullName}));");
                }

                sb.AppendLine("        }");
                sb.AppendLine();

                var enumInfos = CollectEnumInfos(entities, symbols);
                sb.AppendLine("        /// <summary>");
                sb.AppendLine("        /// 预注册实体/视图列所用枚举类型的显示名称映射，替代 NativeAOT 下运行时反射扫描。");
                sb.AppendLine("        /// </summary>");
                sb.AppendLine("        private static void RegisterEnums()");
                sb.AppendLine("        {");

                if (symbols.EnumUtil != null)
                {
                    foreach (var enumInfo in enumInfos)
                    {
                        sb.AppendLine($"            global::LiteOrm.EnumUtil.Register(typeof({enumInfo.FullName}), new global::System.Collections.Generic.KeyValuePair<global::System.Enum, string>[]");
                        sb.AppendLine("            {");
                        for (int i = 0; i < enumInfo.Fields.Count; i++)
                        {
                            var f = enumInfo.Fields[i];
                            var trailing = i < enumInfo.Fields.Count - 1 ? "," : "";
                            sb.AppendLine($"                new global::System.Collections.Generic.KeyValuePair<global::System.Enum, string>({enumInfo.FullName}.{f.Name}, \"{EscapeString(f.DisplayName)}\"){trailing}");
                        }
                        sb.AppendLine("            });");
                    }
                }

                sb.AppendLine("        }");
            }
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// 收集实体/视图列中使用的所有枚举类型及其字段显示名称，
        /// 供生成器预注册到 <c>EnumUtil</c>。
        /// </summary>
        private static List<EnumInfo> CollectEnumInfos(List<EntityInfo> entities, ResolvedSymbols symbols)
        {
            var result = new List<EnumInfo>();
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);

            foreach (var e in entities)
            {
                foreach (var c in e.Columns)
                {
                    var type = c.Symbol?.Type;
                    if (type is null) continue;
                    // 解包 Nullable<T>
                    if (type is INamedTypeSymbol nts && nts.IsGenericType &&
                        nts.OriginalDefinition?.SpecialType == SpecialType.System_Nullable_T &&
                        nts.TypeArguments.Length == 1)
                        type = nts.TypeArguments[0];
                    if (type is not INamedTypeSymbol named || named.TypeKind != TypeKind.Enum) continue;
                    if (!seen.Add(named)) continue;

                    var fields = new List<EnumFieldInfo>();
                    foreach (var member in named.GetMembers())
                    {
                        if (member is IFieldSymbol field &&
                            field.IsConst &&
                            field.HasConstantValue &&
                            field.DeclaredAccessibility == Accessibility.Public &&
                            field.Name != "value__")
                        {
                            fields.Add(new EnumFieldInfo(field.Name, GetEnumFieldDisplayName(field, symbols)));
                        }
                    }
                    result.Add(new EnumInfo(
                        named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        fields));
                }
            }
            return result;
        }

        private static string GetEnumFieldDisplayName(IFieldSymbol field, ResolvedSymbols symbols)
        {
            foreach (var attr in field.GetAttributes())
            {
                if (symbols.DisplayNameAttribute != null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.DisplayNameAttribute))
                {
                    if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string dn && !string.IsNullOrEmpty(dn))
                        return dn;
                }
            }
            foreach (var attr in field.GetAttributes())
            {
                if (symbols.DescriptionAttribute != null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.DescriptionAttribute))
                {
                    if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string de && !string.IsNullOrEmpty(de))
                        return de;
                }
            }
            return field.Name;
        }

        private static string EscapeString(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private sealed class EnumInfo
        {
            public EnumInfo(string fullName, List<EnumFieldInfo> fields) { FullName = fullName; Fields = fields; }
            public string FullName { get; }
            public List<EnumFieldInfo> Fields { get; }
        }

        private sealed class EnumFieldInfo
        {
            public EnumFieldInfo(string name, string displayName) { Name = name; DisplayName = displayName; }
            public string Name { get; }
            public string DisplayName { get; }
        }

        // ──────────────────────────────────────────────────────────────
        // 5. 生成 AOT 类型注册代码
        //    扫描编译中所有引用的程序集，查找继承自 SqlBuilder / DbConnection 的类型，
        //    在模块初始化器中生成 RegisterSqlBuilderType<T>() /
        //    RegisterDbConnectionType<T>() 调用，以支持 NativeAOT。
        //    通过基类继承关系自动发现派生类型，无需维护硬编码列表。
        // ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 读取当前编译单元声明的 <c>[assembly: LiteOrmCodeGen]</c> 要生成的内容掩码。
        /// 无此特性或声明 <c>Default</c>（0）时返回 0（按 AOT 自动判定）；声明 <c>Never</c> 时返回 Never 位；
        /// 存在但未传构造参数时默认生成全部（与 <see cref="LiteOrmCodeGenKind.All"/> 一致）。
        /// </summary>
        private static int GetConfiguredKinds(Compilation compilation)
        {
            foreach (var attr in compilation.Assembly.GetAttributes())
            {
                if (attr.AttributeClass != null &&
                    attr.AttributeClass.ToDisplayString() == CodeGenAttributeFullTypeName)
                {
                    if (attr.ConstructorArguments.Length > 0 &&
                        attr.ConstructorArguments[0].Value is not null)
                    {
                        int kinds = Convert.ToInt32(attr.ConstructorArguments[0].Value);
                        // Never 优先：与其他位组合时统一归一到 Never，确保不生成任何内容。
                        return (kinds & Kind_Never) != 0 ? Kind_Never : kinds;
                    }
                    // All（31）：与 LiteOrm.Common.LiteOrmCodeGenKind.All 一致。
                    return (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3) | (1 << 4);
                }
            }
            return 0;
        }

        /// <summary>
        /// 计算某类内容是否应生成：声明了 <c>[assembly: LiteOrmCodeGen]</c> 时以定义为唯一依据
        /// （<paramref name="relevantMask"/> 与定义位求交集，不依赖 AOT）；未声明时按
        /// <paramref name="isAot"/> 自动判定（AOT 开启即启用 <paramref name="relevantMask"/> 全位）。
        /// </summary>
        private static int GetEnabledKinds(Compilation compilation, int relevantMask, bool isAot)
        {
            int configured = GetConfiguredKinds(compilation);
            return configured != 0 ? configured & relevantMask : (isAot ? relevantMask : 0);
        }

        /// <summary>
        /// 判断某一位置 <paramref name="kindBit"/> 对应的内容是否应生成：声明了
        /// <c>[assembly: LiteOrmCodeGen]</c> 时以定义为唯一依据；未声明时按 AOT 自动判定。
        /// </summary>
        private static bool ShouldGenerateKind(Compilation compilation, int kindBit, bool isAot)
        {
            int configured = GetConfiguredKinds(compilation);
            return configured != 0 ? (configured & kindBit) != 0 : isAot;
        }

        private static void GenerateAotTypeRegistration(SourceProductionContext spc, Compilation compilation)
        {
            var registrationLines = new List<string>();

            // 查找 SqlBuilder 派生类型
            var sqlBuilderBaseType = compilation.GetTypeByMetadataName("LiteOrm.SqlBuilder");
            if (sqlBuilderBaseType != null &&
                compilation.GetTypeByMetadataName("LiteOrm.SqlBuilderFactory") != null)
            {
                foreach (var derivedType in FindDerivedTypes(compilation, sqlBuilderBaseType))
                {
                    var fullyQualified = derivedType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    registrationLines.Add($"            SqlBuilderFactory.RegisterSqlBuilderType<{fullyQualified}>();");
                }
            }

            // 查找 DbConnection 派生类型
            var dbConnectionBaseType = compilation.GetTypeByMetadataName("System.Data.Common.DbConnection");
            if (dbConnectionBaseType != null &&
                compilation.GetTypeByMetadataName("LiteOrm.DAOContextPoolFactory") != null)
            {
                foreach (var derivedType in FindDerivedTypes(compilation, dbConnectionBaseType))
                {
                    var fullyQualified = derivedType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    registrationLines.Add($"            DAOContextPoolFactory.RegisterDbConnectionType<{fullyQualified}>();");
                }
            }

            if (registrationLines.Count == 0) return;

            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("using System.Runtime.CompilerServices;");
            sb.AppendLine("using System.Diagnostics.CodeAnalysis;");
            sb.AppendLine("using LiteOrm;");
            sb.AppendLine();
            sb.AppendLine($"namespace {CodeGenHelper.ProviderFullNamespace}");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// 源生成的 AOT 类型注册器，在模块初始化时预注册 SqlBuilder 和 DbConnection 类型，");
            sb.AppendLine("    /// 以支持 NativeAOT 下的类型实例化。");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    internal static class LiteOrmAotTypeRegistration");
            sb.AppendLine("    {");
            sb.AppendLine("        [ModuleInitializer]");
            sb.AppendLine("        [UnconditionalSuppressMessage(\"Trimming\", \"IL2111\", Justification = \"Only registers type-name mappings with TypeResolverHelper; does not invoke annotated SqlBuilder / DbConnection methods via reflection.\")]");
            sb.AppendLine("        internal static void RegisterAotTypes()");
            sb.AppendLine("        {");
            foreach (var line in registrationLines)
            {
                sb.AppendLine(line);
            }
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");

            spc.AddSource("AotTypeRegistration.g.cs", sb.ToString());
        }

        /// <summary>
        /// 在编译的所有程序集中查找继承自指定基类型的非抽象、具有公共无参构造函数的类型。
        /// <para>
        /// 仅扫描直接引用了基类型所在程序集的引用程序集，以避免遍历无关程序集。
        /// </para>
        /// </summary>
        private static List<INamedTypeSymbol> FindDerivedTypes(Compilation compilation, INamedTypeSymbol baseType)
        {
            var result = new List<INamedTypeSymbol>();
            var baseTypeAssembly = baseType.ContainingAssembly;
            var visited = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);

            // 扫描源程序集
            CollectDerivedTypes(compilation.Assembly.GlobalNamespace, baseType, result);
            visited.Add(compilation.Assembly);

            // 扫描引用程序集中直接引用了基类型所在程序集的
            foreach (var module in compilation.Assembly.Modules)
            {
                foreach (var refAssembly in module.ReferencedAssemblySymbols)
                {
                    if (visited.Contains(refAssembly)) continue;

                    // 基类型自身的程序集或引用了基类型程序集的程序集才可能包含派生类型
                    if (refAssembly.Equals(baseTypeAssembly, SymbolEqualityComparer.Default) ||
                        AssemblyReferencesAssembly(refAssembly, baseTypeAssembly))
                    {
                        visited.Add(refAssembly);
                        CollectDerivedTypes(refAssembly.GlobalNamespace, baseType, result);
                    }
                }
            }

            result.Sort((a, b) => string.Compare(a.ToDisplayString(), b.ToDisplayString(), StringComparison.Ordinal));
            return result;
        }

        /// <summary>
        /// 检查程序集是否直接引用了目标程序集。
        /// </summary>
        private static bool AssemblyReferencesAssembly(IAssemblySymbol assembly, IAssemblySymbol target)
        {
            foreach (var module in assembly.Modules)
            {
                foreach (var refAssembly in module.ReferencedAssemblySymbols)
                {
                    if (refAssembly.Equals(target, SymbolEqualityComparer.Default))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 递归遍历命名空间，收集继承自指定基类型的类型。
        /// </summary>
        private static void CollectDerivedTypes(INamespaceSymbol namespaceSymbol, INamedTypeSymbol baseType, List<INamedTypeSymbol> result)
        {
            foreach (var member in namespaceSymbol.GetMembers())
            {
                if (member is INamespaceSymbol ns)
                {
                    CollectDerivedTypes(ns, baseType, result);
                }
                else if (member is INamedTypeSymbol typeSymbol)
                {
                    CheckTypeAndNested(typeSymbol, baseType, result);
                }
            }
        }

        /// <summary>
        /// 检查类型及其嵌套类型是否继承自指定基类型且满足注册条件。
        /// </summary>
        private static void CheckTypeAndNested(INamedTypeSymbol typeSymbol, INamedTypeSymbol baseType, List<INamedTypeSymbol> result)
        {
            if (!typeSymbol.IsAbstract &&
                InheritsFrom(typeSymbol, baseType) &&
                HasPublicParameterlessConstructor(typeSymbol))
            {
                result.Add(typeSymbol);
            }

            // 递归检查嵌套类型
            foreach (var nested in typeSymbol.GetTypeMembers())
            {
                CheckTypeAndNested(nested, baseType, result);
            }
        }

        /// <summary>
        /// 检查类型是否继承自指定基类型（含间接继承）。
        /// </summary>
        private static bool InheritsFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
        {
            var current = type.BaseType;
            while (current != null)
            {
                if (current.Equals(baseType, SymbolEqualityComparer.Default))
                    return true;
                current = current.BaseType;
            }
            return false;
        }

        /// <summary>
        /// 检查类型是否具有公共无参构造函数。
        /// </summary>
        private static bool HasPublicParameterlessConstructor(INamedTypeSymbol typeSymbol)
        {
            foreach (var constructor in typeSymbol.InstanceConstructors)
            {
                if (constructor.Parameters.IsEmpty && constructor.DeclaredAccessibility == Accessibility.Public)
                    return true;
            }
            return false;
        }
    }
}
