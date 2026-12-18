using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace LiteOrm.Service
{

    /// <summary>
    /// 实体类查询接口
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    [Service]
    [ServicePermission(true)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Generic read-only entity query service interface providing operations to query entities by primary key or condition, iterate entities, and project query results.")]
    public interface IEntityViewService<
        [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] 
        T> : IEntityViewService
    {
        /// <summary>
        /// 获取实体
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>id对应实体，若不存在则返回null</returns>
        [ServiceMethod]
        [Description("Gets a single entity by primary key; returns null if not found.")]
        new T? GetObject([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件获取单个实体
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>第一个符合条件的实体，若不存在则返回null</returns>
        [ServiceMethod]
        [Description("Gets the first entity matching the condition; returns null if not found.")]
        new T? SearchOne([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件遍历对象
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="func">调用的函数委托</param>
        /// <param name="tableArgs">表名参数</param>
        [ServiceMethod(false)]
        [Description("Iterates entities matching the condition and invokes the specified delegate for each entity.")]
        void ForEach([Description("Query expression; null means no condition")] Expr? expr, [Description("Delegate invoked for each entity")] Action<T> func, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件获取实体列表
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>符合条件的实体列表</returns>
        [ServiceMethod]
        [Description("Gets the list of entities matching the condition.")]
        new List<T> Search([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] params string[]? tableArgs);

        /// <summary>
        /// 根据查询表达式获取投影结果列表
        /// </summary>
        /// <typeparam name="TResult">结果类型</typeparam>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>投影结果列表</returns>
        [ServiceMethod]
        [Description("Queries using the full select expression and projects results into a list of the specified type.")]
        List<TResult> SearchAs<
            [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            TResult>([Description("Full query expression")] SelectExpr? selectExpr = null, [Description("Sharding table name arguments")] params string[]? tableArgs);

        /// <summary>
        /// 根据条件获取单个符合条件的实体，并将结果转换为指定类型的对象。
        /// </summary>
        /// <typeparam name="TResult">结果类型</typeparam>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns></returns>
        [ServiceMethod]
        [Description("Queries using the full select expression and projects a single result into the specified type; returns default if not found.")]
        TResult? SearchOneAs<
            [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            TResult>([Description("Full query expression")] SelectExpr? selectExpr = null, [Description("Sharding table name arguments")] params string[]? tableArgs);

        /// <summary>
        /// 根据查询表达式获取字典投影结果列表。
        /// </summary>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>按列名/别名作为 key 的字典列表</returns>
        [ServiceMethod]
        [Description("Queries using the full select expression and returns rows as dictionaries keyed by column name or alias.")]
        List<Dictionary<string, object?>> SearchAsDict(
            [Description("Full query expression")] SelectExpr? selectExpr = null,
            [Description("Sharding table name arguments")] params string[]? tableArgs);

        /// <summary>
        /// 根据查询表达式获取单个字典投影结果。
        /// </summary>
        /// <param name="selectExpr">完整查询表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>按列名/别名作为 key 的字典，若不存在则返回 null</returns>
        [ServiceMethod]
        [Description("Queries using the full select expression and returns the first matching row as a dictionary keyed by column name or alias; returns null if not found.")]
        Dictionary<string, object?>? SearchOneAsDict(
            [Description("Full query expression")] SelectExpr? selectExpr = null,
            [Description("Sharding table name arguments")] params string[]? tableArgs);
    }

    /// <summary>
    /// 提供对实体视图（只读或关联视图）进行查询操作的非泛型接口。
    /// </summary>  
    [ServicePermission(true)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Non-generic read-only entity view query service interface providing queries by primary key or condition, existence checks, and counting.")]
    public interface IEntityViewService
    {
        /// <summary>
        /// 获取实体
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>id对应实体，若不存在则返回null</returns>
        [Description("Gets a single entity by primary key; returns null if not found.")]
        object? GetObject([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 检测ID是否存在
        /// </summary>
        /// <param name="id">实体主键</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>是否存在记录</returns>
        [ServiceMethod]
        [Description("Checks whether an entity with the specified primary key exists.")]
        bool ExistsID([Description("Entity primary key")] object id, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件检查是否存在记录
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>是否存在记录</returns>
        [ServiceMethod]
        [Description("Checks whether any record matches the condition.")]
        bool Exists([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件获取记录总数
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>符合条件的记录总数</returns>
        [ServiceMethod]
        [Description("Counts records matching the condition.")]
        int Count([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件获取单个实体
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>第一个符合条件的实体，若不存在则返回null</returns>
        [Description("Gets the first entity matching the condition; returns null if not found.")]
        object? SearchOne([Description("Query expression; null means no condition")] Expr? expr, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 根据条件获取实体列表
        /// </summary>
        /// <param name="expr">查询条件，若为null则表示没有条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>符合条件的实体列表</returns>
        [Description("Gets the list of entities matching the condition.")]
        IList Search([Description("Query expression; null means no condition")] Expr? expr = null, [Description("Sharding table name arguments")] params string[]? tableArgs);
    }
}
