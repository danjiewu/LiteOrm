using LiteOrm.Common;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm.Service
{
    /// <summary>
    /// 异步版本 - 泛型实体更改接口
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    [Service]
    [ServicePermission(false)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Asynchronous generic entity mutation service interface providing single and batch asynchronous insert, update, delete, and upsert operations.")]
    public interface IEntityServiceAsync<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : IEntityServiceAsync
    {
        /// <summary>
        /// 异步新增实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [ServiceMethod]
        [Description("Asynchronously inserts an entity and writes back the generated primary key.")]
        Task<bool> InsertAsync([IdentityOut] [Description("Entity to insert")] T entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步更新实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [ServiceMethod]
        [Description("Asynchronously updates an entity by primary key.")]
        Task<bool> UpdateAsync([Description("Entity to update")] T entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步更新或新增实体（实体存在则更新，否则新增）
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [ServiceMethod]
        [Description("Asynchronously updates the entity if it exists; otherwise inserts it and writes back the generated primary key.")]
        Task<bool> UpdateOrInsertAsync([IdentityOut] [Description("Entity to save")] T entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步删除实体
        /// </summary>
        /// <param name="entity">待删除的实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [ServiceMethod]
        [Description("Asynchronously deletes an entity by primary key.")]
        Task<bool> DeleteAsync([Description("Entity to delete")] T entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量新增实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [ServiceMethod]
        [Description("Asynchronously inserts entities in a batch within a transaction and writes back generated primary keys.")]
        Task BatchInsertAsync([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entities to insert")] IEnumerable<T> entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量更新实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [ServiceMethod]
        [Description("Asynchronously updates entities in a batch within a transaction.")]
        Task BatchUpdateAsync([Description("Entities to update")] IEnumerable<T> entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量更新或新增实体（实体存在则更新，否则新增）
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [ServiceMethod]
        [Description("Asynchronously updates existing entities or inserts new ones in a batch within a transaction.")]
        Task BatchUpdateOrInsertAsync([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entities to save")] IEnumerable<T> entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量删除实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [ServiceMethod]
        [Description("Asynchronously deletes entities in a batch within a transaction.")]
        Task BatchDeleteAsync([Description("Entities to delete")] IEnumerable<T> entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量操作实体（操作类型可以为新增、更新或删除）
        /// </summary>
        /// <param name="entities">实体操作列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [ServiceMethod]
        [Description("Asynchronously performs batch insert, update, or delete operations within a transaction.")]
        Task BatchAsync([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entity operations")] IEnumerable<EntityOperation<T>> entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);
    }


    /// <summary>
    /// 异步版本 - 非泛型实体更改接口
    /// </summary>
    [ServicePermission(false)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Asynchronous non-generic entity mutation service interface providing asynchronous insert, update, delete, conditional update/delete, and batch operations for any entity type.")]
    public interface IEntityServiceAsync
    {
        /// <summary>
        /// 异步新增实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [Description("Asynchronously inserts an entity and writes back the generated primary key.")]
        Task<bool> InsertAsync([Description("Entity to insert")] object entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步更新实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [Description("Asynchronously updates an entity by primary key.")]
        Task<bool> UpdateAsync([Description("Entity to update")] object entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步更新或新增实体（实体存在则更新，否则新增）
        /// </summary>
        /// <param name="entity">实体</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [Description("Asynchronously updates the entity if it exists; otherwise inserts it and writes back the generated primary key.")]
        Task<bool> UpdateOrInsertAsync([Description("Entity to save")] object entity, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据ID删除实体
        /// </summary>
        /// <param name="id">待删除id</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>操作结果，true表示成功，false表示失败</returns>
        [ServiceMethod]
        [Description("Asynchronously deletes an entity by primary key.")]
        Task<bool> DeleteIDAsync([Description("Primary key of the entity to delete")] object id, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据条件删除实体
        /// </summary>
        /// <param name="expr">删除条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>受影响的行数</returns>
        [ServiceMethod]
        [Description("Asynchronously deletes entities matching the condition and returns the number of affected rows.")]
        Task<int> DeleteAllAsync([Description("Delete condition expression; null means no condition")] LogicExpr? expr, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步根据UpdateExpr更新实体
        /// </summary>
        /// <param name="expr">更新表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>表示异步操作的任务，任务结果包含更新的记录数</returns>
        [ServiceMethod]
        [Description("Asynchronously updates entities in a batch using the UpdateExpr and returns the number of updated records.")]
        Task<int> UpdateAllAsync([Description("Update expression")] UpdateExpr expr, [Description("Sharding table name arguments")] string[]? tableArgs = null, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量新增实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [Description("Asynchronously inserts entities in a batch within a transaction.")]
        Task BatchInsertAsync([Description("Entities to insert")] IEnumerable entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量更新实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [Description("Asynchronously updates entities in a batch within a transaction.")]
        Task BatchUpdateAsync([Description("Entities to update")] IEnumerable entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量更新或新增实体（实体存在则更新，否则新增）
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [Description("Asynchronously updates existing entities or inserts new ones in a batch within a transaction.")]
        Task BatchUpdateOrInsertAsync([Description("Entities to save")] IEnumerable entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量删除实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [Description("Asynchronously deletes entities in a batch within a transaction.")]
        Task BatchDeleteAsync([Description("Entities to delete")] IEnumerable entities, [Description("Cancellation token")] CancellationToken cancellationToken = default);

        /// <summary>
        /// 异步批量根据ID删除实体
        /// </summary>
        /// <param name="ids">待删除id</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <param name="tableArgs">分表参数</param>
        /// <returns>异步任务</returns>
        [Transaction]
        [Description("Asynchronously deletes entities by primary key in a batch within a transaction.")]
        Task BatchDeleteIDAsync([Description("Primary keys of entities to delete")] IEnumerable ids, [Description("Cancellation token")] CancellationToken cancellationToken = default, [Description("Sharding table name arguments")] params string[]? tableArgs);
    }
}
