// Translated from behavioral/events__iam__sts/check_put_rule_arn_as_policy_resource_admits_its_rule_and_denies_a_sibling.py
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
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsIamSts;

/// <summary>events__iam__sts.put-rule-arn-as-policy-resource-admits-its-rule-and-denies-a-sibling</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleArnAsPolicyResourceAdmitsItsRuleAndDeniesASibling
{
    private const string Check = "put-rule-arn-as-policy-resource-admits-its-rule-and-denies-a-sibling";

    private const string Session = "rule-arn-reader";
    // A just-minted session token or just-written policy is not honoured everywhere at once.
    private static readonly HashSet<string> NotYet = new HashSet<string> { "AccessDeniedException", "UnrecognizedClientException" };
    private static readonly string Pattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)"sim2real.rule-arn-scope") });

    /// <summary>
    /// The RuleArn PutRule returns is the resource IAM authorizes: a policy naming it admits that rule and
    /// refuses a sibling rule on the same bus until the sibling's own returned ARN is added.
    /// </summary>
    [Test]
    [DisplayName("events__iam__sts.put-rule-arn-as-policy-resource-admits-its-rule-and-denies-a-sibling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;
        List<IamTag> tag = [new IamTag { Key = "sim2real", Value = Check }];

        var bus = FidelityContext.UniqueName("sim2real-xsvc-arnbus");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = EventsTags(tag) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), "ResourceNotFoundException"));
        var partition = busArn.Split(":").ToList()[1];

        var owned = FidelityContext.UniqueName("sim2real-xsvc-owned");
        var sibling = FidelityContext.UniqueName("sim2real-xsvc-sibling");
        var ownedArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = owned,
            EventBusName = bus,
            EventPattern = Pattern,
            State = "DISABLED",
            Tags = EventsTags(tag),
        })).RuleArn;
        ctx.OnCleanup(Teardown(
            () => events.DeleteRuleAsync(new DeleteRuleRequest { Name = owned, EventBusName = bus }),
            "ResourceNotFoundException"));
        var siblingArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = sibling,
            EventBusName = bus,
            EventPattern = Pattern,
            State = "DISABLED",
            Tags = EventsTags(tag),
        })).RuleArn;
        ctx.OnCleanup(Teardown(
            () => events.DeleteRuleAsync(new DeleteRuleRequest { Name = sibling, EventBusName = bus }),
            "ResourceNotFoundException"));

        var prefix = $"arn:{partition}:events:{ctx.Region}:{ctx.Account}:rule/{bus}/";
        Ensure(ownedArn == prefix + owned, $"PutRule returned {Py.Repr(ownedArn)}, not the bus-qualified rule ARN");
        Ensure(siblingArn == prefix + sibling, $"PutRule returned {Py.Repr(siblingArn)} for the sibling rule");

        var role = FidelityContext.UniqueName("sim2real-xsvc-rulearn");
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
        await AllowDescribe(iam, role, new JsonArray((JsonNode?)ownedArn));
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "describe-rules" }),
            "NoSuchEntity"));

        var reader = await SessionClient(ctx, roleArn);
        var seen = await OnceEffective(() => reader.DescribeRuleAsync(new DescribeRuleRequest { Name = owned, EventBusName = bus }));
        Ensure(seen.Arn == ownedArn, $"DescribeRule through the policy gave Arn {Py.Repr(seen.Arn)}");
        Ensure(seen.EventBusName == bus, $"DescribeRule gave EventBusName {Py.Repr(seen.EventBusName)}");

        var got = await Refused(() => reader.DescribeRuleAsync(new DescribeRuleRequest { Name = sibling, EventBusName = bus }));
        var sessionArn = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{Session}";
        Ensure(
            got == ("AccessDeniedException", $"User: {sessionArn} is not authorized to perform: events:DescribeRule on resource: {siblingArn} because no identity-based policy allows the events:DescribeRule action"),
            $"DescribeRule of the sibling rule outside the policy gave {Py.Repr(got)}");

        var still = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = sibling, EventBusName = bus });
        Ensure(still.Arn == siblingArn, $"the sibling rule read by its owner gave {Py.Repr(still.Arn)}");

        await AllowDescribe(iam, role, new JsonArray(ownedArn, siblingArn));
        var admitted = await OnceEffective(() => reader.DescribeRuleAsync(new DescribeRuleRequest { Name = sibling, EventBusName = bus }));
        Ensure(admitted.Arn == siblingArn, $"once its returned ARN is in the policy the sibling read gave {Py.Repr(admitted.Arn)}");
    }

    /// <summary>
    /// Replace the role's one inline policy with events:DescribeRule on exactly `rule_arns`.
    /// </summary>
    private static async Task AllowDescribe(AmazonIdentityManagementServiceClient iam, string role, JsonNode? ruleArns)
    {
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "events:DescribeRule",
                ["Resource"] = ruleArns?.DeepClone(),
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "describe-rules", PolicyDocument = Dumps(doc) });
    }

    /// <summary>
    /// An EventBridge client for a session of `role_arn`, retrying only trust propagation.
    /// </summary>
    private static async Task<AmazonEventBridgeClient> SessionClient(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;

        Credentials cred = default!;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                cred = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        return ctx.EventsClient(credentials: cred);
    }

    /// <summary>
    /// `call()` after a new session and its policy take effect; waits only through those codes.
    /// </summary>
    private static async Task<DescribeRuleResponse> OnceEffective(Func<Task<DescribeRuleResponse>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (!NotYet.Contains(exc.ErrorCode) || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// `(code, message)` of the error `call()` raises; a success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, got => $"the call was expected to be refused but returned {Py.Repr(got)}");
}
