// Translated from behavioral/sqs/check_message_attribute_with_both_value_fields_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-attribute-with-both-value-fields-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageAttributeWithBothValueFieldsRejected
{
    private const string Check = "message-attribute-with-both-value-fields-rejected";
    private const string Name = "payload";

    /// <summary>
    /// A String, Number or Binary attribute that sets both StringValue and BinaryValue is refused as
    /// not single-valued; in a batch only that entry fails. Each type with its one field is accepted
    /// and read back with the DataType and value sent.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.message-attribute-with-both-value-fields-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-twofield-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = "60" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), $"queue URL has an unexpected form: '{url}'");

        var runId = Guid.NewGuid().ToString("N")[..8];
        (string? Code, string Message) wantErr = ("InvalidParameterValue", $"Message (user) attribute '{Name}' must have a single value.");
        var doubled = new Dictionary<string, SqsAttributeDict>
        {
            ["string"] = new("String", "alpha", [0x00, 0x01]),
            ["number"] = new("Number", "42", [0x2a]),
            ["binary"] = new("Binary", "alpha", [0x00, 0x01]),
        };
        foreach (var (label, attr) in doubled)
        {
            var got = await SqsFidelity.Refusal(() => Send($"doubled-{label}-{runId}", attr));
            Ensure(got == wantErr, $"SendMessage with a {label} attribute carrying both value fields answered {got}, expected {wantErr}");
        }

        // The legal neighbours: each logical type with only the field it uses.
        var single = new Dictionary<string, SqsAttributeDict>
        {
            [$"single-string-{runId}"] = new("String", "alpha"),
            [$"single-number-{runId}"] = new("Number", "42"),
            [$"single-binary-{runId}"] = new("Binary", BinaryValue: [0x00, 0x01]),
        };
        foreach (var (body, attr) in single)
        {
            await Send(body, attr);
        }

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "clean", MessageBody = $"batch-clean-{runId}", MessageAttributes = new() { [Name] = single[$"single-number-{runId}"].ToMessageAttribute() } },
                new() { Id = "doubled", MessageBody = $"batch-doubled-{runId}", MessageAttributes = new() { [Name] = doubled["number"].ToMessageAttribute() } },
            ],
        });
        var okIds = (batch.Successful ?? []).Select(e => e.Id).ToList();
        var failed = (batch.Failed ?? []).Select(e => (e.Id, e.SenderFault, (string?)e.Code, e.Message)).ToList();
        Ensure(okIds.SequenceEqual(["clean"]), $"batch Successful ids were {SqsFidelity.Repr(okIds)}, expected ['clean']");
        Ensure(failed.SequenceEqual([("doubled", true, wantErr.Code, wantErr.Message)]),
            $"batch Failed entries were {Py.Repr(failed)}, expected [('doubled', True, *{wantErr})]");

        HashSet<string> want = [.. single.Keys, $"batch-clean-{runId}"];
        var seen = await Collect(sqs, url, want, Budget(ctx, 20.0, 120.0, 60));
        Ensure(want.SetEquals(seen.Keys),
            $"the queue held {Sorted(seen.Keys)}; only the accepted messages {Sorted(want)} may be enqueued");
        foreach (var (body, attr) in single)
        {
            var back = MessageAttributeDataTypePrefixIsCaseSensitiveRejected.ScalarView(seen[body].GetValueOrDefault(Name));
            Ensure(Py.Equal(back, attr.View()), $"{body}: attribute read back as {Py.Repr(back)}, sent {Py.Repr(attr.View())}");
        }

        Task<SendMessageResponse> Send(string body, SqsAttributeDict attr) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageAttributes = new() { [Name] = attr.ToMessageAttribute() },
        });
    }

    /// <summary>
    /// Attributes by body, each message deleted once read, until every expected body arrived and the
    /// queue counts read 0.
    /// </summary>
    private static async Task<Dictionary<string, Dictionary<string, MessageAttributeValue>>> Collect(
        AmazonSQSClient sqs, string url, HashSet<string> expected, double budgetS)
    {
        var seen = new Dictionary<string, Dictionary<string, MessageAttributeValue>>();
        await DrainToZero(sqs, url, expected, seen.Keys, m => seen[m.Body] = m.MessageAttributes ?? [], budgetS, attributes: ["All"]);
        return seen;
    }
}
