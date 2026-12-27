using System.Security.Principal;

namespace LiteOrm.Service
{
    /// <summary>
    /// 默认的用户上下文实现，仅承载一个可读写的用户主体。
    /// 适用于测试、手动构造或简单场景；框架不会自动注册此类型。
    /// 实例非线程安全，不要以单例方式在多个请求之间共享可变实例。
    /// </summary>
    public class UserContext : IUserContext
    {
        /// <summary>
        /// 初始化一个没有用户主体的 <see cref="UserContext"/> 实例。
        /// </summary>
        public UserContext()
        {
        }

        /// <summary>
        /// 使用指定的用户主体初始化 <see cref="UserContext"/> 实例。
        /// </summary>
        /// <param name="userPrincipal">当前用户主体；为 null 表示未认证。</param>
        public UserContext(IPrincipal? userPrincipal)
        {
            UserPrincipal = userPrincipal;
        }

        /// <summary>
        /// 获取或设置当前用户主体；为 null 表示未认证。
        /// </summary>
        public IPrincipal? UserPrincipal { get; set; }
    }
}
