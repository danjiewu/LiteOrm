using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 资源处理器：内置资源与自定义资源使用同一注册表。
    /// </summary>
    internal sealed class LiteOrmMcpResources
    {
        private const string ExprFormatResource = """
            LiteOrm Expr JSON 极简格式示例：
            - 属性: {"#":"Name"}
            - 参数值: {"@":"value"}
            - 逻辑比较: {"==":[{"#":"Name"},{"@":"alice"}]}
            - 组合条件: {"$and":[{"==":[{"#":"Age"},{"@":18}]},{"!=":[{"#":"Status"},{"@":"Deleted"}]}]}
            - 函数: {"$fn":["ToUpper",{"#":"Name"}]}
            - 查询: {"$query":{"$table":"Namespace.Entity"},"where":{"==":[{"#":"Id"},{"@":1}]},"selects":[{"alias":"Name","value":{"#":"Name"}}]}
            - 批量更新: {"$update":{"$table":"Namespace.Entity"},"sets":[{"Name":{"@":"new"}}],"where":{"==":[{"#":"Id"},{"@":1}]}}
            用 liteorm_validate_expr 校验语法，用 liteorm_describe_entity 查看实体属性名与类型。
            """;

        private readonly JsonSerializerOptions _jsonOptions;
        private readonly IServiceProvider? _services;
        private readonly IServiceScopeFactory? _scopeFactory;
        private readonly IReadOnlyList<LiteOrmMcpResourceDefinition> _resources;
        private readonly Dictionary<LiteOrmMcpResourceDefinition, Regex> _templateMatchers;
        private readonly int _maxOutputCharacters;
        private readonly ILiteOrmMcpInterceptor[] _interceptors;
        private readonly LiteOrmMcpSkills _skills;

        public LiteOrmMcpResources(
            ILiteOrmMcpGateway gateway,
            LiteOrmMcpOptions options,
            IServiceProvider? services = null)
        {
            _ = gateway ?? throw new ArgumentNullException(nameof(gateway));
            if (options is null) throw new ArgumentNullException(nameof(options));
            _services = services;
            _scopeFactory = services?.GetService(typeof(IServiceScopeFactory)) as IServiceScopeFactory;
            _jsonOptions = options.JsonSerializerOptions;
            _maxOutputCharacters = options.MaxOutputCharacters;
            _interceptors = LiteOrmMcpInterceptorPipeline.Capture(options);
            _skills = new LiteOrmMcpSkills(options);
            _resources = BuildDefinitions(gateway, options, _skills);
            _templateMatchers = _resources
                .Where(r => r.IsTemplate)
                .ToDictionary(r => r, r => BuildTemplateRegex(r.Uri));
        }

        public async ValueTask<ListResourcesResult> ListResourcesAsync(RequestContext<ListResourcesRequestParams> context, CancellationToken cancellationToken)
        {
            AsyncServiceScope? scope = null;
            try
            {
                IServiceProvider? callServices = _services;
                if (_scopeFactory is not null)
                {
                    scope = _scopeFactory.CreateAsyncScope();
                    callServices = scope.Value.ServiceProvider;
                }

                var interceptorContext = new LiteOrmMcpListInterceptorContext(LiteOrmMcpListKind.Resources, callServices, cancellationToken);
                var interceptors = LiteOrmMcpInterceptorPipeline.Resolve(_interceptors, callServices);
                var next = LiteOrmMcpInterceptorPipeline.Build(
                    interceptors,
                    interceptorContext,
                    static (interceptor, ctx, inner) => interceptor.OnListResourcesAsync(ctx, inner),
                    () =>
                    {
                        var resources = _resources
                            .Where(r => !r.IsTemplate)
                            .Select(r => new Resource
                            {
                                Uri = r.Uri,
                                Name = r.Name ?? r.Uri,
                                Title = r.Title,
                                Description = r.Description,
                                MimeType = r.MimeType,
                            })
                            .ToList();
                        return ValueTask.FromResult(new ListResourcesResult { Resources = resources });
                    });
                return await next().ConfigureAwait(false);
            }
            finally
            {
                if (scope.HasValue)
                    await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        public async ValueTask<ListResourceTemplatesResult> ListResourceTemplatesAsync(RequestContext<ListResourceTemplatesRequestParams> context, CancellationToken cancellationToken)
        {
            AsyncServiceScope? scope = null;
            try
            {
                IServiceProvider? callServices = _services;
                if (_scopeFactory is not null)
                {
                    scope = _scopeFactory.CreateAsyncScope();
                    callServices = scope.Value.ServiceProvider;
                }

                var interceptorContext = new LiteOrmMcpListInterceptorContext(LiteOrmMcpListKind.ResourceTemplates, callServices, cancellationToken);
                var interceptors = LiteOrmMcpInterceptorPipeline.Resolve(_interceptors, callServices);
                var next = LiteOrmMcpInterceptorPipeline.Build(
                    interceptors,
                    interceptorContext,
                    static (interceptor, ctx, inner) => interceptor.OnListResourceTemplatesAsync(ctx, inner),
                    () =>
                    {
                        var templates = _resources
                            .Where(r => r.IsTemplate)
                            .Select(r => new ResourceTemplate
                            {
                                UriTemplate = r.Uri,
                                Name = r.Name ?? r.Uri,
                                Title = r.Title,
                                Description = r.Description,
                                MimeType = r.MimeType,
                            })
                            .ToList();
                        return ValueTask.FromResult(new ListResourceTemplatesResult { ResourceTemplates = templates });
                    });
                return await next().ConfigureAwait(false);
            }
            finally
            {
                if (scope.HasValue)
                    await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        public async ValueTask<ReadResourceResult> ReadResourceAsync(RequestContext<ReadResourceRequestParams> context, CancellationToken cancellationToken)
        {
            var uri = context.Params?.Uri;
            if (string.IsNullOrWhiteSpace(uri))
                throw new McpProtocolException("Invalid params: 'uri' is required.", McpErrorCode.InvalidParams);

            if (!Uri.TryCreate(uri, UriKind.Absolute, out _))
                throw new McpProtocolException($"Unsupported resource URI: {uri}", McpErrorCode.InvalidParams);

            var definition = FindDefinition(uri, out var variables);
            if (definition is null)
                throw new McpProtocolException($"Unknown resource URI: {uri}", McpErrorCode.InvalidParams);

            AsyncServiceScope? scope = null;
            ReadResourceResult result;
            try
            {
                IServiceProvider? callServices = _services;
                if (_scopeFactory is not null)
                {
                    scope = _scopeFactory.CreateAsyncScope();
                    callServices = scope.Value.ServiceProvider;
                }

                var interceptorContext = new LiteOrmMcpResourceInterceptorContext(uri, variables, definition.MimeType, callServices, cancellationToken);
                var interceptors = LiteOrmMcpInterceptorPipeline.Resolve(_interceptors, callServices);
                var next = LiteOrmMcpInterceptorPipeline.Build(
                    interceptors,
                    interceptorContext,
                    static (interceptor, ctx, inner) => interceptor.OnReadResourceAsync(ctx, inner),
                    () => ReadResourceCoreAsync(definition, uri, variables, callServices, cancellationToken));

                try
                {
                    result = await next().ConfigureAwait(false);
                }
                catch (McpProtocolException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidOperationException)
                {
                    var message = ex is McpToolException { ErrorCode: var errorCode }
                        ? $"{errorCode}: {ex.Message}"
                        : ex.Message;
                    throw new McpProtocolException(message, McpErrorCode.InvalidParams);
                }
            }
            finally
            {
                if (scope.HasValue)
                    await scope.Value.DisposeAsync().ConfigureAwait(false);
            }

            EnsureOutputWithinLimit(result);
            return result;
        }

        private async ValueTask<ReadResourceResult> ReadResourceCoreAsync(
            LiteOrmMcpResourceDefinition definition,
            string uri,
            IReadOnlyDictionary<string, string> variables,
            IServiceProvider? callServices,
            CancellationToken cancellationToken)
        {
            var resourceContext = new LiteOrmMcpResourceContext(uri, variables, callServices);
            var payload = await definition.Handler(resourceContext, cancellationToken).ConfigureAwait(false);
            var text = payload switch
            {
                null => string.Empty,
                string value => value,
                JsonNode node => node.ToJsonString(_jsonOptions),
                JsonElement element => element.GetRawText(),
                _ => JsonSerializer.Serialize(payload, _jsonOptions.GetTypeInfo(payload.GetType())),
            };

            return new ReadResourceResult
            {
                Contents = new List<ResourceContents>
                {
                    new TextResourceContents
                    {
                        Uri = uri,
                        MimeType = definition.MimeType,
                        Text = text,
                    },
                },
            };
        }

        private void EnsureOutputWithinLimit(ReadResourceResult result)
        {
            var length = 0;
            if (result.Contents is not null)
            {
                foreach (var content in result.Contents)
                {
                    length += content switch
                    {
                        TextResourceContents text => text.Text?.Length ?? 0,
                        BlobResourceContents blob => blob.Blob.Length,
                        _ => 0,
                    };
                    if (length > _maxOutputCharacters) break;
                }
            }

            if (length > _maxOutputCharacters)
            {
                throw new McpProtocolException(
                    $"output_too_large: Resource output exceeds MaxOutputCharacters ({_maxOutputCharacters}) with {length} characters.",
                    McpErrorCode.InternalError);
            }
        }

        private LiteOrmMcpResourceDefinition? FindDefinition(string uri, out IReadOnlyDictionary<string, string> variables)
        {
            foreach (var resource in _resources)
            {
                if (!resource.IsTemplate && string.Equals(resource.Uri, uri, StringComparison.OrdinalIgnoreCase))
                {
                    variables = EmptyVariables.Instance;
                    return resource;
                }
            }

            foreach (var resource in _resources)
            {
                if (!resource.IsTemplate) continue;
                if (!_templateMatchers.TryGetValue(resource, out var matcher)) continue;
                var match = matcher.Match(uri);
                if (!match.Success) continue;

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var groupName in match.Groups.Keys)
                {
                    if (groupName == "0") continue;
                    var group = match.Groups[groupName];
                    if (group.Success) map[groupName] = Uri.UnescapeDataString(group.Value);
                }
                variables = map;
                return resource;
            }

            variables = EmptyVariables.Instance;
            return null;
        }

        private static Regex BuildTemplateRegex(string template)
        {
            var pattern = new System.Text.StringBuilder("^");
            var index = 0;
            while (index < template.Length)
            {
                var open = template.IndexOf('{', index);
                if (open < 0)
                {
                    pattern.Append(Regex.Escape(template.Substring(index)));
                    break;
                }
                var close = template.IndexOf('}', open + 1);
                if (close < 0)
                {
                    pattern.Append(Regex.Escape(template.Substring(index)));
                    break;
                }
                pattern.Append(Regex.Escape(template.Substring(index, open - index)));
                var name = template.Substring(open + 1, close - open - 1);
                pattern.Append("(?<").Append(name).Append(">[^/]+)");
                index = close + 1;
            }
            pattern.Append('$');
            return new Regex(pattern.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static IReadOnlyList<LiteOrmMcpResourceDefinition> BuildDefinitions(
            ILiteOrmMcpGateway gateway,
            LiteOrmMcpOptions options,
            LiteOrmMcpSkills skills)
        {
            var merged = new Dictionary<string, LiteOrmMcpResourceDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var resource in CreateBuiltInResources(gateway, skills))
                merged[resource.Uri] = resource;
            foreach (var resource in options.Resources)
            {
                if (string.IsNullOrWhiteSpace(resource.Uri))
                    throw new ArgumentException("Custom MCP resource URI is required.", nameof(options));
                merged[resource.Uri] = resource;
            }
            return merged.Values.ToList();
        }

        private static IEnumerable<LiteOrmMcpResourceDefinition> CreateBuiltInResources(ILiteOrmMcpGateway gateway, LiteOrmMcpSkills skills)
        {
            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://entities",
                Name = "entities",
                Title = "LiteOrm Entity Catalog",
                Description = "Summary list of all scanned entities (tables/views)",
                Handler = async (_, ct) => await gateway.ListEntitiesAsync(new EntityListRequest(), ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://skills",
                Name = "skills",
                Title = "LiteOrm Skill Catalog",
                Description = "Summary list of available LiteOrm MCP skills (usage guides)",
                Handler = (_, _) => ValueTask.FromResult<object?>(skills.List()),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://skills/{name}",
                Name = "skill-content",
                Title = "LiteOrm Skill Content",
                Description = "Full content of the specified LiteOrm MCP skill",
                MimeType = "text/markdown",
                Handler = async (ctx, ct) =>
                {
                    var skill = skills.Get(ctx.Variables["name"]);
                    return await skills.GetContentAsync(skill, ctx.Services, ct).ConfigureAwait(false);
                },
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://services",
                Name = "services",
                Title = "LiteOrm Service Catalog",
                Description = "Summary list of all service interfaces marked with [Service]",
                Handler = async (_, ct) => await gateway.ListServicesAsync(new ServiceListRequest(), ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://expr-format",
                Name = "expr-format",
                Title = "LiteOrm Expr JSON Format",
                Description = "Minimal Expr JSON syntax and examples",
                MimeType = "text/plain",
                Handler = (_, _) => ValueTask.FromResult<object?>(ExprFormatResource),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://entities/{entity}",
                Name = "entity-schema",
                Title = "Entity Schema",
                Description = "Table schema of the specified entity (description, columns with descriptions, primary keys, identity columns, writable columns, joined tables, indexes)",
                Handler = async (ctx, ct) => await gateway.DescribeEntityAsync(
                    new EntitySchemaRequest { Entity = ctx.Variables["entity"] }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://relations/{entity}",
                Name = "entity-relations",
                Title = "Entity Relations",
                Description = "Forward and reverse table relationships of the specified entity (source/target entities and key property mappings)",
                Handler = async (ctx, ct) => await gateway.DescribeEntityRelationsAsync(
                    new EntityRelationsRequest { Entity = ctx.Variables["entity"] }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpResourceDefinition
            {
                Uri = "liteorm://services/{service}",
                Name = "service-schema",
                Title = "Service Schema",
                Description = "Description, methods, and parameter metadata of the specified service interface (supports generic service names)",
                Handler = async (ctx, ct) => await gateway.DescribeServiceAsync(
                    new ServiceSchemaRequest { Service = ctx.Variables["service"] }, ct).ConfigureAwait(false),
            };
        }

        private sealed class EmptyVariables : IReadOnlyDictionary<string, string>
        {
            public static readonly EmptyVariables Instance = new();
            public string this[string key] => throw new KeyNotFoundException(key);
            public IEnumerable<string> Keys => Array.Empty<string>();
            public IEnumerable<string> Values => Array.Empty<string>();
            public int Count => 0;
            public bool ContainsKey(string key) => false;
            public bool TryGetValue(string key, out string value) { value = string.Empty; return false; }
            public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, string>>().GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
