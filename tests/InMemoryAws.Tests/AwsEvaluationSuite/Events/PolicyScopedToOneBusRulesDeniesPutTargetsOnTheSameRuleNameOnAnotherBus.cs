// Translated from behavioral/events/check_policy_scoped_to_one_bus_rules_denies_put_targets_on_the_same_rule_name_on_another_bus.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.policy-scoped-to-one-bus-rules-denies-put-targets-on-the-same-rule-name-on-another-bus</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyScopedToOneBusRulesDeniesPutTargetsOnTheSameRuleNameOnAnotherBus
{
    private const string Check = "policy-scoped-to-one-bus-rules-denies-put-targets-on-the-same-rule-name-on-another-bus";

    private const string Session = "sim2real-behav";

    /// <summary>
    /// Same-named rules on two buses are distinct IAM resources (rule/&lt;bus&gt;/&lt;name&gt;): a role
    /// allowed PutTargets only on busA's rules succeeds there and gets AccessDenied naming busB's rule ARN,
    /// leaving busB's rule with no target.
    /// </summary>
    [Test]
    [DisplayName("events.policy-scoped-to-one-bus-rules-denies-put-targets-on-the-same-rule-name-on-another-bus")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var busA = FidelityContext.UniqueName("sim2real-evb-a-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = busA, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = busA }));
        var busB = FidelityContext.UniqueName("sim2real-evb-b-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = busB, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = busB }));

        var rule = FidelityContext.UniqueName("sim2real-evb-same-");
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)FidelityContext.UniqueName("sim2real.scope.")) });
        var arnA = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = busA, EventPattern = pattern })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = busA }));
        var arnB = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = busB, EventPattern = pattern })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = busB }));
        Ensure(
            arnA == $"arn:aws:events:{ctx.Region}:{ctx.Account}:rule/{busA}/{rule}",
            $"busA's rule ARN has the shape {Py.Repr(arnA.Replace(ctx.Account, "<account>", StringComparison.Ordinal))}");
        Ensure(
            arnB == $"arn:aws:events:{ctx.Region}:{ctx.Account}:rule/{busB}/{rule}",
            $"busB's rule ARN has the shape {Py.Repr(arnB.Replace(ctx.Account, "<account>", StringComparison.Ordinal))}");

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-evb-q-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await Role(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:PutTargets",
                    ["Resource"] = $"arn:aws:events:{ctx.Region}:{ctx.Account}:rule/{busA}/*",
                }),
            });
        var scoped = ctx.EventsClient(credentials: await Assume(ctx, roleArn));
        List<Target> target = [new Target { Id = "q", Arn = queueArn }];

        var resp = await UntilAllowed(
            () => scoped.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = busA, Targets = target }),
            timeoutS: 90.0);
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = busA, Ids = ["q"] }));
        Ensure(resp.FailedEntryCount == 0, $"PutTargets on busA's rule reported {Py.Repr((resp.FailedEntries ?? []))}");

        var (code, message) = await Error(() => scoped.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = busB, Targets = target }));
        Ensure(code == "AccessDeniedException", $"PutTargets on the same rule name on busB gave {Py.Repr(code)}");
        var expected = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:PutTargets on resource: {arnB} because no identity-based policy allows the events:PutTargets action";
        Ensure(message == expected, $"PutTargets refusal message was {Py.Repr(message)}");

        var onA = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = busA })).Targets ?? []).Select(t => t.Arn).ToList();
        var onB = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = busB })).Targets ?? []);
        Ensure(onA.SequenceEqual([queueArn]), $"busA's rule lists {onA.Count} target(s), expected exactly the queue");
        Ensure(Py.Equal(onB, Array.Empty<object>()), $"busB's rule gained {onB.Count} target(s) from a refused PutTargets");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails. A
    /// just-minted session token can be refused as unrecognized for a few seconds; that is retried, never
    /// returned.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<PutTargetsResponse>> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            PutTargetsResponse result = default!;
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
    /// Retry fn past AccessDeniedException while a just-written IAM policy propagates.
    /// </summary>
    private static async Task<PutTargetsResponse> UntilAllowed(Func<Task<PutTargetsResponse>> fn, double timeoutS)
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

        throw Fail($"the role's policy never took effect: {last?.Message}");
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
