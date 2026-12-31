// Translated from behavioral/events/check_put_rule_role_arn_of_1601_characters_rejected_and_an_unassumable_role_refused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-role-arn-of-1601-characters-rejected-and-an-unassumable-role-refused</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleRoleArnOf1601CharactersRejectedAndAnUnassumableRoleRefused
{
    private const string Check = "put-rule-role-arn-of-1601-characters-rejected-and-an-unassumable-role-refused";

    private static readonly string Pattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)"sim2real.rolearn.check") });

    /// <summary>
    /// PutRule stores a role the events principal can assume, refuses a 1600-character RoleArn naming no
    /// assumable role, and refuses a 1601-character one on length, leaving the rule as it was.
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-role-arn-of-1601-characters-rejected-and-an-unassumable-role-refused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-rule-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        var bus = FidelityContext.UniqueName("sim2real-rolearn-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), "ResourceNotFoundException"));

        var rule = FidelityContext.UniqueName("sim2real-rolearn-rule-");
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), "ResourceNotFoundException"));
        await PutRuleOnceRoleTrusts(ev, rule, bus, roleArn);
        var stored = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(stored.RoleArn == roleArn, $"DescribeRule returned RoleArn {Py.Repr(stored.RoleArn)}, not the role the rule was put with");

        var arnPrefix = $"arn:aws:iam::{ctx.Account}:role/";
        var atLimit = arnPrefix + (new string('p', 1600 - arnPrefix.Length));
        var otherRule = FidelityContext.UniqueName("sim2real-rolearn-none-");
        ctx.OnCleanup(Teardown(
            () => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = otherRule, EventBusName = bus }),
            "ResourceNotFoundException"));
        var got = await Refusal(() => ev.PutRuleAsync(new PutRuleRequest
        {
            Name = otherRule,
            EventBusName = bus,
            EventPattern = Pattern,
            RoleArn = atLimit,
        }));
        Ensure(
            got == ("ValidationException", AssumableMessage(atLimit)),
            $"a 1600-character RoleArn naming no role was answered with {Py.Repr(got)}");
        var absent = await Refusal(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = otherRule, EventBusName = bus }));
        Ensure(
            absent == ("ResourceNotFoundException", $"Rule {otherRule} does not exist on EventBus {bus}."),
            $"the refused PutRule left a readable rule: {Py.Repr(absent)}");

        var pastLimit = atLimit + "p";
        got = await Refusal(() => ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Pattern,
            RoleArn = pastLimit,
        }));
        Ensure(
            got == ("ValidationException", $"1 validation error detected: Value '{pastLimit}' at 'roleArn' failed to satisfy constraint: Member must have length less than or equal to 1600"),
            $"a 1601-character RoleArn was answered with {Py.Repr(got)}");
        var after = await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(after.RoleArn == roleArn, $"the refused update changed the rule's RoleArn to one of {(after.RoleArn ?? "").Length} characters");
    }

    /// <summary>
    /// `(code, message)` of the ClientError `call` raises; a success fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but returned {Py.Repr(answer)}");

    private static string AssumableMessage(string roleArn)
    {
        return $"Provided role '{roleArn}' cannot be assumed by principal 'events.amazonaws.com'.";
    }

    /// <summary>
    /// PutRule naming a freshly created role, retried while the role's trust has not propagated.
    /// </summary>
    private static async Task<PutRuleResponse> PutRuleOnceRoleTrusts(AmazonEventBridgeClient ev, string rule, string bus, string roleArn)
    {
        var delay = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await ev.PutRuleAsync(new PutRuleRequest
                {
                    Name = rule,
                    EventBusName = bus,
                    EventPattern = Pattern,
                    RoleArn = roleArn,
                    Tags = [new EventsTag { Key = "sim2real", Value = Check }],
                });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var propagating = err.ErrorCode == "ValidationException" && err.Message == AssumableMessage(roleArn);

                if (!propagating || attempt == 9)
                {
                    throw;
                }
            }

            // IAM exposes no signal for when a new trust policy takes effect
            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 20.0);
        }

        throw Fail("unreachable");
    }
}
