using LiteOrm.Cli;
using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteOrm.Tests.Mcp
{
    public class McpApiKeyAuthTests
    {
        [Fact]
        public async Task ServerApiKey_ShouldBindApiKeyToUserIdentity()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);

            using var httpClient = new HttpClient { BaseAddress = new Uri(server.BaseAddress) };
            httpClient.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Key", "alice-key");
            using var response = await httpClient.GetAsync("/test/whoami", ct);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            Assert.Equal("alice", document.RootElement.GetProperty("name").GetString());
            var roles = document.RootElement.GetProperty("roles").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("LiteOrmUser", roles);
        }

        [Fact]
        public async Task CliCommands_ShouldAuthenticateWithApiKeyAndGenericHeader()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);

            // --api-key 成功
            var (exit, stdout, stderr) = await RunCliAsync(new[]
            {
                "entity", "list", "--keyword", "SqliteTestUser",
                "--remote", server.BaseAddress,
                "--api-key", "alice-key",
            }, ct);
            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr);
            Assert.Contains("SqliteTestUser", stdout);

            // --header 通用鉴权请求头成功
            var (headerExit, headerOut, headerErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--keyword", "SqliteTestUser",
                "--remote", server.BaseAddress,
                "--header", "X-Api-Key: alice-key",
            }, ct);
            Assert.Equal(0, headerExit);
            Assert.Equal(string.Empty, headerErr);
            Assert.Contains("SqliteTestUser", headerOut);

            // --api-key-login：先以 API Key 登录换取 Bearer 票据
            var (keyLoginExit, keyLoginOut, keyLoginErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--keyword", "SqliteTestUser",
                "--remote", server.BaseAddress,
                "--api-key", "alice-key", "--api-key-login",
            }, ct);
            Assert.Equal(0, keyLoginExit);
            Assert.Equal(string.Empty, keyLoginErr);
            Assert.Contains("SqliteTestUser", keyLoginOut);

            var (badKeyLoginExit, _, badKeyLoginErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress,
                "--api-key", "unknown-key", "--api-key-login",
            }, ct);
            Assert.Equal(1, badKeyLoginExit);
            Assert.Contains("sign-in with API key failed", badKeyLoginErr, StringComparison.OrdinalIgnoreCase);

            // 缺少 API Key → 401
            var (missingExit, _, missingErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress,
            }, ct);
            Assert.Equal(1, missingExit);
            Assert.Contains("401", missingErr);

            // 无效 API Key → 401
            var (invalidExit, _, invalidErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress, "--api-key", "unknown-key",
            }, ct);
            Assert.Equal(1, invalidExit);
            Assert.Contains("401", invalidErr);

            // 有效身份但缺少 LiteOrmUser 角色 → 403
            var (forbiddenExit, _, forbiddenErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress, "--api-key", "reader-key",
            }, ct);
            Assert.Equal(1, forbiddenExit);
            Assert.Contains("403", forbiddenErr);

            // --header 格式错误 → 用法错误
            var (usageExit, _, usageErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress, "--header", "InvalidHeader",
            }, ct);
            Assert.Equal(2, usageExit);
            Assert.Contains("--header", usageErr);
        }

        [Fact]
        public async Task CliCommands_ShouldSignInWithUsernameAndPassword()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);

            var (exit, stdout, stderr) = await RunCliAsync(new[]
            {
                "entity", "list", "--keyword", "SqliteTestUser",
                "--remote", server.BaseAddress,
                "--username", "alice", "--password", "demo-password",
            }, ct);
            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr);
            Assert.Contains("SqliteTestUser", stdout);

            var (badExit, _, badErr) = await RunCliAsync(new[]
            {
                "entity", "list", "--remote", server.BaseAddress,
                "--username", "alice", "--password", "wrong-password",
            }, ct);
            Assert.Equal(1, badExit);
            Assert.Contains("sign-in failed", badErr, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task RemoteClient_ShouldSignInAndSendBearerTicket()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);

            using var httpClient = new HttpClient { BaseAddress = new Uri(server.BaseAddress) };
            var resolver = new StaticCredentialsResolver(httpClient, RemoteAuthDefaults.SignInPath);
            Assert.True(await resolver.LoginAsync(new RemoteCredentials
            {
                GrantType = AuthGrantType.Password,
                Username = "alice",
                Password = "demo-password",
            }, ct));

            var transport = new HttpRemoteServiceTransport(httpClient, resolver);
            var method = typeof(ILiteOrmMcpGateway).GetMethod(nameof(ILiteOrmMcpGateway.ListEntitiesAsync))!;
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var requestJson = JsonSerializer.Serialize(new RemoteInvocationRequest
            {
                ServiceName = nameof(ILiteOrmMcpGateway),
                Method = method,
                Arguments = new object?[] { new EntityListRequest() },
            }, options);

            var responseJson = await transport.GetResponseJsonAsync(requestJson, ct);
            Assert.Contains("SqliteTestUser", responseJson);

            // API Key 登录换取票据模式（共用 SignIn 协议）
            var keyResolver = new StaticCredentialsResolver(httpClient, RemoteAuthDefaults.SignInPath);
            Assert.True(await keyResolver.LoginAsync(new RemoteCredentials
            {
                GrantType = AuthGrantType.ApiKey,
                ApiKey = "alice-key",
            }, ct));
            var keyTransport = new HttpRemoteServiceTransport(httpClient, keyResolver);
            var keyResponseJson = await keyTransport.GetResponseJsonAsync(requestJson, ct);
            Assert.Contains("SqliteTestUser", keyResponseJson);
        }

        [Fact]
        public async Task McpHttpEndpoint_ShouldRequireAuthenticatedApiKeyWithRole()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);
            var endpoint = new Uri(new Uri(server.BaseAddress), "/mcp");

            var unauthorizedTransport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
            }, NullLoggerFactory.Instance);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await using var _ = await McpClient.CreateAsync(unauthorizedTransport, cancellationToken: ct);
            });

            var forbiddenTransport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["X-Api-Key"] = "reader-key" },
            }, NullLoggerFactory.Instance);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await using var _ = await McpClient.CreateAsync(forbiddenTransport, cancellationToken: ct);
            });

            var authorizedTransport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["X-Api-Key"] = "alice-key" },
            }, NullLoggerFactory.Instance);
            await using var client = await McpClient.CreateAsync(authorizedTransport, cancellationToken: ct);
            Assert.Equal("liteorm-mcp", client.ServerInfo?.Name);

            var call = await client.CallToolAsync(new CallToolRequestParams
            {
                Name = "liteorm_list_entities",
                Arguments = McpTestHost.ToArguments(new JsonObject { ["keyword"] = "SqliteTestUser" }),
            }, ct);
            var text = call.Content.OfType<TextContentBlock>().First().Text;
            Assert.Contains("SqliteTestUser", text);
        }

        [Fact]
        public async Task CliMcpServe_ShouldPassApiKeyToRemoteGateway()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = await McpHttpTestServer.StartAsync(enableWrite: false, ct, enableApiKeyAuth: true);

            var transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = new List<string>
                {
                    FindCliAssemblyPath(), "mcp", "serve",
                    "--remote", server.BaseAddress,
                    "--api-key", "alice-key",
                },
                Name = "liteorm-cli-mcp-auth",
            }, NullLoggerFactory.Instance);
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);

            var call = await client.CallToolAsync(new CallToolRequestParams
            {
                Name = "liteorm_list_entities",
                Arguments = McpTestHost.ToArguments(new JsonObject { ["keyword"] = "SqliteTestUser" }),
            }, ct);
            var text = call.Content.OfType<TextContentBlock>().First().Text;
            Assert.Contains("SqliteTestUser", text);
        }

        private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCliAsync(string[] args, CancellationToken cancellationToken)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exitCode = await CliApplication.RunAsync(args, stdout, stderr, cancellationToken);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }

        private static string FindCliAssemblyPath()
        {
            var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
            var config = baseDir.Parent?.Name ?? "Debug";

            var dir = baseDir;
            while (dir is not null)
            {
                var projectDir = Path.Combine(dir.FullName, "LiteOrm.Cli");
                if (File.Exists(Path.Combine(projectDir, "LiteOrm.Cli.csproj")))
                {
                    var candidate = Path.Combine(projectDir, "bin", config, "net10.0", "liteorm-cli.dll");
                    if (File.Exists(candidate)) return candidate;
                }
                dir = dir.Parent;
            }

            return typeof(CliApplication).Assembly.Location;
        }
    }
}
