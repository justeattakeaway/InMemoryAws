// Translated from behavioral/sqs/check_recreated_queue_does_not_inherit_the_deleted_queues_policy.py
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

/// <summary>sqs.recreated-queue-does-not-inherit-the-deleted-queues-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatedQueueDoesNotInheritTheDeletedQueuesPolicy
{
    private const string Check = "recreated-queue-does-not-inherit-the-deleted-queues-policy";

    private const string Session = "sim2real-behav-former-grantee";

    /// <summary>
    /// A queue recreated under a deleted queue's name keeps its URL and ARN but has no Policy and no old
    /// messages: the old grantee's send is AccessDenied there (NonExistentQueue on the deleted queue), and
    /// re-attaching the policy lets that session send again.
    /// </summary>
    [Test]
    [DisplayName("sqs.recreated-queue-does-not-inherit-the-deleted-queues-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var name = FidelityContext.UniqueName("sim2real-behav-recreate-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => DeleteIfPresent(sqs, name));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await SetPolicy(sqs, url, Policy(roleArn, queueArn));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "sent-to-the-old-queue" }));

        await sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url });
        var err = await Poll(
            () => SendOutcome(roleSqs, url, "sent-after-delete"),
            e => e!.ErrorCode == "AWS.SimpleQueueService.NonExistentQueue",
            timeoutS: 60.0);
        Ensure(err!.Message == "The specified queue does not exist.", $"got {Py.Repr(err!.Message)}");

        var newUrl = await Recreate(sqs, name);
        Ensure(newUrl == url, $"recreated queue URL {Py.Repr(newUrl)} differs from the original {Py.Repr(url)}");
        var attrs = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = newUrl, AttributeNames = ["All"] })).Attributes ?? []);
        Ensure(attrs["QueueArn"] == queueArn, $"recreated QueueArn {Py.Repr(attrs["QueueArn"])}, expected {Py.Repr(queueArn)}");
        Ensure(!attrs.ContainsKey("Policy"), $"the recreated queue inherited a Policy: {Py.Repr(attrs.GetValueOrDefault("Policy"))}");
        Ensure(
            attrs["ApproximateNumberOfMessages"] == "0",
            $"the recreated queue holds old messages: ApproximateNumberOfMessages={Py.Repr(attrs["ApproximateNumberOfMessages"])}");

        err = await Error(() => roleSqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = newUrl,
            MessageBody = "sent-to-the-new-queue-unpermitted",
        }));
        Ensure(err!.ErrorCode == "AccessDenied", $"the former grantee's send to the recreated queue gave {Py.Repr(err)}");
        Ensure(err!.Message == Denied(caller, "sendmessage", queueArn), $"got {Py.Repr(err!.Message)}");

        await SetPolicy(sqs, newUrl, Policy(roleArn, queueArn));
        var body = $"sent-to-the-new-queue-{roleName}";
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = newUrl, MessageBody = body }), timeoutS: 180.0);
        var got = await Poll(
            async () => ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = newUrl,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
            })).Messages ?? []),
            msgs => msgs!.Count > 0,
            timeoutS: 30.0);
        Ensure(
            (got!.Select(m => m.Body).ToList()).SequenceEqual([body]),
            $"the recreated queue held {Py.Repr(got!.Select(m => m.Body).ToList())}, expected [{Py.Repr(body)}]");
    }

    /// <summary>
    /// The Error dict of a send, or a marker while a just-deleted queue still accepts sends.
    /// </summary>
    private static async Task<AmazonServiceException?> SendOutcome(AmazonSQSClient client, string url, string body)
    {
        try
        {
            await client.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        return new AmazonServiceException("") { ErrorCode = "<accepted>" };
    }

    /// <summary>
    /// CreateQueue under `name` once SQS frees it; only QueueDeletedRecently is retried.
    /// </summary>
    private static async Task<string> Recreate(AmazonSQSClient sqs, string name, double timeoutS = 180.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return (await sqs.CreateQueueAsync(new CreateQueueRequest
                {
                    QueueName = name,
                    Tags = new Dictionary<string, string> { ["sim2real"] = Check },
                })).QueueUrl;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code != "AWS.SimpleQueueService.QueueDeletedRecently" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task DeleteIfPresent(AmazonSQSClient sqs, string name)
    {
        string url = "";
        try
        {
            url = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl;
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "AWS.SimpleQueueService.NonExistentQueue")
            {
                return;
            }

            throw;
        }

        await sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url });
    }

    private static JsonNode? Policy(string roleArn, string queueArn)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "grantee",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
            }),
        };
    }
}
