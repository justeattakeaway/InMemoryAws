// Translated from behavioral/sns__sqs/check_json_message_structure_still_carries_message_attributes_to_a_raw_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.json-message-structure-still-carries-message-attributes-to-a-raw-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class JsonMessageStructureStillCarriesMessageAttributesToARawQueue
{
    private const string Check = "json-message-structure-still-carries-message-attributes-to-a-raw-queue";

    /// <summary>
    /// A JSON-structured publish reaches a raw-delivery queue as its sqs-protocol text and still
    /// carries the published message attributes, exactly as a String-structured publish does.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.json-message-structure-still-carries-message-attributes-to-a-raw-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-jsonstruct-", Check);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-jsonstruct-", Check, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var nonce = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5));
        Dictionary<string, SnsMessageAttributeValue> Attrs() => new() { ["origin"] = new() { DataType = "String", StringValue = $"origin-{nonce}" } };

        var plain = $"plain-{nonce}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = plain, MessageAttributes = Attrs() });
        var got = (await Take(ctx, url, plain, 90)).Where(m => m.Body == plain).ToList();
        Ensure(got.Count == 1, $"the String-structured publish arrived {got.Count} times");
        var carried = Repr(got[0].MessageAttributes);
        Ensure(carried == $"{{'origin': {{'DataType': 'String', 'StringValue': 'origin-{nonce}'}}}}",
            $"the String-structured publish carried attributes {carried}");

        var forSqs = $"for-sqs-{nonce}";
        var structured = new JsonObject { ["default"] = $"default-{nonce}", ["sqs"] = forSqs }.ToJsonString();
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = structured, MessageStructure = "json", MessageAttributes = Attrs() });
        var seen = await Take(ctx, url, forSqs, 90);
        var bodies = seen.Select(m => m.Body).ToList();
        Ensure(!bodies.Contains($"default-{nonce}") && !bodies.Contains(structured),
            $"the JSON-structured publish delivered its default value or its raw JSON; got {Py.Repr(bodies)}");
        var kept = Repr(seen.First(m => m.Body == forSqs).MessageAttributes);
        Ensure(kept == carried, $"the JSON-structured publish carried attributes {kept}, expected {carried}");
    }

    /// <summary>The message attributes as boto3 hands them back (its <c>{}</c> when there are none).</summary>
    private static string Repr(Dictionary<string, Amazon.SQS.Model.MessageAttributeValue>? attributes) =>
        Py.Repr((attributes ?? []).ToDictionary(
            a => a.Key,
            a =>
            {
                var value = new Dictionary<string, object?>();
                if (a.Value.StringValue is not null)
                {
                    value["StringValue"] = a.Value.StringValue;
                }

                if (a.Value.BinaryValue is not null)
                {
                    value["BinaryValue"] = a.Value.BinaryValue.ToArray();
                }

                value["DataType"] = a.Value.DataType;
                return (object?)value.OrderBy(e => e.Key == "DataType" ? 0 : 1).ToDictionary(e => e.Key, e => e.Value);
            }));

    /// <summary>Receive and delete until a message with <paramref name="body"/> arrives; return every message seen.</summary>
    private static async Task<List<Message>> Take(FidelityContext ctx, string url, string body, double budgetS)
    {
        var seen = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            seen.AddRange(await ReceiveAndDelete(ctx, url, waitSeconds: 5, messageAttributeNames: ["All"]));
            if (seen.Any(m => m.Body == body))
            {
                return seen;
            }
        }

        throw Fail($"no message with body {Py.Repr(body)} reached the queue in {budgetS}s");
    }
}
