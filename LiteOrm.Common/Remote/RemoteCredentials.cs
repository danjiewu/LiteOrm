using System.Collections.Generic;

namespace LiteOrm.Common
{
    /// <summary>
    /// 远程调用凭据。用于远程服务 SignIn 阶段的身份认证。
    /// <para>
    /// 根据 <see cref="GrantType"/> 区分两种认证方式：
    /// <list type="bullet">
    /// <item><see cref="AuthGrantType.Password"/>：使用 <see cref="Username"/> + <see cref="Password"/> 进行用户身份认证</item>
    /// <item><see cref="AuthGrantType.ApiKey"/>：使用 <see cref="ApiKey"/> 认证（也可直接在每次请求的 API Key 请求头中携带）</item>
    /// </list>
    /// </para>
    /// </summary>
    public class RemoteCredentials
    {
        /// <summary>认证方式，默认为 <see cref="AuthGrantType.Password"/></summary>
        public AuthGrantType GrantType { get; set; } = AuthGrantType.Password;

        /// <summary>用户名（<see cref="AuthGrantType.Password"/> 模式必填）</summary>
        public string? Username { get; set; }

        /// <summary>密码（<see cref="AuthGrantType.Password"/> 模式必填）</summary>
        public string? Password { get; set; }

        /// <summary>API Key（<see cref="AuthGrantType.ApiKey"/> 模式必填）</summary>
        public string? ApiKey { get; set; }

        /// <summary>
        /// 自定义扩展字段。可用于传递额外的身份信息（如租户 ID、令牌等），
        /// 服务端 <c>RemoteAuthenticationOptions.ValidateCredentials</c> 可读取这些字段。
        /// </summary>
        public Dictionary<string, string>? Extensions { get; set; }
    }

    /// <summary>
    /// 远程调用凭据认证方式类型。
    /// </summary>
    public enum AuthGrantType
    {
        /// <summary>密码模式，使用用户名 + 密码认证用户身份。</summary>
        Password,

        /// <summary>API Key 模式，使用 <see cref="RemoteCredentials.ApiKey"/> 登录换取身份票据，或直接通过请求头携带。</summary>
        ApiKey,
    }
}
