using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm.Service
{
    /// <summary>
    /// 异步版本 - 泛型实体查询接口
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    [Service]
    [ServicePermission(true)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Asynchronous generic read-only entity query service interface providing operations to query entities by primary key or condition, iterate entities, and project query results.")]
    public interface IEntityViewServiceAsync<
        [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] 
        T> : IEntityViewServiceAsync
    {
        /// <summary>
        /// 异步获取实体
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>id对应实体，若不存在则返回null</returns>
        [ServiceMethod]
        [Description("Asynchronously gets a single entity by primary key; returns null if not found.")]
        new Task<T?> GetObjectAsync([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件获取单个实体
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>第一个符合条件的实体，若不存在则返回null</returns>
        [ServiceMethod]
        [Description("Asynchronously gets the first entity matching the condition; returns null if not found.")]
        new Task<T?> SearchOneAsync([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件遍历对象
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="func">调用的异步函数委托</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [ServiceMethod(false)]
        [Description("Asynchronously iterates entities matching the condition and invokes the specified asynchronous delegate for each entity.")]
        Task ForEachAsync([Description("Query expression; null means no condition")] Expr? expr, [Description("Asynchronous delegate invoked for each entity")] Func<T, Task> func, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件获取实体列表
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>符合条件的实体列表</returns>
        [ServiceMethod]
        [Description("Asynchronously gets the list of entities matching the condition.")]
        new Task<List<T>> SearchAsync([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步查询符合条件的实体列表，并将结果转换为指定类型的列表。
        /// </summary>
        /// <typeparam name="TResult">结果类型</typeparam>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>结果列表</returns>
        [ServiceMethod]
        [Description("Asynchronously queries using the full select expression and projects results into a list of the specified type.")]
        Task<List<TResult>> SearchAsAsync<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>([Description("Full query expression")] SelectExpr? selectExpr = null, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步获取单个符合条件的实体，并将结果转换为指定类型的对象。
        /// </summary>
        /// <typeparam name="TResult">结果类型</typeparam>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌 </param>
        /// <returns>结果对象</returns>
        [ServiceMethod]
        [Description("Asynchronously queries using the full select expression and projects a single result into the specified type; returns default if not found.")]
        Task<TResult?> SearchOneAsAsync<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>([Description("Full query expression")] SelectExpr? selectExpr = null, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步查询并获取字典投影结果列表。
        /// </summary>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>按列名/别名作为 key 的字典列表</returns>
        [ServiceMethod]
        [Description("Asynchronously queries using the full select expression and returns rows as dictionaries keyed by column name or alias.")]
        Task<List<Dictionary<string, object?>>> SearchAsDictAsync(
            [Description("Full query expression")] SelectExpr? selectExpr = null,
            [Description("Sharding table name arguments")] string[]? tableArgs = null,
            [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步查询并获取单个字典投影结果。
        /// </summary>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>按列名/别名作为 key 的字典，若不存在则返回 null</returns>
        [ServiceMethod]
        [Description("Asynchronously queries using the full select expression and returns the first matching row as a dictionary keyed by column name or alias; returns null if not found.")]
        Task<Dictionary<string, object?>?> SearchOneAsDictAsync(
            [Description("Full query expression")] SelectExpr? selectExpr = null,
            [Description("Sharding table name arguments")] string[]? tableArgs = null,
            [Description("Cancellation token")] CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// 异步版本 - 非泛型实体查询接口
    /// </summary>
    [ServicePermission(true)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Asynchronous non-generic read-only entity view query service interface providing queries by primary key or condition, existence checks, and counting.")]
    public interface IEntityViewServiceAsync
    {
        /// <summary>
        /// 异步获取实体
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>id对应实体，若不存在则返回null</returns>
        [Description("Asynchronously gets a single entity by primary key; returns null if not found.")]
        Task<object?> GetObjectAsync([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步检测ID是否存在
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>是否存在记录</returns>
        [ServiceMethod]
        [Description("Asynchronously checks whether an entity with the specified primary key exists.")]
        Task<bool> ExistsIDAsync([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件检查是否存在记录
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>是否存在记录</returns>
        [ServiceMethod]
        [Description("Asynchronously checks whether any record matches the condition.")]
        Task<bool> ExistsAsync([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件获取记录总数
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>符合条件的记录总数</returns>
        [ServiceMethod]
        [Description("Asynchronously counts records matching the condition.")]
        Task<int> CountAsync([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件获取单个实体
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>第一个符合条件的实体，若不存在则返回null</returns>
        [Description("Asynchronously gets the first entity matching the condition; returns null if not found.")]
        Task<object?> SearchOneAsync([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件获取实体列表
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>符合条件的实体列表</returns>
        [Description("Asynchronously gets the list of entities matching the condition.")]
        Task<IList> SearchAsync([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);
    }
}
