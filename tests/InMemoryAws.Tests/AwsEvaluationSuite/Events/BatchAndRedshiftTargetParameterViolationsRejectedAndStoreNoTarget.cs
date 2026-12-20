// Translated from behavioral/events/check_batch_and_redshift_target_parameter_violations_rejected_and_store_no_target.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.batch-and-redshift-target-parameter-violations-rejected-and-store-no-target</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchAndRedshiftTargetParameterViolationsRejectedAndStoreNoTarget
{
    private const string Check = "batch-and-redshift-target-parameter-violations-rejected-and-store-no-target";
    private const string Pattern = """{"source": ["com.example.orders"], "detail-type": ["OrderShipped"]}""";

    /// <summary>
    /// PutTargets refuses Batch array size 1, 11 retry attempts, Sql with Sqls and DbUser with
    /// SecretManagerArn (ValidationException, 400), stores none, and accepts each legal neighbour, which
    /// ListTargetsByRule returns whole as sent (an omitted Redshift WithEvent reads back false).
    /// </summary>
    [Test]
    [DisplayName("events.batch-and-redshift-target-parameter-violations-rejected-and-store-no-target")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var (region, account) = (ctx.Region, ctx.Account);

        // IAM is setup only: the role's ARN goes on the targets, and EventBridge never assumes it here.
        var role = FidelityContext.UniqueName("sim2real-evt-tgtrole-");
        var roleArn = ctx.RoleArn(role);
        Ensure(
            Regex.IsMatch(roleArn, $"^arn:aws[a-z-]*:iam::{account}:role/{Regex.Escape(role)}$"),
            $"CreateRole returned an ARN of unexpected shape: {Repr(roleArn)}");
        var queueArn = $"arn:aws:batch:{region}:{account}:job-queue/{FidelityContext.UniqueName("sim2real-jq-")}";
        var clusterArn = $"arn:aws:redshift:{region}:{account}:cluster:{FidelityContext.UniqueName("sim2real-rs-")}";
        var secretArn = $"arn:aws:secretsmanager:{region}:{account}:secret:{FidelityContext.UniqueName("sim2real-db-")}-AbCdEf";
        var rule = FidelityContext.UniqueName("sim2real-evt-params-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventPattern = Pattern, State = RuleState.DISABLED, Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule }), NotFound));
        ctx.OnCleanup(Teardown(() => RemoveAll(ctx, rule), NotFound));
        Ensure(
            Regex.IsMatch(ruleArn, $"^arn:aws[a-z-]*:events:{region}:{account}:rule/{Regex.Escape(rule)}$"),
            $"PutRule returned an ARN of unexpected shape: {Repr(ruleArn)}");
        var described = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule });
        Ensure(described.State == RuleState.DISABLED, $"the rule state is {Repr(described.State?.Value)}");
        var jobDef = FidelityContext.UniqueName("sim2real-jd-");

        Target Batch(string targetId, BatchArrayProperties? arrayProperties = null, BatchRetryStrategy? retryStrategy = null) => new()
        {
            Id = targetId,
            Arn = queueArn,
            RoleArn = roleArn,
            BatchParameters = new BatchParameters { JobDefinition = jobDef, JobName = "nightly-report", ArrayProperties = arrayProperties, RetryStrategy = retryStrategy },
        };

        Target Redshift(string targetId, string? dbUser = null, string? secretManagerArn = null, string? sql = null, List<string>? sqls = null) => new()
        {
            Id = targetId,
            Arn = clusterArn,
            RoleArn = roleArn,
            RedshiftDataParameters = new RedshiftDataParameters { Database = "dev", DbUser = dbUser, SecretManagerArn = secretManagerArn, Sql = sql, Sqls = sqls },
        };

        var cases = new (Target Refused, string Message, Target Neighbour)[]
        {
            (
                Batch("array-size", arrayProperties: new BatchArrayProperties { Size = 1 }),
                "Parameter ArrayProperties is not valid. Reason: Size must be in between 2 and 10000.",
                Batch("array-size", arrayProperties: new BatchArrayProperties { Size = 2 })),
            (
                Batch("retry-attempts", retryStrategy: new BatchRetryStrategy { Attempts = 11 }),
                "Parameter RetryStrategy is not valid. Reason: Attempts must be in between 1 and 10.",
                Batch("retry-attempts", retryStrategy: new BatchRetryStrategy { Attempts = 10 })),
            (
                Redshift("sql-and-sqls", dbUser: "report_user", sql: "select 1", sqls: ["select 1", "select 2"]),
                "Parameter(s) not valid for target sql-and-sqls. Reason: Either " +
                "RedshiftDataParameters.sql or RedshiftDataParameters.sqls need to be provided, " +
                "but not both",
                Redshift("sql-and-sqls", dbUser: "report_user", sql: "select 1")),
            (
                Redshift("user-and-secret", dbUser: "report_user", secretManagerArn: secretArn, sql: "select 1"),
                "Parameter(s) not valid for target user-and-secret. Reason: Either " +
                "RedshiftDataParameters.dBUser or RedshiftDataParameters.secretsManagerArn " +
                "could be provided, but not both",
                Redshift("user-and-secret", secretManagerArn: secretArn, sql: "select 1")),
        };
        var accepted = new HashSet<string>();
        foreach (var (refused, message, neighbour) in cases)
        {
            var tid = refused.Id;
            var (response, error) = await FidelityContext.Capture(() => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [refused] }));
            if (error is null)
            {
                throw Fail($"PutTargets was expected to be refused but returned {Repr(new Dictionary<string, object?> { ["FailedEntryCount"] = response!.FailedEntryCount })}");
            }

            var got = (error.Code, error.Message ?? "", (int)error.StatusCode);
            Ensure(
                got == ("ValidationException", message, 400),
                $"target {Repr(tid)}: expected ValidationException/400 {Repr(message)}, got {Repr(got)}");
            var stored = await EventsTargetDicts.ById(ctx, rule);
            Ensure(!stored.ContainsKey(tid), $"the refused target {Repr(tid)} was stored: {Repr(stored.GetValueOrDefault(tid))}");
            var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, Targets = [neighbour] });
            Ensure(
                @out.FailedEntryCount == 0 && (@out.FailedEntries ?? []).Count == 0,
                $"the legal neighbour of {Repr(tid)} was not accepted: {FailedTargets(@out)}");
            accepted.Add(tid);
            stored = await UntilIds(ctx, rule, accepted);
            Ensure(
                EventsCaseSink.PyEqual(stored[tid], AsStored(neighbour)),
                $"target {Repr(tid)} stored {Repr(stored[tid])}, expected {Repr(AsStored(neighbour))}");
        }

        var final = await UntilIds(ctx, rule, accepted);
        foreach (var (_, _, neighbour) in cases)
        {
            Ensure(
                EventsCaseSink.PyEqual(final[neighbour.Id], AsStored(neighbour)),
                $"target {Repr(neighbour.Id)} changed after later PutTargets: {Repr(final[neighbour.Id])}");
        }
    }

    /// <summary><paramref name="target"/> as ListTargetsByRule returns it: an omitted WithEvent reads back false.</summary>
    private static JsonObject AsStored(Target target)
    {
        var d = EventsTargetDicts.Dict(target);
        if (d["RedshiftDataParameters"] is JsonObject redshift && !redshift.ContainsKey("WithEvent"))
        {
            redshift["WithEvent"] = false;
        }

        return d;
    }

    /// <summary>Poll ListTargetsByRule until its Id set equals <paramref name="want"/>; raise with the last set otherwise.</summary>
    private static async Task<Dictionary<string, JsonObject>> UntilIds(FidelityContext ctx, string rule, HashSet<string> want)
    {
        var left = ctx.TimeLeftSeconds;
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(15.0, Math.Min(60.0, left - 30.0));
        while (true)
        {
            var stored = await EventsTargetDicts.ById(ctx, rule);
            if (stored.Keys.ToHashSet().SetEquals(want))
            {
                return stored;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"rule targets are {Repr(Sorted(stored.Keys))}, expected {Repr(Sorted(want))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static async Task RemoveAll(FidelityContext ctx, string rule)
    {
        var ids = Sorted((await EventsTargetDicts.ById(ctx, rule)).Keys);
        if (ids.Count > 0)
        {
            var @out = await ctx.Events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ids });
            Ensure(@out.FailedEntryCount == 0, $"RemoveTargets failed: {Repr(@out.FailedEntries?.Select(e => e.TargetId).ToList())}");
        }
    }
}
