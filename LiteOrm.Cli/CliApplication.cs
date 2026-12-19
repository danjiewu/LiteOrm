using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LiteOrm.Cli
{
    /// <summary>
    /// LiteOrm CLI 应用：解析命令行并调用 <see cref="ILiteOrmMcpGateway"/>
    /// （远程模式经内置轻量 HTTP 客户端访问 <c>LiteOrm.Remote.Server</c> 上的 MCP 网关）。
    /// </summary>
    public static class CliApplication
    {
        private const string DefaultRemoteEnvironmentVariable = "LITEORM_REMOTE";
        private const string ApiKeyEnvironmentVariable = "LITEORM_API_KEY";
        private const string ApiKeyHeaderEnvironmentVariable = "LITEORM_API_KEY_HEADER";
        private const string UsernameEnvironmentVariable = "LITEORM_USERNAME";
        private const string PasswordEnvironmentVariable = "LITEORM_PASSWORD";
        private const string SignInPathEnvironmentVariable = "LITEORM_SIGNIN_PATH";
        private const string DefaultInvokePath = RemoteAuthDefaults.InvokePath;

        private static readonly HashSet<string> FlagOptions = new(StringComparer.OrdinalIgnoreCase)
        {
            "allow-write", "include-total", "api-key-login", "help", "version",
        };

        private static readonly HashSet<string> MultiValueOptions = new(StringComparer.OrdinalIgnoreCase)
        {
            "header",
        };

        /// <summary>
        /// 执行 CLI 命令。
        /// </summary>
        /// <param name="args">命令行参数。</param>
        /// <param name="stdout">标准输出写入器。</param>
        /// <param name="stderr">标准错误写入器。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>进程退出码：0 成功，1 执行错误，2 用法错误。</returns>
        public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken = default)
        {
            ParsedArgs parsed;
            try
            {
                parsed = ParseArgs(args);
            }
            catch (CliUsageException ex)
            {
                await stderr.WriteLineAsync($"Error: {ex.Message}").ConfigureAwait(false);
                return 2;
            }

            var positional = parsed.Positional;
            if (parsed.HasFlag("version") || (positional.Count == 1 && positional[0] is "version" or "--version" or "-v"))
            {
                await stdout.WriteLineAsync($"liteorm-cli {GetAssemblyVersion()}").ConfigureAwait(false);
                return 0;
            }

            if (positional.Count == 0 || parsed.HasFlag("help") || (positional.Count == 1 && positional[0] is "help" or "--help" or "-h"))
            {
                await stdout.WriteAsync(GetHelpText()).ConfigureAwait(false);
                return 0;
            }

            try
            {
                if (positional[0] == "mcp")
                    return await RunMcpCommandAsync(positional, parsed, stdout, stderr, cancellationToken).ConfigureAwait(false);

                var gateway = await CreateGatewayAsync(parsed, cancellationToken).ConfigureAwait(false);
                await using (gateway)
                {
                    var result = await DispatchAsync(positional, parsed, gateway.Value, cancellationToken).ConfigureAwait(false);
                    if (result is not null)
                    {
                        var json = result is string text
                            ? text
                            : SerializeOutput(result);
                        await stdout.WriteLineAsync(json).ConfigureAwait(false);
                    }
                }
                return 0;
            }
            catch (CliUsageException ex)
            {
                await stderr.WriteLineAsync($"Error: {ex.Message}").ConfigureAwait(false);
                await stderr.WriteLineAsync("Run 'liteorm-cli --help' to see available commands.").ConfigureAwait(false);
                return 2;
            }
            catch (OperationCanceledException)
            {
                return 130;
            }
            catch (Exception ex)
            {
                await stderr.WriteLineAsync($"Error: {ex.Message}").ConfigureAwait(false);
                return 1;
            }
        }

        private static async Task<object?> DispatchAsync(IReadOnlyList<string> positional, ParsedArgs parsed, ILiteOrmMcpGateway gateway, CancellationToken cancellationToken)
        {
            var command = positional[0];
            switch (command)
            {
                case "entity":
                    return await RunEntityCommandAsync(positional, parsed, gateway, cancellationToken).ConfigureAwait(false);
                case "service":
                    return await RunServiceCommandAsync(positional, parsed, gateway, cancellationToken).ConfigureAwait(false);
                case "expr":
                    return await RunExprCommandAsync(positional, parsed, gateway, cancellationToken).ConfigureAwait(false);
                case "data":
                    return await RunDataCommandAsync(positional, parsed, gateway, cancellationToken).ConfigureAwait(false);
                default:
                    throw new CliUsageException($"Unknown command '{command}'.");
            }
        }

        private static async Task<object?> RunEntityCommandAsync(IReadOnlyList<string> positional, ParsedArgs parsed, ILiteOrmMcpGateway gateway, CancellationToken cancellationToken)
        {
            var sub = positional.Count > 1 ? positional[1] : throw new CliUsageException("Usage: liteorm-cli entity <list|describe|relations>");
            switch (sub)
            {
                case "list":
                    return await gateway.ListEntitiesAsync(new EntityListRequest
                    {
                        Keyword = parsed.GetOption("keyword"),
                        DataSource = parsed.GetOption("data-source"),
                    }, cancellationToken).ConfigureAwait(false);
                case "describe":
                    return await gateway.DescribeEntityAsync(new EntitySchemaRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                    }, cancellationToken).ConfigureAwait(false);
                case "relations":
                    return await gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                    }, cancellationToken).ConfigureAwait(false);
                default:
                    throw new CliUsageException($"Unknown entity sub-command '{sub}'. Expected 'list', 'describe' or 'relations'.");
            }
        }

        private static async Task<object?> RunServiceCommandAsync(IReadOnlyList<string> positional, ParsedArgs parsed, ILiteOrmMcpGateway gateway, CancellationToken cancellationToken)
        {
            var sub = positional.Count > 1 ? positional[1] : throw new CliUsageException("Usage: liteorm-cli service <list|describe>");
            switch (sub)
            {
                case "list":
                    return await gateway.ListServicesAsync(new ServiceListRequest
                    {
                        Keyword = parsed.GetOption("keyword"),
                    }, cancellationToken).ConfigureAwait(false);
                case "describe":
                    var service = parsed.GetOption("service") ?? (positional.Count > 2 ? positional[2] : throw new CliUsageException("Service name is required."));
                    return await gateway.DescribeServiceAsync(new ServiceSchemaRequest { Service = service }, cancellationToken).ConfigureAwait(false);
                default:
                    throw new CliUsageException($"Unknown service sub-command '{sub}'. Expected 'list' or 'describe'.");
            }
        }

        private static async Task<object?> RunExprCommandAsync(IReadOnlyList<string> positional, ParsedArgs parsed, ILiteOrmMcpGateway gateway, CancellationToken cancellationToken)
        {
            RequireSubCommand(positional, "expr", "validate");
            var expr = ReadJsonElementArgument(parsed.RequireOption("expr"), "expr");
            return await gateway.ValidateExprAsync(new ExprValidateRequest
            {
                Expr = expr,
                Entity = parsed.GetOption("entity"),
                Mode = parsed.GetOption("mode"),
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<object?> RunDataCommandAsync(IReadOnlyList<string> positional, ParsedArgs parsed, ILiteOrmMcpGateway gateway, CancellationToken cancellationToken)
        {
            var sub = positional.Count > 1 ? positional[1] : throw new CliUsageException("Usage: liteorm-cli data <query|query-dynamic|count|get|insert|update|delete|update-where>");
            switch (sub)
            {
                case "query":
                    return await gateway.QueryEntitiesAsync(new QueryRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Filter = ReadOptionalLogicExpr(parsed.GetOption("filter")),
                        OrderBy = ParseOrderBy(parsed.GetOption("order-by")),
                        Skip = ParseOptionalInt(parsed.GetOption("skip"), "skip"),
                        Take = ParseOptionalInt(parsed.GetOption("take"), "take"),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                        IncludeTotal = parsed.HasFlag("include-total"),
                    }, cancellationToken).ConfigureAwait(false);
                case "query-dynamic":
                    return await gateway.QueryDynamicEntitiesAsync(new DynamicQueryRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        SelectExpr = ReadSelectExprArgument(parsed.GetOption("select-expr"))
                            ?? throw new CliUsageException("data query-dynamic requires --select-expr."),
                        ResultType = parsed.GetOption("result-type"),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                        IncludeTotal = parsed.HasFlag("include-total"),
                    }, cancellationToken).ConfigureAwait(false);
                case "count":
                    return await gateway.CountEntitiesAsync(new CountRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Filter = ReadOptionalLogicExpr(parsed.GetOption("filter")),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                case "get":
                    return await gateway.GetEntityAsync(new GetRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Key = ParseKeyValue(parsed.RequireOption("id")),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                case "insert":
                    RequireWrite(parsed);
                    return await gateway.InsertEntityAsync(new InsertRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Data = ReadJsonElementArgument(parsed.RequireOption("data"), "data"),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                case "update":
                    RequireWrite(parsed);
                    return await gateway.UpdateEntityAsync(new UpdateRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Data = ReadJsonElementArgument(parsed.RequireOption("data"), "data"),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                case "delete":
                    RequireWrite(parsed);
                    var id = parsed.GetOption("id");
                    var filter = parsed.GetOption("filter");
                    if (string.IsNullOrWhiteSpace(id) && string.IsNullOrWhiteSpace(filter))
                        throw new CliUsageException("data delete requires --id or --filter.");
                    return await gateway.DeleteEntityAsync(new DeleteRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        Key = string.IsNullOrWhiteSpace(id) ? null : ParseKeyValue(id),
                        Filter = string.IsNullOrWhiteSpace(filter) ? null : ReadOptionalLogicExpr(filter),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                case "update-where":
                    RequireWrite(parsed);
                    return await gateway.UpdateWhereAsync(new UpdateWhereRequest
                    {
                        Entity = RequireEntityValue(positional, parsed),
                        UpdateExpr = ReadJsonElementArgument(parsed.RequireOption("update-expr"), "update-expr"),
                        TableArgs = ParseTableArgs(parsed.GetOption("table-args")),
                    }, cancellationToken).ConfigureAwait(false);
                default:
                    throw new CliUsageException($"Unknown data sub-command '{sub}'.");
            }
        }

        private static async Task<int> RunMcpCommandAsync(IReadOnlyList<string> positional, ParsedArgs parsed, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
        {
            var sub = positional.Count > 1 ? positional[1] : throw new CliUsageException("Usage: liteorm-cli mcp serve --remote <uri>");
            if (sub != "serve")
                throw new CliUsageException($"Unknown mcp sub-command '{sub}'. Expected 'serve'.");

            var allowWrite = parsed.HasFlag("allow-write");
            var options = new LiteOrmMcpOptions
            {
                ServerName = "liteorm-cli-mcp",
                ToolFilter = allowWrite ? static _ => true : null,
                Instructions = "LiteOrm MCP service (remote gateway mode). Call liteorm_list_entities / liteorm_describe_entity first to discover entity schemas, "
                    + "and use liteorm_validate_expr to validate query expressions; write operations and service invocation are allowed only when explicitly enabled.",
            };

            await using var gateway = await CreateGatewayAsync(parsed, cancellationToken).ConfigureAwait(false);
            var serverOptions = new ModelContextProtocol.Server.McpServerOptions();
            LiteOrmMcpServerBuilder.Apply(serverOptions, gateway.Value, options);
            await stderr.WriteLineAsync($"LiteOrm MCP stdio server started (remote: {parsed.GetRemoteUri()}, write: {(allowWrite ? "enabled" : "disabled")}).").ConfigureAwait(false);
            var transport = new ModelContextProtocol.Server.StdioServerTransport(serverOptions, loggerFactory: null);
            var server = ModelContextProtocol.Server.McpServer.Create(transport, serverOptions, loggerFactory: null, serviceProvider: null);
            await server.RunAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        private static string GetAssemblyVersion()
        {
            var version = typeof(CliApplication).Assembly.GetName().Version;
            if (version is null) return "0.0.0";
            return version.Build >= 0
                ? $"{version.Major}.{version.Minor}.{version.Build}"
                : $"{version.Major}.{version.Minor}";
        }

        private static async Task<GatewayHandle> CreateGatewayAsync(ParsedArgs parsed, CancellationToken cancellationToken)
        {
            var remoteUri = parsed.GetRemoteUri();
            var invokePath = parsed.GetOption("invoke-path") ?? DefaultInvokePath;

            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                UseCookies = false,
            };
            var httpClient = new HttpClient(handler) { BaseAddress = new Uri(remoteUri) };
            try
            {
                await ApplyAuthAsync(parsed, httpClient, cancellationToken).ConfigureAwait(false);
                return new GatewayHandle(new RemoteLiteOrmMcpGateway(httpClient, invokePath), httpClient);
            }
            catch
            {
                httpClient.Dispose();
                throw;
            }
        }

        private static async Task ApplyAuthAsync(ParsedArgs parsed, HttpClient httpClient, CancellationToken cancellationToken)
        {
            var apiKey = parsed.GetOption("api-key");
            if (string.IsNullOrEmpty(apiKey))
                apiKey = Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable);

            var username = parsed.GetOption("username");
            if (string.IsNullOrEmpty(username))
                username = Environment.GetEnvironmentVariable(UsernameEnvironmentVariable);

            var password = parsed.GetOption("password");
            if (string.IsNullOrEmpty(password))
                password = Environment.GetEnvironmentVariable(PasswordEnvironmentVariable);

            var signInPath = parsed.GetOption("signin-path");
            if (string.IsNullOrWhiteSpace(signInPath))
                signInPath = Environment.GetEnvironmentVariable(SignInPathEnvironmentVariable);
            signInPath = string.IsNullOrWhiteSpace(signInPath) ? RemoteAuthDefaults.SignInPath : signInPath!;

            if (!string.IsNullOrEmpty(apiKey))
            {
                if (!string.IsNullOrWhiteSpace(username) || !string.IsNullOrEmpty(password))
                    throw new CliUsageException("Options '--api-key' and '--username/--password' cannot be used together.");

                if (parsed.HasFlag("api-key-login"))
                {
                    var ticket = await RemoteAuthProtocol.SignInAsync(httpClient, new RemoteCredentials
                    {
                        GrantType = AuthGrantType.ApiKey,
                        ApiKey = apiKey,
                    }, signInPath, cancellationToken).ConfigureAwait(false);

                    if (string.IsNullOrWhiteSpace(ticket))
                        throw new InvalidOperationException("Remote sign-in with API key failed: invalid API key or sign-in is not enabled on the server.");

                    RemoteAuthProtocol.SetBearerTicket(httpClient.DefaultRequestHeaders, ticket!);
                }
                else
                {
                    var headerName = parsed.GetOption("api-key-header");
                    if (string.IsNullOrWhiteSpace(headerName))
                        headerName = Environment.GetEnvironmentVariable(ApiKeyHeaderEnvironmentVariable);
                    headerName = string.IsNullOrWhiteSpace(headerName) ? RemoteAuthDefaults.ApiKeyHeader : headerName;
                    try
                    {
                        RemoteAuthProtocol.SetApiKey(httpClient.DefaultRequestHeaders, apiKey!, headerName);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new CliUsageException(ex.Message);
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(username) || !string.IsNullOrEmpty(password))
            {
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                    throw new CliUsageException("Both '--username' and '--password' are required for remote sign-in.");

                var ticket = await RemoteAuthProtocol.SignInAsync(httpClient, new RemoteCredentials
                {
                    GrantType = AuthGrantType.Password,
                    Username = username,
                    Password = password,
                }, signInPath, cancellationToken).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(ticket))
                    throw new InvalidOperationException("Remote sign-in failed: invalid credentials or authentication is not enabled on the server.");

                RemoteAuthProtocol.SetBearerTicket(httpClient.DefaultRequestHeaders, ticket!);
            }

            foreach (var rawHeader in parsed.GetOptions("header"))
            {
                var separatorIndex = rawHeader.IndexOf(':');
                if (separatorIndex <= 0)
                    throw new CliUsageException("Option '--header' must be in the form 'Name: Value'.");
                var headerName = rawHeader.Substring(0, separatorIndex).Trim();
                var headerValue = rawHeader.Substring(separatorIndex + 1).Trim();
                if (headerName.Length == 0)
                    throw new CliUsageException("Option '--header' requires a non-empty header name.");
                if (!httpClient.DefaultRequestHeaders.TryAddWithoutValidation(headerName, headerValue))
                    throw new CliUsageException($"Invalid HTTP header '{headerName}'.");
            }
        }

        private static string SerializeOutput(object result)
        {
            var typeInfo = LiteOrmMcpJsonContext.Default.GetTypeInfo(result.GetType())
                ?? throw new InvalidOperationException($"JSON serialization metadata for '{result.GetType()}' is not registered.");
            var compact = JsonSerializer.Serialize(result, typeInfo);

            using var document = JsonDocument.Parse(compact);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                document.RootElement.WriteTo(writer);
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void RequireWrite(ParsedArgs parsed)
        {
            if (!parsed.HasFlag("allow-write"))
                throw new CliUsageException("This command modifies data and requires --allow-write (and server-side ToolFilter allowing write tools).");
        }

        private static void RequireSubCommand(IReadOnlyList<string> positional, string command, string expected)
        {
            if (positional.Count < 2 || positional[1] != expected)
                throw new CliUsageException($"Usage: liteorm-cli {command} {expected} ...");
        }

        private static string RequireEntityValue(IReadOnlyList<string> positional, ParsedArgs parsed)
        {
            return parsed.GetOption("entity")
                ?? (positional.Count > 2 ? positional[2] : throw new CliUsageException("Entity name is required (pass --entity <name> or a positional argument)."));
        }

        private static string ReadOptionalJsonArgument(string? value, string name)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : ReadJsonArgument(value, name);
        }

        private static string ReadJsonArgument(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new CliUsageException($"--{name} is required.");
            if (!value.StartsWith('@'))
                return value;

            var path = value.Substring(1);
            if (!File.Exists(path))
                throw new CliUsageException($"File not found for --{name}: {path}");
            return File.ReadAllText(path);
        }

        private static LogicExpr? ReadOptionalLogicExpr(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            try
            {
                return McpExprParser.ParseLogicExpr(ReadJsonArgument(value, "filter"));
            }
            catch (ArgumentException ex)
            {
                throw new CliUsageException(ex.Message);
            }
        }

        private static SelectExpr? ReadSelectExprArgument(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            try
            {
                return McpExprParser.ParseSelectExpr(ReadJsonArgument(value, "select-expr"));
            }
            catch (ArgumentException ex)
            {
                throw new CliUsageException(ex.Message);
            }
        }

        private static JsonElement ParseKeyValue(string raw)
        {
            raw = raw.Trim();
            try
            {
                using var document = JsonDocument.Parse(raw);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                var stringTypeInfo = (System.Text.Json.Serialization.Metadata.JsonTypeInfo<string>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(string))!;
                return JsonSerializer.SerializeToElement(raw, stringTypeInfo);
            }
        }

        private static JsonElement ReadJsonElementArgument(string value, string name)
        {
            var raw = ReadJsonArgument(value, name);
            try
            {
                using var document = JsonDocument.Parse(raw);
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new CliUsageException($"Invalid JSON for --{name}: {ex.Message}");
            }
        }

        private static int? ParseOptionalInt(string? value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (int.TryParse(value, out var number)) return number;
            throw new CliUsageException($"--{name} must be an integer.");
        }

        private static string[]? ParseTableArgs(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        private static List<OrderBySpecDto>? ParseOrderBy(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var result = new List<OrderBySpecDto>();
            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var text = part;
                bool descending = false;
                if (text.StartsWith("-", StringComparison.Ordinal))
                {
                    descending = true;
                    text = text.Substring(1).Trim();
                }
                var segments = text.Split(new[] { ' ', ':' }, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (segments.Length == 0) continue;
                if (segments.Length > 1 && (string.Equals(segments[1], "desc", StringComparison.OrdinalIgnoreCase) || segments[1] == "-"))
                    descending = true;
                result.Add(new OrderBySpecDto { Field = segments[0], Descending = descending });
            }
            return result.Count == 0 ? null : result;
        }

        private static ParsedArgs ParseArgs(string[] args)
        {
            var parsed = new ParsedArgs();
            for (int i = 0; i < args.Length; i++)
            {
                var token = args[i];
                if (token is "-h")
                {
                    parsed.Flags.Add("help");
                    continue;
                }
                if (token is "-v")
                {
                    parsed.Positional.Add("version");
                    continue;
                }
                if (!token.StartsWith("--", StringComparison.Ordinal))
                {
                    parsed.Positional.Add(token);
                    continue;
                }

                var optionText = token.Substring(2);
                string? inlineValue = null;
                var equalsIndex = optionText.IndexOf('=');
                if (equalsIndex >= 0)
                {
                    inlineValue = optionText.Substring(equalsIndex + 1);
                    optionText = optionText.Substring(0, equalsIndex);
                }

                var name = optionText.ToLowerInvariant();
                if (FlagOptions.Contains(name))
                {
                    if (inlineValue is null)
                    {
                        parsed.Flags.Add(name);
                    }
                    else if (bool.TryParse(inlineValue, out var enabled))
                    {
                        if (enabled) parsed.Flags.Add(name);
                    }
                    else
                    {
                        throw new CliUsageException($"Option '--{name}' does not accept value '{inlineValue}'.");
                    }
                    continue;
                }

                string? value = inlineValue;
                if (value is null)
                {
                    if (i + 1 >= args.Length)
                        throw new CliUsageException($"Option '--{name}' requires a value.");
                    value = args[++i];
                }
                if (MultiValueOptions.Contains(name))
                {
                    if (!parsed.MultiOptions.TryGetValue(name, out var values))
                    {
                        values = new List<string>();
                        parsed.MultiOptions[name] = values;
                    }
                    values.Add(value);
                }
                else
                {
                    parsed.Options[name] = value;
                }
            }
            return parsed;
        }

        private static string GetHelpText() => """
            LiteOrm CLI - metadata queries, Expr validation, data access, and MCP service

            Usage:
              liteorm-cli <command> [sub-command] [options]

            Global options:
              --remote <uri>           LiteOrm.Remote.Server base URI (defaults to the LITEORM_REMOTE environment variable)
              --invoke-path <path>     Remote invocation path (default: api/remote/invoke)
              --api-key <key>          API key for remote authentication (defaults to the LITEORM_API_KEY environment variable)
              --api-key-header <name>  Request header for --api-key (default: X-Api-Key / LITEORM_API_KEY_HEADER)
              --api-key-login          Exchange --api-key at the signin endpoint for a Bearer ticket instead of sending it directly
              --username <name>        Username for remote sign-in (defaults to the LITEORM_USERNAME environment variable)
              --password <password>    Password for remote sign-in (defaults to the LITEORM_PASSWORD environment variable)
              --signin-path <path>     Remote sign-in path (default: api/remote/signin / LITEORM_SIGNIN_PATH)
              --header <Name: Value>   Additional HTTP request header for remote calls (repeatable)
              --allow-write            Allow write operations / expose write tools to MCP clients
              --help, -h               Show help
              --version, -v            Show version

            Metadata commands:
              entity list              [--keyword <text>] [--data-source <name>]
              entity describe <name>   [--entity <name>]
              entity relations <name>  [--entity <name>]
              service list             [--keyword <text>]
              service describe <name>  [--service <name>]

            Expr commands:
              expr validate --expr <json|@file> [--entity <name>] [--mode query|minimum|any]

            Data commands:
              data query --entity <name> [--filter <json|@file>] [--order-by "Field:asc,Other:desc"]
                         [--skip <n>] [--take <n>] [--table-args a,b] [--include-total]
              data query-dynamic --entity <name> --select-expr <json|@file> [--result-type <type>]
                                 [--table-args a,b] [--include-total]
              data count --entity <name> [--filter <json|@file>] [--table-args a,b]
              data get --entity <name> --id <value|json> [--table-args a,b]
              data insert --entity <name> --data <json|@file> [--table-args a,b] [--allow-write]  (table-args only apply to entities implementing IArged)
              data update --entity <name> --data <json|@file> [--table-args a,b] [--allow-write]  (table-args only apply to entities implementing IArged)
              data delete --entity <name> (--id <value> | --filter <json|@file>) [--table-args a,b] [--allow-write]
              data update-where --entity <name> --update-expr <json|@file> [--table-args a,b] [--allow-write]

            MCP service:
              mcp serve --remote <uri> [--allow-write] [--api-key <key> | --username <name> --password <password>]
                  Start an MCP stdio server for AI clients; tools map one-to-one to the commands above,
                  plus MCP resources (liteorm://entities, liteorm://services, and templates).

            Examples:
              liteorm-cli entity list --remote http://localhost:5000
              liteorm-cli entity describe SqliteTestUser --remote http://localhost:5000
              liteorm-cli entity relations TestUserView --remote http://localhost:5000
              liteorm-cli entity list --remote http://localhost:5000 --api-key "your-api-key"
              liteorm-cli entity list --remote http://localhost:5000 --api-key "your-api-key" --api-key-login
              liteorm-cli entity list --remote http://localhost:5000 --username alice --password "your-password"
              liteorm-cli entity list --remote http://localhost:5000 --header "Authorization: Bearer <token>"
              liteorm-cli expr validate --expr "{\"$\":\"==\",\"Left\":{\"#\":\"Name\"},\"Right\":{\"@\":\"alice\"}}" --entity SqliteTestUser --remote http://localhost:5000
              liteorm-cli data query --entity SqliteTestUser --filter "{\"$\":\">=\",\"Left\":{\"#\":\"Age\"},\"Right\":{\"@\":18}}" --order-by "Age:desc" --take 10 --remote http://localhost:5000
            """;

        private sealed class ParsedArgs
        {
            public List<string> Positional { get; } = new();
            public Dictionary<string, string> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, List<string>> MultiOptions { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);

            public bool HasFlag(string name) => Flags.Contains(name);

            public string? GetOption(string name) => Options.TryGetValue(name, out var value) ? value : null;

            public IReadOnlyList<string> GetOptions(string name)
                => MultiOptions.TryGetValue(name, out var values) ? values : Array.Empty<string>();

            public string RequireOption(string name)
            {
                var value = GetOption(name);
                if (string.IsNullOrWhiteSpace(value))
                    throw new CliUsageException($"Option '--{name}' is required.");
                return value;
            }

            public string GetRemoteUri()
            {
                var uri = GetOption("remote") ?? Environment.GetEnvironmentVariable(DefaultRemoteEnvironmentVariable);
                if (string.IsNullOrWhiteSpace(uri))
                    throw new CliUsageException("Remote server URI is required. Pass --remote <uri> or set LITEORM_REMOTE.");
                return uri;
            }
        }

        private sealed class GatewayHandle : IAsyncDisposable
        {
            private readonly HttpClient _httpClient;

            public GatewayHandle(ILiteOrmMcpGateway value, HttpClient httpClient)
            {
                Value = value;
                _httpClient = httpClient;
            }

            public ILiteOrmMcpGateway Value { get; }

            public ValueTask DisposeAsync()
            {
                _httpClient.Dispose();
                return ValueTask.CompletedTask;
            }
        }

        private sealed class CliUsageException : Exception
        {
            public CliUsageException(string message) : base(message) { }
        }
    }
}
