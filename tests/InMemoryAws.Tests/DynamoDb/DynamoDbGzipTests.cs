using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using InMemoryAws.Http;
using Shouldly;

namespace InMemoryAws.Tests.DynamoDb;

/// <summary>DynamoDB answers a client that accepts gzip with a compressed body, and every other client as before.</summary>
public sealed class DynamoDbGzipTests
{
    [Test]
    [Arguments("gzip", true)]
    [Arguments("GZip", true)]
    [Arguments("br, gzip;q=0.5", true)]
    [Arguments("gzip;q=0", false)]
    [Arguments("gzip; q=0.000, br", false)]
    [Arguments("identity", false)]
    [Arguments("deflate, br", false)]
    [Arguments(null, false)]
    public async Task ABodyIsCompressedOnlyForARequestThatAcceptsGzip(string? acceptEncoding, bool compressed)
    {
        using var handler = new InMemoryAwsHttpMessageHandler(new InMemoryAwsCloud(), AwsServiceType.DynamoDb);
        using var http = new HttpClient(handler, disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://dynamodb.us-east-1.amazonaws.com/")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/x-amz-json-1.0"),
        };
        request.Headers.Add("X-Amz-Target", "DynamoDB_20120810.ListTables");
        if (acceptEncoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding).ShouldBeTrue();
        }

        using var response = await http.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentEncoding.ShouldBe(compressed ? ["gzip"] : []);
        var body = await response.Content.ReadAsByteArrayAsync();
        response.Headers.GetValues("x-amz-crc32").ShouldBe([Crc32.Compute(body).ToString(CultureInfo.InvariantCulture)]);
        using var plain = compressed ? new GZipStream(new MemoryStream(body), CompressionMode.Decompress) : (Stream)new MemoryStream(body);
        using var document = await JsonDocument.ParseAsync(plain);
        document.RootElement.GetProperty("TableNames").GetArrayLength().ShouldBe(0);
    }

    /// <summary>
    /// The AWS SDK neither asks for gzip nor decompresses an answer, and checks each body against its
    /// x-amz-crc32, so its answers have to stay as they are.
    /// </summary>
    [Test]
    public async Task TheAwsSdkIsAnsweredUncompressed()
    {
        using var recorder = new AcceptEncodingRecorder { InnerHandler = new InMemoryAwsHttpMessageHandler(new InMemoryAwsCloud(), AwsServiceType.DynamoDb) };
        using var client = new AmazonDynamoDBClient(
            new BasicAWSCredentials("test", "test"),
            new AmazonDynamoDBConfig { ServiceURL = "https://dynamodb.us-east-1.amazonaws.com", HttpClientFactory = new HandlerFactory(recorder) });

        (await client.ListTablesAsync(new ListTablesRequest())).HttpStatusCode.ShouldBe(HttpStatusCode.OK);
        await Should.ThrowAsync<ResourceNotFoundException>(() => client.DescribeTableAsync("missing"));

        recorder.Accepted.ShouldBe([null, null]);
        recorder.Answered.ShouldBe([0, 0]);
    }

    private sealed class AcceptEncodingRecorder : DelegatingHandler
    {
        public List<string?> Accepted { get; } = [];

        public List<int> Answered { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Accepted.Add(request.Headers.TryGetValues("Accept-Encoding", out var values) ? string.Join(",", values) : null);
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            Answered.Add(response.Content.Headers.ContentEncoding.Count);
            return response;
        }
    }

    private sealed class HandlerFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);
    }
}
