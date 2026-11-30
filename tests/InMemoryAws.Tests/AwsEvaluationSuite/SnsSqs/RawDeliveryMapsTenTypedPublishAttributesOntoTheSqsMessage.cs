// Translated from behavioral/sns__sqs/check_raw_delivery_maps_ten_typed_publish_attributes_onto_the_sqs_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.raw-delivery-maps-ten-typed-publish-attributes-onto-the-sqs-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class RawDeliveryMapsTenTypedPublishAttributesOntoTheSqsMessage
{
    private const string Check = "raw-delivery-maps-ten-typed-publish-attributes-onto-the-sqs-message";

    /// <summary>
    /// A raw-delivery SQS subscription receives the published body unwrapped and all ten
    /// published attributes as SQS message attributes, each with its data type and exact value.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.raw-delivery-maps-ten-typed-publish-attributes-onto-the-sqs-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-rawattr-", Check);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-rawattr-", Check, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var blob = RandomNumberGenerator.GetBytes(48);
        var body = $"order {Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))} shipped";
        var sent = new (string Name, string DataType, string? StringValue, byte[]? BinaryValue)[]
        {
            ("colour", "String", "teal", null),
            ("note", "String", "naïve café ✓", null),
            ("qty", "Number", "42", null),
            ("price", "Number", "-17.25", null),
            ("sizes", "String.Array", "[\"S\",\"M\",\"L\"]", null),
            ("mixed", "String.Array", "[\"x\",3,true,null]", null),
            ("digest", "Binary", null, blob),
            ("flag", "Binary", null, [0x00, 0xff]),
            ("region", "String", ctx.Region, null),
            ("weight", "Number", "0.5", null),
        };
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = sent.ToDictionary(s => s.Name, s => new SnsMessageAttributeValue
            {
                DataType = s.DataType, StringValue = s.StringValue, BinaryValue = s.BinaryValue is null ? null : new MemoryStream(s.BinaryValue),
            }),
        });

        var msgs = await Arrivals(ctx, url, 90);
        // Delivery is at least once: a redelivered copy carries the same body.
        var bodies = msgs.Select(m => m.Body).ToHashSet();
        Ensure(bodies.Count == 1, $"one publish produced {bodies.Count} distinct messages on the queue");
        var msg = msgs[0];
        Ensure(msg.Body == body, $"raw body was {Py.Repr(msg.Body[..Math.Min(200, msg.Body.Length)])}, expected {Py.Repr(body)}");

        var got = msg.MessageAttributes ?? [];
        var gotNames = got.Keys.Order(StringComparer.Ordinal).ToList();
        var sentNames = sent.Select(s => s.Name).Order(StringComparer.Ordinal).ToList();
        Ensure(gotNames.SequenceEqual(sentNames), $"SQS message attributes were {Py.Repr(gotNames)}, expected {Py.Repr(sentNames)}");
        foreach (var (name, dataType, stringValue, binaryValue) in sent)
        {
            var have = got[name];
            Ensure(have.DataType == dataType, $"attribute {Py.Repr(name)} arrived as {Py.Repr(have.DataType)}, sent as {Py.Repr(dataType)}");
            if (dataType == "Binary")
            {
                var haveBytes = have.BinaryValue?.ToArray();
                Ensure(haveBytes is not null && haveBytes.SequenceEqual(binaryValue!),
                    $"binary attribute {Py.Repr(name)} arrived as {Py.Repr(haveBytes)}");
            }
            else
            {
                Ensure(have.StringValue == stringValue,
                    $"attribute {Py.Repr(name)} arrived as {Py.Repr(have.StringValue)}, sent {Py.Repr(stringValue)}");
            }
        }
    }

    /// <summary>Long-poll <paramref name="url"/> until messages arrive, with every message attribute requested.</summary>
    private static async Task<List<Message>> Arrivals(FidelityContext ctx, string url, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs;
            }
        }

        throw Fail($"nothing reached the raw-delivery queue in {budgetS}s");
    }
}
