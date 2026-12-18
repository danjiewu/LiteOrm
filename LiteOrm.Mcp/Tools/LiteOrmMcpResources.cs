using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Text.Json;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 资源处理器：暴露实体/服务目录与结构资源。
    /// </summary>
    internal sealed class LiteOrmMcpResources
    {
        private readonly ILiteOrmMcpGateway _gateway;
        private readonly JsonSerializerOptions _jsonOptions;

        public LiteOrmMcpResources(ILiteOrmMcpGateway gateway, LiteOrmMcpOptions options)
        {
            _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
            if (options is null) throw new ArgumentNullException(nameof(options));
            _jsonOptions = options.JsonSerializerOptions;
        }

        public ValueTask<ListResourcesResult> ListResourcesAsync(RequestContext<ListResourcesRequestParams> context, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new ListResourcesResult
            {
                Resources = new List<Resource>
                {
                    new Resource
                    {
                        Uri = "liteorm://entities",
                        Name = "entities",
                        Title = "LiteOrm Entity Catalog",
                        Description = "Summary list of all scanned entities (tables/views)",
                        MimeType = "application/json",
                    },
                    new Resource
                    {
                        Uri = "liteorm://services",
                        Name = "services",
                        Title = "LiteOrm Service Catalog",
                        Description = "Summary list of all service interfaces marked with [Service]",
                        MimeType = "application/json",
                    },
                },
            });
        }

        public ValueTask<ListResourceTemplatesResult> ListResourceTemplatesAsync(RequestContext<ListResourceTemplatesRequestParams> context, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new ListResourceTemplatesResult
            {
                ResourceTemplates = new List<ResourceTemplate>
                {
                    new ResourceTemplate
                    {
                        UriTemplate = "liteorm://entities/{entity}",
                        Name = "entity-schema",
                        Title = "Entity Schema",
                        Description = "Table schema of the specified entity (description, columns with descriptions, primary keys, identity columns, writable columns, joined tables)",
                        MimeType = "application/json",
                    },
                    new ResourceTemplate
                    {
                        UriTemplate = "liteorm://relations/{entity}",
                        Name = "entity-relations",
                        Title = "Entity Relations",
                        Description = "Forward and reverse table relationships of the specified entity (source/target entities and key property mappings)",
                        MimeType = "application/json",
                    },
                    new ResourceTemplate
                    {
                        UriTemplate = "liteorm://services/{service}",
                        Name = "service-schema",
                        Title = "Service Schema",
                        Description = "Description, methods, and parameter metadata of the specified service interface (supports generic service names)",
                        MimeType = "application/json",
                    },
                },
            });
        }

        public async ValueTask<ReadResourceResult> ReadResourceAsync(RequestContext<ReadResourceRequestParams> context, CancellationToken cancellationToken)
        {
            var uri = context.Params?.Uri;
            if (string.IsNullOrWhiteSpace(uri))
                throw new McpProtocolException("Invalid params: 'uri' is required.", McpErrorCode.InvalidParams);

            if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !string.Equals(parsed.Scheme, "liteorm", StringComparison.OrdinalIgnoreCase))
                throw new McpProtocolException($"Unsupported resource URI: {uri}", McpErrorCode.InvalidParams);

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
                    case "relations":
                        payload = await _gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest { Entity = name }, cancellationToken).ConfigureAwait(false);
                        break;
                    case "services" when name.Length == 0:
                        payload = await _gateway.ListServicesAsync(new ServiceListRequest(), cancellationToken).ConfigureAwait(false);
                        break;
                    case "services":
                        payload = await _gateway.DescribeServiceAsync(new ServiceSchemaRequest { Service = name }, cancellationToken).ConfigureAwait(false);
                        break;
                    default:
                        throw new McpProtocolException($"Unknown resource URI: {uri}", McpErrorCode.InvalidParams);
                }
            }
            catch (McpProtocolException)
            {
                throw;
            }
            catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidOperationException)
            {
                throw new McpProtocolException(ex.Message, McpErrorCode.InvalidParams);
            }

            var text = JsonSerializer.Serialize(payload, _jsonOptions.GetTypeInfo(payload.GetType()));
            return new ReadResourceResult
            {
                Contents = new List<ResourceContents>
                {
                    new TextResourceContents
                    {
                        Uri = uri,
                        MimeType = "application/json",
                        Text = text,
                    },
                },
            };
        }
    }
}
