// Translated from behavioral/sqs/check_dlq_deny_non_sqs_producers_refuses_direct_send_but_admits_redrive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dlq-deny-non-sqs-producers-refuses-direct-send-but-admits-redrive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DlqDenyNonSqsProducersRefusesDirectSendButAdmitsRedrive
{
    private const string Check = "dlq-deny-non-sqs-producers-refuses-direct-send-but-admits-redrive";

    private const string Session = "sim2real-dlq-producer";

    /// <summary>
    /// A dead-letter queue policy denying SendMessage unless aws:SourceArn is an SQS queue of the account
    /// refuses a direct producer, yet its source queue still moves an exhausted message in. Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-least-privilege-policy.html
    /// </summary>
    [Test]
    [DisplayName("sqs.dlq-deny-non-sqs-producers-refuses-direct-send-but-admits-redrive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var account = ctx.Account;
        var region = ctx.Region;
        var noQueue = "AWS.SimpleQueueService.NonExistentQueue";

        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-guarded-dlq-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = dlqUrl }), noQueue));
        var dlqArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-guarded-src-"),
            Attributes = new Dictionary<string, string>
            {
                ["RedrivePolicy"] = Dumps(new JsonObject { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 1 }),
            },
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = srcUrl }), noQueue));
        var srcArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = srcUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var role = FidelityContext.UniqueName("sim2real-dlq-producer-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => RemoveRole(iam, role), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "send-to-dlq",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:SendMessage", ["Resource"] = dlqArn }),
            }),
        });
        var producer = ctx.Client(credentials: await ProducerSession(ctx, roleArn));

        // Positive control: with no queue policy the role's own grant lets it send to the DLQ.
        var (before, _, _) = await SendUntil(producer, dlqUrl, true, "direct-before");
        await Collect(sqs, dlqUrl, seen => Task.FromResult(seen.ContainsKey(before[^1])));

        JsonNode? guard = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "DenyAnyProducersExceptSQS",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = dlqArn,
                ["Condition"] = new JsonObject { ["ArnNotLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:sqs:{region}:{account}:*" } },
            }),
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = dlqUrl,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(guard) },
        });
        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        Ensure(Py.Equal(stored!["Statement"]![0]!["Condition"], guard!["Statement"]![0]!["Condition"]), $"stored policy {Py.Repr(stored)}");

        var (leaked, refusedBody, err) = await SendUntil(producer, dlqUrl, false, "direct-guarded");
        var caller = $"arn:aws:sts::{account}:assumed-role/{role}/{Session}";
        Ensure(
            (err!.ErrorCode, err.Message) == ("AccessDenied", $"User: {caller} is not authorized to perform: sqs:sendmessage on resource: {dlqArn} with an explicit deny in a resource-based policy"),
            $"a direct send under the deny statement gave {Py.Repr(err)}");

        // SQS itself moves a message received past maxReceiveCount into the guarded DLQ.
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "exhausted-order" });
        var deadline = FidelityTime.Monotonic() + 60;

        List<Message> got = default!;
        while (true)
        {
            got = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = srcUrl,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 2,
                VisibilityTimeout = 0,
            })).Messages ?? []);

            if (got.Count > 0)
            {
                break;
            }

            Ensure(FidelityTime.Monotonic() < deadline, "the message sent to the source queue never arrived");
        }

        Ensure(got[0].Body == "exhausted-order", $"source queue returned {Py.Repr(got[0].Body)}");

        async Task<bool> Moved(Dictionary<string, Dictionary<string, string>> seen)
        {
            // Receiving again past maxReceiveCount is what makes SQS move the message.
            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = srcUrl,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 1,
                VisibilityTimeout = 0,
            });
            return seen.ContainsKey("exhausted-order");
        }

        var dead = await Collect(sqs, dlqUrl, Moved, budgetS: 120);
        Ensure(
            dead["exhausted-order"]["DeadLetterQueueSourceArn"] == srcArn,
            $"the moved message names source {Py.Repr(dead["exhausted-order"].GetValueOrDefault("DeadLetterQueueSourceArn"))}");

        // Restore: without the deny the same producer sends to the DLQ again.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = dlqUrl,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });
        var (after, _, _) = await SendUntil(producer, dlqUrl, true, "direct-after");
        var back = await Collect(sqs, dlqUrl, seen => Task.FromResult(seen.ContainsKey(after[^1])));
        Ensure(
            back.ContainsKey(after[^1]),
            $"the restored direct send was not received: {Py.Repr(back.Keys.Order(StringComparer.Ordinal).ToList())}");

        // The restored send arriving bounds the absence: drain the DLQ to empty, then grade every body
        // it ever yielded after the deny went on.
        var rest = await DrainEmpty(sqs, dlqUrl);
        var delivered = (List<string>)[.. (List<string>)[.. dead.Keys.ToList(), .. back.Keys.ToList()], .. rest];
        Ensure(
            !delivered.Contains(refusedBody),
            $"the refused direct send reached the DLQ: {Py.Repr(delivered.Order(StringComparer.Ordinal).ToList())}");
        var allowed = leaked.ToHashSet().Union(after.ToHashSet()).ToHashSet().Union(["exhausted-order"]).ToHashSet();
        Ensure(
            delivered.ToHashSet().IsSubsetOf(allowed),
            $"unexpected DLQ bodies {Py.Repr(delivered.ToHashSet().Except(allowed).ToHashSet().Order(StringComparer.Ordinal).ToList())}");
    }

    private static async Task RemoveRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var policy in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policy });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    /// <summary>
    /// Credentials of the producer role; AssumeRole is retried only while its trust propagates.
    /// </summary>
    private static async Task<AWSCredentials> ProducerSession(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 15)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// Send fresh bodies until a send is accepted (True) or refused (False); returns (accepted bodies,
    /// refused body, error) across the propagation of a policy change.
    /// </summary>
    private static async Task<(List<string> Accepted, string Refused, AmazonServiceException? Error)> SendUntil(AmazonSQSClient producer, string url, bool acceptedWanted, string label)
    {
        List<string> accepted = [];

        foreach (var attempt in Enumerable.Range(0, 20))
        {
            var body = $"{label}-{attempt}";

            try
            {
                await producer.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
                accepted.Add(body);

                if (acceptedWanted)
                {
                    return (accepted, "", null);
                }
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                if (!acceptedWanted)
                {
                    return (accepted, body, exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 + attempt, 8)));
        }

        throw Fail($"the {label} sends never settled; accepted {Py.Repr(accepted)}");
    }

    /// <summary>
    /// Receive-and-delete from `url` until `until(bodies)`; returns {body: attributes}.
    /// </summary>
    private static async Task<Dictionary<string, Dictionary<string, string>>> Collect(AmazonSQSClient sqs, string url, Func<Dictionary<string, Dictionary<string, string>>, Task<bool>> until, double budgetS = 90.0)
    {
        var seen = new Dictionary<string, Dictionary<string, string>>();
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (!(await until(seen)))
        {
            Ensure(
                FidelityTime.Monotonic() < deadline,
                $"within {budgetS} s the queue yielded only {Py.Repr(seen.Keys.Order(StringComparer.Ordinal).ToList())}");

            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["All"],
            })).Messages ?? []))
            {
                seen[m.Body] = (m.Attributes ?? []);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return seen;
    }

    /// <summary>
    /// Receive-and-delete until a receive comes back empty while the queue counts no visible and no
    /// in-flight message; returns every body drained on the way.
    /// </summary>
    private static async Task<List<string>> DrainEmpty(AmazonSQSClient sqs, string url, double budgetS = 90.0)
    {
        List<string> drained = [];
        var zero = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "0", ["ApproximateNumberOfMessagesNotVisible"] = "0" };
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);

            foreach (var m in msgs)
            {
                drained.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            var counts = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = zero.Keys.Order(StringComparer.Ordinal).ToList(),
            })).Attributes ?? []);

            if (msgs.Count == 0 && Py.Equal(counts, zero))
            {
                return drained;
            }

            Ensure(FidelityTime.Monotonic() < deadline, $"within {budgetS} s the queue still reports {Py.Repr(counts)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
