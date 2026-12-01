// Translated from behavioral/events/check_put_targets_role_arn_over_1600_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-role-arn-over-1600-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsRoleArnOver1600CharactersRejected
{
    private const string Check = "put-targets-role-arn-over-1600-characters-rejected";
    private const string TargetId = "len-probe";

    /// <summary>
    /// A target RoleArn of exactly 1600 characters is stored verbatim, while one of 1601 is refused
    /// as a whole request and leaves the rule's stored target as it was.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-role-arn-over-1600-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var account = ctx.Account;
        var bus = FidelityContext.UniqueName("sim2real-rolelen-bus-");
        var rule = FidelityContext.UniqueName("sim2real-rolelen-rule-");

        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-rolelen-q-", Check);

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray($"sim2real.{rule}") }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var atLimit = RoleArn(account, 1600);
        var overLimit = RoleArn(account, 1601);

        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = TargetId, Arn = queueArn, RoleArn = atLimit }],
        });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [TargetId] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the 1600-character RoleArn failed: {FailedTargets(put)}");
        var stored = await Targets(ctx, rule, bus);
        Ensure(
            stored.Select(t => (t.Id, t.Arn, t.RoleArn)).SequenceEqual([(TargetId, queueArn, atLimit)]),
            $"the rule lists {stored.Count} target(s) not holding the 1600-character RoleArn verbatim");

        var got = await Refusal(() => events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = TargetId, Arn = queueArn, RoleArn = overLimit }],
        }));
        Ensure(
            got == (
                "ValidationException",
                $"1 validation error detected: Value '{overLimit}' at 'targets.1.member.roleArn' " +
                "failed to satisfy constraint: Member must have length less than or equal to 1600"),
            $"a 1601-character RoleArn gave {Repr(got)}");

        var after = await Targets(ctx, rule, bus);
        Ensure(
            after.Select(t => (t.Id, t.RoleArn)).SequenceEqual([(TargetId, atLimit)]),
            $"after the refused update the rule lists {after.Count} target(s), " +
            $"RoleArn lengths {Repr(after.Select(t => (t.RoleArn ?? "").Length).ToList())}, expected one of 1600");
    }

    /// <summary>A role ARN in this account padded with path segments to exactly <paramref name="length"/> characters.</summary>
    private static string RoleArn(string account, int length)
    {
        var head = $"arn:aws:iam::{account}:role/";
        const string tail = "/sim2real-role";
        var room = length - head.Length - tail.Length;
        var segments = new List<string>();
        while (room > 0)
        {
            var piece = room > 1 ? new string('p', Math.Min(room - 1, 63)) : "";
            if (piece.Length == 0)
            {
                break;
            }

            segments.Add(piece);
            room -= piece.Length + 1;
        }

        var path = string.Join("/", segments);
        var arn = head + path + tail + new string('x', length - (head + path + tail).Length);
        Ensure(arn.Length == length, $"built a {arn.Length}-character role ARN, wanted {length}");
        return arn;
    }
}
