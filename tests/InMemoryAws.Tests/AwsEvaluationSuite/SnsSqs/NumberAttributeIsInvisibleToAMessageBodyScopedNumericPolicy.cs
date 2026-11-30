// Translated from behavioral/sns__sqs/check_number_attribute_is_invisible_to_a_message_body_scoped_numeric_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.number-attribute-is-invisible-to-a-message-body-scoped-numeric-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumberAttributeIsInvisibleToAMessageBodyScopedNumericPolicy
{
    private const string Tag = "body-scope-number";

    // label -> (message body `amount`, Number `amount` attribute or null).
    private static readonly (string Label, Func<JsonNode> Amount, string? Attribute)[] Publishes =
    [
        ("body-only", () => 250, null),
        ("attribute-only", () => 5, "250"),
        ("both", () => 100, "100"),
        ("body-quoted", () => "250", null),
        ("neither", () => 99.99999, "99.99999"),
    ];

    private static JsonObject Policy() => new() { ["amount"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">=", 100) }) };

    /// <summary>
    /// One numeric policy <c>amount &gt;= 100</c> under scope MessageBody reads only the body's number,
    /// so a matching Number attribute does not deliver and a quoted body value does not match; the
    /// same policy under MessageAttributes on the same topic reads only the attribute.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.number-attribute-is-invisible-to-a-message-body-scoped-numeric-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-bodynum-", Tag);
        var (bodyUrl, bodyArn) = await CreateQueue(ctx, "sim2real-xsvc-bodynum-body-", Tag, topicArn);
        var (attrUrl, attrArn) = await CreateQueue(ctx, "sim2real-xsvc-bodynum-attr-", Tag, topicArn);

        foreach (var (queueArn, scope) in new[] { (bodyArn, "MessageBody"), (attrArn, "MessageAttributes") })
        {
            await Subscribe(ctx, topicArn, queueArn, new()
            {
                ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy().ToJsonString(), ["FilterPolicyScope"] = scope,
            });
        }

        foreach (var (label, amount, attribute) in Publishes)
        {
            var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["origin"] = new() { DataType = "String", StringValue = "ledger" } };
            if (attribute is not null)
            {
                attrs["amount"] = new SnsMessageAttributeValue { DataType = "Number", StringValue = attribute };
            }

            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = new JsonObject { ["label"] = label, ["amount"] = amount() }.ToJsonString(), MessageAttributes = attrs,
            });
        }

        HashSet<string> wantBody = ["body-only", "both"];
        HashSet<string> wantAttr = ["attribute-only", "both"];
        var seen = await Gather(ctx, new() { [bodyUrl] = wantBody, [attrUrl] = wantAttr }, LabelOf);
        await AssertDrained(ctx, bodyUrl, "MessageBody-scoped");
        await AssertDrained(ctx, attrUrl, "MessageAttributes-scoped");

        var gotBody = seen[bodyUrl].ToHashSet();
        var gotAttr = seen[attrUrl].ToHashSet();
        Ensure(gotBody.SetEquals(wantBody),
            $"MessageBody-scoped amount>=100 received {Py.Repr(SortedSet(gotBody))}, expected exactly {Py.Repr(SortedSet(wantBody))}");
        Ensure(gotAttr.SetEquals(wantAttr),
            $"MessageAttributes-scoped amount>=100 received {Py.Repr(SortedSet(gotAttr))}, expected exactly {Py.Repr(SortedSet(wantAttr))}");
    }
}
