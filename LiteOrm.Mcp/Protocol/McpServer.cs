using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// 内置的 MCP（Model Context Protocol）服务端协议处理核心。
    /// <para>
    /// 支持 JSON-RPC 2.0 消息：<c>initialize</c>、<c>ping</c>、<c>tools/list</c>、<c>tools/call</c>、
    /// <c>resources/list</c>、<c>resources/templates/list</c>、<c>resources/read</c> 与
    /// <c>notifications/*</c>。stdio 与 Streamable HTTP 传输共用本类。
    /// </para>
    /// </summary>
    public sealed class McpServer
    {
        private static readonly string[] SupportedProtocolVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        private readonly LiteOrmMcpOptions _options;
        private readonly ILiteOrmMcpGateway _gateway;
        private readonly IReadOnlyList<McpTool> _tools;
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly JsonSerializerOptions _indentedJsonOptions;

        /// <summary>
        /// 使用选项与网关创建 MCP 服务端处理器。
        /// </summary>
        public McpServer(LiteOrmMcpOptions options, ILiteOrmMcpGateway gateway)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
            _jsonOptions = options.JsonSerializerOptions;
            _indentedJsonOptions = new JsonSerializerOptions(options.JsonSerializerOptions)
            {
                WriteIndented = true,
            };
            _tools = LiteOrmMcpTools.CreateAll(gateway, options);
        }

        /// <summary>
        /// 当前已注册（并按 <see cref="LiteOrmMcpOptions.EnableWriteOperations"/> 过滤）的工具名称。
        /// </summary>
        public IReadOnlyList<string> ToolNames => _tools.Select(t => t.Name).ToList();

        /// <summary>
        /// 处理一条 JSON-RPC 消息（对象或批量数组），返回响应 JSON；
        /// 若消息均为通知，返回 <c>null</c>。
        /// </summary>
        public async Task<JsonNode?> HandleAsync(JsonElement message, CancellationToken cancellationToken = default)
        {
            if (message.ValueKind == JsonValueKind.Array)
            {
                var responses = new JsonArray();
                foreach (var item in message.EnumerateArray())
                {
                    var response = await HandleSingleAsync(item, cancellationToken).ConfigureAwait(false);
                    if (response is not null) responses.Add(response);
                }
                return responses.Count == 0 ? null : responses;
            }

            return await HandleSingleAsync(message, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 处理单条 JSON-RPC 消息，返回响应 JSON；通知消息返回 <c>null</c>。
        /// </summary>
        public async Task<JsonNode?> HandleSingleAsync(JsonElement message, CancellationToken cancellationToken = default)
        {
            if (message.ValueKind != JsonValueKind.Object)
                return CreateError(null, -32600, "Invalid Request: expected a JSON object.");

            bool hasId = message.TryGetProperty("id", out var idElement) &&
                idElement.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
            JsonNode? id = hasId ? JsonNode.Parse(idElement.GetRawText()) : null;

            if (!message.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != "2.0")
                return hasId ? CreateError(id, -32600, "Invalid Request: jsonrpc must be \"2.0\".") : null;

            if (!message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
                return hasId ? CreateError(id, -32600, "Invalid Request: method is required.") : null;

            var method = methodElement.GetString()!;
            JsonElement? parameters = message.TryGetProperty("params", out var paramsElement) ? paramsElement : null;

            if (method.StartsWith("notifications/", StringComparison.Ordinal))
                return null;

            // 非通知场景必须带 id；无 id 的消息按通知处理，不返回响应。
            if (!hasId) return null;

            try
            {
                return method switch
                {
                    "initialize" => CreateResult(id, HandleInitialize(parameters)),
                    "ping" => CreateResult(id, new JsonObject()),
                    "tools/list" => CreateResult(id, CreateToolsList()),
                    "tools/call" => CreateResult(id, await HandleToolsCallAsync(parameters, cancellationToken).ConfigureAwait(false)),
                    "resources/list" => CreateResult(id, CreateResourcesList()),
                    "resources/templates/list" => CreateResult(id, CreateResourceTemplatesList()),
                    "resources/read" => CreateResult(id, await HandleResourcesReadAsync(parameters, cancellationToken).ConfigureAwait(false)),
                    _ => CreateError(id, -32601, $"Method not found: {method}"),
                };
            }
            catch (JsonRpcException ex)
            {
                return CreateError(id, ex.Code, ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return CreateError(id, -32603, ex.Message);
            }
        }

        private JsonObject HandleInitialize(JsonElement? parameters)
        {
            string? requestedVersion = null;
            if (parameters is { ValueKind: JsonValueKind.Object } p &&
                p.TryGetProperty("protocolVersion", out var versionElement) &&
                versionElement.ValueKind == JsonValueKind.String)
            {
                requestedVersion = versionElement.GetString();
            }

            var negotiated = requestedVersion is not null && SupportedProtocolVersions.Contains(requestedVersion)
                ? requestedVersion
                : SupportedProtocolVersions[0];

            var result = new JsonObject
            {
                ["protocolVersion"] = negotiated,
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject { ["listChanged"] = false },
                    ["resources"] = new JsonObject { ["subscribe"] = false, ["listChanged"] = false },
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = _options.ServerName,
                    ["version"] = _options.ServerVersion,
                },
            };

            if (!string.IsNullOrWhiteSpace(_options.Instructions))
                result["instructions"] = _options.Instructions;

            return result;
        }

        private JsonObject CreateToolsList()
        {
            var tools = new JsonArray();
            foreach (var tool in _tools)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["inputSchema"] = tool.InputSchema.DeepClone(),
                });
            }
            return new JsonObject { ["tools"] = tools };
        }

        private async Task<JsonObject> HandleToolsCallAsync(JsonElement? parameters, CancellationToken cancellationToken)
        {
            if (parameters is not { ValueKind: JsonValueKind.Object } p ||
                !p.TryGetProperty("name", out var nameElement) ||
                nameElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(nameElement.GetString()))
            {
                throw new JsonRpcException(-32602, "Invalid params: 'name' is required.");
            }

            var toolName = nameElement.GetString()!;
            var tool = _tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal));
            if (tool is null)
                throw new JsonRpcException(-32602, $"Unknown tool: {toolName}");

            JsonElement? arguments = p.TryGetProperty("arguments", out var argsElement) ? argsElement : null;
            try
            {
                var payload = await tool.Handler(new McpToolArguments(arguments), cancellationToken).ConfigureAwait(false);
                return BuildToolResult(payload, isError: false);
            }
            catch (McpToolException ex)
            {
                return BuildToolResult(ex.Message, isError: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return BuildToolResult(ex.Message, isError: true);
            }
        }

        private JsonObject BuildToolResult(object? payload, bool isError)
        {
            if (isError)
            {
                var message = payload as string ?? "Tool execution failed.";
                return new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = message }),
                    ["isError"] = true,
                };
            }

            string json;
            if (payload is null)
            {
                json = "null";
            }
            else if (payload is string text)
            {
                json = JsonSerializer.Serialize(text, _jsonOptions);
            }
            else if (payload is JsonNode node)
            {
                json = node.ToJsonString(_jsonOptions);
            }
            else
            {
                json = JsonSerializer.Serialize(payload, payload.GetType(), _jsonOptions);
            }

            JsonNode? parsed = null;
            try
            {
                parsed = JsonNode.Parse(json);
            }
            catch (JsonException)
            {
                // 非 JSON 文本时仅返回 text 内容
            }

            var content = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = parsed is not null ? parsed.ToJsonString(_indentedJsonOptions) : json,
            });

            var result = new JsonObject
            {
                ["content"] = content,
                ["isError"] = false,
            };

            if (parsed is JsonObject structured)
                result["structuredContent"] = structured.DeepClone();

            return result;
        }

        private JsonObject CreateResourcesList()
        {
            return new JsonObject
            {
                ["resources"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uri"] = "liteorm://entities",
                        ["name"] = "entities",
                        ["title"] = "LiteOrm Entity Catalog",
                        ["description"] = "Summary list of all scanned entities (tables/views)",
                        ["mimeType"] = "application/json",
                    },
                    new JsonObject
                    {
                        ["uri"] = "liteorm://services",
                        ["name"] = "services",
                        ["title"] = "LiteOrm Service Catalog",
                        ["description"] = "Summary list of all service interfaces marked with [Service]",
                        ["mimeType"] = "application/json",
                    },
                },
            };
        }

        private JsonObject CreateResourceTemplatesList()
        {
            return new JsonObject
            {
                ["resourceTemplates"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uriTemplate"] = "liteorm://entities/{entity}",
                        ["name"] = "entity-schema",
                        ["title"] = "Entity Schema",
                        ["description"] = "Table schema of the specified entity (columns, primary keys, identity columns, writable columns, joined tables)",
                        ["mimeType"] = "application/json",
                    },
                    new JsonObject
                    {
                        ["uriTemplate"] = "liteorm://services/{service}",
                        ["name"] = "service-schema",
                        ["title"] = "Service Schema",
                        ["description"] = "Methods and parameter metadata of the specified service interface (supports generic service names)",
                        ["mimeType"] = "application/json",
                    },
                },
            };
        }

        private async Task<JsonObject> HandleResourcesReadAsync(JsonElement? parameters, CancellationToken cancellationToken)
        {
            if (parameters is not { ValueKind: JsonValueKind.Object } p ||
                !p.TryGetProperty("uri", out var uriElement) ||
                uriElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(uriElement.GetString()))
            {
                throw new JsonRpcException(-32602, "Invalid params: 'uri' is required.");
            }

            var uri = uriElement.GetString()!;
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !string.Equals(parsed.Scheme, "liteorm", StringComparison.OrdinalIgnoreCase))
                throw new JsonRpcException(-32602, $"Unsupported resource URI: {uri}");

            var kind = parsed.Host.ToLowerInvariant();
            var name = Uri.UnescapeDataString(parsed.AbsolutePath.Trim('/'));

            object payload;
            try
            {
                switch (kind)
                {
                    case "entities" when name.Length == 0:
                        payload = await _gateway.ListEntitiesAsync(new EntityListRequest(), cancellationToken).ConfigureAwait(false);
                        break;
                    case "entities":
                        payload = await _gateway.DescribeEntityAsync(new EntitySchemaRequest { Entity = name }, cancellationToken).ConfigureAwait(false);
                        break;
                    case "services" when name.Length == 0:
                        payload = await _gateway.ListServicesAsync(new ServiceListRequest(), cancellationToken).ConfigureAwait(false);
                        break;
                    case "services":
                        payload = await _gateway.DescribeServiceAsync(new ServiceSchemaRequest { Service = name }, cancellationToken).ConfigureAwait(false);
                        break;
                    default:
                        throw new JsonRpcException(-32602, $"Unknown resource URI: {uri}");
                }
            }
            catch (JsonRpcException)
            {
                throw;
            }
            catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidOperationException)
            {
                throw new JsonRpcException(-32602, ex.Message);
            }

            var text = JsonSerializer.Serialize(payload, payload.GetType(), _jsonOptions);
            return new JsonObject
            {
                ["contents"] = new JsonArray(new JsonObject
                {
                    ["uri"] = uri,
                    ["mimeType"] = "application/json",
                    ["text"] = text,
                }),
            };
        }

        private static JsonObject CreateResult(JsonNode? id, JsonNode? result)
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id?.DeepClone(),
                ["result"] = result,
            };
        }

        private static JsonObject CreateError(JsonNode? id, int code, string message)
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id?.DeepClone(),
                ["error"] = new JsonObject
                {
                    ["code"] = code,
                    ["message"] = message,
                },
            };
        }

        private sealed class JsonRpcException : Exception
        {
            public JsonRpcException(int code, string message) : base(message)
            {
                Code = code;
            }

            public int Code { get; }
        }
    }
}
