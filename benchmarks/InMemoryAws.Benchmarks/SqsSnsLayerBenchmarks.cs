using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using BenchmarkDotNet.Attributes;
using InMemoryAws.Http;

namespace InMemoryAws.Benchmarks;

/// <summary>
/// Splits the cost of SQS and SNS operations across layers so AWS SDK overhead and InMemoryAws
/// overhead can be measured independently:
/// <list type="bullet">
/// <item><c>Full</c>: real AWS SDK client (unsigned, as <c>CreateSqsClient()</c> builds it) over <see cref="InMemoryAwsHttpMessageHandler"/>.</item>
/// <item><c>Full_Signed</c>: real AWS SDK client with <see cref="BasicAWSCredentials"/> (SigV4 signing enabled) over <see cref="InMemoryAwsHttpMessageHandler"/>.</item>
/// <item><c>SdkOnly</c> / <c>SdkOnly_Signed</c>: real AWS SDK client over a zero-work stub handler returning pre-encoded valid AWS responses.</item>
/// <item><c>InMemoryAwsOnly</c>: raw <see cref="HttpClient"/> sending pre-encoded wire requests directly to <see cref="InMemoryAwsHttpMessageHandler"/>, bypassing the AWS SDK.</item>
/// </list>
/// </summary>
[MemoryDiagnoser]
public class SqsSnsLayerBenchmarks
{
    private const string Region = "us-east-1";
    private const string SampleMessage = "hello from the layer benchmark";

    private AmazonSQSClient _sqsFull = null!;
    private AmazonSQSClient _sqsFullSigned = null!;
    private AmazonSQSClient _sqsSdkOnly = null!;
    private AmazonSQSClient _sqsSdkOnlySigned = null!;
    private HttpClient _sqsRaw = null!;

    private AmazonSimpleNotificationServiceClient _snsFull = null!;
    private AmazonSimpleNotificationServiceClient _snsFullSigned = null!;
    private AmazonSimpleNotificationServiceClient _snsSdkOnly = null!;
    private AmazonSimpleNotificationServiceClient _snsSdkOnlySigned = null!;
    private HttpClient _snsRaw = null!;

    private string _queueUrl = null!;
    private string _topicArn = null!;
    private byte[] _rawSqsSendBody = null!;
    private byte[] _rawSqsReceiveBody = null!;
    private byte[] _rawSnsPublishBody = null!;

    private static readonly MediaTypeHeaderValue SqsJsonMediaType = new("application/x-amz-json-1.0");
    private static readonly MediaTypeHeaderValue FormMediaType = new("application/x-www-form-urlencoded");

