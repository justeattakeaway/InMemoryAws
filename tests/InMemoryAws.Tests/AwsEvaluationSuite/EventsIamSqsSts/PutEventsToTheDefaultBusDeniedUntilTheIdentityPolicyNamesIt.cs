// Translated from behavioral/events__iam__sqs__sts/check_put_events_to_the_default_bus_denied_until_the_identity_policy_names_it.py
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
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsIamSqsSts;

/// <summary>events__iam__sqs__sts.put-events-to-the-default-bus-denied-until-the-identity-policy-names-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsToTheDefaultBusDeniedUntilTheIdentityPolicyNamesIt
{
    private const string Check = "put-events-to-the-default-bus-denied-until-the-identity-policy-names-it";

    private const string Session = "default-bus-publisher";
    private const string DetailType = "sim2real default bus admission";
    // A session token minted moments ago, or a policy just written, is not yet honoured everywhere.
    private static readonly HashSet<string> Propagating = new HashSet<string> { "AccessDeniedException", "UnrecognizedClientException" };

    /// <summary>
    /// A session whose identity policy allows events:PutEvents only on a custom bus is refused on the
    /// default bus; once the policy names the default bus, the default bus accepts and routes it.
    /// </summary>
    [Test]
    [DisplayName("events__iam__sqs__sts.put-events-to-the-default-bus-denied-until-the-identity-policy-names-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        List<IamTag> tag = [new IamTag { Key = "sim2real", Value = Check }];
        var source = $"sim2real.{FidelityContext.UniqueName("admit")}";
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray((JsonNode?)source), ["detail-type"] = new JsonArray((JsonNode?)DetailType) });

        var queue = FidelityContext.UniqueName("sim2real-xsvc-defbus");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queue,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var bus = FidelityContext.UniqueName("sim2real-xsvc-pubbus");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = EventsTags(tag) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), "ResourceNotFoundException"));
        var partition = busArn.Split(":").ToList()[1];
        var defaultArn = $"arn:{partition}:events:{ctx.Region}:{ctx.Account}:event-bus/default";

        var rule = FidelityContext.UniqueName("sim2real-xsvc-defrule");
        var ruleArns = new Dictionary<string, string>();

        foreach (var (name, onBus) in new[] { (rule, "default"), (rule, bus) })
        {
            ruleArns[onBus] = (await events.PutRuleAsync(new PutRuleRequest
            {
                Name = name,
                EventBusName = onBus,
                EventPattern = pattern,
                Tags = EventsTags(tag),
            })).RuleArn;
            ctx.OnCleanup(Teardown(
                () => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = onBus }),
                "ResourceNotFoundException"));
        }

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
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject
                        {
                            ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ToJson(ruleArns.Values.Order(StringComparer.Ordinal)) },
                        },
                    }),
                }),
            },
        });

        foreach (var onBus in new[] { "default", bus })
        {
            var put = await events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = onBus,
                Targets = [new Target { Id = "queue", Arn = queueArn }],
            });
            Ensure(put.FailedEntryCount == 0, $"PutTargets on {Py.Repr(onBus)} failed: {Py.Repr((put.FailedEntries ?? []))}");
            ctx.OnCleanup(Teardown(
                () => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = onBus, Ids = ["queue"] }),
                "ResourceNotFoundException"));
        }

        var role = FidelityContext.UniqueName("sim2real-xsvc-defpub");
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
        await PublishPolicy(iam, role, new JsonArray((JsonNode?)busArn));
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "publish" }),
            "NoSuchEntity"));
        var publisher = await Publisher(ctx, roleArn);

        var control = await Admitted(() => publisher.PutEventsAsync(new PutEventsRequest { Entries = [Entry(source, "custom", bus)] }));
        Ensure(control.FailedEntryCount == 0, $"PutEvents to the allowed bus failed: {Py.Repr(control)}");
        var (latency, delivered) = await Arrival(sqs, url, (control.Entries ?? [])[0].EventId);
        Ensure(
            Py.Equal(delivered!["detail"], new JsonObject { ["leg"] = "custom" }),
            $"the custom-bus event arrived with detail {Py.Repr(delivered!["detail"])}");

        var got = await Refused(() => publisher.PutEventsAsync(new PutEventsRequest { Entries = [Entry(source, "denied")] }));
        var sessionArn = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{Session}";
        Ensure(
            got == ("AccessDeniedException", $"User: {sessionArn} is not authorized to perform: events:PutEvents on resource: {defaultArn} because no identity-based policy allows the events:PutEvents action"),
            $"PutEvents with no EventBusName outside the policy gave {Py.Repr(got)}");
        var leaked = (await AbsentFor(sqs, url, latency)).Where(e => Py.Equal(e?["detail"], new JsonObject { ["leg"] = "denied" })).ToList();
        Ensure(Py.Equal(leaked, Array.Empty<object>()), $"{leaked.Count} event(s) reached the default-bus rule after the refusal: {Py.Repr(leaked)}");

        await PublishPolicy(iam, role, new JsonArray(busArn, defaultArn));
        var accepted = await Admitted(() => publisher.PutEventsAsync(new PutEventsRequest { Entries = [Entry(source, "default")] }));
        Ensure(accepted.FailedEntryCount == 0, $"PutEvents to the default bus failed: {Py.Repr(accepted)}");
        var eventId = (accepted.Entries ?? [])[0].EventId;
        var (_, routed) = await Arrival(sqs, url, eventId);
        Ensure(
            Py.Equal((routed!["source"], routed!["detail-type"], routed!["detail"]), (source, DetailType, new JsonObject { ["leg"] = "default" })),
            $"the default-bus event arrived as {Py.Repr(routed)}");
        Ensure(
            Py.Equal((routed!["account"], routed!["region"]), (ctx.Account, ctx.Region)),
            $"the default-bus event names account/region of shape {routed!["account"]!.GetValue<string>().Length}/{Py.Repr(routed!["region"])}");
    }

    /// <summary>
    /// Make the role's one inline policy allow events:PutEvents on exactly `bus_arns`.
    /// </summary>
    private static async Task PublishPolicy(AmazonIdentityManagementServiceClient iam, string role, JsonNode? busArns)
    {
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "events:PutEvents",
                ["Resource"] = busArns?.DeepClone(),
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "publish", PolicyDocument = Dumps(doc) });
    }

    /// <summary>
    /// An EventBridge client for a session of `role_arn`, retrying only trust propagation.
    /// </summary>
    private static async Task<AmazonEventBridgeClient> Publisher(FidelityContext ctx, string roleArn)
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
    /// `call()` once a new session and identity policy are in effect; waits only through those.
    /// </summary>
    private static async Task<PutEventsResponse> Admitted(Func<Task<PutEventsResponse>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (!Propagating.Contains(exc.ErrorCode) || attempt == 9)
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

    /// <summary>
    /// Every event body the queue hands out in one short poll, deleted once read.
    /// </summary>
    private static async Task<List<JsonNode?>> Drain(AmazonSQSClient sqs, string url)
    {
        var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? []);

        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return msgs.Select(m => JsonNode.Parse(m.Body)).ToList();
    }

    /// <summary>
    /// `(seconds, event)` until the event with `event_id` reaches the queue.
    /// </summary>
    private static async Task<(double, JsonNode?)> Arrival(AmazonSQSClient sqs, string url, string eventId, double budgetS = 120.0)
    {
        var start = FidelityTime.Monotonic();

        while (true)
        {
            foreach (var body in (await Drain(sqs, url)))
            {
                if (Py.Equal(body?["id"], eventId))
                {
                    return (FidelityTime.Monotonic() - start, body);
                }
            }

            if (FidelityTime.Monotonic() - start > budgetS)
            {
                throw Fail($"event {Py.Repr(eventId)} did not reach the queue in {budgetS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// Every event the queue delivers over `max(10 s, 3 * latency_s)`.
    /// </summary>
    private static async Task<List<JsonNode?>> AbsentFor(AmazonSQSClient sqs, string url, double latencyS)
    {
        var deadline = FidelityTime.Monotonic() + Math.Max(10.0, 3 * latencyS);
        List<JsonNode?> seen = [];

        while (true)
        {
            seen.AddRange(await Drain(sqs, url));

            if (FidelityTime.Monotonic() >= deadline)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static PutEventsRequestEntry Entry(string source, string leg, string? bus = null)
    {
        var entry = new PutEventsRequestEntry { Source = source, DetailType = DetailType, Detail = Dumps(new JsonObject { ["leg"] = leg }) };

        if (!string.IsNullOrEmpty(bus))
        {
            entry.EventBusName = bus;
        }

        return entry;
    }
}
