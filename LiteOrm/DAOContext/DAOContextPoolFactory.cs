using LiteOrm.Common;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading.Tasks;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using System.Data.Common;

namespace LiteOrm
{
    /// <summary>
    /// DAOContext 连接池工厂类 - 管理多个数据源的连接池
    /// </summary>
    /// <remarks>
    /// DAOContextPoolFactory 是一个工厂类，负责为每个配置的数据源创建和管理对应的连接池。
    /// 
    /// 主要功能包括：
    /// 1. 连接池创建 - 根据数据源配置创建对应的连接池
    /// 2. 连接池管理 - 管理多个数据源的连接池
    /// 3. 连接池获取 - 根据数据源名称获取对应的连接池
    /// 4. 自动初始化 - 在构造时自动初始化所有配置的连接池
    /// 5. 线程安全 - 使用 ConcurrentDictionary 和锁确保线程安全
    /// 6. 资源管理 - 实现 IDisposable 接口确保所有连接池资源正确释放
    /// 7. 生命周期管理 - 管理连接池的创建和销毁生命周期
    /// 
    /// 该类通过依赖注入框架以单例方式注册，通常由 SessionManager 使用来获取连接。
    /// 
    /// 使用示例：
    /// <code>
    /// var factory = serviceProvider.GetRequiredService&lt;DAOContextPoolFactory&gt;();
    /// 
    /// // 获取指定数据源的连接池
    /// var pool = factory.GetDataSourcePool(\"DefaultConnection\");
    /// 
    /// // 从连接池中获取连接
    /// var context = pool.PeekContext();
    /// 
    /// // 使用连接进行数据库操作
    /// // ...
    /// 
    /// // 将连接返回到池中
    /// pool.ReturnContext(context);
    /// </code>
    /// </remarks>
    public class DAOContextPoolFactory : IDisposable
    {
        private readonly ConcurrentDictionary<string, DAOContextPool> _pools = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed = false;
        private readonly object _initLock = new object();
        private readonly IDataSourceProvider _dataSourceProvider;
        private readonly ILogger<DAOContextPoolFactory>? _logger;

        /// <summary>
        /// 注册 DbConnection 类型以支持 AOT 名称解析。
        /// <para>
        /// 将类型注册到 <see cref="TypeResolverHelper"/>，使 AOT 模式下可通过类型全名反查类型。
        /// <typeparamref name="T"/> 上的 <see cref="DynamicallyAccessedMembersAttribute"/> 注解确保
        /// 裁剪器保留其公共构造函数，从而 <see cref="Activator.CreateInstance(Type)"/> 在 AOT 下可用。
        /// </para>
        /// </summary>
        /// <typeparam name="T">DbConnection 的类型。</typeparam>
        public static void RegisterDbConnectionType<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>() where T : System.Data.Common.DbConnection, new()
        {
            var type = typeof(T);
            // 注册多种名称形式，使配置文件中的短名（如 "Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite"）在 AOT 下也可解析
            TypeResolverHelper.Register(type.AssemblyQualifiedName!, type);
            TypeResolverHelper.Register(type.FullName!, type);
            TypeResolverHelper.Register($"{type.FullName}, {type.Assembly.GetName().Name}", type);
        }

        /// <summary>
        /// 初始化 <see cref="DAOContextPoolFactory"/> 类的新实例。
        /// </summary>
        /// <param name="dataSourceProvider">数据源提供程序。</param>
        /// <param name="logger">日志记录器。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="dataSourceProvider"/> 为 null 时抛出。</exception>
        public DAOContextPoolFactory(IDataSourceProvider dataSourceProvider, ILogger<DAOContextPoolFactory>? logger = null)
        {
            _dataSourceProvider = dataSourceProvider ?? throw new ArgumentNullException(nameof(dataSourceProvider));
            _logger = logger;
            InitializePools();
        }

        /// <summary>
        /// 初始化所有连接池
        /// </summary>
        private void InitializePools()
        {
            lock (_initLock)
            {
                foreach (var config in _dataSourceProvider)
                {
                    var configName = config.Name;
                    if (string.IsNullOrWhiteSpace(configName))
                    {
                        throw new InvalidOperationException("Name cannot be empty in connection configuration");
                    }

                    if (_pools.ContainsKey(configName!))
                    {
                        throw new InvalidOperationException($"Duplicate connection pool name: {configName}");
                    }

                    try
                    {
                        CreatePool(config);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException($"Failed to initialize connection pool for data source '{configName}'", ex);
                    }
                }
            }
        }

