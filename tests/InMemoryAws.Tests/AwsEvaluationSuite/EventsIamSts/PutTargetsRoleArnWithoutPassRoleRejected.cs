// Translated from behavioral/events__iam__sts/check_put_targets_role_arn_without_pass_role_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsIamSts;

/// <summary>events__iam__sts.put-targets-role-arn-without-pass-role-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsRoleArnWithoutPassRoleRejected
{
    private const string Check = "put-targets-role-arn-without-pass-role-rejected";

    private const string TargetId = "relay";
    private const string Session = "put-targets-caller";

    /// <summary>
    /// PutTargets naming a target RoleArn is refused when the caller may not iam:PassRole that role, and
    /// stores no target; granting PassRole makes the identical call succeed. Reference:
    /// https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-events-iam-roles.html
    /// </summary>
    [Test]
    [DisplayName("events__iam__sts.put-targets-role-arn-without-pass-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-xsvc-passrole-");
        List<EventsTag> tags = [new EventsTag { Key = "sim2real", Value = Check }];

        var sourceBus = $"{name}-src";
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = sourceBus, Tags = tags });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = sourceBus }), "ResourceNotFoundException"));
        var sinkBus = $"{name}-dst";
        var sinkArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = sinkBus, Tags = tags })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = sinkBus }), "ResourceNotFoundException"));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = name,
            EventBusName = sourceBus,
            State = "ENABLED",
            Tags = tags,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)"sim2real.relay") }),
        })).RuleArn;
        ctx.OnCleanup(Teardown(
            () => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = sourceBus }),
            "ResourceNotFoundException"));

        var relayRole = await Role(ctx, iam, $"{name}-relay", new JsonObject { ["Service"] = "events.amazonaws.com" }, ["events:PutEvents"], sinkArn);
        var callerName = $"{name}-caller";
        var callerArn = await Role(
            ctx,
            iam,
            callerName,
            new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            ["events:PutTargets", "events:ListTargetsByRule"],
            ruleArn);
        var caller = await Caller(ctx, callerArn);
        var session = $"arn:aws:sts::{ctx.Account}:assumed-role/{callerName}/{Session}";
        var denied = ("AccessDeniedException", $"User: {session} is not authorized to perform: iam:PassRole on resource: {relayRole} because no identity-based policy allows the iam:PassRole action");

        var listed = await UntilAllowed(
            () => caller.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = name, EventBusName = sourceBus }),
            "AccessDeniedException");
        Ensure(Py.Equal((listed.Targets ?? []), Array.Empty<object>()), $"the new rule already lists targets {Py.Repr((listed.Targets ?? []))}");

        // Registered after the roles, so the target is gone before either role is deleted.
        ctx.OnCleanup(Teardown(
            () => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = sourceBus, Ids = [TargetId] }),
            "ResourceNotFoundException"));
        var target = new Target { Id = TargetId, Arn = sinkArn, RoleArn = relayRole };
        var got = await Refusal(() => caller.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = sourceBus, Targets = [target] }));
        Ensure(got == denied, $"PutTargets without iam:PassRole was answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(await Targets(events, name, sourceBus), Array.Empty<object>()),
            $"the refused PutTargets stored {Py.Repr(await Targets(events, name, sourceBus))}");

        await Grant(
            ctx,
            iam,
            callerName,
            "pass",
            new JsonArray((JsonNode?)"iam:PassRole"),
            relayRole,
            new JsonObject { ["StringEquals"] = new JsonObject { ["iam:PassedToService"] = "events.amazonaws.com" } });
        var put = await UntilAllowed(
            () => caller.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = sourceBus, Targets = [target] }),
            denied.Item1, denied.Item2);
        Ensure(put.FailedEntryCount == 0, $"PutTargets with PassRole failed: {Py.Repr((put.FailedEntries ?? []))}");
        var stored = (await Targets(events, name, sourceBus)).Select(t => (t.Id, t.Arn, t.RoleArn)).ToList();
        Ensure(
            stored.SequenceEqual(new[] { (TargetId, sinkArn, relayRole) }),
            $"after PassRole was granted the rule lists {stored.Count} target(s): {Py.Repr(stored)}");
    }

    /// <summary>
    /// A role trusting `principal` whose one inline policy allows `actions` on `resource`.
    /// </summary>
    private static async Task<string> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? principal, string[] actions, string resource)
    {
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = principal?.DeepClone(),
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        await Grant(ctx, iam, name, "base", ToJson(actions), resource);
        return arn;
    }

    private static async Task Grant(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string role, string policy, JsonNode? actions, string resource, JsonNode? condition = null)
    {
        JsonNode? stmt = new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource };

        if (Truthy(condition))
        {
            stmt!["Condition"] = condition?.DeepClone();
        }

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policy,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy }),
            "NoSuchEntity"));
    }

    /// <summary>
    /// An EventBridge client signing as `role_arn`, once its trust policy has propagated.
    /// </summary>
    private static async Task<AmazonEventBridgeClient> Caller(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;

        Credentials c = default!;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
            }
        }

        var creds = c;
        return ctx.EventsClient(credentials: creds);
    }

    /// <summary>
    /// `fn()` once a just-granted permission is effective; only that denial is waited through.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> fn, string code, string? message = null)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var waiting = err.ErrorCode == code && new[] { null, err.Message }.Contains(message);

                if (!waiting || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn` raises; an unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");

    private static async Task<List<Target>> Targets(AmazonEventBridgeClient events, string rule, string bus)
    {
        var found = new List<Target>();
        string? token = null;
        do
        {
            var page = await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus, NextToken = token });
            found.AddRange(page.Targets ?? []);
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return found;
    }
}
