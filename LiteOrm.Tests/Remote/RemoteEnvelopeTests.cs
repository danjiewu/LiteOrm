using LiteOrm.Common;
using LiteOrm.Remote;
using System.Text;
using System.Text.Json;
using Xunit;

namespace LiteOrm.Tests
{
    /// <summary>
    /// 共享协议信封 <see cref="RemoteEnvelope"/> 与请求转换器构造注入测试。
    /// </summary>
    public class RemoteEnvelopeTests
    {
        public sealed class Payload
        {
            public int Value { get; set; }
        }

        public interface IEnvelopeDemoService
        {
            void Accept(object value);
        }

        [Fact]
        public void WriteRequest_ReadRequest_RoundTrip()
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                RemoteEnvelope.WriteRequest(writer, "req-1", "MyService", "GetConfig<String>", w =>
                {
                    w.WriteStringValue("arg1");
                    w.WriteNumberValue(2);
                });
            }

            var json = Encoding.UTF8.GetString(stream.ToArray());
            var envelope = RemoteEnvelope.ReadRequest(json);

            Assert.Equal("req-1", envelope.RequestID);
            Assert.Equal("MyService", envelope.ServiceName);
            Assert.Equal("GetConfig<String>", envelope.Method);
            Assert.NotNull(envelope.Arguments);
            Assert.Equal(JsonValueKind.Array, envelope.Arguments!.Value.ValueKind);
            Assert.Equal(2, envelope.Arguments.Value.GetArrayLength());
        }

        [Fact]
        public void ReadRequest_InvalidJson_Throws()
        {
            Assert.Throws<JsonException>(() => RemoteEnvelope.ReadRequest("[]"));
            Assert.Throws<JsonException>(() => RemoteEnvelope.ReadRequest("{\"Method\":\"Ping\"}"));
            Assert.Throws<JsonException>(() => RemoteEnvelope.ReadRequest(""));
        }

        [Fact]
        public void WriteResponse_ReadResponse_RoundTrip()
        {
            using var resultDoc = JsonDocument.Parse("{\"Value\":7}");
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                RemoteEnvelope.WriteResponse(
                    writer,
                    "req-2",
                    success: false,
                    result: resultDoc.RootElement,
                    error: new RemoteErrorInfo { Type = "InvalidOperationException", Message = "failed" },
                    writeOutArguments: w => w.WriteNumber("0", 42));
            }

            var json = Encoding.UTF8.GetString(stream.ToArray());
            var envelope = RemoteEnvelope.ReadResponse(json);

            Assert.Equal("req-2", envelope.RequestID);
            Assert.False(envelope.Success);
            Assert.Equal("InvalidOperationException", envelope.ErrorType);
            Assert.Equal("failed", envelope.ErrorMessage);
            Assert.Null(envelope.ErrorStackTrace);
            Assert.NotNull(envelope.Result);
            Assert.Equal(7, envelope.Result!.Value.GetProperty("Value").GetInt32());
            Assert.NotNull(envelope.OutArguments);
            Assert.Equal(42, envelope.OutArguments!.Value.GetProperty("0").GetInt32());
        }

        [Fact]
        public void ReadResponse_SerializedResponse_IsCompatible()
        {
            var response = new RemoteInvocationResponse
            {
                RequestID = "req-3",
                Success = false,
                Error = new RemoteErrorInfo { Type = "System.Exception", Message = "boom", StackTrace = "stack" },
                OutArguments = new SortedList<int, object> { [0] = 5 },
            };
            var json = JsonSerializer.Serialize(response);

            var envelope = RemoteEnvelope.ReadResponse(json);

            Assert.Equal("req-3", envelope.RequestID);
            Assert.False(envelope.Success);
            Assert.Equal("System.Exception", envelope.ErrorType);
            Assert.Equal("boom", envelope.ErrorMessage);
            Assert.Equal("stack", envelope.ErrorStackTrace);
            Assert.NotNull(envelope.OutArguments);
        }

        [Fact]
        public void ReadResponse_MissingSuccess_Throws()
        {
            Assert.Throws<JsonException>(() => RemoteEnvelope.ReadResponse("{\"RequestID\":\"x\"}"));
            Assert.Throws<JsonException>(() => RemoteEnvelope.ReadResponse("[]"));
        }

        [Fact]
        public void UnwrapValue_StripsTypeWrapper_LeavesPlainValues()
        {
            using var doc = JsonDocument.Parse("{\"$type\":\"Alias\",\"$value\":{\"Value\":9}}");
            var unwrapped = RemoteEnvelope.UnwrapValue(doc.RootElement);

            Assert.Equal(9, unwrapped.GetProperty("Value").GetInt32());

            using var plainDoc = JsonDocument.Parse("{\"Value\":3}");
            Assert.Equal(3, RemoteEnvelope.UnwrapValue(plainDoc.RootElement).GetProperty("Value").GetInt32());
        }

        [Fact]
        public void ConverterConstructor_InjectsTypeNameResolver()
        {
            var registry = new TypeRegistry();
            registry.Register("PayloadAlias", typeof(Payload));
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            options.Converters.Add(new RemoteInvocationRequestConverter(registry));

            var method = typeof(IEnvelopeDemoService).GetMethod(nameof(IEnvelopeDemoService.Accept))!;
            var request = new RemoteInvocationRequest
            {
                RequestID = "req-4",
                ServiceName = "DemoService",
                Method = method,
                Arguments = new object?[] { new Payload { Value = 11 } },
            };

            var json = JsonSerializer.Serialize(request, options);
            Assert.Contains("\"$type\":\"PayloadAlias\"", json);

            var roundTrip = JsonSerializer.Deserialize<RemoteInvocationRequest>(json, options)!;
            Assert.Equal("req-4", roundTrip.RequestID);
            Assert.Equal("DemoService", roundTrip.ServiceName);
            var payload = Assert.IsType<Payload>(Assert.Single(roundTrip.Arguments));
            Assert.Equal(11, payload.Value);
        }

        [Fact]
        public void ConverterOutput_IsReadableByEnvelope()
        {
            var registry = new TypeRegistry();
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            options.Converters.Add(new RemoteInvocationRequestConverter(registry));
            var method = typeof(IEnvelopeDemoService).GetMethod(nameof(IEnvelopeDemoService.Accept))!;
            var request = new RemoteInvocationRequest
            {
                RequestID = "req-5",
                ServiceName = "DemoService",
                Method = method,
                Arguments = new object?[] { new Payload { Value = 5 } },
            };

            var json = JsonSerializer.Serialize(request, options);
            var envelope = RemoteEnvelope.ReadRequest(json);

            Assert.Equal("req-5", envelope.RequestID);
            Assert.Equal("DemoService", envelope.ServiceName);
            Assert.Equal(nameof(IEnvelopeDemoService.Accept), envelope.Method);
            Assert.Equal(JsonValueKind.Array, envelope.Arguments!.Value.ValueKind);
            Assert.Equal(1, envelope.Arguments.Value.GetArrayLength());
        }
    }
}
