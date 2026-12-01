// Translated from behavioral/sns__sqs/check_exists_false_withholds_a_message_published_without_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.exists-false-withholds-a-message-published-without-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsFalseWithholdsAMessagePublishedWithoutAttributes
{
    private const string Check = "exists-false-withholds-a-message-published-without-attributes";

    /// <summary>
    /// An attribute policy <c>{"store": [{"exists": false}]}</c> matches only a message that carries at
    /// least one attribute: one with another attribute is delivered, one with none is withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.exists-false-withholds-a-message-published-without-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        JsonNode Policy() => new JsonObject { ["store"] = new JsonArray(new JsonObject { ["exists"] = false }) };
        var withOther = FidelityContext.UniqueName("sim2real-other-");
        var bare = FidelityContext.UniqueName("sim2real-bare-");
        var got = await FilterDeliveries(ctx, Check, "MessageAttributes",
        [
            ("other", Policy(), new PublishRequest
            {
                Message = withOther,
                MessageAttributes = new() { ["channel"] = new MessageAttributeValue { DataType = "String", StringValue = "sms" } },
            }),
            ("bare", Policy(), new PublishRequest { Message = bare }),
        ], new HashSet<string> { "other" });

        Ensure(got["other"].SequenceEqual([withOther]),
            $"a message with another attribute and no store must be delivered; got {Py.Repr(got["other"])}");
        Ensure(got["bare"].Count == 0,
            $"exists:false must not match a message with no attributes at all; the queue received {Py.Repr(got["bare"])}");
    }
}
