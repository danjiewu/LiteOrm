using LiteOrm.Common;
using LiteOrm.Service;
using LiteOrm.Demo.Models;
using System.ComponentModel;
using System.Threading;

namespace LiteOrm.Demo.Services;

[Service]
[Description("Demo order service providing asynchronous read/write operations for DemoOrder and query operations for DemoOrderView.")]
public interface IDemoOrderService :
    IEntityServiceAsync<DemoOrder>,
    IEntityViewServiceAsync<DemoOrderView>
{
}
