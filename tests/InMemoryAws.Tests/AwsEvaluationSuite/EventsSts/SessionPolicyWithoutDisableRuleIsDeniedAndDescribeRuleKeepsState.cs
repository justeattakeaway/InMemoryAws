// Translated from behavioral/events__sts/check_session_policy_without_disable_rule_is_denied_and_describe_rule_keeps_state.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSts;

/// <summary>events__sts.session-policy-without-disable-rule-is-denied-and-describe-rule-keeps-state</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionPolicyWithoutDisableRuleIsDeniedAndDescribeRuleKeepsState
{
    private const string Check = "session-policy-without-disable-rule-is-denied-and-describe-rule-keeps-state";

    private const string Narrow = "sim2real-narrow";
    private const string Full = "sim2real-full";

    /// <summary>
    /// An AssumeRole session policy that omits events:DisableRule denies it even though the role allows it;
    /// DescribeRule keeps reporting ENABLED until a session the policy permits disables it.
    /// </summary>
    [Test]
    [DisplayName("events__sts.session-policy-without-disable-rule-is-denied-and-describe-rule-keeps-state")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;
        List<IamTag> tag = [new IamTag { Key = "sim2real", Value = Check }];

        var bus = FidelityContext.UniqueName("sim2real-xsvc-sess-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = EventsTags(tag) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), "ResourceNotFoundException"));
        var rule = FidelityContext.UniqueName("sim2real-xsvc-sess-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = "ENABLED",
            Tags = EventsTags(tag),
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)"sim2real.session") }),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), "ResourceNotFoundException"));

        var partition = ruleArn.Split(":").ToList()[1];
        var role = FidelityContext.UniqueName("sim2real-xsvc-sess-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = tag })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "rule-switch",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("events:DescribeRule", "events:EnableRule", "events:DisableRule"),
                    ["Resource"] = ruleArn,
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "rule-switch" }),
            "NoSuchEntity"));

        JsonNode? narrowPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("events:DescribeRule", "events:EnableRule"),
                ["Resource"] = ruleArn,
            }),
        };
        var narrow = await Assume(ctx, roleArn, Narrow, narrowPolicy?.DeepClone());
        var full = await Assume(ctx, roleArn, Full, null);
        var (narrowEvents, narrowSts) = Clients(ctx, narrow.Credentials);
        var (fullEvents, fullSts) = Clients(ctx, full.Credentials);

        var narrowArn = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{Narrow}";
        var who = (await narrowSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            (narrow.AssumedRoleUser.Arn, who) == (narrowArn, narrowArn),
            "the narrow session's AssumedRoleUser and caller identity do not both name the role session");

        Ensure(await State(narrowEvents, rule, bus) == "ENABLED", "the new rule did not read ENABLED");
        var (code, message) = await Refusal(() => narrowEvents.DisableRuleAsync(new DisableRuleRequest { Name = rule, EventBusName = bus }));
        Ensure(code == "AccessDeniedException", $"DisableRule outside the session policy was answered with code {Py.Repr(code)}");
        Ensure(
            message.StartsWith("User: ", StringComparison.Ordinal) && message.Contains(" is not authorized to perform: events:DisableRule on resource: ", StringComparison.Ordinal) && message.EndsWith(" because no session policy allows the events:DisableRule action", StringComparison.Ordinal),
            "the DisableRule refusal does not say no session policy allows events:DisableRule");
        var kept = await State(narrowEvents, rule, bus);
        Ensure(kept == "ENABLED", $"after the denied DisableRule the rule reads {Py.Repr(kept)}");

        await fullEvents.DisableRuleAsync(new DisableRuleRequest { Name = rule, EventBusName = bus });
        var off = await Settled(fullEvents, rule, bus, "DISABLED");
        Ensure(off == "DISABLED", $"after the permitted DisableRule the rule reads {Py.Repr(off)}");
        Ensure(
            (await fullSts.GetCallerIdentityAsync(
                new GetCallerIdentityRequest())).Arn.EndsWith($"assumed-role/{role}/{Full}", StringComparison.Ordinal),
            "the permitted DisableRule was not made as the session without a session policy");

        await narrowEvents.EnableRuleAsync(new EnableRuleRequest { Name = rule, EventBusName = bus });
        var on = await Settled(events, rule, bus, "ENABLED");
        Ensure(on == "ENABLED", $"after the narrow session's EnableRule the rule reads {Py.Repr(on)}");
    }

    /// <summary>
    /// The (code, message) `fn` is refused with; a success raises, naming what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused but returned {Py.Repr(result)}");

    /// <summary>
    /// STS credentials for `role_arn`, retried while the new role's trust policy propagates.
    /// </summary>
    private static async Task<AssumeRoleResponse> Assume(FidelityContext ctx, string roleArn, string session, JsonNode? policy)
    {
        var sts = ctx.Sts;
        var kw = Truthy(policy) ? new AssumeRoleRequest { Policy = Dumps(policy) } : new AssumeRoleRequest();

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = session;
                    }));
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

        throw Fail("unreachable");
    }

    private static (AmazonEventBridgeClient, AmazonSecurityTokenServiceClient) Clients(FidelityContext ctx, Credentials creds)
    {
        var keys = creds;
        return (ctx.EventsClient(credentials: keys), ctx.StsClient(credentials: keys));
    }

    /// <summary>
    /// The rule's State, retried while a just-minted session is not yet recognized or allowed.
    /// </summary>
    private static async Task<string> State(AmazonEventBridgeClient events, string rule, string bus)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus })).State.Value;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("UnrecognizedClientException" or "AccessDeniedException") || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// DescribeRule's State polled until it reads `want` or the bounded wait ends.
    /// </summary>
    private static async Task<string> Settled(AmazonEventBridgeClient events, string rule, string bus, string want)
    {
        var deadline = FidelityTime.Monotonic() + 30;

        while (true)
        {
            var state = await State(events, rule, bus);

            if (state == want || FidelityTime.Monotonic() > deadline)
            {
                return state;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
