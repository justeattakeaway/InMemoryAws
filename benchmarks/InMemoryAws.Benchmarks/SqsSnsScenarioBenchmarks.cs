using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using BenchmarkDotNet.Attributes;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;
using SqsMessageAttributeValue = Amazon.SQS.Model.MessageAttributeValue;

namespace InMemoryAws.Benchmarks;

/// <summary>
/// End-to-end SQS and SNS workload scenarios through the library's in-memory handler and real AWS SDK
/// clients: standard queues, batching, FIFO queues, SNS publishing, and SNS-to-SQS fan-out (signed
/// envelope, raw delivery, filter policies, and batch fan-out).
/// </summary>
[MemoryDiagnoser]
public class SqsSnsScenarioBenchmarks
{
    private const string SamplePayload = """{"orderId":"ord-12345","customerId":"cust-67890","total":49.95,"currency":"GBP","items":[{"sku":"ITEM-1","qty":2}]}""";

    private AmazonSQSClient _sqs = null!;
    private AmazonSimpleNotificationServiceClient _sns = null!;

    private string _standardQueueUrl = null!;
    private string _batchQueueUrl = null!;
    private string _fifoQueueUrl = null!;
    private string _emptyTopicArn = null!;
    private string _envelopeTopicArn = null!;
    private string _envelopeQueueUrl = null!;
    private string _rawTopicArn = null!;
    private string _rawQueueUrl = null!;
    private string _filteredTopicArn = null!;
    private string _filteredMatchQueueUrl = null!;
    private string _batchFanOutTopicArn = null!;
    private string _batchFanOutQueueUrl = null!;

    private long _fifoCounter;

