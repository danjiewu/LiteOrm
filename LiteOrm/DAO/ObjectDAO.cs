using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm
{
    /// <summary>
    /// 实体类数据访问对象实现 - 负责增删改等操作
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    /// <remarks>
    /// ObjectDAO&lt;T&gt; 是 IObjectDAO&lt;T&gt; 接口的实现，提供针对特定实体类型的数据访问操作。
    /// 
    /// 主要功能包括：
    /// 1. 插入操作 - 向数据库插入新的实体记录
    /// 2. 更新操作 - 更新现有的实体记录
    /// 3. 删除操作 - 删除指定的实体记录
    /// 4. 批量操作 - 支持批量插入、更新、删除等操作
    /// 5. 事务支持 - 支持事务处理以确保数据一致性
    /// 
    /// 该类继承自 DAOBase，使用泛型参数 T 来指定具体的实体类型，
    /// 提供强类型的数据访问接口。
    /// </remarks>
    [AutoRegister(Lifetime = Lifetime.Scoped)]
    public partial class ObjectDAO<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : DAOBase, IObjectDAO<T>
        where T : notnull
    {
        /// <summary>
        /// 初始化 <see cref="ObjectDAO{T}"/> 类的新实例。
        /// </summary>
        /// <param name="sessionManager">会话管理器，由依赖注入容器自动解析。</param>
        public ObjectDAO(SessionManager sessionManager)
            : base(sessionManager)
        {
        }

        /// <summary>
        /// 实体对象类型
        /// </summary>
        public override Type ObjectType
        {
            [return: DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            get { return typeof(T); }
        }
        /// <summary>
        /// 获取实体对应的数据库表元数据。
        /// </summary>
        public override SqlTable Table
        {
            get { return TableInfoProvider.GetTableDefinition(ObjectType)!; }
        }

        /// <summary>
        /// 使用指定的参数创建新的DAO实例
        /// </summary>
        /// <param name="args">表名参数</param>
        /// <returns>新的DAO实例</returns>
        public ObjectDAO<T> WithArgs(params string[]? args)
        {
            ObjectDAO<T> newDAO = (MemberwiseClone() as ObjectDAO<T>)!;
            newDAO.TableArgs = args;
            return newDAO;
        }



        /// <summary>
        /// 获取可插入的列定义数组，排除自增列和不可插入的列。
        /// </summary>
        protected ColumnDefinition[] InsertableColumns => TableDefinition.InsertableColumns;

        /// <summary>
        /// 获取可更新的列定义数组，排除主键列和不可更新的列。
        /// </summary>
        protected ColumnDefinition[] UpdatableColumns => TableDefinition.UpdatableColumns;

        /// <summary>
        /// 识别列
        /// </summary>
        protected ColumnDefinition IdentityColumn => TableDefinition.IdentityColumn!;

        /// <summary>
        /// 时间戳列（用于乐观并发控制）
        /// </summary>
        protected ColumnDefinition TimestampColumn => TableDefinition.TimestampColumn!;

        /// <summary>
        /// 获取或设置用于生成 SQL 的上下文。
        /// </summary>

        public override SqlBuildContext CreateSqlBuildContext(bool initTable = false)
        {
            var context = base.CreateSqlBuildContext(initTable);
            context.SingleTable = true;
            return context;
        }

    }
}
