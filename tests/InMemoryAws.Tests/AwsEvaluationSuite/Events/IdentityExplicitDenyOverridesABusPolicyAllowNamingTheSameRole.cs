// Translated from behavioral/events/check_identity_explicit_deny_overrides_a_bus_policy_allow_naming_the_same_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using EventsTag = Amazon.EventBridge.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.identity-explicit-deny-overrides-a-bus-policy-allow-naming-the-same-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityExplicitDenyOverridesABusPolicyAllowNamingTheSameRole
{
    private const string Check = "identity-explicit-deny-overrides-a-bus-policy-allow-naming-the-same-role";

    private const string Session = "sim2real-behav";

    /// <summary>
    /// An identity-policy explicit Deny on PutEvents refuses a role (AccessDeniedException) even though the
    /// bus policy allows it by ARN; a role without the Deny is admitted, and removing the Deny admits it.
    /// </summary>
    [Test]
    [DisplayName("events.identity-explicit-deny-overrides-a-bus-policy-allow-naming-the-same-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;

        var bus = FidelityContext.UniqueName("sim2real-evb-deny-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = bus,
            Tags = [new EventsTag { Key = "sim2real", Value = Check }],
        })).EventBusArn;
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));
        var source = FidelityContext.UniqueName("sim2real.iddeny.");
        var rule = FidelityContext.UniqueName("sim2real-evb-denyrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)source) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        var (queueUrl, queueArn) = await QueueForRule(ctx, sqs, ruleArn);
        await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }));

        var (plainName, plainArn) = await BareRole(ctx);
        var (deniedName, deniedArn) = await BareRole(ctx);
        JsonNode? deny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "events:PutEvents", ["Resource"] = busArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = deniedName, PolicyName = "deny", PolicyDocument = Dumps(deny) });
        ctx.OnCleanup(() => DeleteRolePolicyIfPresent(iam, deniedName, "deny"));

        await PutBusPolicy(
            events,
            bus,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "AllowBothRoles",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = new JsonArray(plainArn, deniedArn) },
                    ["Action"] = "events:PutEvents",
                    ["Resource"] = busArn,
                }),
            });
        ctx.OnCleanup(
            () => events.RemovePermissionAsync(new Amazon.EventBridge.Model.RemovePermissionRequest { EventBusName = bus, RemoveAllPermissions = true }));

        var plain = ctx.EventsClient(credentials: await Assume(ctx, plainArn));
        var denied = ctx.EventsClient(credentials: await Assume(ctx, deniedArn));

        var marker = FidelityContext.UniqueName("plain-");
        var resp = await PutUntilAdmitted(plain, Entry(bus, source, marker), timeoutS: 90.0);
        Ensure(resp.FailedEntryCount == 0, $"the plain role's PutEvents reported {Py.Repr((resp.Entries ?? []))}");
        await AwaitMarker(sqs, queueUrl, marker, timeoutS: 60.0);

        var (code, message, refused) = await PutUntilRefused(
            denied,
            m => Entry(bus, source, m),
            () => FidelityContext.UniqueName("refused-"),
            timeoutS: 90.0);
        Ensure(code == "AccessDeniedException", $"PutEvents by the role with an identity Deny gave {Py.Repr(code)}");
        Ensure(message == ExplicitDenyMessage(ctx, deniedName, busArn), $"refusal message was {Py.Repr(message)}");

        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = deniedName, PolicyName = "deny" });
        var restored = FidelityContext.UniqueName("restored-");
        resp = await PutUntilAdmitted(denied, Entry(bus, source, restored), timeoutS: 120.0);
        Ensure(resp.FailedEntryCount == 0, $"PutEvents after removing the Deny reported {Py.Repr((resp.Entries ?? []))}");
        var seen = await DrainUntil(sqs, queueUrl, restored, timeoutS: 60.0);
        Ensure(!seen.Any(x => Py.Equal(x, refused)), "the event of the refused PutEvents reached the rule's queue");
    }

    private static async Task DeleteRolePolicyIfPresent(AmazonIdentityManagementServiceClient iam, string role, string policy)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static string ExplicitDenyMessage(FidelityContext ctx, string roleName, string busArn)
    {
        return $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:PutEvents on resource: {busArn} with an explicit deny in an identity-based policy";
    }

    private static PutEventsRequestEntry Entry(string bus, string source, string marker)
    {
        return new PutEventsRequestEntry
        {
            EventBusName = bus,
            Source = source,
            DetailType = "sim2real-policy",
            Detail = Dumps(new JsonObject { ["marker"] = marker }),
        };
    }

    /// <summary>
    /// PutPermission, retried while a just-created role is not yet a resolvable principal.
    /// </summary>
    private static async Task PutBusPolicy(AmazonEventBridgeClient events, string bus, JsonNode? policy, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await events.PutPermissionAsync(new PutPermissionRequest { EventBusName = bus, Policy = Dumps(policy) });
                return;
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.Message != "Policy contains an invalid principal" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// A role the account may assume, with no identity policy of any kind.
    /// </summary>
    private static async Task<(string, string)> BareRole(FidelityContext ctx)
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

    /// <summary>
    /// PutEvents until a just-changed policy admits the call (policy propagation).
    /// </summary>
    private static async Task<PutEventsResponse> PutUntilAdmitted(AmazonEventBridgeClient client, PutEventsRequestEntry entry, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await client.PutEventsAsync(new PutEventsRequest { Entries = [entry] });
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

        throw Fail($"PutEvents was never admitted: {last?.Message}");
    }

    /// <summary>
    /// PutEvents, each attempt with a fresh marker, until a just-attached Deny is in force. Returns the
    /// refusal's code and message and the marker of the refused attempt.
    /// </summary>
    private static async Task<(string, string, string)> PutUntilRefused(AmazonEventBridgeClient client, Func<string, PutEventsRequestEntry> makeEntry, Func<string> newMarker, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            var marker = newMarker();

            try
            {
                await client.PutEventsAsync(new PutEventsRequest { Entries = [makeEntry(marker)] });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode != "UnrecognizedClientException")
                {
                    return (err.ErrorCode, err.Message, marker);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"the identity Deny never took effect within {timeoutS}s; PutEvents kept succeeding");
    }

    private static async Task<(string, string)> QueueForRule(FidelityContext ctx, AmazonSQSClient sqs, string ruleArn)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-evb-q-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var arn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string>
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = arn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
                    }),
                }),
            },
        });
        return (url, arn);
    }

    /// <summary>
    /// Every marker received until `marker` arrives; fails if it never does.
    /// </summary>
    private static async Task<HashSet<JsonNode?>> DrainUntil(AmazonSQSClient sqs, string url, string marker, double timeoutS)
    {
        var seen = new HashSet<JsonNode?>();
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
            })).Messages ?? []))
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                seen.Add(JsonNode.Parse(m.Body)?["detail"]?["marker"]);
            }

            if (seen.Any(x => Py.Equal(x, marker)))
            {
                return seen;
            }
        }

        throw Fail($"marker {Py.Repr(marker)} never arrived; saw {Py.Repr(seen.Select(x => $"{x}").Order(StringComparer.Ordinal).ToList())}");
    }

    private static async Task<JsonNode?> AwaitMarker(AmazonSQSClient sqs, string url, string marker, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
            })).Messages ?? []))
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                var body = JsonNode.Parse(m.Body);

                if (Py.Equal(body?["detail"]?["marker"], marker))
                {
                    return body;
                }
            }
        }

        throw Fail($"event {Py.Repr(marker)} was never delivered to the rule's queue in {timeoutS}s");
    }
}
