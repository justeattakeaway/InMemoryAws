// Translated from behavioral/sns__sqs/check_or_branch_under_a_shared_key_delivers_only_publishes_satisfying_the_conjunct_and_one_branch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.or-branch-under-a-shared-key-delivers-only-publishes-satisfying-the-conjunct-and-one-branch</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrBranchUnderASharedKeyDeliversOnlyPublishesSatisfyingTheConjunctAndOneBranch
{
    private const string Tag = "or-under-conjunct";

    // label -> the String attributes it is published with.
    private static readonly (string Label, (string Key, string Value)[] Values)[] Publishes =
    [
        ("billing-gold", [("source", "billing"), ("tier", "gold")]),
        ("billing-eu", [("source", "billing"), ("zone", "eu-west")]),
        ("billing-both", [("source", "billing"), ("tier", "gold"), ("zone", "eu-north")]),
        ("billing-neither", [("source", "billing"), ("tier", "silver"), ("zone", "us-east")]),
        ("shipping-gold", [("source", "shipping"), ("tier", "gold"), ("zone", "eu-west")]),
        ("no-source", [("tier", "gold")]),
    ];

    private static JsonObject Policy() => new()
    {
        ["source"] = new JsonArray("billing"),
        ["$or"] = new JsonArray(
            new JsonObject { ["tier"] = new JsonArray("gold") },
            new JsonObject { ["zone"] = new JsonArray(new JsonObject { ["prefix"] = "eu-" }) }),
    };

    /// <summary>
    /// <c>{source: [billing], $or: [{tier: [gold]}, {zone: [prefix eu-]}]}</c> is source AND (tier OR
    /// zone): a publish meeting both branches arrives, and one failing the conjunct or both
    /// branches is withheld while an unfiltered subscription on the same topic receives all six.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.or-branch-under-a-shared-key-delivers-only-publishes-satisfying-the-conjunct-and-one-branch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-orconj-", Tag);
        var (filtUrl, filtArn) = await CreateQueue(ctx, "sim2real-xsvc-orconj-filt-", Tag, topicArn);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-orconj-all-", Tag, topicArn);

        foreach (var (queueArn, attributes) in new[]
        {
            (filtArn, new Dictionary<string, string> { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy().ToJsonString() }),
            (allArn, new Dictionary<string, string> { ["RawMessageDelivery"] = "true" }),
        })
        {
            await Subscribe(ctx, topicArn, queueArn, attributes);
        }

        foreach (var (label, values) in Publishes)
        {
            var attrs = values.ToDictionary(v => v.Key, v => new SnsMessageAttributeValue { DataType = "String", StringValue = v.Value });
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
        }

        var all = Publishes.Select(p => p.Label).ToHashSet();
        HashSet<string> wantFilt = ["billing-gold", "billing-eu", "billing-both"];
        var seen = await Gather(ctx, new() { [filtUrl] = wantFilt, [allUrl] = all });
        await AssertDrained(ctx, filtUrl, "$or-under-conjunct");
        await AssertDrained(ctx, allUrl, "unfiltered");

        Ensure(seen[allUrl].ToHashSet().SetEquals(all),
            $"unfiltered subscription received {Py.Repr(SortedSet(seen[allUrl]))}, expected all of {Py.Repr(SortedSet(all))}");
        Ensure(seen[filtUrl].ToHashSet().SetEquals(wantFilt),
            $"$or-under-conjunct subscription received {Py.Repr(SortedSet(seen[filtUrl]))}, expected exactly {Py.Repr(SortedSet(wantFilt))}");
    }
}
