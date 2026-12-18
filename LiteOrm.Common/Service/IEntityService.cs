using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace LiteOrm.Service
{
    /// <summary>
    /// 实体操作类型定义
    /// </summary>
    [Serializable]
    public enum OpDef
    {
        /// <summary>
        /// 无操作
        /// </summary>
        None,

        /// <summary>
        /// 新增操作
        /// </summary>
        Insert,

        /// <summary>
        /// 更新操作
        /// </summary>
        Update,

        /// <summary>
        /// 删除操作
        /// </summary>
        Delete
    }

    /// <summary>
    /// 实体操作类，封装实体和对应的操作类型
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    [Serializable]
    public class EntityOperation<T>
    {
        /// <summary>
        /// 操作类型
        /// </summary>
        public OpDef Operation { get; set; }

        /// <summary>
        /// 实体对象
        /// </summary>
        public T? Entity { get; set; }
    }
    /// <summary>
    /// 实体类更改接口
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    [Service]
    [ServicePermission(false)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Generic entity mutation service interface providing single and batch insert, update, delete, and upsert operations.")]
    public interface IEntityService<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : IEntityService
    {
        /// <summary>
        /// 新增实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [ServiceMethod]
        [Description("Inserts an entity and writes back the generated primary key.")]
        bool Insert([IdentityOut] [Description("Entity to insert")] T entity);
        /// <summary>
        /// 更新实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [ServiceMethod]
        [Description("Updates an entity by primary key.")]
        bool Update([Description("Entity to update")] T entity);
        /// <summary>
        /// 实体存在则更新，否则新增
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [ServiceMethod]
        [Description("Updates the entity if it exists; otherwise inserts it and writes back the generated primary key.")]
        bool UpdateOrInsert([IdentityOut] [Description("Entity to save")] T entity);
        /// <summary>
        /// 删除实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [ServiceMethod]
        [Description("Deletes an entity by primary key.")]
        bool Delete([Description("Entity to delete")] T entity);
        /// <summary>
        /// 批量新增实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [ServiceMethod]
        [Description("Inserts entities in a batch within a transaction and writes back generated primary keys.")]
        void BatchInsert([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entities to insert")] IEnumerable<T> entities);
        /// <summary>
        /// 批量更新实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [ServiceMethod]
        [Description("Updates entities in a batch within a transaction.")]
        void BatchUpdate([Description("Entities to update")] IEnumerable<T> entities);
        /// <summary>
        /// 批量更新或新增实体，实体存在则更新，否则新增
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [ServiceMethod]
        [Description("Updates existing entities or inserts new ones in a batch within a transaction.")]
        void BatchUpdateOrInsert([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entities to save")] IEnumerable<T> entities);
        /// <summary>
        /// 批量删除实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [ServiceMethod]
        [Description("Deletes entities in a batch within a transaction.")]
        void BatchDelete([Description("Entities to delete")] IEnumerable<T> entities);
        /// <summary>
        /// 批量操作实体，操作类型可以为新增、更新或删除
        /// </summary>
        /// <param name="entities">实体操作列表</param>
        [Transaction]
        [ServiceMethod]
        [Description("Performs batch insert, update, or delete operations within a transaction.")]
        void Batch([IdentityOut(Mode = ArgumentMode.Collection)] [Description("Entity operations")] IEnumerable<EntityOperation<T>> entities);
    }

    /// <summary>
    /// 非泛型实体更改基接口，定义对任意实体类型的增删改操作
    /// </summary>
    [ServicePermission(false)]
    [ServiceLog(LogLevel = ServiceLogLevel.Debug)]
    [Description("Non-generic entity mutation service interface providing insert, update, delete, conditional update/delete, and batch operations for any entity type.")]
    public interface IEntityService
    {
        /// <summary>
        /// 新增实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [Description("Inserts an entity and writes back the generated primary key.")]
        bool Insert([Description("Entity to insert")] object entity);
        /// <summary>
        /// 更新实体
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [Description("Updates an entity by primary key.")]
        bool Update([Description("Entity to update")] object entity);
        /// <summary>
        /// 实体存在则更新，否则新增
        /// </summary>
        /// <param name="entity">实体</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [Description("Updates the entity if it exists; otherwise inserts it and writes back the generated primary key.")]
        bool UpdateOrInsert([Description("Entity to save")] object entity);
        /// <summary>
        /// 根据ID删除实体
        /// </summary>
        /// <param name="id">待删除id</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>
        /// true:成功
        /// false:失败</returns>
        [ServiceMethod]
        [Description("Deletes an entity by primary key.")]
        bool DeleteID([Description("Primary key of the entity to delete")] object id, [Description("Sharding table name arguments")] params string[]? tableArgs);

        /// <summary>
        /// 根据条件删除实体
        /// </summary>
        /// <param name="expr">删除条件</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>删除的记录数</returns>
        [ServiceMethod]
        [Description("Deletes entities matching the condition and returns the number of deleted records.")]
        int DeleteAll([Description("Delete condition expression; null means no condition")] LogicExpr? expr, [Description("Sharding table name arguments")] params string[]? tableArgs);
        
        /// <summary>
        /// 根据UpdateExpr更新实体
        /// </summary>
        /// <param name="expr">更新表达式</param>
        /// <param name="tableArgs">表名参数</param>
        /// <returns>更新的记录数</returns>
        [ServiceMethod]
        [Description("Updates entities in a batch using the UpdateExpr and returns the number of updated records.")]
        int UpdateAll([Description("Update expression")] UpdateExpr expr, [Description("Sharding table name arguments")] params string[]? tableArgs);
        /// <summary>
        /// 批量新增实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [Description("Inserts entities in a batch within a transaction.")]
        void BatchInsert([Description("Entities to insert")] IEnumerable entities);
        /// <summary>
        /// 批量更新实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [Description("Updates entities in a batch within a transaction.")]
        void BatchUpdate([Description("Entities to update")] IEnumerable entities);
        /// <summary>
        /// 批量更新或新增实体，实体存在则更新，否则新增
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [Description("Updates existing entities or inserts new ones in a batch within a transaction.")]
        void BatchUpdateOrInsert([Description("Entities to save")] IEnumerable entities);
        /// <summary>
        /// 批量删除实体
        /// </summary>
        /// <param name="entities">实体列表</param>
        [Transaction]
        [Description("Deletes entities in a batch within a transaction.")]
        void BatchDelete([Description("Entities to delete")] IEnumerable entities);
        /// <summary>
        /// 批量根据ID删除实体
        /// </summary>
        /// <param name="ids">待删除id</param>
        /// <param name="tableArgs">分表参数</param>
        [Transaction]
        [Description("Deletes entities by primary key in a batch within a transaction.")]
        void BatchDeleteID([Description("Primary keys of entities to delete")] IEnumerable ids, [Description("Sharding table name arguments")] params string[]? tableArgs);
    }
}