    [GlobalSetup]
    public async Task SetupAsync()
    {
        var cloud = new InMemoryAwsCloud();
        _sqsFull = cloud.CreateSqsClient();
        _snsFull = cloud.CreateSnsClient();

        _queueUrl = (await _sqsFull.CreateQueueAsync("layer-bench")).QueueUrl;
        _topicArn = (await _snsFull.CreateTopicAsync("layer-bench")).TopicArn;

        var signedFactory = cloud.CreateAwsSdkHttpClientFactory();
        var signedCreds = new BasicAWSCredentials("AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");
        _sqsFullSigned = new AmazonSQSClient(signedCreds, Configure(new AmazonSQSConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sqs), signedFactory));
        _snsFullSigned = new AmazonSimpleNotificationServiceClient(signedCreds, Configure(new AmazonSimpleNotificationServiceConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sns), signedFactory));

        var sqsStubFactory = new StubHttpClientFactory(new CannedSqsHandler());
        var snsStubFactory = new StubHttpClientFactory(new CannedSnsHandler());
        var anonCreds = new AnonymousAWSCredentials();

        _sqsSdkOnly = new AmazonSQSClient(anonCreds, Configure(new AmazonSQSConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sqs), sqsStubFactory));
        _sqsSdkOnlySigned = new AmazonSQSClient(signedCreds, Configure(new AmazonSQSConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sqs), sqsStubFactory));
        _snsSdkOnly = new AmazonSimpleNotificationServiceClient(anonCreds, Configure(new AmazonSimpleNotificationServiceConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sns), snsStubFactory));
        _snsSdkOnlySigned = new AmazonSimpleNotificationServiceClient(signedCreds, Configure(new AmazonSimpleNotificationServiceConfig(), AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sns), snsStubFactory));

        _sqsRaw = new HttpClient(new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.Sqs), disposeHandler: true)
        {
            BaseAddress = AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sqs),
        };
        _snsRaw = new HttpClient(new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.Sns), disposeHandler: true)
        {
            BaseAddress = AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sns),
        };

        _rawSqsSendBody = Encoding.UTF8.GetBytes($$"""{"QueueUrl":"{{_queueUrl}}","MessageBody":"{{SampleMessage}}"}""");
        _rawSqsReceiveBody = Encoding.UTF8.GetBytes($$"""{"QueueUrl":"{{_queueUrl}}","MaxNumberOfMessages":1,"MessageAttributeNames":["All"]}""");
        _rawSnsPublishBody = Encoding.UTF8.GetBytes(
            $"Action=Publish&Version=2010-03-31&TopicArn={Uri.EscapeDataString(_topicArn)}&Message={Uri.EscapeDataString(SampleMessage)}&MessageAttributes.entry.1.Name=kind&MessageAttributes.entry.1.Value.DataType=String&MessageAttributes.entry.1.Value.StringValue=bench");

        // Smoke-check every benchmark once before timing.
        await SqsRoundTrip_Full();
        await SqsRoundTrip_Full_Signed();
        await SqsRoundTrip_SdkOnly();
        await SqsRoundTrip_SdkOnly_Signed();
        await SqsRoundTrip_InMemoryAwsOnly();
        await SnsPublish_Full();
        await SnsPublish_Full_Signed();
        await SnsPublish_SdkOnly();
        await SnsPublish_SdkOnly_Signed();
        await SnsPublish_InMemoryAwsOnly();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _sqsFull.Dispose();
        _sqsFullSigned.Dispose();
        _sqsSdkOnly.Dispose();
        _sqsSdkOnlySigned.Dispose();
        _sqsRaw.Dispose();
        _snsFull.Dispose();
        _snsFullSigned.Dispose();
        _snsSdkOnly.Dispose();
        _snsSdkOnlySigned.Dispose();
        _snsRaw.Dispose();
    }

    [Benchmark]
    public Task SqsRoundTrip_Full() => RunSqsRoundTripAsync(_sqsFull);

    [Benchmark]
    public Task SqsRoundTrip_Full_Signed() => RunSqsRoundTripAsync(_sqsFullSigned);

    [Benchmark]
    public Task SqsRoundTrip_SdkOnly() => RunSqsRoundTripAsync(_sqsSdkOnly);

    [Benchmark]
    public Task SqsRoundTrip_SdkOnly_Signed() => RunSqsRoundTripAsync(_sqsSdkOnlySigned);

    [Benchmark]
    public async Task SqsRoundTrip_InMemoryAwsOnly()
    {
        using (var sendReq = CreateSqsJsonRequest("AmazonSQS.SendMessage", _rawSqsSendBody))
        using (var sendResp = await _sqsRaw.SendAsync(sendReq))
        {
            sendResp.EnsureSuccessStatusCode();
        }

        string receiptHandle;
        using (var recvReq = CreateSqsJsonRequest("AmazonSQS.ReceiveMessage", _rawSqsReceiveBody))
        using (var recvResp = await _sqsRaw.SendAsync(recvReq))
        {
            recvResp.EnsureSuccessStatusCode();
            var bytes = await recvResp.Content.ReadAsByteArrayAsync();
            using var doc = JsonDocument.Parse(bytes);
            receiptHandle = doc.RootElement.GetProperty("Messages")[0].GetProperty("ReceiptHandle").GetString()!;
        }

        var deleteBody = Encoding.UTF8.GetBytes($$"""{"QueueUrl":"{{_queueUrl}}","ReceiptHandle":"{{receiptHandle}}"}""");
        using (var delReq = CreateSqsJsonRequest("AmazonSQS.DeleteMessage", deleteBody))
        using (var delResp = await _sqsRaw.SendAsync(delReq))
        {
            delResp.EnsureSuccessStatusCode();
        }
    }

    [Benchmark]
    public Task SnsPublish_Full() => RunSnsPublishAsync(_snsFull);

    [Benchmark]
    public Task SnsPublish_Full_Signed() => RunSnsPublishAsync(_snsFullSigned);

    [Benchmark]
    public Task SnsPublish_SdkOnly() => RunSnsPublishAsync(_snsSdkOnly);

    [Benchmark]
    public Task SnsPublish_SdkOnly_Signed() => RunSnsPublishAsync(_snsSdkOnlySigned);

    [Benchmark]
    public async Task SnsPublish_InMemoryAwsOnly()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri("/", UriKind.Relative))
        {
            Content = new ByteArrayContent(_rawSnsPublishBody),
        };
        req.Content.Headers.ContentType = FormMediaType;
        using var resp = await _snsRaw.SendAsync(req);
        resp.EnsureSuccessStatusCode();
    }

    private async Task RunSqsRoundTripAsync(AmazonSQSClient client)
    {
        await client.SendMessageAsync(_queueUrl, SampleMessage);
        var received = await client.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _queueUrl,
            MaxNumberOfMessages = 1,
            MessageAttributeNames = ["All"],
        });
        await client.DeleteMessageAsync(_queueUrl, received.Messages![0].ReceiptHandle);
    }

    private Task<PublishResponse> RunSnsPublishAsync(AmazonSimpleNotificationServiceClient client) => client.PublishAsync(new PublishRequest
    {
        TopicArn = _topicArn,
        Message = SampleMessage,
        MessageAttributes = new Dictionary<string, Amazon.SimpleNotificationService.Model.MessageAttributeValue>
        {
            ["kind"] = new() { DataType = "String", StringValue = "bench" },
        },
    });

    private static HttpRequestMessage CreateSqsJsonRequest(string target, byte[] body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, new Uri("/", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        req.Headers.TryAddWithoutValidation("x-amz-target", target);
        req.Content.Headers.ContentType = SqsJsonMediaType;
        return req;
    }

    private static T Configure<T>(T config, Uri serviceUrl, HttpClientFactory factory)
        where T : ClientConfig
    {
        config.ServiceURL = serviceUrl.AbsoluteUri;
        config.AuthenticationRegion = Region;
        config.MaxErrorRetry = 0;
        config.IgnoreConfiguredEndpointUrls = true;
        config.HttpClientFactory = factory;
        return config;
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

        public override string GetConfigUniqueString(IClientConfig clientConfig) => "Stub";

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => false;

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
    }

    private sealed class CannedSqsHandler : HttpMessageHandler
    {
#pragma warning disable CA5351, CA1308
        private static readonly string SampleMd5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(SampleMessage))).ToLowerInvariant();
