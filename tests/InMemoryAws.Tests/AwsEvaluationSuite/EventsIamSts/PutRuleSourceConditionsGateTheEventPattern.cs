// Translated from behavioral/events__iam__sts/check_put_rule_source_conditions_gate_the_event_pattern.py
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

/// <summary>events__iam__sts.put-rule-source-conditions-gate-the-event-pattern</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleSourceConditionsGateTheEventPattern
{
    private const string Check = "put-rule-source-conditions-gate-the-event-pattern";

    private const string Session = "sim2real-behav";
    // A session token AssumeRole just minted can be refused for a few seconds.
    private static readonly (string, string) TokenNotYetValid = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// A Null events:source condition on PutRule refuses a pattern with no source field and admits one that
    /// has it; a ForAllValues:StringEquals condition further limits that source.
    /// </summary>
    [Test]
    [DisplayName("events__iam__sts.put-rule-source-conditions-gate-the-event-pattern")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;

        var bus = FidelityContext.UniqueName("sim2real-behav-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var (nullRole, nullRoleArn) = await Role(
            ctx,
            iam,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:PutRule",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["Null"] = new JsonObject { ["events:source"] = "false" } },
                }),
            });
        var nullClient = ctx.EventsClient(credentials: await Assume(ctx, nullRoleArn));

        // --- the Null condition admits a pattern that has a source, proving the policy is in force. ---
        var sourcedRule = FidelityContext.UniqueName("sim2real-behav-rule-");
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = sourcedRule, EventBusName = bus }));
        var source = FidelityContext.UniqueName("sim2real.");
        await UntilAdmitted(
            () => nullClient.PutRuleAsync(new PutRuleRequest
            {
                Name = sourcedRule,
                EventBusName = bus,
                EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)source) }),
            }),
            Denied(ctx, nullRole, bus, sourcedRule));
        var described = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = sourcedRule, EventBusName = bus });
        Ensure(
            Py.Equal(JsonNode.Parse(described.EventPattern), new JsonObject { ["source"] = new JsonArray((JsonNode?)source) }),
            $"the admitted rule's pattern was {Py.Repr(described.EventPattern)}");

        // --- the same condition refuses a pattern that has no source field, and nothing is created. ---
        var sourcelessRule = FidelityContext.UniqueName("sim2real-behav-rule-");
        ctx.OnCleanup(() => DeleteRuleIfPresent(events, sourcelessRule, bus));
        var noSourceDenied = Denied(ctx, nullRole, bus, sourcelessRule);
        var (code, message) = await Error(() => nullClient.PutRuleAsync(new PutRuleRequest
        {
            Name = sourcelessRule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["detail-type"] = new JsonArray((JsonNode?)"sim2real.detail") }),
        }));
        Ensure(noSourceDenied == (code, message), $"the sourceless PutRule gave {Py.Repr(code)} {Py.Repr(message)}");
        var (absentCode, absentMessage) = await Error(() => events.DescribeRuleAsync(new DescribeRuleRequest
        {
            Name = sourcelessRule,
            EventBusName = bus,
        }));
        Ensure(
            (absentCode, absentMessage) == ("ResourceNotFoundException", $"Rule {sourcelessRule} does not exist on EventBus {bus}."),
            $"the refused PutRule must create no rule; DescribeRule gave {Py.Repr(absentCode)} {Py.Repr(absentMessage)}");

        // --- a ForAllValues:StringEquals condition restricts PutRule to that one source value. ---
        var allowedSource = FidelityContext.UniqueName("sim2real.");
        var otherSource = FidelityContext.UniqueName("sim2real.");
        var (eqRole, eqRoleArn) = await Role(
            ctx,
            iam,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:PutRule",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["ForAllValues:StringEquals"] = new JsonObject { ["events:source"] = allowedSource } },
                }),
            });
        var eqClient = ctx.EventsClient(credentials: await Assume(ctx, eqRoleArn));

        var eqRule = FidelityContext.UniqueName("sim2real-behav-rule-");
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = eqRule, EventBusName = bus }));
        await UntilAdmitted(
            () => eqClient.PutRuleAsync(new PutRuleRequest
            {
                Name = eqRule,
                EventBusName = bus,
                EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)allowedSource) }),
            }),
            Denied(ctx, eqRole, bus, eqRule));
        described = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = eqRule, EventBusName = bus });
        Ensure(
            Py.Equal(JsonNode.Parse(described.EventPattern), new JsonObject { ["source"] = new JsonArray((JsonNode?)allowedSource) }),
            $"the allowed-source rule's pattern was {Py.Repr(described.EventPattern)}");

        var otherRule = FidelityContext.UniqueName("sim2real-behav-rule-");
        ctx.OnCleanup(() => DeleteRuleIfPresent(events, otherRule, bus));
        var otherSourceDenied = Denied(ctx, eqRole, bus, otherRule);
        (code, message) = await Error(() => eqClient.PutRuleAsync(new PutRuleRequest
        {
            Name = otherRule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)otherSource) }),
        }));
        Ensure(otherSourceDenied == (code, message), $"the other-source PutRule gave {Py.Repr(code)} {Py.Repr(message)}");
        (absentCode, absentMessage) = await Error(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = otherRule, EventBusName = bus }));
        Ensure(
            (absentCode, absentMessage) == ("ResourceNotFoundException", $"Rule {otherRule} does not exist on EventBus {bus}."),
            $"the refused PutRule must create no rule; DescribeRule gave {Py.Repr(absentCode)} {Py.Repr(absentMessage)}");
    }

    /// <summary>
    /// The (code, message) PutRule of `rule` on `bus` is refused with for the role's session.
    /// </summary>
    private static (string, string) Denied(FidelityContext ctx, string role, string bus, string rule)
    {
        return ("AccessDeniedException", $"User: arn:aws:sts::{ctx.Account}:assumed-role/{role}/{Session} is not authorized to perform: events:PutRule on resource: arn:aws:events:{ctx.Region}:{ctx.Account}:rule/{bus}/{rule} because no identity-based policy allows the events:PutRule action");
    }

    /// <summary>
    /// A role the account may assume, carrying exactly `policy` as its one inline policy.
    /// </summary>
    private static async Task<(string, string)> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? policy)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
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

    /// <summary>
    /// Credentials for `role_arn`, retrying only the refusal a not-yet-propagated trust policy gives.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double timeoutS = 60.0)
    {
        var sts = ctx.Sts;
        var caller = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var unpropagated = ("AccessDenied", $"User: {caller} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (unpropagated != (err.ErrorCode, err.Message) || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails. A
    /// just-minted session token can be refused as unrecognized for a few seconds; that is retried, never
    /// returned.
    /// </summary>
    private static async Task<(string, string)> Error<T>(Func<Task<T>> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (TokenNotYetValid == (err.ErrorCode, err.Message) && FidelityTime.Monotonic() < deadline)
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
    /// Retry fn() while a just-attached identity policy propagates: only `denied` or a not-yet-valid
    /// session token is retried.
    /// </summary>
    private static async Task<PutRuleResponse> UntilAdmitted(Func<Task<PutRuleResponse>> fn, (string, string) denied, double timeoutS = 90.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (!new[] { denied, TokenNotYetValid }.Contains((err.ErrorCode, err.Message)))
                {
                    throw;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the role's identity policy never admitted the call in {timeoutS}s: {exc.Message}", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// Teardown for a rule a refused PutRule must not have created.
    /// </summary>
    private static async Task DeleteRuleIfPresent(AmazonEventBridgeClient events, string name, string bus)
    {
        try
        {
            await events.DescribeRuleAsync(new DescribeRuleRequest { Name = name, EventBusName = bus });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "ResourceNotFoundException")
            {
                return;
            }

            throw;
        }

        await events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus });
    }
}
