// Translated from behavioral/events/check_untagging_the_keys_just_tagged_restores_the_rule_tags_set_at_creation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.untagging-the-keys-just-tagged-restores-the-rule-tags-set-at-creation</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntaggingTheKeysJustTaggedRestoresTheRuleTagsSetAtCreation
{
    private const string Check = "untagging-the-keys-just-tagged-restores-the-rule-tags-set-at-creation";

    /// <summary>
    /// A rule on a custom bus keeps the tags it was created with: tagging two new keys adds exactly
    /// those, and untagging exactly those keys lists the creation-time set again, values intact.
    /// </summary>
    [Test]
    [DisplayName("events.untagging-the-keys-just-tagged-restores-the-rule-tags-set-at-creation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-tagset-bus-");
        var rule = FidelityContext.UniqueName("sim2real-tagset-rule-");

        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var createdWith = new Dictionary<string, string> { ["sim2real"] = Check, ["team"] = "payments", ["tier"] = "gold" };
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = """{"source": ["sim2real.tagset"]}""",
            State = RuleState.DISABLED,
            Tags = [.. createdWith.Select(kv => new Tag { Key = kv.Key, Value = kv.Value })],
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var before = await ListedWhen(ev, ruleArn, createdWith, "after PutRule with Tags");

        var added = new Dictionary<string, string> { ["cost-center"] = "cc-0042", ["stage"] = "canary" };
        await ev.TagResourceAsync(new TagResourceRequest { ResourceARN = ruleArn, Tags = [.. added.Select(kv => new Tag { Key = kv.Key, Value = kv.Value })] });
        var union = await ListedWhen(ev, ruleArn, before.Concat(added).ToDictionary(kv => kv.Key, kv => kv.Value), "after TagResource");
        var newKeys = union.Keys.Except(before.Keys).ToHashSet();
        Ensure(newKeys.SetEquals(added.Keys), $"TagResource added keys {Repr(Sorted(newKeys))}, expected {Repr(Sorted(added.Keys))}");

        await ev.UntagResourceAsync(new UntagResourceRequest { ResourceARN = ruleArn, TagKeys = Sorted(added.Keys) });
        var restored = await ListedWhen(ev, ruleArn, before, "after UntagResource of the added keys");
        Ensure(SameTags(restored, createdWith), $"after untagging {Repr(Sorted(added.Keys))} the rule lists {Repr(restored)}, expected {Repr(createdWith)}");

        var described = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(described.Arn == ruleArn, $"DescribeRule Arn {Repr(described.Arn)} differs from the ARN PutRule returned");
        Ensure(described.State == RuleState.DISABLED, $"tagging changed the rule state to {Repr(described.State?.Value)}");
    }

    private static bool SameTags(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static async Task<Dictionary<string, string>> TagMap(Amazon.EventBridge.AmazonEventBridgeClient ev, string arn) =>
        ((await ev.ListTagsForResourceAsync(new ListTagsForResourceRequest { ResourceARN = arn })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);

    /// <summary>Poll ListTagsForResource until it equals <paramref name="want"/>; raise naming the last listing.</summary>
    private static async Task<Dictionary<string, string>> ListedWhen(
        Amazon.EventBridge.AmazonEventBridgeClient ev, string arn, Dictionary<string, string> want, string what)
    {
        var seen = new Dictionary<string, string>();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            seen = await TagMap(ev, arn);
            if (SameTags(seen, want))
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(8.0, 0.5 * Math.Pow(2, attempt))));
        }

        throw Fail($"{what}: ListTagsForResource never showed {Repr(want)}; last listing {Repr(seen)}");
    }
}