#pragma warning restore CA5351, CA1308
        private static readonly byte[] SendBody = Encoding.UTF8.GetBytes($$"""{"MD5OfMessageBody":"{{SampleMd5}}","MessageId":"00000000-0000-0000-0000-000000000001"}""");
        private static readonly byte[] ReceiveBody = Encoding.UTF8.GetBytes($$"""{"Messages":[{"MessageId":"00000000-0000-0000-0000-000000000001","ReceiptHandle":"stub-receipt-handle","MD5OfBody":"{{SampleMd5}}","Body":"{{SampleMessage}}"}]}""");
        private static readonly byte[] DeleteBody = Encoding.UTF8.GetBytes("{}");
        private static readonly MediaTypeHeaderValue ContentType = new("application/x-amz-json-1.0");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] payload = DeleteBody;
            if (request.Headers.TryGetValues("x-amz-target", out var targets))
            {
                var target = targets.FirstOrDefault();
                if (string.Equals(target, "AmazonSQS.SendMessage", StringComparison.Ordinal))
                {
                    payload = SendBody;
                }
                else if (string.Equals(target, "AmazonSQS.ReceiveMessage", StringComparison.Ordinal))
                {
                    payload = ReceiveBody;
                }
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            response.Content.Headers.ContentType = ContentType;
            response.Headers.TryAddWithoutValidation("x-amzn-RequestId", "00000000-0000-0000-0000-000000000000");
            return Task.FromResult(response);
        }
    }

    private sealed class CannedSnsHandler : HttpMessageHandler
    {
        private static readonly byte[] PublishBody = Encoding.UTF8.GetBytes(
            """<?xml version="1.0" encoding="utf-8"?><PublishResponse xmlns="http://sns.amazonaws.com/doc/2010-03-31/"><PublishResult><MessageId>00000000-0000-0000-0000-000000000001</MessageId></PublishResult><ResponseMetadata><RequestId>00000000-0000-0000-0000-000000000000</RequestId></ResponseMetadata></PublishResponse>""");

        private static readonly MediaTypeHeaderValue ContentType = new("text/xml") { CharSet = "utf-8" };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PublishBody) };
            response.Content.Headers.ContentType = ContentType;
            response.Headers.TryAddWithoutValidation("x-amzn-RequestId", "00000000-0000-0000-0000-000000000000");
            return Task.FromResult(response);
        }
    }
}
