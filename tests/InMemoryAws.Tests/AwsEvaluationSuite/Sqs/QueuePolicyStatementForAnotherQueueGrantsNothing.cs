// Translated from behavioral/sqs/check_queue_policy_statement_for_another_queue_grants_nothing.py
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
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsRoleChecks;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-policy-statement-for-another-queue-grants-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyStatementForAnotherQueueGrantsNothing
{
    private const string Check = "queue-policy-statement-for-another-queue-grants-nothing";

    private const string Session = "sim2real-behav-scoped";

    /// <summary>
    /// A SendMessage grant in queue A's policy whose Resource names queue B authorizes nothing on A or B;
    /// pointing the Resource at A lets the role send to A only, so a policy grants access only to the queue
    /// it is attached to and only where its Resource matches.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-statement-for-another-queue-grants-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var urlA = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-scope-a-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = urlA }));
        var urlB = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-scope-b-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = urlB }));
        var arnA = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = urlA, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        var arnB = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = urlB, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await SetPolicy(sqs, urlA, Policy(roleArn, arnA, arnB));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));

        var seen = await UntilAllowed(() => roleSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = urlA,
            AttributeNames = ["QueueArn"],
        }));
        Ensure((seen.Attributes ?? [])["QueueArn"] == arnA, $"role read QueueArn {Py.Repr((seen.Attributes ?? []))}");

        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = urlA, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        var sendStmt = (stored!["Statement"]!.AsArray().Where(s => Py.Equal(s?["Sid"], "send"))).First();
        Ensure(Py.Equal(sendStmt!["Resource"], arnB), $"queue A's policy should store queue B's ARN as written, got {Py.Repr(sendStmt)}");

        var err = await Error(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlA, MessageBody = "to-a-under-b-statement" }));
        Ensure(err.ErrorCode == "AccessDenied", $"send to A under a statement naming B gave {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "sendmessage", arnA), $"got {Py.Repr(err.Message)}");
        err = await Error(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlB, MessageBody = "to-b-via-a-policy" }));
        Ensure(err.ErrorCode == "AccessDenied", $"queue A's policy must not authorize sends to B; got {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "sendmessage", arnB), $"got {Py.Repr(err.Message)}");

        await SetPolicy(sqs, urlA, Policy(roleArn, arnA, arnA));
        var body = $"to-a-under-a-statement-{roleName}";
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlA, MessageBody = body }), timeoutS: 180.0);
        err = await Error(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlB, MessageBody = "to-b-still" }));
        Ensure(err.ErrorCode == "AccessDenied", $"B must stay closed after A's fix; got {Py.Repr(err)}");

        var onA = await Poll(
            async () => ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = urlA,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
            })).Messages ?? []),
            msgs => msgs!.Count > 0,
            timeoutS: 30.0);
        Ensure(
            (onA!.Select(m => m.Body).ToList()).SequenceEqual([body]),
            $"queue A held {Py.Repr(onA!.Select(m => m.Body).ToList())}, expected [{Py.Repr(body)}]");
        var onB = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = urlB, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);
        Ensure(Py.Equal(onB, Array.Empty<object>()), $"queue B must hold nothing; owner received {Py.Repr(onB.Select(m => m.Body).ToList())}");
    }

    private static JsonNode? Policy(string roleArn, string queueArn, string sendResource)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "read",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = "sqs:GetQueueAttributes",
                    ["Resource"] = queueArn,
                },
                new JsonObject
                {
                    ["Sid"] = "send",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = "sqs:SendMessage",
                    ["Resource"] = sendResource,
                }),
        };
    }
}
