// Translated from behavioral/sqs/check_trace_header_value_outside_the_xml_character_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.trace-header-value-outside-the-xml-character-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TraceHeaderValueOutsideTheXmlCharacterSetRejected
{
    private const string Check = "trace-header-value-outside-the-xml-character-set-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Permitted = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";
    private const string Trace = "Root=1-6a1b2c3d-0f1e2d3c4b5a69788796a5b4;Parent=a1b2c3d4e5f60718;Sampled=0";

    /// <summary>
    /// An AWSTraceHeader system attribute holding a code point outside the XML character set is
    /// refused with InvalidParameterValue naming the character and enqueues nothing; the same header
    /// without it is delivered back as the message's AWSTraceHeader.
    /// </summary>
    [Test]
    [DisplayName("sqs.trace-header-value-outside-the-xml-character-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-tracechar-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "trace-kept",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = Trace } },
        });
        var err = await SqsFidelity.Error(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "trace-refused",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = Trace + "\u0000" } },
        }));
        var want =
            "Message system attribute 'AWSTraceHeader' value contains invalid binary character " +
            $"'#x0'. You must use only the following supported characters: {Permitted}.";
        var got = (err.Code, err.Message);
        Ensure(got == ("InvalidParameterValue", want), $"expected ('InvalidParameterValue', '{want}'), got {got}");

        var delivered = await SqsFidelity.Drain(sqs, url, 1, systemAttributeNames: ["AWSTraceHeader"]);
        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["trace-kept"]), $"only the valid-header message belongs here; got {SqsFidelity.Repr(bodies)}");
        var header = delivered[0].Attributes?.GetValueOrDefault("AWSTraceHeader");
        Ensure(header == Trace, $"the delivered AWSTraceHeader was '{header}', sent '{Trace}'");
    }
}
