// Translated from behavioral/events/check_role_backed_targets_without_role_arn_rejected_and_rule_keeps_no_target.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.role-backed-targets-without-role-arn-rejected-and-rule-keeps-no-target</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleBackedTargetsWithoutRoleArnRejectedAndRuleKeepsNoTarget
{
    private const string Check = "role-backed-targets-without-role-arn-rejected-and-rule-keeps-no-target";
    private const string Pattern = """{"source": ["com.example.billing"], "detail-type": ["InvoiceIssued"]}""";

    /// <summary>
    /// A Firehose stream, Batch job queue, Redshift cluster, SageMaker pipeline or Run Command target
    /// sent without RoleArn is refused ('RoleArn is required for target &lt;arn&gt;.') and never stored, while
    /// the same target with the rule's own role is accepted and listed with that role.
    /// </summary>
    [Test]
    [DisplayName("events.role-backed-targets-without-role-arn-rejected-and-rule-keeps-no-target")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var (region, account) = (ctx.Region, ctx.Account);
        var streamArn = $"arn:aws:firehose:{region}:{account}:deliverystream/{FidelityContext.UniqueName("sim2real-ds-")}";
        var queueArn = $"arn:aws:batch:{region}:{account}:job-queue/{FidelityContext.UniqueName("sim2real-jq-")}";
        var clusterArn = $"arn:aws:redshift:{region}:{account}:cluster:{FidelityContext.UniqueName("sim2real-rs-")}";
        var pipelineArn = $"arn:aws:sagemaker:{region}:{account}:pipeline/{FidelityContext.UniqueName("sim2real-pl-")}";
        var documentArn = $"arn:aws:ssm:{region}:{account}:document/{FidelityContext.UniqueName("sim2real-doc-")}";

        // IAM is setup only: the role's ARN goes on the targets, and EventBridge never assumes it here.
        var role = FidelityContext.UniqueName("sim2real-evt-invoke-");
        var roleArn = ctx.RoleArn(role);
        Ensure(
            Regex.IsMatch(roleArn, $"^arn:aws[a-z-]*:iam::{account}:role/{Regex.Escape(role)}$"),
            $"CreateRole returned an ARN of unexpected shape: {Repr(roleArn)}");
        var rule = FidelityContext.UniqueName("sim2real-evt-norole-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventPattern = Pattern, State = RuleState.DISABLED, Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule }), NotFound));
        ctx.OnCleanup(Teardown(() => Clear(ctx, rule), NotFound));
        Ensure(
            Regex.IsMatch(ruleArn, $"^arn:aws[a-z-]*:events:{region}:{account}:rule/{Regex.Escape(rule)}$"),
            $"PutRule returned an ARN of unexpected shape: {Repr(ruleArn)}");
        Ensure((await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule })).State == RuleState.DISABLED, "the rule is not DISABLED");

        var jobDefinition = FidelityContext.UniqueName("sim2real-jd-");

        // A fresh copy each time, so adding RoleArn below leaves the refused forms as sent.
        Target[] WithoutRole() =>
        [
            new Target { Id = "stream", Arn = streamArn },
            new Target
            {
                Id = "jobs",
                Arn = queueArn,
                BatchParameters = new BatchParameters { JobDefinition = jobDefinition, JobName = "invoice-export" },
            },
            new Target
            {
                Id = "warehouse",
                Arn = clusterArn,
                RedshiftDataParameters = new RedshiftDataParameters { Database = "dev", DbUser = "loader", Sql = "select 1" },
            },
            new Target
            {
                Id = "pipeline",
                Arn = pipelineArn,
                SageMakerPipelineParameters = new SageMakerPipelineParameters { PipelineParameterList = [new SageMakerPipelineParameter { Name = "Mode", Value = "batch" }] },
            },
            new Target
            {
                Id = "command",
                Arn = documentArn,
                RunCommandParameters = new RunCommandParameters { RunCommandTargets = [new RunCommandTarget { Key = "tag:Stage", Values = ["sandbox"] }] },
            },
        ];

        var withoutRole = WithoutRole();
        foreach (var target in withoutRole)
        {
            var (response, error) = await FidelityContext.Capture(() => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [target] }));
            if (error is null)
            {
                throw Fail($"PutTargets without RoleArn was expected to be refused, got {Repr(new Dictionary<string, object?> { ["FailedEntryCount"] = response!.FailedEntryCount })}");
            }

            var got = (error.Code, error.Message ?? "", (int)error.StatusCode);
            var want = ("ValidationException", $"RoleArn is required for target {target.Arn}.", 400);
            Ensure(got == want, $"target {Repr(target.Id)} without RoleArn: expected {Repr(want)}, got {Repr(got)}");
        }

        var listed = await EventsTargetDicts.ById(ctx, rule);
        Ensure(listed.Count == 0, $"refused targets were stored on the rule: {Repr(Sorted(listed.Keys))}");
        var accepted = new HashSet<string>();
        foreach (var target in WithoutRole())
        {
            target.RoleArn = roleArn;
            var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [target] });
            Ensure(
                @out.FailedEntryCount == 0 && (@out.FailedEntries ?? []).Count == 0,
                $"target {Repr(target.Id)} with RoleArn was not accepted: {FailedTargets(@out)}");
            accepted.Add(target.Id);
        }

        var final = await Converge(ctx, rule, accepted);
        foreach (var target in withoutRole)
        {
            var kept = final[target.Id];
            Ensure(
                kept["Arn"]?.GetValue<string>() == target.Arn && kept["RoleArn"]?.GetValue<string>() == roleArn,
                $"target {Repr(target.Id)} was stored with Arn/RoleArn other than sent: {Repr(kept)}");
        }

        var sentCommand = EventsTargetDicts.Dict(withoutRole[4])["RunCommandParameters"];
        Ensure(
            EventsCaseSink.PyEqual(final["command"]["RunCommandParameters"], sentCommand),
            $"Run Command targets were not kept as sent: {Repr(final["command"]["RunCommandParameters"])}");
    }

    /// <summary>Poll until the rule's target Ids equal <paramref name="want"/>; raise naming the last Ids seen.</summary>
    private static async Task<Dictionary<string, JsonObject>> Converge(FidelityContext ctx, string rule, HashSet<string> want)
    {
        var left = ctx.TimeLeftSeconds;
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(15.0, Math.Min(60.0, left - 30.0));
        while (true)
        {
            var seen = await EventsTargetDicts.ById(ctx, rule);
            if (seen.Keys.ToHashSet().SetEquals(want))
            {
                return seen;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"rule target Ids are {Repr(Sorted(seen.Keys))}, expected {Repr(Sorted(want))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static async Task Clear(FidelityContext ctx, string rule)
    {
        var ids = Sorted((await EventsTargetDicts.ById(ctx, rule)).Keys);
        if (ids.Count > 0)
        {
            var @out = await ctx.Events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ids });
            Ensure(@out.FailedEntryCount == 0, $"RemoveTargets failed: {Repr(@out.FailedEntries?.Select(e => e.TargetId).ToList())}");
        }
    }
}
