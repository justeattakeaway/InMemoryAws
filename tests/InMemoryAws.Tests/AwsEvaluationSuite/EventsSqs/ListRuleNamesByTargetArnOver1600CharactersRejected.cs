// Translated from behavioral/events__sqs/check_list_rule_names_by_target_arn_over_1600_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.list-rule-names-by-target-arn-over-1600-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRuleNamesByTargetArnOver1600CharactersRejected
{
    private const string Check = "list-rule-names-by-target-arn-over-1600-characters-rejected";

    /// <summary>
    /// ListRuleNamesByTarget refuses a TargetArn of 1601 characters, answers one of exactly 1600 with
    /// no rules, and still resolves the queue a rule on the bus targets to that rule.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.list-rule-names-by-target-arn-over-1600-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-lookup-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-lookup-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-lookup-q-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.lookup") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }), NotFound));
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");

        // The target index may show a new target late; poll until it converges.
        var clock = FidelityTime.StartNew();
        var found = await RuleNames(events, queueArn, bus);
        while (!found.SequenceEqual([rule]) && clock.Elapsed.TotalSeconds < 60)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            found = await RuleNames(events, queueArn, bus);
        }

        Ensure(found.SequenceEqual([rule]), $"the queue's ARN resolved to rules {Repr(found)}, expected only this rule");

        // The queue ARN padded with a trailing path names no target but has a legal length.
        var atLimit = queueArn + "/" + new string('x', 1600 - queueArn.Length - 1);
        Ensure(atLimit.Length == 1600, $"built a {atLimit.Length}-character ARN, expected 1600");
        Ensure((await RuleNames(events, atLimit, bus)).Count == 0, "a 1600-character ARN matched a rule");

        var tooLong = atLimit + "x";
        var (code, message) = await Refusal(() => events.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = tooLong, EventBusName = bus }));
        var expected = $"1 validation error detected: Value '{tooLong}' at 'targetArn' failed to satisfy constraint: Member must have length less than or equal to 1600";
        Ensure(
            (code, message) == ("ValidationException", expected),
            $"a 1601-character TargetArn gave {Repr(code)} with message ending {Repr(Tail(message ?? "", 200))}, " +
            $"expected ValidationException ending {Repr(Tail(expected, 200))}");
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    private static async Task<List<string>> RuleNames(AmazonEventBridgeClient events, string targetArn, string bus)
    {
        var names = new List<string>();
        string? token = null;
        while (true)
        {
            var page = await events.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = targetArn, EventBusName = bus, NextToken = token });
            names.AddRange(page.RuleNames ?? []);
            if (string.IsNullOrEmpty(page.NextToken))
            {
                return names;
            }

            token = page.NextToken;
        }
    }
}
