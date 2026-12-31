// Translated from behavioral/events/check_identity_policy_events_source_condition_denies_put_events_for_any_other_source.py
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

/// <summary>events.identity-policy-events-source-condition-denies-put-events-for-any-other-source</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityPolicyEventsSourceConditionDeniesPutEventsForAnyOtherSource
{
    private const string Check = "identity-policy-events-source-condition-denies-put-events-for-any-other-source";

    private const string Session = "sim2real-behav";

    /// <summary>
    /// A role allowed PutEvents only under events:source = S publishes S, but is refused for any other
    /// source, and a batch mixing S with another source is refused whole with neither entry delivered.
    /// </summary>
    [Test]
    [DisplayName("events.identity-policy-events-source-condition-denies-put-events-for-any-other-source")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-evb-cond-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = bus,
            Tags = [new EventsTag { Key = "sim2real", Value = Check }],
        })).EventBusArn;
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var allowed = FidelityContext.UniqueName("sim2real.allowed.");
        var other = FidelityContext.UniqueName("sim2real.other.");
        var rule = FidelityContext.UniqueName("sim2real-evb-condrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(allowed, other) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        var (queueUrl, queueArn) = await QueueForRule(ctx, sqs, ruleArn);
        await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }));

        var (roleName, roleArn) = await Role(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "events:PutEvents",
                    ["Resource"] = busArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["events:source"] = allowed } },
                }),
            });
        var scoped = ctx.EventsClient(credentials: await Assume(ctx, roleArn));

        var okMarker = FidelityContext.UniqueName("ok-");
        var resp = await PutUntilAdmitted(scoped, [Entry(bus, allowed, okMarker)], timeoutS: 90.0);
        Ensure(resp.FailedEntryCount == 0, $"the allowed source was rejected per entry: {Py.Repr((resp.Entries ?? []))}");
        var got = await AwaitMarker(sqs, queueUrl, okMarker, timeoutS: 60.0);
        Ensure(Py.Equal(got!["source"], allowed), $"delivered event source was {Py.Repr(got!["source"])}");

        var expected = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{Session} is not authorized to perform: events:PutEvents on resource: {busArn} because no identity-based policy allows the events:PutEvents action";
        var deniedMarker = FidelityContext.UniqueName("denied-");
        var (code, message) = await Error(() => scoped.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, other, deniedMarker)] }));
        Ensure(code == "AccessDeniedException", $"PutEvents for a source the condition excludes gave {Py.Repr(code)}");
        Ensure(message == expected, $"refusal message was {Py.Repr(message)}");

        var mixedOk = FidelityContext.UniqueName("mixok-");
        var mixedOther = FidelityContext.UniqueName("mixother-");
        (code, message) = await Error(() => scoped.PutEventsAsync(new PutEventsRequest
        {
            Entries = [Entry(bus, allowed, mixedOk), Entry(bus, other, mixedOther)],
        }));
        Ensure(code == "AccessDeniedException", $"a batch mixing the allowed and another source gave {Py.Repr(code)}");
        Ensure(message == expected, $"mixed-batch refusal message was {Py.Repr(message)}");

        var barrier = FidelityContext.UniqueName("barrier-");
        await events.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, other, barrier)] });
        var seen = await DrainUntil(sqs, queueUrl, barrier, timeoutS: 60.0);
        var leaked = (new[] { deniedMarker, mixedOk, mixedOther }.Where(m => seen.Any(x => Py.Equal(x, m)))).Order(StringComparer.Ordinal).ToList();
        Ensure(leaked.Count == 0, $"entries of refused PutEvents calls were delivered: {Py.Repr(leaked)}");
    }

    private static PutEventsRequestEntry Entry(string bus, string source, string marker)
    {
        return new PutEventsRequestEntry
        {
            EventBusName = bus,
            Source = source,
            DetailType = "sim2real-condition",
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

    /// <summary>
    /// PutEvents until the new identity policy is in force (IAM propagation).
    /// </summary>
    private static async Task<PutEventsResponse> PutUntilAdmitted(AmazonEventBridgeClient client, List<PutEventsRequestEntry> entries, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await client.PutEventsAsync(new PutEventsRequest { Entries = entries });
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

        throw Fail($"the role's identity policy never admitted the allowed source: {last?.Message}");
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