    [GlobalSetup]
    public async Task SetupAsync()
    {
        var cloud = new InMemoryAwsCloud();
        _sqs = cloud.CreateSqsClient();
        _sns = cloud.CreateSnsClient();

        _standardQueueUrl = (await _sqs.CreateQueueAsync("scenario-standard")).QueueUrl;
        _batchQueueUrl = (await _sqs.CreateQueueAsync("scenario-batch")).QueueUrl;
        _fifoQueueUrl = (await _sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = "scenario-fifo.fifo",
            Attributes = new Dictionary<string, string>
            {
                [QueueAttributeName.FifoQueue] = "true",
            },
        })).QueueUrl;

        _emptyTopicArn = (await _sns.CreateTopicAsync("scenario-empty")).TopicArn;

        // Envelope (default, RSA-signed) SNS -> SQS fan-out
        _envelopeTopicArn = (await _sns.CreateTopicAsync("scenario-envelope")).TopicArn;
        (_envelopeQueueUrl, var envelopeQueueArn) = await CreateQueueWithArnAsync("scenario-envelope-q");
        await _sns.SubscribeAsync(_envelopeTopicArn, "sqs", envelopeQueueArn);

        // Raw delivery SNS -> SQS fan-out
        _rawTopicArn = (await _sns.CreateTopicAsync("scenario-raw")).TopicArn;
        (_rawQueueUrl, var rawQueueArn) = await CreateQueueWithArnAsync("scenario-raw-q");
        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = _rawTopicArn,
            Protocol = "sqs",
            Endpoint = rawQueueArn,
            Attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" },
        });

        // Filtered fan-out: 3 subscribers with filter policies (1 matching, 2 non-matching)
        _filteredTopicArn = (await _sns.CreateTopicAsync("scenario-filtered")).TopicArn;
        (_filteredMatchQueueUrl, var matchQueueArn) = await CreateQueueWithArnAsync("scenario-filter-match");
        (_, var skipQueue1Arn) = await CreateQueueWithArnAsync("scenario-filter-skip-1");
        (_, var skipQueue2Arn) = await CreateQueueWithArnAsync("scenario-filter-skip-2");
        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = _filteredTopicArn,
            Protocol = "sqs",
            Endpoint = matchQueueArn,
            Attributes = new Dictionary<string, string>
            {
                ["RawMessageDelivery"] = "true",
                ["FilterPolicy"] = """{"eventType":["order.created"],"region":["eu-west-1","us-east-1"]}""",
            },
        });
        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = _filteredTopicArn,
            Protocol = "sqs",
            Endpoint = skipQueue1Arn,
            Attributes = new Dictionary<string, string>
            {
                ["RawMessageDelivery"] = "true",
                ["FilterPolicy"] = """{"eventType":["order.cancelled"]}""",
            },
        });
        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = _filteredTopicArn,
            Protocol = "sqs",
            Endpoint = skipQueue2Arn,
            Attributes = new Dictionary<string, string>
            {
                ["RawMessageDelivery"] = "true",
                ["FilterPolicy"] = """{"eventType":["payment.failed"],"priority":["high"]}""",
            },
        });

        // Batch SNS -> SQS (raw) fan-out
        _batchFanOutTopicArn = (await _sns.CreateTopicAsync("scenario-batch-fanout")).TopicArn;
        (_batchFanOutQueueUrl, var batchFanOutQueueArn) = await CreateQueueWithArnAsync("scenario-batch-fanout-q");
        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = _batchFanOutTopicArn,
            Protocol = "sqs",
            Endpoint = batchFanOutQueueArn,
            Attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" },
        });

        // Verify every scenario works during setup rather than measuring failures.
        await SqsStandard_SendReceiveDelete();
        await SqsStandard_Batch10_SendReceiveDelete();
        await SqsFifo_SendReceiveDelete();
        await Sns_Publish_NoSubscribers();
        await Sns_FanOutToSqs_Envelope();
        await Sns_FanOutToSqs_Raw();
        await Sns_FanOutToSqs_Filtered();
        await Sns_PublishBatch10_FanOutToSqs_Raw();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _sqs.Dispose();
        _sns.Dispose();
    }

    [Benchmark]
    public async Task SqsStandard_SendReceiveDelete()
    {
        await _sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = _standardQueueUrl,
            MessageBody = SamplePayload,
            MessageAttributes = new Dictionary<string, SqsMessageAttributeValue>
            {
                ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
                ["region"] = new() { DataType = "String", StringValue = "us-east-1" },
            },
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _standardQueueUrl,
            MaxNumberOfMessages = 1,
            MessageAttributeNames = ["All"],
            MessageSystemAttributeNames = ["All"],
        });

        await _sqs.DeleteMessageAsync(_standardQueueUrl, received.Messages![0].ReceiptHandle);
    }

    [Benchmark]
    public async Task SqsStandard_Batch10_SendReceiveDelete()
    {
        var sendEntries = new List<SendMessageBatchRequestEntry>(10);
        for (var i = 0; i < 10; i++)
        {
            sendEntries.Add(new SendMessageBatchRequestEntry
            {
                Id = i.ToString(CultureInfo.InvariantCulture),
                MessageBody = SamplePayload,
                MessageAttributes = new Dictionary<string, SqsMessageAttributeValue>
                {
                    ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
                },
            });
        }

        await _sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = _batchQueueUrl,
            Entries = sendEntries,
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _batchQueueUrl,
            MaxNumberOfMessages = 10,
            MessageAttributeNames = ["All"],
        });

        var deleteEntries = new List<DeleteMessageBatchRequestEntry>(received.Messages!.Count);
        for (var i = 0; i < received.Messages.Count; i++)
        {
            deleteEntries.Add(new DeleteMessageBatchRequestEntry
            {
                Id = i.ToString(CultureInfo.InvariantCulture),
                ReceiptHandle = received.Messages[i].ReceiptHandle,
            });
        }

        await _sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = _batchQueueUrl,
            Entries = deleteEntries,
        });
    }

    [Benchmark]
    public async Task SqsFifo_SendReceiveDelete()
    {
        var seq = Interlocked.Increment(ref _fifoCounter);
        await _sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = _fifoQueueUrl,
            MessageBody = SamplePayload,
            MessageGroupId = "group-1",
            MessageDeduplicationId = seq.ToString(CultureInfo.InvariantCulture),
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _fifoQueueUrl,
            MaxNumberOfMessages = 1,
            MessageSystemAttributeNames = ["All"],
        });

        await _sqs.DeleteMessageAsync(_fifoQueueUrl, received.Messages![0].ReceiptHandle);
    }

    [Benchmark]
    public Task Sns_Publish_NoSubscribers() => _sns.PublishAsync(new PublishRequest
    {
        TopicArn = _emptyTopicArn,
        Message = SamplePayload,
        MessageAttributes = new Dictionary<string, SnsMessageAttributeValue>
        {
            ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
            ["region"] = new() { DataType = "String", StringValue = "us-east-1" },
        },
    });

    [Benchmark]
    public async Task Sns_FanOutToSqs_Envelope()
    {
        await _sns.PublishAsync(new PublishRequest
        {
            TopicArn = _envelopeTopicArn,
            Message = SamplePayload,
            MessageAttributes = new Dictionary<string, SnsMessageAttributeValue>
            {
                ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
            },
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _envelopeQueueUrl,
            MaxNumberOfMessages = 1,
        });

        await _sqs.DeleteMessageAsync(_envelopeQueueUrl, received.Messages![0].ReceiptHandle);
    }

    [Benchmark]
    public async Task Sns_FanOutToSqs_Raw()
    {
        await _sns.PublishAsync(new PublishRequest
        {
            TopicArn = _rawTopicArn,
            Message = SamplePayload,
            MessageAttributes = new Dictionary<string, SnsMessageAttributeValue>
            {
                ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
            },
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _rawQueueUrl,
            MaxNumberOfMessages = 1,
            MessageAttributeNames = ["All"],
        });

        await _sqs.DeleteMessageAsync(_rawQueueUrl, received.Messages![0].ReceiptHandle);
    }

    [Benchmark]
    public async Task Sns_FanOutToSqs_Filtered()
    {
        await _sns.PublishAsync(new PublishRequest
        {
            TopicArn = _filteredTopicArn,
            Message = SamplePayload,
            MessageAttributes = new Dictionary<string, SnsMessageAttributeValue>
            {
                ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
                ["region"] = new() { DataType = "String", StringValue = "us-east-1" },
            },
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _filteredMatchQueueUrl,
            MaxNumberOfMessages = 1,
            MessageAttributeNames = ["All"],
        });

        await _sqs.DeleteMessageAsync(_filteredMatchQueueUrl, received.Messages![0].ReceiptHandle);
    }

    [Benchmark]
    public async Task Sns_PublishBatch10_FanOutToSqs_Raw()
    {
        var entries = new List<PublishBatchRequestEntry>(10);
        for (var i = 0; i < 10; i++)
        {
            entries.Add(new PublishBatchRequestEntry
            {
                Id = i.ToString(CultureInfo.InvariantCulture),
                Message = SamplePayload,
                MessageAttributes = new Dictionary<string, SnsMessageAttributeValue>
                {
                    ["eventType"] = new() { DataType = "String", StringValue = "order.created" },
                },
            });
        }

        await _sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = _batchFanOutTopicArn,
            PublishBatchRequestEntries = entries,
        });

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = _batchFanOutQueueUrl,
            MaxNumberOfMessages = 10,
            MessageAttributeNames = ["All"],
        });

        var deleteEntries = new List<DeleteMessageBatchRequestEntry>(received.Messages!.Count);
        for (var i = 0; i < received.Messages.Count; i++)
        {
            deleteEntries.Add(new DeleteMessageBatchRequestEntry
            {
                Id = i.ToString(CultureInfo.InvariantCulture),
                ReceiptHandle = received.Messages[i].ReceiptHandle,
            });
        }

        await _sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = _batchFanOutQueueUrl,
            Entries = deleteEntries,
        });
    }

    private async Task<(string QueueUrl, string QueueArn)> CreateQueueWithArnAsync(string name)
    {
        var queueUrl = (await _sqs.CreateQueueAsync(name)).QueueUrl;
        var attrs = await _sqs.GetQueueAttributesAsync(queueUrl, [QueueAttributeName.QueueArn]);
        return (queueUrl, attrs.QueueARN);
    }
}
