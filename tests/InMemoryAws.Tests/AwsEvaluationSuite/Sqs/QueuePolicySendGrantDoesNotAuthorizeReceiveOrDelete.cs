// Translated from behavioral/sqs/check_queue_policy_send_grant_does_not_authorize_receive_or_delete.py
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

/// <summary>sqs.queue-policy-send-grant-does-not-authorize-receive-or-delete</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicySendGrantDoesNotAuthorizeReceiveOrDelete
{
    private const string Check = "queue-policy-send-grant-does-not-authorize-receive-or-delete";

    private const string Session = "sim2real-behav-producer";

    /// <summary>
    /// A queue policy granting only sqs:SendMessage leaves the role's ReceiveMessage, DeleteMessage and
    /// DeleteMessageBatch AccessDenied, with no delivery consumed and the message redelivered; widening the
    /// same statement lets the same session receive and delete it.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-send-grant-does-not-authorize-receive-or-delete")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-sendonly-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await SetPolicy(sqs, url, Policy(roleArn, queueArn, ["sqs:SendMessage"]));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));

        var body = $"producer-only-{roleName}";
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body }));

        var err = await Error(() => roleSqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 1 }));
        Ensure(err.ErrorCode == "AccessDenied", $"a send-only role's ReceiveMessage gave {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "receivemessage", queueArn), $"got {Py.Repr(err.Message)}");

        // Effect absent: the denied receive consumed no delivery of the message.
        var first = await ReceiveOne(sqs, url, visibility: 3);
        Ensure(first!.Body == body, $"owner received {Py.Repr(first!.Body)}, expected {Py.Repr(body)}");
        Ensure(
            (first!.Attributes ?? [])["ApproximateReceiveCount"] == "1",
            $"the role's denied ReceiveMessage must not count as a delivery; the owner's first receive has ApproximateReceiveCount={Py.Repr((first!.Attributes ?? [])["ApproximateReceiveCount"])}");

        err = await Error(() => roleSqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = first!.ReceiptHandle }));
        Ensure(err.ErrorCode == "AccessDenied", $"a send-only role's DeleteMessage gave {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "deletemessage", queueArn), $"got {Py.Repr(err.Message)}");
        err = await Error(() => roleSqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [new DeleteMessageBatchRequestEntry { Id = "only", ReceiptHandle = first!.ReceiptHandle }],
        }));
        Ensure(
            err.ErrorCode == "AccessDenied",
            $"DeleteMessageBatch by a role without sqs:DeleteMessage must be refused as a whole request, not reported per entry; got {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "deletemessage", queueArn), $"got {Py.Repr(err.Message)}");

        // Effect absent: neither denied delete removed the message, so it is redelivered.
        var again = await ReceiveOne(sqs, url, visibility: 30);
        Ensure(again!.Body == body, $"redelivered body was {Py.Repr(again!.Body)}, expected {Py.Repr(body)}");
        Ensure(
            (again!.Attributes ?? [])["ApproximateReceiveCount"] == "2",
            $"the message should come back as its second delivery, got ApproximateReceiveCount={Py.Repr((again!.Attributes ?? [])["ApproximateReceiveCount"])}");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url,
            ReceiptHandle = again!.ReceiptHandle,
            VisibilityTimeout = 0,
        });

        // Restore: the same statement widened to Receive and Delete; the same session now consumes.
        await SetPolicy(sqs, url, Policy(roleArn, queueArn, ["sqs:SendMessage", "sqs:ReceiveMessage", "sqs:DeleteMessage"]));
        var got = await UntilAllowed(() => RoleReceive(roleSqs, url), timeoutS: 180.0);
        Ensure(got.Body == body, $"the role received {Py.Repr(got.Body)}, expected {Py.Repr(body)}");
        await UntilAllowed(() => roleSqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = got.ReceiptHandle }));
        var counts = await Poll(
            async () => ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes ?? []),
            a => a!["ApproximateNumberOfMessages"] == "0" && a!["ApproximateNumberOfMessagesNotVisible"] == "0",
            timeoutS: 60.0);
        Ensure(counts!["ApproximateNumberOfMessages"] == "0", $"queue not empty after the role's delete: {Py.Repr(counts)}");
    }

    private static JsonNode? Policy(string roleArn, string queueArn, string[] actions)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "role",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = ToJson(actions),
                ["Resource"] = queueArn,
            }),
        };
    }
}
