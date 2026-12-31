// Translated from behavioral/events/check_bus_policy_role_statement_admits_put_events_but_account_statement_leaves_bare_role_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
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

/// <summary>events.bus-policy-role-statement-admits-put-events-but-account-statement-leaves-bare-role-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class BusPolicyRoleStatementAdmitsPutEventsButAccountStatementLeavesBareRoleDenied
{
    private const string Check = "bus-policy-role-statement-admits-put-events-but-account-statement-leaves-bare-role-denied";

    private const string Session = "sim2real-behav";

    /// <summary>
    /// On a bus whose policy allows one role by ARN and the account, a role with no identity policy named
    /// by ARN can PutEvents and its event is delivered, while the other stays AccessDenied: an account
    /// principal only delegates to the account's IAM policies.
    /// </summary>
    [Test]
    [DisplayName("events.bus-policy-role-statement-admits-put-events-but-account-statement-leaves-bare-role-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-evb-pol-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = bus,
            Tags = [new EventsTag { Key = "sim2real", Value = Check }],
        })).EventBusArn;
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var source = FidelityContext.UniqueName("sim2real.polrole.");
        var rule = FidelityContext.UniqueName("sim2real-evb-polrule-");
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

        var (namedName, namedArn) = await BareRole(ctx);
        var (otherName, otherArn) = await BareRole(ctx);
        var namedEvents = ctx.EventsClient(credentials: await Assume(ctx, namedArn));
        var otherEvents = ctx.EventsClient(credentials: await Assume(ctx, otherArn));

        // Before any bus policy: an unpermissioned role is refused, naming the missing identity grant.
        var (code, message) = await Error(() => namedEvents.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, source, "pre")] }));
        Ensure(code == "AccessDeniedException", $"PutEvents by a role with no policy gave {Py.Repr(code)}");
        Ensure(message == NoIdentityMessage(ctx, namedName, busArn), $"PutEvents refusal message was {Py.Repr(message)}");

        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "AllowNamedRole",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = namedArn },
                    ["Action"] = "events:PutEvents",
                    ["Resource"] = busArn,
                },
                new JsonObject
                {
                    ["Sid"] = "AllowOwnAccount",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = "events:PutEvents",
                    ["Resource"] = busArn,
                }),
        };
        await PutBusPolicy(events, bus, policy?.DeepClone());
        ctx.OnCleanup(
            () => events.RemovePermissionAsync(new Amazon.EventBridge.Model.RemovePermissionRequest { EventBusName = bus, RemoveAllPermissions = true }));
        var stored = JsonNode.Parse((await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus })).Policy);
        Ensure(
            (stored!["Statement"]!.AsArray().Select(s => s!["Sid"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToList()).SequenceEqual([
                "AllowNamedRole",
                "AllowOwnAccount",
            ]),
            $"bus policy read back with statements {Py.Repr(stored!["Statement"]!.AsArray().Select(s => s?["Sid"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToList())}");

        var marker = FidelityContext.UniqueName("named-");
        var resp = await PutUntilAdmitted(namedEvents, Entry(bus, source, marker), timeoutS: 90.0);
        Ensure(resp.FailedEntryCount == 0, $"admitted PutEvents reported failed entries {Py.Repr((resp.Entries ?? []))}");
        var delivered = await AwaitMarker(sqs, queueUrl, marker, timeoutS: 60.0);
        Ensure(Py.Equal(delivered!["source"], source), $"delivered event source was {Py.Repr(delivered!["source"])}");

        // The policy document is live (its first statement just admitted a call), so its account
        // statement is live too: the unpermissioned role must still be refused, with the same reason.
        var otherMarker = FidelityContext.UniqueName("other-");
        (code, message) = await Error(() => otherEvents.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, source, otherMarker)] }));
        Ensure(code == "AccessDeniedException", $"PutEvents by a role the bus policy grants only through its account statement gave {Py.Repr(code)}");
        Ensure(message == NoIdentityMessage(ctx, otherName, busArn), $"refusal message under the account statement was {Py.Repr(message)}");

        // Barrier: a second admitted event arrives after the refused one was attempted.
        var marker2 = FidelityContext.UniqueName("named2-");
        await namedEvents.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, source, marker2)] });
        var seen = await DrainUntil(sqs, queueUrl, marker2, timeoutS: 60.0);
        Ensure(!seen.Any(x => Py.Equal(x, otherMarker)), "the refused role's event reached the rule's queue");
    }

    private static string NoIdentityMessage(FidelityContext ctx, string roleName, string busArn)
    {
        return $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:PutEvents on resource: {busArn} because no identity-based policy allows the events:PutEvents action";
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
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails. A
    /// just-minted session token can be refused as unrecognized for a few seconds; that is retried, never
    /// returned.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<PutEventsResponse>> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            PutEventsResponse result = default!;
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
    /// PutEvents until the freshly attached bus policy admits the call (policy propagation).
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

        throw Fail($"the bus policy statement naming the role never admitted it: {last?.Message}");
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
