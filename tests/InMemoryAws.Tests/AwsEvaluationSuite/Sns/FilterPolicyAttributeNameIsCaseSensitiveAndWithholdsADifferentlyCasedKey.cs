// Translated from behavioral/sns/check_filter_policy_attribute_name_is_case_sensitive_and_withholds_a_differently_cased_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.filter-policy-attribute-name-is-case-sensitive-and-withholds-a-differently-cased-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class FilterPolicyAttributeNameIsCaseSensitiveAndWithholdsADifferentlyCasedKey
{
    private const string Label = "sns-filter-key-case";

    private const string Key = "Shade";

    /// <summary>
    /// A filter policy matches message attribute names case-sensitively: a policy on "Shade" withholds
    /// messages whose attribute is "shade" or "SHADE" while an unfiltered twin subscription gets them all.
    /// </summary>
    [Test]
    [DisplayName("sns.filter-policy-attribute-name-is-case-sensitive-and-withholds-a-differently-cased-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var tname = FidelityContext.UniqueName("sim2real-behav-sns-fkt-");
        var topic = await CreateTopicNamed(ctx, tname, Label);
        Ensure(IsArnOf(ctx, "sns", tname, topic),
            $"CreateTopic should return the ARN of topic {Py.Repr(tname)} in this account and Region, got {Py.Repr(topic)}");
        var (filteredUrl, filteredArn) = await QueueShouldBeNamed(ctx, "sim2real-behav-sns-fkq-", Label, topic);
        var (twinUrl, twinArn) = await QueueShouldBeNamed(ctx, "sim2real-behav-sns-fkq-", Label, topic);
        const string policy = $$"""{"{{Key}}": ["teal"]}""";
        var fsub = await Subscribe(ctx, topic, filteredArn, new() { ["FilterPolicy"] = policy });
        var tsub = await Subscribe(ctx, topic, twinArn);
        foreach (var sub in new[] { fsub, tsub })
        {
            Ensure(FullMatch($"{Regex.Escape(topic)}:[^:]+", sub),
                $"a subscription ARN should be the topic ARN followed by ':' and an id, got {Py.Repr(sub)}");
        }

        Ensure(fsub != tsub, "the two queues' subscriptions should have distinct ARNs");
        var stored = await SubscriptionAttribute(ctx, fsub, "FilterPolicy");
        Ensure(SameJson(stored, policy), $"the filter policy should read back as set, got {Py.Repr(stored)}");

        var mark = FidelityContext.UniqueName("sim2real-behav-sns-fk-msg-");
        var matching = $"{mark}-exact-case";
        var lowered = $"{mark}-lower-case";
        var raised = $"{mark}-upper-case";
        foreach (var (text, key) in new[] { (lowered, "shade"), (raised, "SHADE"), (matching, Key) })
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = text, MessageAttributes = new() { [key] = StringAttribute("teal") } });
        }

        HashSet<string> every = [matching, lowered, raised];
        var twinSeen = new HashSet<string>();
        var filteredSeen = new HashSet<string>();
        var budget = Within(ctx, 5.0, 90.0, 60.0);
        var start = FidelityTime.StartNew();
        while (!(every.IsSubsetOf(twinSeen) && filteredSeen.Contains(matching)))
        {
            Ensure(start.Elapsed.TotalSeconds < budget,
                $"after {Seconds(budget)}s the twin had {Py.Repr(SortedSet(twinSeen))}, the filtered queue {Py.Repr(SortedSet(filteredSeen))}");
            twinSeen.UnionWith(await EnvelopeMessages(ctx, twinUrl, waitSeconds: 1));
            filteredSeen.UnionWith(await EnvelopeMessages(ctx, filteredUrl, waitSeconds: 1));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the filtered queue open past the measured delivery time so a late mismatch is seen.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            filteredSeen.UnionWith(await EnvelopeMessages(ctx, filteredUrl, waitSeconds: 1));
        }

        Ensure(filteredSeen.SetEquals([matching]),
            "only the exactly-cased attribute should pass the filter; the filtered queue also got " +
            Py.Repr(SortedSet(filteredSeen.Where(b => b != matching))));
        Ensure(twinSeen.SetEquals(every), $"the unfiltered twin got unexpected bodies {Py.Repr(SortedSet(twinSeen.Except(every)))}");
    }
}
