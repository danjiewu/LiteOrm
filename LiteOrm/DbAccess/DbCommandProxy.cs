using LiteOrm.Common;
using Microsoft.Extensions.Logging;
using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm
{
    /// <summary>
    /// 数据库命令代理类 - 为DbCommand提供包装和扩展功能
    /// </summary>
    /// <remarks>
    /// DbCommandProxy 是一个代理类，它包装了 DbCommand 对象并提供额外的功能，
    /// 如自动连接管理、事务处理、SQL日志记录等。
    /// 
    /// 主要功能包括：
    /// 1. 命令执行代理 - 代理 DbCommand 的所有操作
    /// 2. 连接管理 - 自动打开和维护数据库连接
    /// 3. 事务支持 - 自动关联当前事务
    /// 4. 执行前后处理 - 在命令执行前后进行必要的设置和清理
    /// 5. SQL日志记录 - 记录执行的SQL语句用于调试
    /// 6. 锁管理 - 管理上下文的锁以确保线程安全
    /// 7. 异步支持 - 支持异步命令执行
    /// 
    /// 该类继承自 DbCommand 类，可以作为标准 DbCommand 的替代品使用。
    /// 实例由 <see cref="DAOContext.CreateCommand"/> 按次创建：包装上下文缓存命令的代理不拥有底层命令，释放代理不会影响缓存；
    /// 包装本次新建命令的代理拥有底层命令，释放代理即释放命令。
    /// </remarks>
    public class DbCommandProxy : DbCommand, IDbCommand
    {
        private readonly DbCommand _target;
        private readonly bool _ownsTarget;
        private readonly Stopwatch _sqlStopwatch = new Stopwatch();
        private bool _disposed;

        /// <summary>
        /// 初始化 <see cref="DbCommandProxy"/> 类的新实例。
        /// </summary>
        /// <param name="context">DAO 上下文，提供数据库连接和事务管理。</param>
        /// <param name="target">要包装的底层数据库命令。</param>
        /// <param name="ownsTarget">是否拥有底层命令，为 true 时释放该代理将释放底层命令。</param>
        internal DbCommandProxy(DAOContext context, DbCommand target, bool ownsTarget)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            SqlBuilder = context.Pool?.SqlBuilder!;
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _ownsTarget = ownsTarget;
            SlowQueryThreshold = context.SlowQueryThreshold;
        }

        /// <summary>
        /// 获取 DAO 上下文。
        /// </summary>
        public DAOContext Context { get; }

        /// <summary>
        /// 获取 SQL 构建器。
        /// </summary>
        public ISqlBuilder SqlBuilder { get; }

        /// <summary>
        /// 获取或设置慢SQL阈值。单条 SQL 执行耗时超过该值时输出慢SQL日志；为 0 时不捕获慢SQL。
        /// 默认取创建此代理的 <see cref="DAOContext.SlowQueryThreshold"/>，创建后可按代理修改。
        /// </summary>
        public TimeSpan SlowQueryThreshold { get; set; }

        /// <summary>
        /// 获取底层数据库命令。代理释放后访问将抛出 <see cref="ObjectDisposedException"/>。
        /// </summary>
        public DbCommand Target
        {
            get
            {
                if (_disposed) throw new ObjectDisposedException(nameof(DbCommandProxy));
                return _target;
            }
        }

        /// <summary>
        /// 获取一个值，指示该命令是否由上下文缓存并在多次调用之间复用。
        /// </summary>
        /// <remarks>
        /// true 表示底层命令存放在 <see cref="DAOContext.PreparedCommands"/> 中，命令文本与参数内容来自首次构建、在多次调用间保持不变，
        /// 释放责任属于上下文，代理对它的释放请求（<see cref="IDisposable.Dispose()"/>）不会生效；
        /// false 表示底层命令仅服务于当前一次调用（同一次调用内可重复执行），命令内容随每次调用重新生成，也不进入上下文缓存，
        /// 持有它的代理在使用完毕后须释放。
        /// </remarks>
        public bool IsReusable => !_ownsTarget;

        #region DbCommand 重写

        /// <summary>
        /// 获取或设置该 <see cref="DbCommand"/> 使用的 <see cref="DbConnection"/>。
        /// </summary>
        protected override DbConnection? DbConnection
        {
            get => Target.Connection;
            set => Target.Connection = value;
        }

        /// <summary>
        /// 获取 <see cref="DbParameterCollection"/>。
        /// </summary>
        protected override DbParameterCollection DbParameterCollection => Target.Parameters;

        /// <summary>
        /// 获取或设置其在该中执行 .NET 数据提供程序的 Command 对象的事务。
        /// </summary>
        protected override DbTransaction? DbTransaction
        {
            get => Target.Transaction;
            set => Target.Transaction = value;
        }

        /// <summary>
        /// 获取或设置一个值，该值指示该命令对象是否应在定制的 Windows 窗体设计器控件中可见。
        /// </summary>
        public override bool DesignTimeVisible
        {
            get => Target.DesignTimeVisible;
            set => Target.DesignTimeVisible = value;
        }

        /// <summary>
        /// 获取或设置要对数据源执行的文本命令。
        /// </summary>
#if !NETSTANDARD2_0
        [AllowNull]
#endif
        public override string CommandText
        {
            get { return Target.CommandText; }
            set { Target.CommandText = value; }
        }

        /// <summary>
        /// 获取或设置在终止执行命令的尝试并生成错误之前的等待时间（以秒为单位）。
        /// </summary>
        public override int CommandTimeout
        {
            get { return Target.CommandTimeout; }
            set { Target.CommandTimeout = value; }
        }

        /// <summary>
        /// 指示或设置如何解释 <see cref="CommandText"/> 属性。
        /// </summary>
        public override CommandType CommandType
        {
            get { return Target.CommandType; }
            set { Target.CommandType = value; }
        }

        /// <summary>
        /// 获取或设置当 <see cref="IDataAdapter.Update(DataSet)"/> 使用 <see cref="IDataAdapter"/> 时如何将查询结果应用于 <see cref="DataRow"/>。
        /// </summary>
        public override UpdateRowSource UpdatedRowSource
        {
            get { return Target.UpdatedRowSource; }
            set { Target.UpdatedRowSource = value; }
        }

        /// <summary>
        /// 尝试取消 <see cref="DbCommand"/> 的执行。
        /// </summary>
        public override void Cancel()
        {
            Target.Cancel();
        }

        /// <summary>
        /// 创建 <see cref="DbParameter"/> 对象的新实例。
        /// </summary>
        /// <returns>DbParameter 对象。</returns>
        protected override DbParameter CreateDbParameter()
        {
            return Target.CreateParameter();
        }

        /// <summary>
        /// 针对 <see cref="DbConnection"/> 执行 <see cref="CommandText"/>，并返回 <see cref="DbDataReader"/>。
        /// </summary>
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            return ExecuteReader(behavior);
        }

        /// <summary>
        /// 对连接对象执行 SQL 语句，并返回受影响的行数。
        /// </summary>
        /// <returns>受影响的行数。</returns>
        public override int ExecuteNonQuery()
        {
            using var scope = Context.AcquireScope();
            PreExcuteCommand(ExcuteType.ExecuteNonQuery);
            try
            {
                int ret = Target.ExecuteNonQuery();
                PostExcuteCommand(ExcuteType.ExecuteNonQuery);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                throw;
            }
        }

        /// <summary>
        /// 对连接对象执行 SQL 语句，并返回受影响的行数。
        /// </summary>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>受影响的行数。</returns>
        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
        {
            using var scope = await Context.AcquireScopeAsync(cancellationToken).ConfigureAwait(false);
            PreExcuteCommand(ExcuteType.ExecuteNonQuery);
            try
            {
                int ret = await Target.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                PostExcuteCommand(ExcuteType.ExecuteNonQuery);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                throw;
            }
        }

        /// <summary>
        /// 执行查询，并返回查询所返回的结果集中第一行的第一列。忽略额外的列或行。
        /// </summary>
        /// <returns>结果集中第一行的第一列。</returns>
        public override object ExecuteScalar()
        {
            using var scope = Context.AcquireScope();
            PreExcuteCommand(ExcuteType.ExecuteScalar);
            try
            {
                object ret = Target.ExecuteScalar()!;
                PostExcuteCommand(ExcuteType.ExecuteScalar);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                throw;
            }
        }

        /// <summary>
        /// 异步执行查询，并返回查询所返回的结果集中第一行的第一列。
        /// </summary>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，其结果为结果集中第一行的第一列。</returns>
        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default)
        {
            using var scope = await Context.AcquireScopeAsync(cancellationToken).ConfigureAwait(false);
            PreExcuteCommand(ExcuteType.ExecuteScalar);
            try
            {
                var ret = await Target.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                PostExcuteCommand(ExcuteType.ExecuteScalar);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                throw;
            }
        }

        /// <summary>
        /// 在数据源上创建该命令的准备好的或编译的版本。
        /// </summary>
        public override void Prepare()
        {
            using var scope = Context.AcquireScope();
            if (Context is not null) Transaction = Context.CurrentTransaction;
            Target.Prepare();
        }

        #endregion

        /// <summary>
        /// 在执行数据库命令之前的处理逻辑。
        /// </summary>
        /// <param name="excuteType">执行类型。</param>
        protected virtual void PreExcuteCommand(ExcuteType excuteType)
        {
            Transaction = Context.CurrentTransaction;
            SessionManager.Current?.PushSql(Target.CommandText);
            _sqlStopwatch.Restart();
        }

        /// <summary>
        /// 在执行数据库命令之后的处理逻辑。
        /// </summary>
        /// <param name="excuteType">执行类型。</param>
        protected virtual void PostExcuteCommand(ExcuteType excuteType)
        {
            Context.SetActivate();
            _sqlStopwatch.Stop();
            if (SlowQueryThreshold > TimeSpan.Zero && _sqlStopwatch.Elapsed > SlowQueryThreshold)
            {
                Context.Logger?.LogWarning("[{SessionID}]<SlowSQL> {SQL} took {Duration} seconds",
                    SessionManager.Current?.SessionID, Target.CommandText, _sqlStopwatch.Elapsed.TotalSeconds);
            }
        }

        #region IDbCommand 成员 

        IDbConnection? IDbCommand.Connection
        {
            get => Connection;
            set => Connection = value as DbConnection;
        }

        IDbTransaction? IDbCommand.Transaction
        {
            get => Transaction;
            set => Transaction = value as DbTransaction;
        }

        IDataParameterCollection IDbCommand.Parameters => Parameters;

        IDbDataParameter IDbCommand.CreateParameter() => CreateParameter();

        #endregion

        #region Execute 方法

        /// <summary>
        /// 对 <see cref="DbConnection"/> 执行 <see cref="CommandText"/>，并使用 <see cref="CommandBehavior"/> 值之一返回 <see cref="AutoLockDataReader"/>。
        /// </summary>
        /// <param name="behavior">命令行为特性。</param>
        /// <returns>一个 <see cref="AutoLockDataReader"/> 对象。</returns>
        public new AutoLockDataReader ExecuteReader(CommandBehavior behavior)
        {
            var scope = Context.AcquireScope();
            try
            {
                PreExcuteCommand(ExcuteType.ExecuteReader);
                AutoLockDataReader ret = new AutoLockDataReader(Target.ExecuteReader(behavior), scope, SqlBuilder);
                PostExcuteCommand(ExcuteType.ExecuteReader);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                scope.Dispose();
                throw;
            }
        }

        IDataReader IDbCommand.ExecuteReader(CommandBehavior behavior) => ExecuteReader(behavior);

        IDataReader IDbCommand.ExecuteReader() => ExecuteReader();

        /// <summary>
        /// 对 <see cref="DbConnection"/> 执行 <see cref="CommandText"/>，并返回 <see cref="IDataReader"/>。
        /// </summary>
        /// <returns>一个 <see cref="IDataReader"/> 对象。</returns>
        public new AutoLockDataReader ExecuteReader()
        {
            return ExecuteReader(CommandBehavior.Default);
        }

        /// <summary>
        /// 异步执行 SQL 语句并返回 <see cref="IDataReader"/>。
        /// </summary>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，其结果为一个 <see cref="IDataReader"/> 对象。</returns>
        public new Task<AutoLockDataReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteReaderAsync(CommandBehavior.Default, cancellationToken);
        }

        /// <summary>
        /// 异步执行 SQL 语句并返回 <see cref="IDataReader"/>。
        /// </summary>
        /// <param name="behavior">命令行为特性。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，其结果为一个 <see cref="IDataReader"/> 对象。</returns>
        public new async Task<AutoLockDataReader> ExecuteReaderAsync(CommandBehavior behavior = CommandBehavior.Default, CancellationToken cancellationToken = default)
        {
            var scope = await Context.AcquireScopeAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                PreExcuteCommand(ExcuteType.ExecuteReader);
                DbDataReader reader = await Target.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
                AutoLockDataReader ret = new AutoLockDataReader(reader, scope, SqlBuilder);
                PostExcuteCommand(ExcuteType.ExecuteReader);
                return ret;
            }
            catch
            {
                Context.RecordFailure();
                scope.Dispose();
                throw;
            }
        }

        #endregion

        #region IDisposable 成员

        /// <summary>
        /// 释放由该 <see cref="DbCommandProxy"/> 使用的资源。
        /// 仅当代理拥有底层命令（<see cref="IsReusable"/> 为 false）时释放它，包装缓存命令的代理不释放，释放责任属于 <see cref="DAOContext"/>。
        /// </summary>
        /// <param name="disposing">如果为 true，则释放托管资源和非托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (disposing && _ownsTarget)
            {
                _target.Dispose();
            }
            base.Dispose(disposing);
        }
        #endregion
    }

    /// <summary>
    /// 命令执行类型。
    /// </summary>
    public enum ExcuteType
    {
        /// <summary>
        /// 非查询执行。
        /// </summary>
        ExecuteNonQuery,
        /// <summary>
        /// 读取器执行。
        /// </summary>
        ExecuteReader,
        /// <summary>
        /// 标量执行。
        /// </summary>
        ExecuteScalar
    }
}