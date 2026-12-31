// Translated from behavioral/events/check_resource_tag_condition_scopes_disable_rule_to_rules_carrying_the_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.resource-tag-condition-scopes-disable-rule-to-rules-carrying-the-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourceTagConditionScopesDisableRuleToRulesCarryingTheTag
{
    private const string Check = "resource-tag-condition-scopes-disable-rule-to-rules-carrying-the-tag";

    private const string Session = "sim2real-behav";
    private const string Tag = "sim2real-team";

    /// <summary>
    /// A role allowed DisableRule only where aws:ResourceTag/sim2real-team is "alpha" disables the alpha
    /// rule, is denied on the beta rule (which stays ENABLED), and succeeds on it once it is retagged
    /// alpha: the decision follows the rule's tags.
    /// </summary>
    [Test]
    [DisplayName("events.resource-tag-condition-scopes-disable-rule-to-rules-carrying-the-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var bus = FidelityContext.UniqueName("sim2real-evb-abac-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)FidelityContext.UniqueName("sim2real.abac.")) });
        var alpha = FidelityContext.UniqueName("sim2real-evb-alpha-");
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = alpha,
            EventBusName = bus,
            EventPattern = pattern,
            Tags = [new EventsTag { Key = Tag, Value = "alpha" }],
        });
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = alpha, EventBusName = bus }));
        var beta = FidelityContext.UniqueName("sim2real-evb-beta-");
        var betaArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = beta,
            EventBusName = bus,
            EventPattern = pattern,
            Tags = [new EventsTag { Key = Tag, Value = "beta" }],
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = beta, EventBusName = bus }));

        var (roleName, roleArn) = await Role(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:DisableRule",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{Tag}"] = "alpha" } },
                }),
            });
        var scoped = ctx.EventsClient(credentials: await Assume(ctx, roleArn));

        await UntilAllowed(() => scoped.DisableRuleAsync(new DisableRuleRequest { Name = alpha, EventBusName = bus }), timeoutS: 90.0);
        var state = (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = alpha, EventBusName = bus })).State.Value;
        Ensure(state == "DISABLED", $"the alpha rule read back {Py.Repr(state)} after the role disabled it");

        var (code, message) = await Error(() => scoped.DisableRuleAsync(new DisableRuleRequest { Name = beta, EventBusName = bus }));
        Ensure(code == "AccessDeniedException", $"DisableRule on the beta-tagged rule gave {Py.Repr(code)}");
        var expected = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:DisableRule on resource: {betaArn} because no identity-based policy allows the events:DisableRule action";
        Ensure(message == expected, $"DisableRule refusal message was {Py.Repr(message)}");
        state = (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = beta, EventBusName = bus })).State.Value;
        Ensure(state == "ENABLED", $"the refused DisableRule left the beta rule {Py.Repr(state)}");

        await events.TagResourceAsync(new TagResourceRequest { ResourceARN = betaArn, Tags = [new EventsTag { Key = Tag, Value = "alpha" }] });
        await UntilAllowed(() => scoped.DisableRuleAsync(new DisableRuleRequest { Name = beta, EventBusName = bus }), timeoutS: 90.0);
        state = (await events.DescribeRuleAsync(new DescribeRuleRequest { Name = beta, EventBusName = bus })).State.Value;
        Ensure(state == "DISABLED", $"after retagging, the beta rule read back {Py.Repr(state)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails. A
    /// just-minted session token can be refused as unrecognized for a few seconds; that is retried, never
    /// returned.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<DisableRuleResponse>> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            DisableRuleResponse result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode == "UnrecognizedClientException" && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(3));
                    continue;
                }

                return (err.ErrorCode, err.Message);
            }

            throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
        }
    }

    /// <summary>
    /// Retry fn past AccessDeniedException while a just-written policy or tag propagates.
    /// </summary>
    private static async Task<DisableRuleResponse> UntilAllowed(Func<Task<DisableRuleResponse>> fn, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("AccessDeniedException" or "UnrecognizedClientException"))
                {
                    throw;
                }

                last = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        throw Fail($"the call was never allowed: {last?.Message}");
    }

    /// <summary>
    /// A role the account may assume, carrying exactly `policy` as its one inline policy.
    /// </summary>
    private static async Task<(string, string)> Role(FidelityContext ctx, JsonNode? policy)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-evb-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "scoped", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scoped" }));
        return (name, arn);
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double timeoutS = 60.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                last = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        throw Fail($"could not assume the check's role in {timeoutS}s: {last?.Message}");
    }
}
