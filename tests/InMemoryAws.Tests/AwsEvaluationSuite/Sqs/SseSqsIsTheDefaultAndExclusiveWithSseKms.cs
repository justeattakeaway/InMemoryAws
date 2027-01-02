// Translated from behavioral/sqs/check_sse_sqs_is_the_default_and_exclusive_with_sse_kms.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.sse-sqs-is-the-default-and-exclusive-with-sse-kms</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseSqsIsTheDefaultAndExclusiveWithSseKms
{
    private const string Check = "sse-sqs-is-the-default-and-exclusive-with-sse-kms";
    private const string BothSse = "You can use one type of server-side encryption (SSE) at one time. You can either enable KMS SSE or SQS SSE.";

    /// <summary>
    /// A new queue defaults to SSE-SQS; requesting SSE-SQS and SSE-KMS together is refused by
    /// CreateQueue and SetQueueAttributes with state unchanged; switching to SSE-KMS and back updates
    /// the related attributes, and a body round-trips byte-exact in each mode.
    /// </summary>
    [Test]
    [DisplayName("sqs.sse-sqs-is-the-default-and-exclusive-with-sse-kms")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;

        // kms.create_key: the library takes every key id to exist.
        var keyId = Guid.NewGuid().ToString();

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-ssedefault-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var sseSqs = new Dictionary<string, string> { ["SqsManagedSseEnabled"] = "true" };
        var got = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(got, sseSqs), $"a new queue's encryption was {Py.Repr(got)}");
        await RoundTrip(sqs, url, "default-sse-sqs");

        var both = new Dictionary<string, string> { ["SqsManagedSseEnabled"] = "true", ["KmsMasterKeyId"] = keyId };
        var refused = FidelityContext.UniqueName("sim2real-behav-bothsse-");
        var (code, message) = await Error(() => sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = refused, Attributes = both }));
        Ensure(code == "InvalidAttributeName", $"CreateQueue with both SSE modes gave {code}: {message}");
        Ensure(message == BothSse, $"got {Py.Repr(message)}");
        (code, message) = await Error(() => sqs.GetQueueUrlAsync(refused));
        Ensure(code == "AWS.SimpleQueueService.NonExistentQueue", $"the refused CreateQueue left a queue: {code}: {message}");

        (code, message) = await Error(() => sqs.SetQueueAttributesAsync(url, both));
        Ensure(code == "InvalidAttributeName", $"SetQueueAttributes with both SSE modes gave {code}: {message}");
        Ensure(message == BothSse, $"got {Py.Repr(message)}");
        got = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(got, sseSqs), $"a refused update changed encryption to {Py.Repr(got)}");

        await sqs.SetQueueAttributesAsync(url, new() { ["KmsMasterKeyId"] = keyId });
        got = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(got, new() { ["SqsManagedSseEnabled"] = "false", ["KmsMasterKeyId"] = keyId, ["KmsDataKeyReusePeriodSeconds"] = "300" }),
            $"after setting KmsMasterKeyId the encryption read {Py.Repr(got)}");
        await RoundTrip(sqs, url, "sse-kms-customer-key");

        await sqs.SetQueueAttributesAsync(url, new() { ["SqsManagedSseEnabled"] = "true" });
        got = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(got, sseSqs), $"switching back to SSE-SQS left {Py.Repr(got)}");
        await RoundTrip(sqs, url, "back-to-sse-sqs");
    }

    private static async Task RoundTrip(AmazonSQSClient sqs, string url, string label)
    {
        var body = $"{label}-é中\U0001f600";
        await sqs.SendMessageAsync(url, body);
        var msgs = await SqsSseChecks.Poll(sqs, url, maxMessages: 10);
        var bodies = msgs.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual([body]), $"{label}: received {Py.Repr(bodies)}, expected [{Py.Repr(body)}]");
        await sqs.DeleteMessageAsync(url, msgs[0].ReceiptHandle);
    }

    /// <summary>The (code, message) fn raises. An unexpected success raises too, naming what came back.</summary>
    private static async Task<(string? Code, string? Message)> Error<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        return error is not null
            ? (error.Code, error.Message)
            : throw Fail($"expected the call to be refused, but it succeeded: {result}");
    }
}
