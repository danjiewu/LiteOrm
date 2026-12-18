using LiteOrm.Demo.Models;
using LiteOrm.Service;
using System.ComponentModel;

namespace LiteOrm.Demo.Services
{
    /// <summary>
    /// 部门业务服务接口
    /// </summary>
    [Service]
    [Description("Department business service interface providing synchronous and asynchronous read/write operations for departments and department views.")]
    public interface IDepartmentService :
        IEntityService<Department>, IEntityServiceAsync<Department>,
        IEntityViewService<DepartmentView>, IEntityViewServiceAsync<DepartmentView>
    {
    }
}
