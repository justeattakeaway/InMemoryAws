// Translated from behavioral/sqs/check_clearing_kms_master_key_id_does_not_restore_sse_sqs.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.clearing-kms-master-key-id-does-not-restore-sse-sqs</summary>
[Category("AwsEvaluationSuite")]
public sealed class ClearingKmsMasterKeyIdDoesNotRestoreSseSqs
{
    private const string Check = "clearing-kms-master-key-id-does-not-restore-sse-sqs";

    /// <summary>
    /// Clearing an SSE-KMS queue's KMS key id drops both KMS attributes but leaves
    /// SqsManagedSseEnabled "false"; messages still round-trip, and setting it "true" restores SSE-SQS.
    /// </summary>
    [Test]
    [DisplayName("sqs.clearing-kms-master-key-id-does-not-restore-sse-sqs")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-kmsclear-");

        // kms.create_key: the library takes every key id to exist.
        var keyId = Guid.NewGuid().ToString();

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["KmsMasterKeyId"] = keyId },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var before = await SqsSseChecks.Sse(sqs, url);
        Ensure(before.GetValueOrDefault("KmsMasterKeyId") == keyId, $"queue did not pick up the KMS key: {Py.Repr(before)}");
        Ensure(before.GetValueOrDefault("SqsManagedSseEnabled") == "false", $"an SSE-KMS queue read {Py.Repr(before)}");
        Ensure(before.ContainsKey("KmsDataKeyReusePeriodSeconds"), $"SSE-KMS queue missing its reuse period: {Py.Repr(before)}");

        await sqs.SetQueueAttributesAsync(url, new() { ["KmsMasterKeyId"] = "" });
        var after = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(after, new() { ["SqsManagedSseEnabled"] = "false" }),
            $"clearing KmsMasterKeyId left {Py.Repr(after)}, expected only SqsManagedSseEnabled 'false' " +
            "with KmsMasterKeyId and KmsDataKeyReusePeriodSeconds both gone");

        var body = $"after-kms-clear-{name}";
        await sqs.SendMessageAsync(url, body);
        var msgs = await SqsSseChecks.Poll(sqs, url, maxMessages: 1);
        Ensure(msgs.Count > 0 && msgs[0].Body == body,
            $"a queue left in the cleared-KMS state must still round-trip a message; got {Py.Repr(msgs.Select(m => m.Body).ToList())}");
        await sqs.DeleteMessageAsync(url, msgs[0].ReceiptHandle);

        await sqs.SetQueueAttributesAsync(url, new() { ["SqsManagedSseEnabled"] = "true" });
        var restored = await SqsSseChecks.Sse(sqs, url);
        Ensure(SqsSseChecks.Same(restored, new() { ["SqsManagedSseEnabled"] = "true" }),
            $"explicitly setting SqsManagedSseEnabled 'true' from the cleared state left {Py.Repr(restored)}");
    }
}
