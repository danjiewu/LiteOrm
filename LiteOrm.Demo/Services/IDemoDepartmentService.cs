using LiteOrm.Common;
using LiteOrm.Service;
using LiteOrm.Demo.Models;
using System.ComponentModel;

namespace LiteOrm.Demo.Services;

[Service]
[Description("Demo department service providing asynchronous read/write operations for DemoDepartment.")]
public interface IDemoDepartmentService :
    IEntityServiceAsync<DemoDepartment>,
    IEntityViewServiceAsync<DemoDepartment>
{
}

