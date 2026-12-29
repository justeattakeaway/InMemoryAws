// Translated from behavioral/sqs/check_trace_header_with_a_list_or_second_value_field_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.trace-header-with-a-list-or-second-value-field-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TraceHeaderWithAListOrSecondValueFieldRejected
{
    private const string Check = "trace-header-with-a-list-or-second-value-field-rejected";
    private const string ListCode = "AWS.SimpleQueueService.UnsupportedOperation";
    private const string ListOnSend = "Message attribute list values in SendMessage operation are not supported.";
    private const string TwoFields = "Message system attribute 'AWSTraceHeader' must have a single value.";

    /// <summary>
    /// An AWSTraceHeader system attribute with StringListValues is refused as unsupported, and one
    /// with a BinaryValue beside its StringValue as not single-valued (only that batch entry fails);
    /// the header with its StringValue alone is accepted and read back as sent.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_MessageSystemAttributeValue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.trace-header-with-a-list-or-second-value-field-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-tracehdr-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = "60" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), $"queue URL has an unexpected form: '{url}'");

        var runId = Guid.NewGuid().ToString("N")[..8];
        // An X-Ray header of the documented form: a root with an epoch and 96-bit id, a parent, a flag.
        var header = $"Root=1-{FidelityTime.UtcNow.ToUnixTimeSeconds():x8}-{Guid.NewGuid().ToString("N")[..24]};" +
            $"Parent={Guid.NewGuid().ToString("N")[..16]};Sampled=1";
        var listed = new SqsAttributeDict("String", StringListValues: [header]);
        var doubled = new SqsAttributeDict("String", header, [0x01]);
        var single = new SqsAttributeDict("String", header);

        var got = await SqsFidelity.Refusal(() => Send($"listed-{runId}", listed));
        Ensure(got == (ListCode, ListOnSend), $"a list-valued AWSTraceHeader answered {got}, expected {(ListCode, ListOnSend)}");
        got = await SqsFidelity.Refusal(() => Send($"doubled-{runId}", doubled));
        Ensure(got == ("InvalidParameterValue", TwoFields),
            $"an AWSTraceHeader with two value fields answered {got}, expected {("InvalidParameterValue", TwoFields)}");

        // The legal neighbour, singly and beside the two-field entry in one batch.
        await Send($"single-{runId}", single);
        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "single", MessageBody = $"batch-single-{runId}", MessageSystemAttributes = new() { ["AWSTraceHeader"] = single.ToSystemAttribute() } },
                new() { Id = "doubled", MessageBody = $"batch-doubled-{runId}", MessageSystemAttributes = new() { ["AWSTraceHeader"] = doubled.ToSystemAttribute() } },
            ],
        });
        var okIds = (batch.Successful ?? []).Select(e => e.Id).ToList();
        var failed = (batch.Failed ?? []).Select(e => (e.Id, e.SenderFault, e.Code, e.Message)).ToList();
        Ensure(okIds.SequenceEqual(["single"]), $"batch Successful ids were {SqsFidelity.Repr(okIds)}, expected ['single']");
        Ensure(failed.SequenceEqual([("doubled", true, "InvalidParameterValue", TwoFields)]),
            $"batch Failed entries were {Py.Repr(failed)}, expected [('doubled', True, 'InvalidParameterValue', \"{TwoFields}\")]");

        string[] want = [$"batch-single-{runId}", $"single-{runId}"];
        var seen = new Dictionary<string, string?>();
        await DrainToZero(sqs, url, [.. want], seen.Keys, m => seen[m.Body] = m.Attributes?.GetValueOrDefault("AWSTraceHeader"),
            Budget(ctx, 20.0, 120.0, 60), system: ["AWSTraceHeader"]);
        Ensure(seen.Keys.ToHashSet().SetEquals(want),
            $"the queue held {Sorted(seen.Keys)}; only the accepted messages {Sorted(want)} may be enqueued");
        foreach (var body in want)
        {
            Ensure(seen[body] == header, $"{body}: AWSTraceHeader read back as '{seen[body]}', sent '{header}'");
        }

        Task<SendMessageResponse> Send(string body, SqsAttributeDict trace) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageSystemAttributes = new() { ["AWSTraceHeader"] = trace.ToSystemAttribute() },
        });
    }
}
