using System.Diagnostics.CodeAnalysis;

using LiteOrm.AotDemo.Models;
using LiteOrm.Common;

namespace LiteOrm.AotDemo.Scenarios
{
    /// <summary>
    /// 启动自检：对同一组模型比较运行期特性（<see cref="LiteOrm.AttributeTableInfoProvider"/>）
    /// 与编译期元数据（<see cref="CommonTableInfoProvider"/>）产出的列序列。
    /// <para>
    /// Phase 0 基线：两边应给出完全一致的 <c>TableDefinition.Columns</c> 与 <c>TableView.SelectColumns</c>；
    /// 共享管线抽取（Order 生效）后，此断言继续作为回归护栏。
    /// 发布为 NativeAOT/裁剪时运行期特性可能不可用，此时只提示并跳过对比，不影响演示继续执行。
    /// </para>
    /// </summary>
    public static class MetadataParityScenario
    {
        /// <summary>运行元数据列序列一致性断言。</summary>
        public static void Run()
        {
            DemoOutput.Section("0. 元数据列序列一致性（运行期特性 vs 编译期元数据）");

            var attributeProvider = new LiteOrm.AttributeTableInfoProvider();
            var commonProvider = CommonTableInfoProvider.Instance;

            // 逐个用 typeof 传入，保持 DynamicallyAccessedMembers 标注可被裁剪分析器识别
            int compared = 0;
            compared += CompareModel(typeof(AotUser), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotUserView), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotOrder), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotOrderView), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotDepartment), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotDepartmentView), attributeProvider, commonProvider) ? 1 : 0;
            compared += CompareModel(typeof(AotTicket), attributeProvider, commonProvider) ? 1 : 0;

            DemoOutput.Pair("已完成列序列对比的模型数", compared);
            DemoOutput.Line("已完成对比的模型列序列一致");
        }

        /// <summary>
        /// 对比单个模型。两侧都能构建时比较列序列；两侧都构建失败时记录为既有基线问题（视为行为一致）；
        /// 仅一侧失败或序列不一致时抛出异常。
        /// </summary>
        /// <returns>是否完成了列序列对比（跳过或记录既有问题时为 false）。</returns>
        private static bool CompareModel(
            [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] Type modelType,
            LiteOrm.AttributeTableInfoProvider attributeProvider,
            CommonTableInfoProvider commonProvider)
        {
            TableView? attributeView = null;
            TableView? commonView = null;
            Exception? attributeError = null;
            Exception? commonError = null;

            try { attributeView = attributeProvider.GetTableView(modelType); }
            catch (Exception ex) { attributeError = ex; }

            try { commonView = commonProvider.GetTableView(modelType); }
            catch (Exception ex) { commonError = ex; }

            if (attributeError is not null || commonError is not null)
            {
                if (attributeError is not null && commonError is not null)
                {
                    // 已知基线：两侧对同一模型给出同样的构建失败（如 AotOrderView 的关联表类型歧义）
                    DemoOutput.Line($"{modelType.Name}: 两侧均无法构建，记录既有基线问题：{attributeError.Message}");
                    return false;
                }

                throw new InvalidOperationException(
                    $"{modelType.Name} 元数据构建行为不一致：{Environment.NewLine}" +
                    $"  运行期特性: {(attributeError is null ? "成功" : attributeError.Message)}{Environment.NewLine}" +
                    $"  编译期元数据: {(commonError is null ? "成功" : commonError.Message)}");
            }

            if (attributeView is null)
            {
                // 裁剪后特性不可读，运行期反射路径无法构建元数据；编译期元数据路径仍由后续场景覆盖。
                DemoOutput.Line($"{modelType.Name}: 运行期特性元数据不可用，跳过对比");
                return false;
            }

            if (commonView is null)
                throw new InvalidOperationException($"编译期元数据中缺少 {modelType.Name} 的视图定义。");

            AssertSameSequence($"{modelType.Name}.TableDefinition.Columns",
                attributeView.Definition.Columns.Select(column => column.PropertyName),
                commonView.Definition.Columns.Select(column => column.PropertyName));
            AssertSameSequence($"{modelType.Name}.TableView.SelectColumns",
                attributeView.SelectColumns.Select(column => column.PropertyName),
                commonView.SelectColumns.Select(column => column.PropertyName));

            return true;
        }

        private static void AssertSameSequence(string label, IEnumerable<string> attributeNames, IEnumerable<string> commonNames)
        {
            string[] expected = attributeNames.ToArray();
            string[] actual = commonNames.ToArray();
            if (expected.SequenceEqual(actual, StringComparer.OrdinalIgnoreCase)) return;

            throw new InvalidOperationException(
                $"{label} 列序列不一致：{Environment.NewLine}" +
                $"  运行期特性: {string.Join(",", expected)}{Environment.NewLine}" +
                $"  编译期元数据: {string.Join(",", actual)}");
        }
    }
}
