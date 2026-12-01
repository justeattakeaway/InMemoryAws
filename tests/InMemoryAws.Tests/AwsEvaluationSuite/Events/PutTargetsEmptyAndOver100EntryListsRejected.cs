// Translated from behavioral/events/check_put_targets_empty_and_over_100_entry_lists_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-targets-empty-and-over-100-entry-lists-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsEmptyAndOver100EntryListsRejected
{
    private const string Check = "put-targets-empty-and-over-100-entry-lists-rejected";

    /// <summary>
    /// PutTargets takes 1 to 100 entries per request: an empty list and a 101-entry list are refused
    /// as validation errors and attach nothing, while a single entry is attached.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-empty-and-over-100-entry-lists-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-evbtcount-");

        var queueUrl = (await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest { QueueName = stem, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new Amazon.SQS.Model.GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] }))
            .Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = stem, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = stem }), NotFound));
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = stem,
            EventBusName = stem,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray($"{stem}.never") }),
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = stem, EventBusName = stem }), NotFound));

        ctx.OnCleanup(Teardown(
            async () =>
            {
                var ids = await TargetIds(ctx, stem, stem);
                if (ids.Count > 0)
                {
                    await events.RemoveTargetsAsync(new RemoveTargetsRequest { EventBusName = stem, Rule = stem, Ids = ids, Force = true });
                }
            },
            NotFound));

        var empty = await PutRefused(ctx, stem, []);
        Ensure(
            empty == (
                "ValidationException",
                "1 validation error detected: Value '[]' at 'targets' failed to satisfy constraint: " +
                "Member must have length greater than or equal to 1"),
            $"an empty Targets list gave {Repr(empty)}");

        var many = Enumerable.Range(0, 101)
            .Select(i => new Target { Id = "t" + i.ToString("000", CultureInfo.InvariantCulture), Arn = queueArn })
            .ToList();
        var (code, message) = await PutRefused(ctx, stem, many);
        // The message echoes the service's own rendering of all 101 targets; grade the clauses around it.
        message ??= "";
        var at = message.LastIndexOf("' at 'targets' ", StringComparison.Ordinal);
        var (echoed, sep, constraint) = at < 0 ? ("", "", message) : (message[..at], "' at 'targets' ", message[(at + "' at 'targets' ".Length)..]);
        var valueAt = echoed.IndexOf("Value '", StringComparison.Ordinal);
        var opening = valueAt < 0 ? echoed : echoed[..valueAt];
        Ensure(
            (code, opening, sep, constraint) == (
                "ValidationException",
                "1 validation error detected: ",
                "' at 'targets' ",
                "failed to satisfy constraint: Member must have length less than or equal to 100"),
            $"101 entries gave {Repr(code)} opening {Repr(message[..Math.Min(40, message.Length)])} ending {Repr(message[Math.Max(0, message.Length - 100)..])}");

        Ensure((await TargetIds(ctx, stem, stem)).Count == 0, "a refused PutTargets attached targets");

        var one = await events.PutTargetsAsync(new PutTargetsRequest { EventBusName = stem, Rule = stem, Targets = [new Target { Id = "t000", Arn = queueArn }] });
        Ensure(
            (one.FailedEntryCount ?? 0) == 0 && (one.FailedEntries ?? []).Count == 0,
            $"one entry was not attached: {FailedTargets(one)}");
        var attached = await TargetIds(ctx, stem, stem);
        Ensure(attached.SequenceEqual(["t000"]), $"after a one-entry PutTargets the rule lists {Repr(attached)}");
    }

    /// <summary>(code, message) of a PutTargets expected to fail; an answer raises with what came back.</summary>
    private static Task<(string? Code, string? Message)> PutRefused(FidelityContext ctx, string stem, List<Target> targets) =>
        Refusal(
            () => ctx.Events.PutTargetsAsync(new PutTargetsRequest { EventBusName = stem, Rule = stem, Targets = targets }),
            got => $"PutTargets of {targets.Count} entries was expected to be refused: {FailedTargets(got)}");
}
