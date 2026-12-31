// Translated from behavioral/sqs/check_dlq_deny_producers_except_sqs_rejects_a_direct_send_and_admits_redrive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dlq-deny-producers-except-sqs-rejects-a-direct-send-and-admits-redrive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DlqDenyProducersExceptSqsRejectsADirectSendAndAdmitsRedrive
{
    private const string Check = "dlq-deny-producers-except-sqs-rejects-a-direct-send-and-admits-redrive";

    private const string Session = "sim2real-dlq-producer";

    /// <summary>
    /// A dead-letter queue policy denying sqs:SendMessage unless aws:SourceArn is an SQS queue of the
    /// account refuses a direct producer with an explicit deny, yet still receives redriven messages.
    /// Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-least-privilege-policy.html
    /// </summary>
    [Test]
    [DisplayName("sqs.dlq-deny-producers-except-sqs-rejects-a-direct-send-and-admits-redrive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var gone = "AWS.SimpleQueueService.NonExistentQueue";

        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-dlqdeny-dlq-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = dlqUrl }), gone));
        var dlqArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var redrive = Dumps(new JsonObject { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = "1" });
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-dlqdeny-src-"),
            Attributes = new Dictionary<string, string> { ["RedrivePolicy"] = redrive },
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = srcUrl }), gone));
        var srcArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = srcUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var roleArn = await ProducerRole(ctx, dlqArn);
        var producer = ctx.Client(credentials: await Assume(ctx, roleArn));

        // Positive control: before the deny, the role's identity grant lets it send to the DLQ.
        string? controlId = null;
        (string, string)? refused = null;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            (controlId, refused) = await SendOutcome(producer, dlqUrl, "before-the-deny");

            if (!string.IsNullOrEmpty(controlId))
            {
                break;
            }

            Ensure(refused!.Value.Item1 == "AccessDenied", $"the role's first send was refused as {Py.Repr(refused)}");
            // the role's inline grant is still propagating
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (Math.Pow(2, attempt)), 10)));
        }

        Ensure(!string.IsNullOrEmpty(controlId), $"the role was never admitted before the deny: last refusal {Py.Repr(refused)}");
        var seen = await Drain(sqs, dlqUrl, rounds: 3);
        Ensure((seen.Select(m => m.MessageId).ToList()).SequenceEqual([controlId!]), $"the DLQ held {Py.Repr(seen)} before the deny");

        JsonNode? deny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "DenyAnyProducersExceptSQS",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = "*" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = dlqArn,
                ["Condition"] = new JsonObject
                {
                    ["ArnNotLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:*" },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = dlqUrl,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(deny) },
        });

        // The deny takes effect after propagation; a probe the old policy still admitted is noted.
        var admitted = new HashSet<string?>();
        refused = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            (var probeId, refused) = await SendOutcome(producer, dlqUrl, $"direct-{attempt}");

            if (refused is not null)
            {
                break;
            }

            admitted.Add(probeId);
            // queue policy propagation exposes no state to poll
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (Math.Pow(2, attempt)), 10)));
        }

        Ensure(refused is not null, "every direct send under the deny was admitted");
        var (code, message) = refused!.Value;
        Ensure(code == "AccessDenied", $"a direct send under the deny answered code {Py.Repr(code)}");
        // The caller and queue ARNs between the fixed parts are minted per run.
        Ensure(
            message.StartsWith("User: arn:aws:sts::", StringComparison.Ordinal) && message.Contains(" is not authorized to perform: sqs:sendmessage on resource: arn:aws:sqs:", StringComparison.Ordinal) && message.EndsWith(" with an explicit deny in a resource-based policy", StringComparison.Ordinal),
            $"a direct send under the deny answered message {Py.Repr(message)}");

        // Redrive: received once, the message moves to the DLQ on its next receive.
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "moved-by-redrive" });
        var first = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = srcUrl,
            MaxNumberOfMessages = 1,
            WaitTimeSeconds = 20,
            VisibilityTimeout = 0,
        })).Messages ?? []);
        Ensure((first.Select(m => m.Body).ToList()).SequenceEqual(["moved-by-redrive"]), $"source queue returned {Py.Repr(first)}");
        List<Message> landed = [];

        foreach (var _ in Enumerable.Range(0, 15))
        {
            var again = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = srcUrl,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 1,
                VisibilityTimeout = 0,
            })).Messages ?? []);
            Ensure(Py.Equal(again, Array.Empty<object>()), $"a message past maxReceiveCount 1 was delivered again: {Py.Repr(again)}");
            landed = (await Drain(sqs, dlqUrl, rounds: 1)).Where(m => !admitted.Contains(m.MessageId)).ToList();

            if (landed.Count > 0)
            {
                break;
            }
        }

        Ensure(
            (landed.Select(m => m.Body).ToList()).SequenceEqual(["moved-by-redrive"]),
            $"the DLQ held {Py.Repr(landed.Select(m => m.Body).ToList())} besides admitted probes, expected the redrive");
        var origin = (landed[0].Attributes ?? []).GetValueOrDefault("DeadLetterQueueSourceArn");
        Ensure(origin == srcArn, $"DeadLetterQueueSourceArn was {Py.Repr(origin)}, expected the source queue");

        // Restore: with the policy removed, the identical direct send is admitted again.
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = dlqUrl,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });

        string? restoredId = null;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            (restoredId, refused) = await SendOutcome(producer, dlqUrl, "after-the-deny");

            if (!string.IsNullOrEmpty(restoredId))
            {
                break;
            }

            // queue policy propagation exposes no state to poll
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (Math.Pow(2, attempt)), 10)));
        }

        Ensure(!string.IsNullOrEmpty(restoredId), $"the direct send stayed refused after the policy was removed: {Py.Repr(refused)}");
        var tail = (await Drain(sqs, dlqUrl, rounds: 3)).Where(m => !admitted.Contains(m.MessageId)).ToList();
        Ensure((tail.Select(m => m.Body).ToList()).SequenceEqual(["after-the-deny"]), $"after restore the DLQ held {Py.Repr(tail)}");
    }

    /// <summary>
    /// A role this account may assume whose only grant is SendMessage on the dead-letter queue.
    /// </summary>
    private static async Task<string> ProducerRole(FidelityContext ctx, string dlqArn)
    {
        var iam = ctx.Iam;
        var name = Py.Head(FidelityContext.UniqueName("sim2real-dlqprod-"), 64);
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
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:SendMessage", ["Resource"] = dlqArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "send-to-dlq", PolicyDocument = Dumps(grant) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "send-to-dlq" }),
            "NoSuchEntity"));
        return arn;
    }

    /// <summary>
    /// Session keys for the role; AssumeRole is retried, with backoff, while the trust propagates.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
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

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (Math.Pow(2, attempt)), 10)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// `(message id, None)` when the send is accepted, `(None, (code, message))` when refused.
    /// </summary>
    private static async Task<(string?, (string Code, string Message)?)> SendOutcome(AmazonSQSClient sqs, string url, string body)
    {
        try
        {
            return ((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId, null);
        }
        catch (AmazonServiceException exc)
        {
            return (null, (exc.ErrorCode, exc.Message));
        }
    }

    /// <summary>
    /// Every message received from `url` over a few long polls, each deleted once read.
    /// </summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, int rounds = 6)
    {
        List<Message> outValue = [];

        foreach (var _ in Enumerable.Range(0, rounds))
        {
            var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["DeadLetterQueueSourceArn"],
            })).Messages ?? []);

            foreach (var m in msgs)
            {
                outValue.Add(m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return outValue;
    }
}
