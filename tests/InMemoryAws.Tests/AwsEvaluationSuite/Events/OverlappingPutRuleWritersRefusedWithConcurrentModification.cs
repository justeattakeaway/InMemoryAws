// Translated from behavioral/events/check_overlapping_put_rule_writers_refused_with_concurrent_modification.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.overlapping-put-rule-writers-refused-with-concurrent-modification</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class OverlappingPutRuleWritersRefusedWithConcurrentModification
{
    private const string Check = "overlapping-put-rule-writers-refused-with-concurrent-modification";
    private const int Writers = 10;

    [GeneratedRegex(@"^arn:aws[a-z-]*:events:[a-z0-9-]+:\d{12}:rule/(?<bus>[^/]+)/(?<rule>[^/]+)$")]
    private static partial Regex RuleArn();

    /// <summary>
    /// PutRule calls that overlap on one rule either succeed or are refused with
    /// ConcurrentModificationException (HTTP 400) naming the rule and its bus; at least one writer
    /// wins, the stored rule carries a winner's description, and a later solo PutRule still applies.
    /// </summary>
    [Test]
    [DisplayName("events.overlapping-put-rule-writers-refused-with-concurrent-modification")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-race-bus-");
        var rule = FidelityContext.UniqueName("sim2real-race-rule-");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray("orders.intake"),
            ["detail-type"] = new JsonArray("OrderReceived"),
        }.ToJsonString();

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => GoneOk(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus })));

        var created = await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = pattern, Description = "before-race" });
        ctx.OnCleanup(() => GoneOk(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus })));
        var shape = RuleArn().Match(created.RuleArn);
        Ensure(shape.Success && shape.Groups["bus"].Value == bus && shape.Groups["rule"].Value == rule,
            "PutRule returned a RuleArn not shaped arn:...:rule/<bus>/<rule> for this bus and rule " +
            $"(length {created.RuleArn.Length})");

        var descriptions = Enumerable.Range(0, Writers).Select(i => $"writer-{i}").ToList();
        List<AwsError?> outcomes;
        using (ctx.Concurrently())
        {
            var futures = descriptions.Select(d => FidelityTime.Run(() => FidelityContext.CaptureError(() =>
                events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = pattern, Description = d })))).ToList();
            outcomes = [.. await Task.WhenAll(futures)];
        }

        var expectedMessage = $"Rule {rule} on EventBus {bus} was modified concurrently.";
        HashSet<string> winners = [];
        foreach (var (desc, error) in descriptions.Zip(outcomes))
        {
            if (error is null)
            {
                winners.Add(desc);
                continue;
            }

            Ensure(error.Code == "ConcurrentModificationException",
                $"an overlapping PutRule was refused with '{error.Code}', expected " +
                "ConcurrentModificationException or success");
            Ensure((int)error.StatusCode == 400, $"ConcurrentModificationException came with HTTP {(int)error.StatusCode}, expected 400");
            Ensure(error.Message == expectedMessage,
                "ConcurrentModificationException message differs from " +
                $"'Rule <rule> on EventBus <bus> was modified concurrently.': '{error.Message}'");
        }

        Ensure(winners.Count > 0, $"none of the {Writers} overlapping PutRule calls succeeded");

        var stored = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(winners.Contains(stored.Description),
            $"after the race DescribeRule shows description '{stored.Description}', " +
            $"which no successful writer sent (winners: [{string.Join(", ", winners.Order(StringComparer.Ordinal).Select(w => $"'{w}'"))}])");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored.EventPattern), JsonNode.Parse(pattern)),
            $"after the race the rule's pattern is '{stored.EventPattern}', expected '{pattern}'");
        Ensure(stored.State == "ENABLED", $"after the race the rule is '{stored.State}'");

        await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = pattern, Description = "after-race" });
        var settled = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(settled.Description == "after-race",
            $"a solo PutRule after the race left description '{settled.Description}', " +
            "expected 'after-race'");
    }

    /// <summary>Run a delete; only the resource's own not-found code counts as already deleted.</summary>
    private static async Task GoneOk(Func<Task> fn)
    {
        var error = await FidelityContext.CaptureError(fn);
        if (error is not null && error.Code != "ResourceNotFoundException")
        {
            throw error.Exception;
        }
    }
}
