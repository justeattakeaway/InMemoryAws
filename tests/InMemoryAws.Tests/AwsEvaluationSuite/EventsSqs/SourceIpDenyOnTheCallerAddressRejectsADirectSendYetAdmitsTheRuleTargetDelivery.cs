// Translated from behavioral/events__sqs/check_source_ip_deny_on_the_caller_address_rejects_a_direct_send_yet_admits_the_rule_target_delivery.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.source-ip-deny-on-the-caller-address-rejects-a-direct-send-yet-admits-the-rule-target-delivery</summary>
[Category("AwsEvaluationSuite")]
public sealed class SourceIpDenyOnTheCallerAddressRejectsADirectSendYetAdmitsTheRuleTargetDelivery
{
    private const string Check = "source-ip-deny-on-the-caller-address-rejects-a-direct-send-yet-admits-the-rule-target-delivery";
    private const int Tries = 10;
    private const string Source = "sim2real.addressdeny";

    /// <summary>
    /// EventBridge sends to an SQS target from its own address: a queue policy denying the caller's
    /// address refuses the caller's direct SendMessage, yet the caller's PutEvents reaches the queue.
    /// Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-keys.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.source-ip-deny-on-the-caller-address-rejects-a-direct-send-yet-admits-the-rule-target-delivery")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (events, sqs) = (ctx.Events, ctx.Sqs);

        // STS serves only the caller's ARN here, for its partition.
        var me = ctx.CallerArn;
        var partition = me.Split(':')[1];
        var callerCidrs = IngressCidrs();
        var marker = Guid.NewGuid().ToString("N");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-xsvc-evip-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var bus = FidelityContext.UniqueName("sim2real-xsvc-evip-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var rule = FidelityContext.UniqueName("sim2real-xsvc-evip-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new() { ["Policy"] = QueuePolicy(partition, ctx.Account, queueArn, ruleArn, callerCidrs) },
        });
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets refused the queue: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }), NotFound));

        var (refusedBody, err, early) = await DirectUntil(ctx, url, $"{marker}-direct", refused: true);
        var (code, msg) = (err!.Code, err.Message ?? "");
        Ensure(code == "AccessDenied", $"the caller's direct send got {Repr((code, msg))}, expected AccessDenied");

        // The principal and queue ARNs in the message are run-specific; only their shape is read.
        Ensure(
            msg.StartsWith("User: arn:", StringComparison.Ordinal) && msg.EndsWith(" with an explicit deny in a resource-based policy", StringComparison.Ordinal),
            $"the caller's direct send was not refused by a resource-based explicit deny: {Repr(msg)}");
        Ensure(
            msg.Contains(" is not authorized to perform: sqs:sendmessage on resource: arn:", StringComparison.Ordinal),
            $"the caller's direct send was not refused for sqs:sendmessage on a queue: {Repr(msg)}");
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                new PutEventsRequestEntry
                {
                    EventBusName = bus,
                    Source = Source,
                    DetailType = "address-deny",
                    Detail = Dumps(new JsonObject { ["marker"] = marker }),
                },
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the entry: {EntriesRepr(sent)}");
        var bodies = await CollectUntil(ctx, url, b => EventMarker(b) == marker);
        var delivered = bodies.Where(b => EventMarker(b) == marker).ToList();
        Ensure(delivered.Count == 1, $"expected one delivered event carrying the marker: {Repr(bodies)}");
        var @event = JsonNode.Parse(delivered[0])!;
        var head = (@event["source"]?.GetValue<string>(), @event["detail-type"]?.GetValue<string>());
        Ensure(
            head == (Source, "address-deny"),
            $"the delivered event reads source/detail-type {Repr(@event["source"])}/{Repr(@event["detail-type"])}");
        var strays = bodies.Where(b => !delivered.Contains(b) && !early.Contains(b)).ToList();
        Ensure(strays.Count == 0, $"the queue held bodies nobody sent through an open path: {Repr(strays)}");
        Ensure(!bodies.Contains(refusedBody), $"the refused direct body {Repr(refusedBody)} was delivered");

        // Only the address deny is lifted; the identical direct send is then accepted.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new() { ["Policy"] = QueuePolicy(partition, ctx.Account, queueArn, ruleArn, []) },
        });
        var (accepted, _, _) = await DirectUntil(ctx, url, $"{marker}-after", refused: false);
        await CollectUntil(ctx, url, b => b == accepted);
    }

    /// <summary>
    /// <c>ctx.ingress_cidrs()</c>: the CIDRs the service sees this runner's requests arrive from.
    /// The context has no equivalent; in-process requests come from loopback.
    /// </summary>
    private static List<string> IngressCidrs() => ["127.0.0.1/32"];

    private static string QueuePolicy(string partition, string account, string queueArn, string ruleArn, List<string> denyCidrs)
    {
        var stmts = new JsonArray(new JsonObject
        {
            ["Sid"] = "RuleTargetSends",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
        });
        if (denyCidrs.Count > 0)
        {
            stmts.Add(new JsonObject
            {
                ["Sid"] = "RefuseCallerAddress",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root", ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["IpAddress"] = new JsonObject { ["aws:SourceIp"] = new JsonArray([.. denyCidrs.Select(c => (JsonNode?)c)]) } },
            });
        }

        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = stmts });
    }

    /// <summary>Direct sends until the policy written last is enforced: <c>(body, error, accepted)</c>.</summary>
    private static async Task<(string Body, AwsError? Error, List<string> Taken)> DirectUntil(FidelityContext ctx, string url, string stem, bool refused)
    {
        var taken = new List<string>();
        for (var n = 0; n < Tries; n++)
        {
            var body = $"{stem}-{n}";
            var error = await FidelityContext.CaptureError(() => ctx.Sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body }));
            if (error is not null)
            {
                if (error.Code != "AccessDenied")
                {
                    throw error.Exception;
                }

                if (refused)
                {
                    return (body, error, taken);
                }
            }
            else
            {
                taken.Add(body);
                if (!refused)
                {
                    return (body, null, taken);
                }
            }

            // A queue policy write is enforced after a short spread; back off, bounded.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << n, 10)));
        }

        throw Fail($"{Tries} direct sends never saw the queue {(refused ? "refuse" : "accept")} them; accepted {Repr(taken)}");
    }

    /// <summary>Receive and delete until a body satisfying <paramref name="wanted"/> arrives; return every body read.</summary>
    private static async Task<List<string>> CollectUntil(FidelityContext ctx, string url, Func<string, bool> wanted, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var bodies = new List<string>();
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var batch = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var m in batch.Messages ?? [])
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            if (bodies.Any(wanted))
            {
                return bodies;
            }
        }

        throw Fail($"nothing wanted arrived within {budgetS:F0}s; read {Repr(bodies)}");
    }

    private static string? EventMarker(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject o && o["detail"] is JsonObject d && d["marker"] is JsonValue v && v.GetValueKind() == JsonValueKind.String
                ? v.GetValue<string>()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
