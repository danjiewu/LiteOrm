using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LiteOrm.Common
{
    /// <summary>
    /// From 片段，表示查询的数据源（由主表和连接表构成）
    /// </summary>
    [JsonConverter(typeof(ExprJsonConverterFactory))]
    public sealed class FromExpr : SqlSegment, ISourceAnchor
    {
        /// <summary>
        /// 默认构造函数，Source 初始为 null
        /// </summary>
        public FromExpr() { }

        /// <summary>
        /// 根据对象类型初始化
        /// </summary>
        /// <param name="objectType">对象类型</param>
        public FromExpr([DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] Type objectType)
        {
            Source = new TableExpr(objectType);
        }

        /// <summary>
        /// 根据主表表达式初始化
        /// </summary>
        /// <param name="source">主表表达式</param>
        public FromExpr(SourceExpr source)
        {
            Source = source;
        }

        /// <summary>
        /// 使用源片段重写 Source 属性，确保它始终是一个 SourceExpr 类型
        /// </summary>
        public new SourceExpr? Source { get => base.Source as SourceExpr; set => base.Source = value; }       

        private List<TableJoinExpr> _joins = new List<TableJoinExpr>();
        /// <summary>
        /// 连接表集合
        /// </summary>
        public List<TableJoinExpr> Joins => _joins;

        /// <summary>
        /// 获取或设置筛选条件表达式
        /// </summary>
        public LogicExpr? Where { get; set; }

        /// <summary>
        /// 表达式类型
        /// </summary>
        public override ExprType ExprType => ExprType.From;

        /// <summary>
        /// 判断两个 FromExpr 是否相等
        /// </summary>
        /// <param name="obj">要比较的对象</param>
        /// <returns>如果相等返回 true，否则返回 false</returns>
        public override bool Equals(object? obj)
        {
            if (obj is FromExpr other)
            {
                if (!Equals(Source, other.Source)) return false;
                if (!Equals(Where, other.Where)) return false;
                if (_joins is null && other._joins is not null) return false;
                if (_joins is not null && other._joins is null) return false;
                if (_joins is not null && other._joins is not null && !_joins.SequenceEqual(other._joins)) return false;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 获取当前对象的哈希码
        /// </summary>
        /// <returns>哈希码值</returns>
        public override int GetHashCode()
        {
            return OrderedHashCodes(
                typeof(FromExpr).GetHashCode(),
                Source?.GetHashCode() ?? 0,
                Where?.GetHashCode() ?? 0,
                SequenceHash(_joins));
        }

        /// <summary>
        /// 返回 FromExpr 的字符串表示
        /// </summary>
        /// <returns>字符串表示</returns>
        public override string ToString()
        {
            if (Source == null && Where == null) return string.Empty;
            if (Source == null) return $"WHERE {Where}";
            if (Where == null) return Source.ToString() ?? string.Empty;
            return $"{Source} WHERE {Where}";
        }

        /// <summary>
        /// 克隆 FromExpr
        /// </summary>
        public override Expr Clone()
        {
            var f = new FromExpr();
            f.Source = Source?.Clone() as SourceExpr;
            f.Where = Where?.Clone() as LogicExpr;
            f._joins = _joins.Select(j => (TableJoinExpr)j.Clone()).ToList();
            return f;
        }
    }
}