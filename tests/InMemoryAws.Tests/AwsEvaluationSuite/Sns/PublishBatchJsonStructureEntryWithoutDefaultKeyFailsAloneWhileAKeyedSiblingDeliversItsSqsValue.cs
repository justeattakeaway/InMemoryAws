// Translated from behavioral/sns/check_publish_batch_json_structure_entry_without_default_key_fails_alone_while_a_keyed_sibling_delivers_its_sqs_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-batch-json-structure-entry-without-default-key-fails-alone-while-a-keyed-sibling-delivers-its-sqs-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchJsonStructureEntryWithoutDefaultKeyFailsAloneWhileAKeyedSiblingDeliversItsSqsValue
{
    private const string Label = "sns-batch-structure-entry";

    /// <summary>
    /// A json-structured PublishBatch entry lacking the "default" key is listed in Failed with
    /// InvalidParameter; a sibling with "default" and "sqs" keys is accepted and the queue gets "sqs".
    /// </summary>
    [Test]
    [DisplayName("sns.publish-batch-json-structure-entry-without-default-key-fails-alone-while-a-keyed-sibling-delivers-its-sqs-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-structt-", Label);
        // The queue's policy statement carries Sid "TopicOnly" upstream; it changes nothing delivery reads.
        var qUrl = await SubscribedQueue(ctx, topicArn, "sim2real-structq-", Label);

        var marker = FidelityContext.UniqueName("sim2real-struct-");
        var queueText = $"{marker} for queues";
        var keyed = new JsonObject { ["default"] = $"{marker} fallback", ["sqs"] = queueText }.ToJsonString();
        var unkeyed = new JsonObject { ["sqs"] = $"{marker} orphan" }.ToJsonString();

        var output = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topicArn,
            PublishBatchRequestEntries =
            [
                new() { Id = "keyed", Message = keyed, MessageStructure = "json" },
                new() { Id = "no-default", Message = unkeyed, MessageStructure = "json" },
            ],
        });
        var expectedRow = Row("no-default", "InvalidParameter", "Invalid parameter: Message Structure - No default entry in JSON message body");
        Ensure(Py.Equal(Rows(output.Failed), new[] { expectedRow }),
            $"expected Failed to hold exactly {Py.Repr(expectedRow)}, got {Py.Repr(Rows(output.Failed))}");
        Ensure((output.Successful ?? []).Select(row => row.Id).SequenceEqual(["keyed"]),
            $"expected only the entry with a default key in Successful, got {Py.Repr(Rows(output.Successful))}");
        var keyedId = output.Successful![0].MessageId;
        Ensure(LowercaseUuid.IsMatch(keyedId),
            $"the keyed entry was accepted with a MessageId of length {keyedId.Length} that is not " +
            "a lowercase UUID");

        // Delivery of the keyed entry proves the wiring; its latency bounds the absence hold below.
        var notes = new List<JsonObject>();
        var began = FidelityTime.StartNew();
        while (!notes.Any(n => Get(n, "MessageId") == keyedId))
        {
            Ensure(began.Elapsed < TimeSpan.FromSeconds(120), $"no notification for the keyed entry within 120 s; got {Py.Repr(notes.Select(n => n.ToJsonString()).ToList())}");
            notes.AddRange(await Envelopes(ctx, qUrl));
        }

        var took = began.Elapsed.TotalSeconds;
        var texts = notes.Where(n => Get(n, "MessageId") == keyedId).Select(n => Get(n, "Message")).ToHashSet();
        Ensure(texts.SetEquals([queueText]), $"the queue should receive the 'sqs' value {Py.Repr(queueText)}, got {Py.Repr(texts.ToList())}");

        var holdUntil = FidelityTime.StartNew();
        while (holdUntil.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * took)))
        {
            notes.AddRange(await Envelopes(ctx, qUrl));
        }

        var stray = notes.Where(n => Get(n, "MessageId") != keyedId).Select(n => Get(n, "Message")).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(stray.Count == 0, $"notifications other than the keyed entry arrived: {Py.Repr(stray)}");
        // All receipts were deleted; an unkeyed entry delivered after the hold would remain counted.
        var vals = await Backlog(ctx, qUrl);
        Ensure(vals == ("0", "0"), $"queue counts [visible, in flight] read {Py.Repr(new[] { vals.Visible, vals.NotVisible })}, expected zeros");
    }
}
