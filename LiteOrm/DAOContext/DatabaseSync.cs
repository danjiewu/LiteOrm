using LiteOrm.Common;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm
{
    /// <summary>
    /// 数据库同步器，负责在 DAO 执行命令前确保相关表结构存在且包含必要列。
    /// </summary>
    public class DatabaseSync : IDisposable
    {
        private readonly ConcurrentDictionary<string, HashSet<string>> _tableColumns = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _tableCreationLocks = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _createdTables = new(StringComparer.OrdinalIgnoreCase);
        private readonly DAOContextPool _daoContextPool;
        private SqlBuilder sqlBuilder => _daoContextPool.SqlBuilder;
        /// <summary>
        ///
        /// </summary>
        /// <param name="daoContextPool"></param>
        public DatabaseSync(DAOContextPool daoContextPool)
        {
            _daoContextPool = daoContextPool;
        }

        /// <summary>
        /// 在对某个实体类型同步时触发，用于判定是否需要同步。
        /// 可通过设置 <see cref="TableSyncingEventArgs.ShouldSync"/> 来覆盖默认的连接池级 <see cref="DAOContextPool.SyncTable"/> 决策，
        /// 从而实现实体类级别的细粒度同步控制。
        /// </summary>
        public event EventHandler<TableSyncingEventArgs>? OnTableSyncing;

        /// <summary>
        /// 判定是否需要对指定实体类型执行表结构同步。
        /// 优先级从高到低依次为：<see cref="OnTableSyncing"/> 订阅者、<see cref="TableDefinition.SyncTable"/>（Never/Always 覆盖数据源配置）、连接池级 <see cref="DAOContextPool.SyncTable"/>。
        /// </summary>
        /// <param name="objectType">实体类型。</param>
        /// <param name="tableName">解析后的表名（已应用 tableArgs）。</param>
        /// <returns>若需要同步返回 true，否则返回 false。</returns>
        protected bool ShouldSyncTable([DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string tableName)
        {
            bool defaultSync = _daoContextPool.SyncTable;

            // 优先使用 TableDefinition.SyncTable 的显式配置（Never / Always 覆盖数据源级配置）
            var tableDefinition = TableInfoProvider.Instance.GetTableDefinition(objectType);
            if (tableDefinition != null)
            {
                switch (tableDefinition.SyncTable)
                {
                    case SyncTableMode.Never:
                        defaultSync = false;
                        break;
                    case SyncTableMode.Always:
                        defaultSync = true;
                        break;
                }
            }

            var handler = OnTableSyncing;
            if (handler == null) return defaultSync;

            var args = new TableSyncingEventArgs(objectType, tableName, defaultSync);
            handler(this, args);
            return args.ShouldSync;
        }
        /// <summary>
        /// 将指定表名标记为已创建，同时缓存已知列名集合。
        /// </summary>
        public void MarkTableCreated(string tableName, IEnumerable<string>? columnNames = null)
        {
            var cols = columnNames != null
                ? new HashSet<string>(columnNames, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _tableColumns.TryAdd(tableName, cols);
        }

        /// <summary>
        /// 获取指定表名的创建锁，用于确保同一表名只被创建一次。
        /// </summary>
        internal SemaphoreSlim GetTableCreationLock(string tableName)
            => _tableCreationLocks.GetOrAdd(tableName, _ => new SemaphoreSlim(1, 1));

        /// <summary>
        /// 生成表名和对象类型的联合主键。
        /// </summary>
        private static string GetTableTypeKey(string tableName, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType)
            => $"{tableName}|{objectType.FullName}";

        /// <summary>
        /// 确保指定表已在数据库中存在且包含所有必要的列。
        /// 同步版本，供 DAO 在命令构建前调用。
        /// </summary>
        public void EnsureTable(DAOContext daoContext, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string[]? tableArgs = null)
        {
            if (typeof(IArged).IsAssignableFrom(objectType) && (tableArgs == null || tableArgs.Length == 0)) return;

            string? tableName = ResolveTableName(objectType, tableArgs);
            if (tableName == null) return;
            if (!ShouldSyncTable(objectType, tableName)) return;

            var statements = ResolveEnsureTableDdl(daoContext, objectType, tableArgs);
            if (statements.Count == 0) return;
            ApplyDdl(daoContext, statements);
        }

        /// <summary>
        /// 确保指定表已在数据库中存在且包含所有必要的列。
        /// 异步版本，供初始化器调用。
        /// </summary>
        public async Task EnsureTableAsync(DAOContext daoContext, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string[]? tableArgs = null)
        {
            if (typeof(IArged).IsAssignableFrom(objectType) && (tableArgs == null || tableArgs.Length == 0)) return;

            string? tableName = ResolveTableName(objectType, tableArgs);
            if (tableName == null) return;
            if (!ShouldSyncTable(objectType, tableName)) return;

            var statements = await ResolveEnsureTableDdlAsync(daoContext, objectType, tableArgs).ConfigureAwait(false);
            if (statements.Count == 0) return;
            await ApplyDdlAsync(daoContext, statements).ConfigureAwait(false);
        }

        /// <summary>
        /// 根据实体类型与动态表名参数解析出最终的表名。
        /// </summary>
        /// <returns>解析后的表名；若该类型无表定义则返回 null。</returns>
        private static string? ResolveTableName([DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string[]? tableArgs)
        {
            var tableDefinition = TableInfoProvider.Instance.GetTableDefinition(objectType);
            if (tableDefinition == null) return null;
            return tableArgs != null && tableArgs.Length > 0
                ? string.Format(tableDefinition.Name!, tableArgs)
                : tableDefinition.Name!;
        }

        /// <summary>
        /// 根据实体类型和数据库当前状态，计算出需要执行的 DDL 语句列表（同步版本）。
        /// 内部自动获取连接、加锁、检查数据库、更新列缓存，并在完成后将表标记为已处理。
        /// 若表已处理则直接返回空列表，可安全用于 DDL 预览与导出。
        /// </summary>
        /// <param name="daoContext">DAO 上下文实例。</param>
        /// <param name="objectType">实体类型。</param>
        /// <param name="tableArgs">动态表名参数，适用于实现了 <see cref="IArged"/> 的类型。</param>
        /// <returns>需要执行的 DDL 语句列表（CREATE TABLE、ADD COLUMN、CREATE INDEX）。</returns>
        public List<string> ResolveEnsureTableDdl(DAOContext daoContext, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string[]? tableArgs = null)
        {
            var tableDefinition = TableInfoProvider.Instance.GetTableDefinition(objectType);
            if (tableDefinition == null) return new List<string>();

            string tableName = tableArgs != null && tableArgs.Length > 0
                ? string.Format(tableDefinition.Name!, tableArgs)
                : tableDefinition.Name!;
            string tableTypeKey = GetTableTypeKey(tableName, objectType);

            if (_createdTables.ContainsKey(tableTypeKey))
                return new List<string>();

            var sem = GetTableCreationLock(tableName);
            if (!sem.Wait(10000))
                throw new TimeoutException($"Unable to acquire table creation lock for table '{tableName}'");
            try
            {
                if (_createdTables.ContainsKey(tableTypeKey))
                    return new List<string>();

                var statements = ResolveEnsureTableDdlCore(daoContext, tableName, tableDefinition);
                _createdTables.TryAdd(tableTypeKey, 0);
                return statements;

            }
            finally { sem.Release(); }
        }

        /// <summary>
        /// 根据实体类型和数据库当前状态，计算出需要执行的 DDL 语句列表（异步版本）。
        /// </summary>
        public async Task<List<string>> ResolveEnsureTableDdlAsync(DAOContext daoContext, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string[]? tableArgs = null)
        {
            var tableDefinition = TableInfoProvider.Instance.GetTableDefinition(objectType);
            if (tableDefinition == null) return new List<string>();

            string tableName = tableArgs != null && tableArgs.Length > 0
                ? string.Format(tableDefinition.Name!, tableArgs)
                : tableDefinition.Name!;
            string tableTypeKey = GetTableTypeKey(tableName, objectType);

            if (_createdTables.ContainsKey(tableTypeKey))
                return new List<string>();

            var sem = GetTableCreationLock(tableName);
            if (!await sem.WaitAsync(10000).ConfigureAwait(false))
                throw new TimeoutException($"Unable to acquire table creation lock for table '{tableName}'");
            try
            {
                if (_createdTables.ContainsKey(tableTypeKey))
                    return new List<string>();
                var statements = await ResolveEnsureTableDdlCoreAsync(daoContext, tableName, tableDefinition).ConfigureAwait(false);
                _createdTables.TryAdd(tableTypeKey, 0);
                return statements;

            }
            finally { sem.Release(); }
        }

        /// <summary>
        /// 清空表结构缓存及已处理标记，以便下次调用时重新检查数据库状态。
        /// </summary>
        public void ClearTableCache()
        {
            _tableColumns.Clear();
            _createdTables.Clear();
        }

        private List<string> ResolveEnsureTableDdlCore(
            DAOContext daoContext, string tableName, TableDefinition tableDefinition)
        {
            // 计算列（非实际列）不参与建表/补列 DDL
            var cols = tableDefinition.Columns.Where(c => !c.IsComputed).ToList();
            var statements = new List<string>();

            if (!_tableColumns.ContainsKey(tableName))
            {
                // 表不在缓存中，需要检查数据库
                if (!TableExistsSync(daoContext, sqlBuilder, tableName))
                {
                    // 表不存在，生成建表语句
                    statements.Add(sqlBuilder.BuildCreateTableSql(tableName, cols));
                    statements.AddRange(BuildIndexStatements(tableName, cols, tableDefinition.Indexes));
                    _tableColumns[tableName] = new HashSet<string>(cols.Select(c => c.Name!), StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    // 表存在，生成补列语句
                    var existingCols = GetExistingColumnsSync(daoContext, sqlBuilder.ToSqlName(tableName));
                    var missing = cols.Where(c => !existingCols.Contains(c.Name!)).ToList();
                    if (missing.Count > 0)
                    {
                        statements.Add(sqlBuilder.BuildAddColumnsSql(tableName, missing));
                        var updateSql = BuildMissingColumnsDefaultUpdateSql(tableName, missing);
                        if (updateSql != null) statements.Add(updateSql);
                        statements.AddRange(BuildIndexStatements(tableName, missing, null));
                        foreach (var c in missing) existingCols.Add(c.Name!);
                    }
                    foreach (var c in cols) existingCols.Add(c.Name!);
                    statements.AddRange(BuildIndexStatements(tableName, Enumerable.Empty<ColumnDefinition>(), tableDefinition.Indexes));
                    _tableColumns[tableName] = existingCols;
                }
            }
            else
            {
                // 表在缓存中，检查是否需要添加列
                var knownCols = _tableColumns[tableName];
                var missing = cols.Where(c => !knownCols.Contains(c.Name!)).ToList();
                if (missing.Count > 0)
                {
                    var existingCols = GetExistingColumnsSync(daoContext, sqlBuilder.ToSqlName(tableName));
                    var actualMissing = missing.Where(c => !existingCols.Contains(c.Name!)).ToList();
                    if (actualMissing.Count > 0)
                    {
                        statements.Add(sqlBuilder.BuildAddColumnsSql(tableName, actualMissing));
                        var updateSql = BuildMissingColumnsDefaultUpdateSql(tableName, actualMissing);
                        if (updateSql != null) statements.Add(updateSql);
                        statements.AddRange(BuildIndexStatements(tableName, actualMissing, null));
                    }
                    statements.AddRange(BuildIndexStatements(tableName, Enumerable.Empty<ColumnDefinition>(), tableDefinition.Indexes));
                    var newCols = new HashSet<string>(knownCols, StringComparer.OrdinalIgnoreCase);
                    foreach (var c in missing) newCols.Add(c.Name!);
                    _tableColumns[tableName] = newCols;
                }
            }

            return statements;
        }

        private async Task<List<string>> ResolveEnsureTableDdlCoreAsync(
            DAOContext daoContext, string tableName, TableDefinition tableDefinition)
        {
            // 计算列（非实际列）不参与建表/补列 DDL
            var cols = tableDefinition.Columns.Where(c => !c.IsComputed).ToList();
            var statements = new List<string>();

            if (!_tableColumns.ContainsKey(tableName))
            {
                // 表不在缓存中，需要检查数据库
                if (!await TableExistsAsync(daoContext, tableName).ConfigureAwait(false))
                {
                    // 表不存在，生成建表语句
                    statements.Add(sqlBuilder.BuildCreateTableSql(tableName, cols));
                    statements.AddRange(BuildIndexStatements(tableName, cols, tableDefinition.Indexes));
                    _tableColumns[tableName] = new HashSet<string>(cols.Select(c => c.Name!), StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    // 表存在，生成补列语句
                    var existingCols = await GetExistingColumnsAsync(daoContext, sqlBuilder.ToSqlName(tableName)).ConfigureAwait(false);
                    var missing = cols.Where(c => !existingCols.Contains(c.Name!)).ToList();
                    if (missing.Count > 0)
                    {
                        statements.Add(sqlBuilder.BuildAddColumnsSql(tableName, missing));
                        var updateSql = BuildMissingColumnsDefaultUpdateSql(tableName, missing);
                        if (updateSql != null) statements.Add(updateSql);
                        statements.AddRange(BuildIndexStatements(tableName, missing, null));
                        foreach (var c in missing) existingCols.Add(c.Name!);
                    }
                    foreach (var c in cols) existingCols.Add(c.Name!);
                    statements.AddRange(BuildIndexStatements(tableName, Enumerable.Empty<ColumnDefinition>(), tableDefinition.Indexes));
                    _tableColumns[tableName] = existingCols;
                }
            }
            else
            {
                // 表在缓存中，检查是否需要添加列
                var knownCols = _tableColumns[tableName];
                var missing = cols.Where(c => !knownCols.Contains(c.Name!)).ToList();
                if (missing.Count > 0)
                {
                    var existingCols = await GetExistingColumnsAsync(daoContext, sqlBuilder.ToSqlName(tableName)).ConfigureAwait(false);
                    var actualMissing = missing.Where(c => !existingCols.Contains(c.Name!)).ToList();
                    if (actualMissing.Count > 0)
                    {
                        statements.Add(sqlBuilder.BuildAddColumnsSql(tableName, actualMissing));
                        var updateSql = BuildMissingColumnsDefaultUpdateSql(tableName, actualMissing);
                        if (updateSql != null) statements.Add(updateSql);
                        statements.AddRange(BuildIndexStatements(tableName, actualMissing, null));
                    }
                    statements.AddRange(BuildIndexStatements(tableName, Enumerable.Empty<ColumnDefinition>(), tableDefinition.Indexes));
                    var newCols = new HashSet<string>(knownCols, StringComparer.OrdinalIgnoreCase);
                    foreach (var c in missing) newCols.Add(c.Name!);
                    _tableColumns[tableName] = newCols;
                }
            }

            return statements;
        }

        /// <summary>
        /// 生成列级索引（<see cref="ColumnDefinition.IsIndex"/> / <see cref="ColumnDefinition.IsUnique"/>）
        /// 与表级联合索引（<see cref="TableDefinition.Indexes"/>）的创建语句。
        /// </summary>
        private List<string> BuildIndexStatements(
            string tableName, IEnumerable<ColumnDefinition> columns, IEnumerable<IndexDefinition>? indexes)
        {
            var statements = new List<string>();
            foreach (var col in columns.Where(c => c.IsIndex || c.IsUnique))
                statements.Add(sqlBuilder.BuildCreateIndexSql(tableName, col));
            if (indexes is not null)
            {
                foreach (var index in indexes)
                    statements.Add(sqlBuilder.BuildCreateIndexSql(tableName, index));
            }
            return statements;
        }

        private void ApplyDdl(DAOContext daoContext, List<string> statements)
        {
            foreach (var sql in statements)
            {
                if (sql.TrimStart().StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)
                    && sql.IndexOf("INDEX", StringComparison.OrdinalIgnoreCase) >= 0)
                    try { ExecuteSqlSync(daoContext, sql); } catch { }
                else
                {
                    try
                    {
                        ExecuteSqlSync(daoContext, sql);
                    }
                    catch (Exception ex) when (LogCreateTableFailure(sql, ex))
                    {
                        throw;
                    }
                }
            }
        }

        private async Task ApplyDdlAsync(DAOContext daoContext, List<string> statements)
        {
            foreach (var sql in statements)
            {
                if (sql.TrimStart().StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)
                    && sql.IndexOf("INDEX", StringComparison.OrdinalIgnoreCase) >= 0)
                    try { await ExecuteSqlAsync(daoContext, sql).ConfigureAwait(false); } catch { }
                else
                {
                    try
                    {
                        await ExecuteSqlAsync(daoContext, sql).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (LogCreateTableFailure(sql, ex))
                    {
                        throw;
                    }
                }
            }
        }

        private bool LogCreateTableFailure(string sql, Exception ex)
        {
            if (!sql.TrimStart().StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
                return false;

            _daoContextPool.Logger?.LogError("Failed to create table in pool '{PoolName}'. Error: {ErrorMessage}. SQL: {Sql}", _daoContextPool.Name, ex.Message, sql);
            return false;
        }

        private bool TableExistsSync(DAOContext daoContext, SqlBuilder sqlBuilder, string tableName)
        {
            try
            {
                using var cmd = daoContext.DbConnection.CreateCommand();
                cmd.CommandText = $"SELECT 1 FROM {sqlBuilder.ToSqlName(tableName)} WHERE 1=0";
                cmd.ExecuteScalar();
                return true;
            }
            catch { return false; }
        }

        private async Task<bool> TableExistsAsync(DAOContext daoContext, string tableName)
        {
            try
            {
                using var cmd = daoContext.CreateCommand();
                cmd.CommandText = $"SELECT 1 FROM {sqlBuilder.ToSqlName(tableName)} WHERE 1=0";
                await cmd.ExecuteScalarAsync().ConfigureAwait(false);
                return true;
            }
            catch { return false; }
        }

        private HashSet<string> GetExistingColumnsSync(DAOContext daoContext, string quotedTableName)
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var cmd = daoContext.CreateCommand();
                cmd.CommandText = $"SELECT * FROM {quotedTableName} WHERE 1=0";
                using var reader = cmd.ExecuteReader();
                for (int i = 0; i < reader.FieldCount; i++)
                    columns.Add(reader.GetName(i));
            }
            catch
            {
                var schema = daoContext.DbConnection.GetSchema("Columns", new[] { null, null, quotedTableName });
                foreach (DataRow row in schema.Rows)
                    columns.Add(row["COLUMN_NAME"].ToString()!);
            }
            return columns;
        }

        private async Task<HashSet<string>> GetExistingColumnsAsync(DAOContext daoContext, string quotedTableName)
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var cmd = daoContext.CreateCommand();
                cmd.CommandText = $"SELECT * FROM {quotedTableName} WHERE 1=0";
                using var reader = await cmd.ExecuteReaderAsync(CancellationToken.None).ConfigureAwait(false);
                for (int i = 0; i < reader.FieldCount; i++)
                    columns.Add(reader.GetName(i));
            }
            catch
            {
                var schema = daoContext.DbConnection.GetSchema("Columns", new[] { null, null, quotedTableName });
                foreach (DataRow row in schema.Rows)
                    columns.Add(row["COLUMN_NAME"].ToString()!);
            }
            return columns;
        }

        private void ExecuteSqlSync(DAOContext daoContext, string sql)
        {
            using var cmd = daoContext.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// 为新增列中未指定 <see cref="ColumnDefinition.DefaultValue"/> 但属性为非空值类型的列，
        /// 生成一条全量 UPDATE 语句，将这些列在已有行中的 NULL 值填充为类型相关的默认值。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="columns">本次新增的列集合。</param>
        /// <returns>UPDATE 语句；若无符合条件的列则返回 <c>null</c>。</returns>
        private string? BuildMissingColumnsDefaultUpdateSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var setters = new List<string>();
            foreach (var column in columns)
            {
                if (column.IsIdentity) continue;
                if (!string.IsNullOrEmpty(column.DefaultValue)) continue;

                var propType = column.PropertyType;
                if (!propType.IsValueType) continue;
                if (Nullable.GetUnderlyingType(propType) != null) continue;

                string quotedCol = sqlBuilder.ToSqlName(column.Name!);
                string defaultValue = sqlBuilder.GetDefaultValueSql(column);
                setters.Add($"{quotedCol} = {defaultValue}");
            }
            if (setters.Count == 0) return null;
            return $"UPDATE {sqlBuilder.ToSqlName(tableName)} SET {string.Join(", ", setters)}";
        }

        private async Task ExecuteSqlAsync(DAOContext daoContext, string sql)
        {
            using var cmd = daoContext.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        /// <summary>
        /// 释放当前对象占用的所有资源。
        /// </summary>
        /// <remarks>
        /// 该方法会释放所有表创建锁的信号量，并清空表列缓存和已创建表的标记。
        /// </remarks>
        public void Dispose()
        {
            foreach (var sem in _tableCreationLocks.Values)
            {
                sem.Dispose();
            }

            _tableColumns.Clear();
            _createdTables.Clear();
        }
    }

    /// <summary>
    /// 为 <see cref="DatabaseSync.OnTableSyncing"/> 事件提供数据，支持实体类级别的表结构同步判定。
    /// </summary>
    public class TableSyncingEventArgs : EventArgs
    {
        /// <summary>
        /// 初始化 <see cref="TableSyncingEventArgs"/> 类的新实例。
        /// </summary>
        /// <param name="objectType">待同步的实体类型。</param>
        /// <param name="tableName">解析后的表名（已应用 tableArgs）。</param>
        /// <param name="defaultSync">基于连接池级 <see cref="DAOContextPool.SyncTable"/> 的默认决策。</param>
        public TableSyncingEventArgs([DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            Type objectType, string tableName, bool defaultSync)
        {
            ObjectType = objectType;
            TableName = tableName;
            ShouldSync = defaultSync;
        }

        /// <summary>
        /// 获取待同步的实体类型。
        /// </summary>
        public Type ObjectType { get; }

        /// <summary>
        /// 获取解析后的表名（已应用 tableArgs）。
        /// </summary>
        public string TableName { get; }

        /// <summary>
        /// 获取或设置是否需要对该实体类型执行表结构同步。
        /// 默认值为连接池级 <see cref="DAOContextPool.SyncTable"/> 配置，订阅者可覆盖此决策。
        /// </summary>
        public bool ShouldSync { get; set; }
    }
}
