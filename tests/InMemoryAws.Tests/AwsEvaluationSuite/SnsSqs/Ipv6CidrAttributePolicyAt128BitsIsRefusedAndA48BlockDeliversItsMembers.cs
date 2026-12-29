// Translated from behavioral/sns__sqs/check_ipv6_cidr_attribute_policy_at_128_bits_is_refused_and_a_48_block_delivers_its_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.ipv6-cidr-attribute-policy-at-128-bits-is-refused-and-a-48-block-delivers-its-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class Ipv6CidrAttributePolicyAt128BitsIsRefusedAndA48BlockDeliversItsMembers
{
    private const string HostOnly = """{"client": [{"cidr": "2001:db8:a:1::5/128"}]}""";

    private const string Block = """{"client": [{"cidr": "2001:db8:a::/48"}]}""";

    // label -> value of the String attribute `client`, and whether the /48 block admits it.
    private static readonly (string Label, string Client, bool Inside)[] Sends =
    [
        ("inside-block", "2001:db8:a:1::5", true),
        ("inside-block-expanded", "2001:0db8:000a:ffff:0000:0000:0000:0001", true),
        ("next-block", "2001:db8:b::5", false),
        ("ipv4-address", "10.20.30.40", false),
    ];

    /// <summary>
    /// An IPv6 <c>cidr</c> filter on a String attribute refuses a /128 host prefix at Subscribe and creates
    /// nothing, while its /48 neighbour delivers exactly the addresses inside the block.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.ipv6-cidr-attribute-policy-at-128-bits-is-refused-and-a-48-block-delivers-its-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var budget = BoundedWait(ctx, floor: 30.0, cap: 240.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var (topic, url, queueArn) = await LabelledRoute(ctx, "sim2real-xsvc-v6cidr", "ipv6-cidr-attr");

        var refused = await RefusedOr("the call was expected to be refused but returned",
            () => ctx.Sns.SubscribeAsync(RawSubscribe(topic, queueArn, ("FilterPolicy", HostOnly))));
        var expected = ("InvalidParameter", "Invalid parameter: Attributes Reason: FilterPolicy: IPv6 mask bits must be < 128");
        Ensure(refused == expected, $"a /128 IPv6 cidr policy answered {Py.Repr(refused)}, expected {Py.Repr(expected)}");

        var sub = await LabelledSubscription(ctx, topic, queueArn, Block);
        var subs = (await ByTopic(ctx, topic)).Select(s => s.SubscriptionArn).ToList();
        Ensure(subs.SequenceEqual([sub]), $"the topic lists subscriptions {Py.Repr(subs)}; only the /48 one should exist");
        await EnsureStoredPolicy(ctx, sub, Block);

        var admitted = Sends.Where(s => s.Inside).Select(s => s.Label).ToHashSet();
        var seen = await LabelsDelivered(ctx, url, started, budget,
            probe => PublishLabelled(ctx, topic, probe, "client", "String", "2001:db8:a::1"),
            "no probe inside 2001:db8:a::/48 reached the queue after ten publishes",
            async () =>
            {
                foreach (var (label, client, _) in Sends)
                {
                    await PublishLabelled(ctx, topic, label, "client", "String", client);
                }
            },
            admitted);
        Ensure(seen.SetEquals(admitted),
            $"the /48 subscription delivered {Py.Repr(SortedSet(seen))}; expected exactly {Py.Repr(SortedSet(admitted))}");
    }
}
