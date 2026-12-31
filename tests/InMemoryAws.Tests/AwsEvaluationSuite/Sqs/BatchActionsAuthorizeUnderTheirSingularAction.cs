// Translated from behavioral/sqs/check_batch_actions_authorize_under_their_singular_action.py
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

/// <summary>sqs.batch-actions-authorize-under-their-singular-action</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchActionsAuthorizeUnderTheirSingularAction
{
    private const string Check = "batch-actions-authorize-under-their-singular-action";

    private const string Session = "sim2real-behav-batcher";

    /// <summary>
    /// SQS authorizes batch APIs under their singular actions: a role allowed only Send, Receive and
    /// DeleteMessage can batch-send and batch-delete, but ChangeMessageVisibilityBatch is refused whole
    /// until sqs:ChangeMessageVisibility is granted, then makes every message visible again.
    /// </summary>
    [Test]
    [DisplayName("sqs.batch-actions-authorize-under-their-singular-action")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-batchauth-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-singular-actions",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sqs:SendMessage", "sqs:ReceiveMessage", "sqs:DeleteMessage"),
                    ["Resource"] = queueArn,
                }),
            }),
        });
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));

        var bodies = Enumerable.Range(0, 3).ToDictionary(i => $"m{i}", i => $"batch-{i}-{roleName}");
        var sent = await UntilAllowed(() => roleSqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = (bodies.Select(x => (x.Key, x.Value))).Select(pair => new SendMessageBatchRequestEntry
            {
                Id = pair.Item1,
                MessageBody = pair.Item2,
            }).ToList(),
        }));
        Ensure(Py.Equal((sent.Failed ?? []), Array.Empty<object>()), $"SendMessageBatch reported failed entries: {Py.Repr((sent.Failed ?? []))}");
        Ensure(
            ((sent.Successful ?? []).Select(e => e.Id)).Order(StringComparer.Ordinal).ToList().SequenceEqual(bodies.Keys.Order(StringComparer.Ordinal).ToList()),
            $"SendMessageBatch Successful ids were {Py.Repr(((sent.Successful ?? []).Select(e => e.Id)).Order(StringComparer.Ordinal).ToList())}");

        var held = await ReceiveAll(roleSqs, url, bodies.Count, visibility: 300);
        Ensure(
            (held.Select(m => m.Body)).Order(StringComparer.Ordinal).ToList().SequenceEqual(bodies.Values.Order(StringComparer.Ordinal).ToList()),
            $"the role received {Py.Repr(held.Select(m => m.Body).Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(bodies.Values.Order(StringComparer.Ordinal).ToList())}");
        List<ChangeMessageVisibilityBatchRequestEntry> entries = (held.Select((x, i) => (i, x))).Select(pair => new ChangeMessageVisibilityBatchRequestEntry
        {
            Id = $"h{pair.Item1}",
            ReceiptHandle = pair.Item2.ReceiptHandle,
            VisibilityTimeout = 0,
        }).ToList();

        var err = await Error(() => roleSqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries = entries,
        }));
        Ensure(
            err.ErrorCode == "AccessDenied",
            $"ChangeMessageVisibilityBatch without sqs:ChangeMessageVisibility must be refused as a whole request; got {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "changemessagevisibility", queueArn), $"got {Py.Repr(err.Message)}");
        // Effect absent: the messages are still held by the role's 300 s visibility timeout.
        var visible = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);
        Ensure(Py.Equal(visible, Array.Empty<object>()), $"a refused visibility change must leave the messages hidden; owner got {Py.Repr(visible)}");

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-change-visibility",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "sqs:ChangeMessageVisibility",
                    ["Resource"] = queueArn,
                }),
            }),
        });
        var changed = await UntilAllowed(
            () => roleSqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest { QueueUrl = url, Entries = entries }),
            timeoutS: 180.0);
        Ensure(
            Py.Equal((changed.Failed ?? []), Array.Empty<object>()),
            $"ChangeMessageVisibilityBatch failed entries: {Py.Repr((changed.Failed ?? []))}");
        Ensure(
            ((changed.Successful ?? []).Select(e => e.Id)).Order(StringComparer.Ordinal).ToList().SequenceEqual((entries.Select(e => e.Id)).Order(StringComparer.Ordinal).ToList()),
            $"ChangeMessageVisibilityBatch Successful ids were {Py.Repr((changed.Successful ?? []))}");

        var again = await ReceiveAll(roleSqs, url, bodies.Count, visibility: 300);
        Ensure(
            (again.Select(m => m.Body)).Order(StringComparer.Ordinal).ToList().SequenceEqual(bodies.Values.Order(StringComparer.Ordinal).ToList()),
            $"after the visibility reset the role received {Py.Repr(again.Select(m => m.Body).Order(StringComparer.Ordinal).ToList())}");
        var deleted = await roleSqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url,
            Entries = (again.Select((x, i) => (i, x))).Select(pair => new DeleteMessageBatchRequestEntry
            {
                Id = $"d{pair.Item1}",
                ReceiptHandle = pair.Item2.ReceiptHandle,
            }).ToList(),
        });
        Ensure(Py.Equal((deleted.Failed ?? []), Array.Empty<object>()), $"DeleteMessageBatch failed entries: {Py.Repr((deleted.Failed ?? []))}");
        Ensure((deleted.Successful ?? []).Count == bodies.Count, $"DeleteMessageBatch Successful: {Py.Repr((deleted.Successful ?? []))}");
        var counts = await Poll(
            async () => ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes ?? []),
            a => a!["ApproximateNumberOfMessages"] == "0" && a!["ApproximateNumberOfMessagesNotVisible"] == "0",
            timeoutS: 60.0);
        Ensure(counts!["ApproximateNumberOfMessagesNotVisible"] == "0", $"queue not empty after batch delete: {Py.Repr(counts)}");
    }

    private static async Task<List<Message>> ReceiveAll(AmazonSQSClient client, string url, int n, int visibility, double timeoutS = 60.0)
    {
        var got = new Dictionary<string, Message>();
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (got.Count < n && FidelityTime.Monotonic() < deadline)
        {
            foreach (var m in ((await client.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                VisibilityTimeout = visibility,
            })).Messages ?? []))
            {
                got[m.MessageId] = m;
            }
        }

        Ensure(got.Count == n, $"received {got.Count} of {n} messages within {timeoutS}s");
        return got.Values.ToList();
    }
}
