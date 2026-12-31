// Translated from behavioral/events/check_put_targets_with_role_arn_denied_without_iam_pass_role_until_granted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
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

/// <summary>events.put-targets-with-role-arn-denied-without-iam-pass-role-until-granted</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsWithRoleArnDeniedWithoutIamPassRoleUntilGranted
{
    private const string Check = "put-targets-with-role-arn-denied-without-iam-pass-role-until-granted";

    private const string Session = "sim2real-behav";

    /// <summary>
    /// Without iam:PassRole, PutTargets with a RoleArn is refused with AccessDenied naming PassRole on that
    /// role and stores nothing, while a role-less target attaches; once PassRole on exactly that role is
    /// granted, the role-bearing PutTargets succeeds and reads back with the role.
    /// </summary>
    [Test]
    [DisplayName("events.put-targets-with-role-arn-denied-without-iam-pass-role-until-granted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;

        var bus = FidelityContext.UniqueName("sim2real-evb-src-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = [new EventsTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));
        var dest = FidelityContext.UniqueName("sim2real-evb-dst-");
        var destArn = (await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = dest,
            Tags = [new EventsTag { Key = "sim2real", Value = Check }],
        })).EventBusArn;
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = dest }));

        var rule = FidelityContext.UniqueName("sim2real-evb-passrule-");
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)FidelityContext.UniqueName("sim2real.pass.")) }),
        });
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        ctx.OnCleanup(() => RemoveAllTargets(events, rule, bus));

        var targetRoleName = FidelityContext.UniqueName("sim2real-evb-tgt-");
        var targetRoleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = targetRoleName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = targetRoleName }));

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-evb-q-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (callerName, callerArn) = await CallerRole(ctx);
        JsonNode? basePolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("events:PutTargets", "events:RemoveTargets", "events:ListTargetsByRule"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = callerName, PolicyName = "scoped", PolicyDocument = Dumps(basePolicy) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = callerName, PolicyName = "scoped" }));
        var caller = ctx.EventsClient(credentials: await Assume(ctx, callerArn));

        // Positive control: the caller CAN put targets (waits out IAM propagation of its policy).
        var resp = await UntilAllowed(
            () => caller.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "queue", Arn = queueArn }],
            }),
            timeoutS: 90.0);
        Ensure(resp.FailedEntryCount == 0, $"role-less PutTargets reported failures {Py.Repr((resp.FailedEntries ?? []))}");

        var busTarget = new Target { Id = "bus", Arn = destArn, RoleArn = targetRoleArn };
        var (code, message) = await Error(() => caller.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [busTarget],
        }));
        Ensure(code == "AccessDeniedException", $"PutTargets with a RoleArn and no iam:PassRole gave {Py.Repr(code)}");
        var expected = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{callerName}/{Session} is not authorized to perform: iam:PassRole on resource: {targetRoleArn} because no identity-based policy allows the iam:PassRole action";
        Ensure(message == expected, $"PassRole refusal message was {Py.Repr(message)}");

        var ids = (((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? []).Select(t => t.Id)).Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["queue"]), $"after the refused PutTargets the rule's targets were {Py.Repr(ids)}");

        var granted = JsonNode.Parse(Dumps(basePolicy));
        granted!["Statement"]!.AsArray().Add(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:PassRole", ["Resource"] = targetRoleArn });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = callerName, PolicyName = "scoped", PolicyDocument = Dumps(granted) });

        resp = await UntilAllowed(
            () => caller.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [busTarget] }),
            timeoutS: 90.0);
        Ensure(resp.FailedEntryCount == 0, $"PutTargets after granting PassRole reported {Py.Repr((resp.FailedEntries ?? []))}");
        var stored = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? []).ToDictionary(t => t.Id, t => t);
        Ensure(
            stored.Keys.Order(StringComparer.Ordinal).ToList().SequenceEqual(["bus", "queue"]),
            $"targets after the grant were {Py.Repr(stored.Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            stored["bus"].Arn == destArn && stored["bus"].RoleArn == targetRoleArn,
            $"bus target read back as Arn={Py.Repr(stored["bus"].Arn)} RoleArn={Py.Repr(stored["bus"].RoleArn)}");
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

        throw Fail($"the caller's policy never took effect: {last?.Message}");
    }

    private static async Task<(string, string)> CallerRole(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-evb-caller-");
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

    private static async Task RemoveAllTargets(AmazonEventBridgeClient events, string rule, string bus)
    {
        var ids = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? []).Select(t => t.Id).ToList();

        if (ids.Count > 0)
        {
            await events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ids });
        }
    }
}
