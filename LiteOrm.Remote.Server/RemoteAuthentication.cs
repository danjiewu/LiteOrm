using LiteOrm.Common;
using LiteOrm.Remote;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// 远程服务端可选鉴权配置。配置 <see cref="ValidateApiKey"/> 或 <see cref="ValidateCredentials"/>
    /// 即启用鉴权；均不配置时保持匿名访问（向后兼容）。
    /// </summary>
    public sealed class RemoteAuthenticationOptions
    {
        /// <summary>
        /// 是否允许匿名访问。为 <c>false</c>（默认）时，启用鉴权后除 SignIn 端点外的请求都必须携带有效凭据。
        /// </summary>
        public bool AllowAnonymous { get; set; }

        /// <summary>
        /// API Key 请求头名称，默认 <see cref="RemoteAuthDefaults.ApiKeyHeader"/>（<c>X-Api-Key</c>）。
        /// </summary>
        public string ApiKeyHeader { get; set; } = RemoteAuthDefaults.ApiKeyHeader;

        /// <summary>
        /// 用户名/密码登录后由服务端签发的票据有效期，默认 2 小时。
        /// </summary>
        public TimeSpan TicketLifetime { get; set; } = TimeSpan.FromHours(2);

        /// <summary>
        /// 校验 API Key 并返回绑定用户主体；返回 <c>null</c> 表示无效。
        /// 同时用于请求头直接携带 API Key 与 <c>GrantType.ApiKey</c> 登录换取票据两种方式；
        /// 为 <c>null</c> 时不启用 API Key 鉴权。
        /// </summary>
        public Func<string, CancellationToken, ValueTask<ClaimsPrincipal?>>? ValidateApiKey { get; set; }

        /// <summary>
        /// 校验用户名/密码（<see cref="RemoteCredentials"/>）并返回绑定用户主体；返回 <c>null</c> 表示无效。
        /// 为 <c>null</c> 时不启用用户名/密码登录。
        /// </summary>
        public Func<RemoteCredentials, CancellationToken, ValueTask<ClaimsPrincipal?>>? ValidateCredentials { get; set; }

        /// <summary>是否启用了任意一种鉴权方式。</summary>
        public bool IsEnabled => ValidateApiKey is not null || ValidateCredentials is not null;

        /// <summary>
        /// 校验鉴权选项：请求头名称必填、票据有效期必须为正数。
        /// </summary>
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(ApiKeyHeader))
                throw new ArgumentException("ApiKeyHeader is required.", nameof(ApiKeyHeader));
            if (TicketLifetime <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(TicketLifetime), TicketLifetime, "TicketLifetime must be positive.");
        }
    }

    /// <summary>
    /// 登录票据的保护/还原：基于 ASP.NET Core Data Protection，自包含声明与过期时间。
    /// </summary>
    internal sealed class RemoteTicketProtector
    {
        private readonly IDataProtector _protector;
        private readonly TimeSpan _lifetime;

        public RemoteTicketProtector(IDataProtectionProvider provider, RemoteServerOptions serverOptions)
        {
            _protector = provider.CreateProtector("LiteOrm.Remote.AuthTicket.v1");
            _lifetime = serverOptions.Authentication.TicketLifetime <= TimeSpan.Zero
                ? TimeSpan.FromHours(2)
                : serverOptions.Authentication.TicketLifetime;
        }

        public string Issue(ClaimsPrincipal principal)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((byte)1);
                writer.Write(DateTimeOffset.UtcNow.Add(_lifetime).UtcDateTime.Ticks);
                var claims = principal.Claims.ToList();
                writer.Write(claims.Count);
                foreach (var claim in claims)
                {
                    writer.Write(claim.Type);
                    writer.Write(claim.Value);
                }
            }
            return WebEncoders.Base64UrlEncode(_protector.Protect(stream.ToArray()));
        }

        public ClaimsPrincipal? Unprotect(string ticket)
        {
            try
            {
                var bytes = _protector.Unprotect(WebEncoders.Base64UrlDecode(ticket));
                using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
                if (reader.ReadByte() != 1) return null;
                var expiresTicks = reader.ReadInt64();
                if (DateTime.UtcNow.Ticks > expiresTicks) return null;

                var count = reader.ReadInt32();
                if (count < 0 || count > 1024) return null;
                var claims = new List<Claim>(count);
                for (int i = 0; i < count; i++)
                {
                    var type = reader.ReadString();
                    var value = reader.ReadString();
                    claims.Add(new Claim(type, value));
                }
                return new ClaimsPrincipal(new ClaimsIdentity(claims, "LiteOrm.Remote"));
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// 远程鉴权中间件与公共校验逻辑。
    /// </summary>
    public static class RemoteAuthenticationExtensions
    {
        /// <summary>
        /// 启用远程鉴权中间件：从 API Key 请求头或 <c>Authorization: Bearer</c> 票据恢复当前用户，
        /// 并按 <see cref="RemoteAuthenticationOptions.AllowAnonymous"/> 拒绝未认证请求（SignIn 端点除外）。
        /// <para>
        /// 未配置 <see cref="RemoteAuthenticationOptions.ValidateApiKey"/> /
        /// <see cref="RemoteAuthenticationOptions.ValidateCredentials"/> 时直接跳过，保持匿名访问。
        /// </para>
        /// </summary>
        public static IApplicationBuilder UseRemoteAuthentication(this IApplicationBuilder app)
        {
            if (app is null) throw new ArgumentNullException(nameof(app));

            var serverOptions = app.ApplicationServices.GetRequiredService<RemoteServerOptions>();
            if (!serverOptions.Authentication.IsEnabled)
                return app;

            var ticketProtector = app.ApplicationServices.GetRequiredService<RemoteTicketProtector>();
            var signInPath = "/" + serverOptions.SignInPath.TrimStart('/');

            return app.Use(async (context, next) =>
            {
                if (string.Equals(context.Request.Path.Value, signInPath, StringComparison.OrdinalIgnoreCase))
                {
                    await next().ConfigureAwait(false);
                    return;
                }

                if (!await RemoteAuthenticationCore.AuthenticateAsync(context, serverOptions, ticketProtector).ConfigureAwait(false))
                    return;

                await next().ConfigureAwait(false);
            });
        }
    }

    internal static class RemoteAuthenticationCore
    {
        public static async Task<bool> AuthenticateAsync(
            HttpContext context,
            RemoteServerOptions serverOptions,
            RemoteTicketProtector ticketProtector)
        {
            var auth = serverOptions.Authentication;
            if (!auth.IsEnabled || context.User.Identity?.IsAuthenticated == true)
                return true;

            if (auth.ValidateApiKey is not null &&
                context.Request.Headers.TryGetValue(auth.ApiKeyHeader, out var keyValues))
            {
                var apiKey = keyValues.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    var principal = await auth.ValidateApiKey(apiKey!, context.RequestAborted).ConfigureAwait(false);
                    if (principal?.Identity?.IsAuthenticated == true)
                    {
                        context.User = principal;
                        return true;
                    }
                    await RejectAsync(context, StatusCodes.Status401Unauthorized, "Invalid API key.").ConfigureAwait(false);
                    return false;
                }
            }

            var authorization = context.Request.Headers[RemoteAuthDefaults.AuthorizationHeader].FirstOrDefault();
            if (!string.IsNullOrEmpty(authorization) &&
                authorization.StartsWith(RemoteAuthDefaults.BearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var ticket = authorization.Substring(RemoteAuthDefaults.BearerPrefix.Length).Trim();
                var principal = ticket.Length > 0 ? ticketProtector.Unprotect(ticket) : null;
                if (principal is not null)
                {
                    context.User = principal;
                    return true;
                }
                await RejectAsync(context, StatusCodes.Status401Unauthorized, "Invalid or expired authentication ticket.").ConfigureAwait(false);
                return false;
            }

            if (auth.AllowAnonymous)
                return true;

            await RejectAsync(context, StatusCodes.Status401Unauthorized, "Authentication required.").ConfigureAwait(false);
            return false;
        }

        public static async Task RejectAsync(HttpContext context, int statusCode, string message)
        {
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { Error = message }), context.RequestAborted).ConfigureAwait(false);
        }
    }
}