        /// <summary>
        /// 创建连接池
        /// </summary>
        private void CreatePool(DataSourceConfig config)
        {
            var configName = config.Name;
            if (string.IsNullOrWhiteSpace(configName))
            {
                throw new InvalidOperationException("Name cannot be empty in connection configuration");
            }

            DAOContextPool pool;
            try
            {
                var providerType = config.ProviderType
                    ?? throw new InvalidOperationException($"Provider type not specified for data source '{configName}'");
                pool = new DAOContextPool(providerType, config.ConnectionString)
                {
                    Name = configName!,
                    PoolSize = config.PoolSize,
                    MaxPoolSize = config.MaxPoolSize,
                    KeepAliveDuration = config.KeepAliveDuration,
                    ParamCountLimit = config.ParamCountLimit,
                    SlowQueryThreshold = config.SlowQueryThreshold,
                    Logger = _logger
                };
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to create connection pool instance for data source '{configName}'", ex);
            }            

            if (config.ReadOnlyConfigs != null)
            {
                foreach (var roConfig in config.ReadOnlyConfigs)
                {
                    try
                    {
                        pool.AddReadOnlyPool(roConfig);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException($"Failed to add read-only connection pool for data source '{configName}'", ex);
                    }
                }
            }

            pool.SyncTable = config.SyncTable;
            if (config.SqlBuilderType != null)
            {
                try
                {
                    Type sqlBuilderType = config.SqlBuilderType;
                    if (!sqlBuilderType.IsSubclassOf(typeof(SqlBuilder))) throw new InvalidOperationException($"SqlBuilderType {sqlBuilderType.FullName} must be a subclass of SqlBuilder");

                    SqlBuilder sqlBuilder = SqlBuilderFactory.CreateSqlBuilderInstance(sqlBuilderType);
                    SqlBuilderFactory.Instance.RegisterSqlBuilder(configName!, sqlBuilder);
                    if (_dataSourceProvider.DefaultDataSourceName == configName)
                    {
                        SqlBuilderFactory.Instance.RegisterSqlBuilder(string.Empty, sqlBuilder);
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Failed to create SqlBuilder of type {config.SqlBuilderType.FullName} for pool {configName}", ex);
                }
            }

            CheckLifetime(pool);

            _pools.TryAdd(configName!, pool);
        }


        /// <summary>
        /// 连接串生命周期短于 KeepAliveDuration 时告警，避免复用半开连接。
        /// </summary>
        private void CheckLifetime(DAOContextPool pool)
        {
            if (_logger == null || string.IsNullOrEmpty(pool.ConnectionString) || pool.KeepAliveDuration <= TimeSpan.Zero) return;
            try
            {
                var builder = new DbConnectionStringBuilder { ConnectionString = pool.ConnectionString };
                foreach (string key in new[] { "Connection Lifetime", "ConnectionLifeTime", "Connection Idle Timeout", "ConnectionIdleTimeout" })
                {
                    if (!builder.TryGetValue(key, out object? raw) || raw == null) continue;
                    if (!int.TryParse(Convert.ToString(raw), out int seconds) || seconds <= 0) continue;
                    if (TimeSpan.FromSeconds(seconds) < pool.KeepAliveDuration)
                    {
                        _logger.LogWarning(
                            "Connection pool '{PoolName}': provider setting '{Key}' ({Seconds}s) is shorter than KeepAliveDuration ({KeepAlive}). " +
                            "LiteOrm may reuse a connection already closed by the provider; align both lifetimes to avoid half-open connections.",
                            pool.Name, key, seconds, pool.KeepAliveDuration);
                    }
                    return;
                }
            }
            catch
            {
                // 格式不合法时留给 Provider 报错。
            }
        }

        /// <summary>
        /// 获取连接池
        /// </summary>
        public DAOContextPool? GetPool(string? name = null)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DAOContextPoolFactory));
            if (string.IsNullOrWhiteSpace(name))
            {
                name = _dataSourceProvider.DefaultDataSourceName;
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Connection pool name cannot be empty", nameof(name));
            }
            _pools.TryGetValue(name!, out var pool);
            return pool;
        }

        /// <summary>
        /// 获取数据库上下文
        /// </summary>
        public DAOContext PeekContext(string? poolName = null, bool readOnly = false)
        {
            var pool = GetPool(poolName);
            return pool!.PeekContext(readOnly);
        }

        /// <summary>
        /// 异步获取数据库上下文
        /// </summary>
        public async Task<DAOContext> PeekContextAsync(string? poolName = null, bool readOnly = false)
        {
            var pool = GetPool(poolName);
            return await pool!.PeekContextAsync(readOnly).ConfigureAwait(false);
        }

        /// <summary>
        /// 返回数据库上下文到连接池
        /// </summary>
        public void ReturnContext(DAOContext context)
        {
            if (context is null)
                throw new ArgumentNullException(nameof(context));

            if (context.Pool is null)
            {
                throw new InvalidOperationException("DAOContext has no associated connection pool");
            }

            context.Pool.ReturnContext(context);
        }


        /// <summary>
        /// 清除所有连接池
        /// </summary>
        public void ClearAllPools()
        {
            lock (_initLock)
            {
                foreach (var pool in _pools.Values)
                {
                    try
                    {
                        pool.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "An error occurred while disposing connection pool '{Pool}'", pool.Name);
                    }
                }

                _pools.Clear();
            }
        }

        /// <summary>
        /// 检查连接池是否存在
        /// </summary>
        public bool PoolExists(string name)
        {
            return _pools.ContainsKey(name);
        }

        /// <summary>
        /// 释放工厂使用的所有资源。
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// 释放工厂使用的非托管资源，并可选择释放托管资源。
        /// </summary>
        /// <param name="disposing">true 表示释放托管资源和非托管资源；false 表示仅释放非托管资源。</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            if (disposing)
            {
                ClearAllPools();
            }

            _disposed = true;
        }
    }
}
