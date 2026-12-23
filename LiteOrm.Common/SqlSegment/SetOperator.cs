namespace LiteOrm.Common
{
    /// <summary>
    /// 集合运算符，表示集合查询分支与前一分支之间的运算类型。
    /// </summary>
    public enum SetOperator
    {
        /// <summary>并集所有（包含重复行）</summary>
        UnionAll,
        /// <summary>并集（去除重复行）</summary>
        Union,
        /// <summary>交集</summary>
        Intersect,
        /// <summary>差集</summary>
        Except
    }
}
