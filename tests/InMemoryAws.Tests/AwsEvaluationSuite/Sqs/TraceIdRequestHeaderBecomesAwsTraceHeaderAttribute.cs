// Translated from behavioral/sqs/check_trace_id_request_header_becomes_aws_trace_header_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.trace-id-request-header-becomes-aws-trace-header-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class TraceIdRequestHeaderBecomesAwsTraceHeaderAttribute
{
    private const string Header = "Root=1-5759e988-bd862e3fe1be46a994272793;Parent=53995c3f42cd8ad8;Sampled=1";
    private const string Attribute = "Root=1-6a1b2c3d-0123456789abcdef01234567;Parent=0f1e2d3c4b5a6978;Sampled=0";

    /// <summary>
    /// An X-Amzn-Trace-Id request header on SendMessage and SendMessageBatch is stored as every
    /// message's AWSTraceHeader; an explicit AWSTraceHeader system attribute overrides the header,
    /// and a send with neither carries none.
    ///
    /// Reference: https://docs.aws.amazon.com/xray/latest/devguide/xray-services-sqs.html
    /// </summary>
    [Test]
    [DisplayName("sqs.trace-id-request-header-becomes-aws-trace-header-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var header = HeaderSwitch(sqs);
        var name = FidelityContext.UniqueName("sim2real-behav-trace-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = "sqs-trace-header" } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        Ensure(url.EndsWith($"/{name}", StringComparison.Ordinal), $"CreateQueue returned QueueUrl '{url}' for queue '{name}'");

        header.On = true;
        var single = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "header-only" });
        Ensure(single.MD5OfMessageSystemAttributes is null,
            $"a header-only send returned MD5OfMessageSystemAttributes '{single.MD5OfMessageSystemAttributes}'");
        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [new() { Id = "a", MessageBody = "batch-a" }, new() { Id = "b", MessageBody = "batch-b" }],
        });
        var failed = batch.Failed ?? [];
        Ensure(failed.Count == 0, $"SendMessageBatch failed entries {SqsFidelity.Repr(failed.Select(f => $"{f.Id}: {f.Code} {f.Message}"))}");
        var okIds = (batch.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(["a", "b"]), $"SendMessageBatch succeeded for {SqsFidelity.Repr(okIds)}");
        var both = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "header-and-attribute",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = Attribute } },
        });
        Ensure(both.MD5OfMessageSystemAttributes is not null,
            $"a send with an AWSTraceHeader attribute returned no MD5OfMessageSystemAttributes: {both.MessageId}");
        header.On = false;
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "untraced" });

        var seen = await Drain(ctx, sqs, url, ["header-only", "batch-a", "batch-b", "header-and-attribute", "untraced"]);
        foreach (var body in new[] { "header-only", "batch-a", "batch-b" })
        {
            var got = seen[body].GetValueOrDefault("AWSTraceHeader");
            Ensure(got == Header, $"'{body}' arrived with AWSTraceHeader '{got}', expected the request header");
        }

        var overridden = seen["header-and-attribute"].GetValueOrDefault("AWSTraceHeader");
        Ensure(overridden == Attribute, $"with header and attribute both set, AWSTraceHeader was '{overridden}'");
        Ensure(!seen["untraced"].ContainsKey("AWSTraceHeader"),
            $"a send with no trace header arrived with AWSTraceHeader '{seen["untraced"].GetValueOrDefault("AWSTraceHeader")}'");
    }

    private sealed class Switch
    {
        public bool On { get; set; }
    }

    /// <summary>Add the X-Amzn-Trace-Id request header to SendMessage(Batch) calls while <c>On</c> is set.</summary>
    private static Switch HeaderSwitch(AmazonSQSClient client)
    {
        var state = new Switch();
        client.BeforeRequestEvent += (_, e) =>
        {
            if (state.On && e is WebServiceRequestEventArgs request && request.Request is SendMessageRequest or SendMessageBatchRequest)
            {
                request.Headers["X-Amzn-Trace-Id"] = Header;
            }
        };
        return state;
    }

    /// <summary>Receive (with every system attribute) and delete until each body in <paramref name="bodies"/> arrived.</summary>
    private static async Task<Dictionary<string, Dictionary<string, string>>> Drain(FidelityContext ctx, AmazonSQSClient sqs, string url, string[] bodies)
    {
        Dictionary<string, Dictionary<string, string>> seen = [];
        var deadline = FidelityTime.StartNew();
        var budget = Math.Max(20.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        while (!bodies.All(seen.ContainsKey))
        {
            Ensure(deadline.Elapsed.TotalSeconds < budget,
                $"received {SqsFidelity.Repr(seen.Keys.Order(StringComparer.Ordinal))}, still missing {SqsFidelity.Repr(bodies.Where(b => !seen.ContainsKey(b)).Order(StringComparer.Ordinal))}");
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var m in msgs)
            {
                seen[m.Body] = m.Attributes ?? [];
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return seen;
    }
}
