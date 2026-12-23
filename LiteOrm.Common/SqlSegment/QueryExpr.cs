using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace LiteOrm.Common
{
    /// <summary>
    /// 查询表达式，表示单个 SELECT 查询块。FROM、JOIN、WHERE、GROUP BY、HAVING、SELECT、ORDER BY、分页和集合操作分支统一由本类型承载。
    /// </summary>
    [JsonConverter(typeof(ExprJsonConverterFactory))]
    public class QueryExpr : SourceExpr
    {
        /// <summary>
        /// 初始化 QueryExpr 类的新实例
        /// </summary>
        public QueryExpr() { }

        /// <summary>
        /// 使用指定的对象类型作为数据源初始化 QueryExpr 类的新实例
        /// </summary>
        /// <param name="objectType">实体类型</param>
        public QueryExpr([System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] Type objectType)
        {
            Source = new TableExpr(objectType);
        }

        /// <summary>
        /// 使用指定的数据源和选择字段列表初始化 QueryExpr 类的新实例
        /// </summary>
        /// <param name="source">数据源</param>
        /// <param name="selects">要选择的字段表达式列表</param>
        public QueryExpr(SourceExpr? source, params SelectItemExpr[] selects)
        {
            InitializeSource(source);
            Selects = selects?.ToList() ?? new List<SelectItemExpr>();
        }

        private void InitializeSource(SourceExpr? source)
        {
            if (source is QueryExpr query && query.Selects.Count == 0 && query.SetBranches.Count == 0)
            {
                Source = query.Source;
                Joins = query.Joins;
                Where = query.Where;
                GroupBys = query.GroupBys;
                Having = query.Having;
                OrderBys = query.OrderBys;
                Skip = query.Skip;
                Take = query.Take;
                SetOperator = query.SetOperator;
            }
            else
            {
                Source = source;
            }
        }

        /// <summary>
        /// 使用指定的数据源和选择字段列表初始化 QueryExpr 类的新实例
        /// </summary>
        /// <param name="source">数据源</param>
        /// <param name="selects">要选择的字段表达式列表</param>
        public QueryExpr(SourceExpr? source, params ValueTypeExpr[] selects)
        {
            InitializeSource(source);
            Selects = selects?.Select(s => s is SelectItemExpr si ? si : new SelectItemExpr(s)).ToList() ?? new List<SelectItemExpr>();
        }

        /// <summary>
        /// 获取片段类型，返回 Query 类型标识
        /// </summary>
        public override ExprType ExprType => ExprType.Query;

        /// <summary>
        /// 获取或设置查询的数据源，必须是 SourceExpr 类型
        /// </summary>
        public new SourceExpr? Source
        {
            get => base.Source as SourceExpr;
            set => base.Source = value;
        }

        /// <summary>
        /// 获取或设置连接表集合
        /// </summary>
        public List<TableJoinExpr> Joins { get; set; } = new List<TableJoinExpr>();

        /// <summary>
        /// 获取或设置筛选条件表达式
        /// </summary>
        public LogicExpr? Where { get; set; }

        /// <summary>
        /// 获取或设置分组字段表达式列表
        /// </summary>
        public List<ValueTypeExpr> GroupBys { get; set; } = new List<ValueTypeExpr>();

        /// <summary>
        /// 获取或设置聚合筛选条件表达式
        /// </summary>
        public LogicExpr? Having { get; set; }

        /// <summary>
        /// 获取或设置要选择的字段表达式列表
        /// </summary>
        public List<SelectItemExpr> Selects { get; set; } = new List<SelectItemExpr>();

        /// <summary>
        /// 获取或设置排序项列表
        /// </summary>
        public List<OrderByItemExpr> OrderBys { get; set; } = new List<OrderByItemExpr>();

        /// <summary>
        /// 获取或设置要跳过的记录数
        /// </summary>
        public int Skip { get; set; }

        /// <summary>
        /// 获取或设置要获取的记录数
        /// </summary>
        public int Take { get; set; }

        private List<QueryExpr>? _setBranches;

        /// <summary>
        /// 后续集合操作分支列表，每个分支通过自身的 SetOperator 表示与前一分支之间的集合运算。
        /// </summary>
        public List<QueryExpr> SetBranches
        {
            get => _setBranches ??= new List<QueryExpr>();
            set => _setBranches = value;
        }

        /// <summary>
        /// 当前分支与前一分支之间的集合运算符。根查询节点上的值忽略。
        /// </summary>
        public SetOperator SetOperator { get; set; }

        /// <summary>
        /// 判断两个 QueryExpr 是否相等
        /// </summary>
        /// <param name="obj">要比较的对象</param>
        /// <returns>如果相等返回 true，否则返回 false</returns>
        public override bool Equals(object? obj)
            => obj is QueryExpr other
            && Equals(Source, other.Source)
            && SequenceEquals(Joins, other.Joins)
            && Equals(Where, other.Where)
            && SequenceEquals(GroupBys, other.GroupBys)
            && Equals(Having, other.Having)
            && SequenceEquals(Selects, other.Selects)
            && SequenceEquals(OrderBys, other.OrderBys)
            && Skip == other.Skip
            && Take == other.Take
            && SetOperator == other.SetOperator
            && SqlNameEquals(Alias, other.Alias)
            && SequenceEquals(_setBranches, other._setBranches);

        /// <summary>
        /// 获取当前对象的哈希码
        /// </summary>
        /// <returns>哈希码值</returns>
        public override int GetHashCode()
            => OrderedHashCodes(
                typeof(QueryExpr).GetHashCode(),
                Source?.GetHashCode() ?? 0,
                SequenceHashOrDefault(Joins),
                Where?.GetHashCode() ?? 0,
                SequenceHashOrDefault(GroupBys),
                Having?.GetHashCode() ?? 0,
                SequenceHashOrDefault(Selects),
                SequenceHashOrDefault(OrderBys),
                Skip,
                Take,
                (int)SetOperator,
                SqlNameHashCode(Alias),
                SequenceHashOrDefault(_setBranches));

        /// <summary>
        /// 返回查询表达式的字符串表示
        /// </summary>
        /// <returns>字符串表示</returns>
        public override string ToString()
        {
            var parts = new List<string>();
            if (Source != null) parts.Add(Source.ToString() ?? string.Empty);
            foreach (var join in Joins)
            {
                if (join != null) parts.Add(join.ToString() ?? string.Empty);
            }
            if (Where != null) parts.Add($"WHERE {Where}");
            if (GroupBys != null && GroupBys.Count > 0) parts.Add($"GROUP BY {string.Join(", ", GroupBys.Where(v => v is not null))}");
            if (Having != null) parts.Add($"HAVING {Having}");
            if (OrderBys != null && OrderBys.Count > 0) parts.Add($"ORDER BY {string.Join(", ", OrderBys.Where(v => v is not null))}");
            if (Skip != 0) parts.Add($"SKIP {Skip}");
            if (Take != 0) parts.Add($"TAKE {Take}");
            var selectItems = Selects?.Where(s => s is not null).Select(s => s.ToString()).ToList() ?? new List<string>();
            if (selectItems.Count > 0) parts.Add($"SELECT {string.Join(", ", selectItems)}");
            if (!string.IsNullOrEmpty(Alias)) parts.Add($"AS {Alias}");

            string result = string.Join(" ", parts);
            if (_setBranches != null && _setBranches.Count > 0)
            {
                foreach (var branch in _setBranches.Where(b => b is not null))
                {
                    string op = branch.SetOperator switch
                    {
                        SetOperator.Union => "UNION",
                        SetOperator.UnionAll => "UNION ALL",
                        SetOperator.Intersect => "INTERSECT",
                        SetOperator.Except => "EXCEPT",
                        _ => "UNION"
                    };
                    result += (result.Length > 0 ? " " : string.Empty) + $"{op} {branch}";
                }
            }
            return result;
        }

        /// <summary>
        /// 克隆 QueryExpr
        /// </summary>
        public override Expr Clone()
        {
            var q = new QueryExpr();
            q.Source = Source?.Clone() as SourceExpr;
            q.Alias = Alias;
            q.Joins = Joins?.Select(j => (TableJoinExpr)j.Clone()).ToList() ?? new List<TableJoinExpr>();
            q.Where = Where?.Clone() as LogicExpr;
            q.GroupBys = GroupBys?.Select(g => (ValueTypeExpr)g.Clone()).ToList() ?? new List<ValueTypeExpr>();
            q.Having = Having?.Clone() as LogicExpr;
            q.Selects = Selects?.Select(s => (SelectItemExpr)s.Clone()).ToList() ?? new List<SelectItemExpr>();
            q.OrderBys = OrderBys?.Select(o => (OrderByItemExpr)o.Clone()).ToList() ?? new List<OrderByItemExpr>();
            q.Skip = Skip;
            q.Take = Take;
            q.SetOperator = SetOperator;
            if (_setBranches != null)
            {
                q._setBranches = _setBranches.Select(b => (QueryExpr)b.Clone()).ToList();
            }
            return q;
        }

        private static bool SequenceEquals<T>(IList<T>? left, IList<T>? right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || left.Count == 0) return right == null || right.Count == 0;
            if (right == null || right.Count == 0) return false;
            return left.SequenceEqual(right);
        }

        private static int SequenceHashOrDefault<T>(IList<T>? items)
        {
            return items == null || items.Count == 0 ? 0 : SequenceHash(items);
        }
    }
}
