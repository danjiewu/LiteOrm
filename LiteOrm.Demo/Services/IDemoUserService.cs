using LiteOrm.Common;
using LiteOrm.Service;
using LiteOrm.Demo.Models;
using System.ComponentModel;

namespace LiteOrm.Demo.Services;

[Service]
[Description("Demo user service providing asynchronous read/write operations for DemoUser and view queries by user name or user ID.")]
public interface IDemoUserService :
    IEntityServiceAsync<DemoUser>,
    IEntityViewServiceAsync<DemoUserView>
{
    [Description("Asynchronously gets a user view by user name; returns null if not found.")]
    Task<DemoUserView?> GetByUserNameAsync([Description("User name")] string userName, [Description("Cancellation token")] CancellationToken cancellationToken = default);
    [Description("Asynchronously gets a user profile view by user ID; returns null if not found.")]
    Task<DemoUserView?> GetProfileAsync([Description("User ID")] int userId, [Description("Cancellation token")] CancellationToken cancellationToken = default);
}