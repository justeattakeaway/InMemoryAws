// Translated from behavioral/sqs/check_queue_policy_naming_the_same_queue_name_in_another_region_grants_nothing.py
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

/// <summary>sqs.queue-policy-naming-the-same-queue-name-in-another-region-grants-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyNamingTheSameQueueNameInAnotherRegionGrantsNothing
{
    private const string Check = "queue-policy-naming-the-same-queue-name-in-another-region-grants-nothing";

    private const string Session = "sim2real-behav-xr-policy";
    private const string NoSuchQueue = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// A home-queue policy statement whose Resource is a same-named queue's ARN in another region is stored
    /// as written but authorizes sends to neither queue; pointing it at the home ARN admits sends home
    /// only, and only that message lands on the home queue.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-naming-the-same-queue-name-in-another-region-grants-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var home = ctx.Sqs;
        var altRegion = OtherRegion(ctx.Region);
        var alt = ctx.Client(region: altRegion);
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var name = FidelityContext.UniqueName("sim2real-behav-xr-pol-");

        var homeUrl = (await home.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => DeleteQuietly(home, homeUrl));
        var farUrl = (await alt.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => DeleteQuietly(alt, farUrl));
        var homeArn = ((await home.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = homeUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        var farArn = ((await alt.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = farUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        Ensure(
            homeArn != farArn && Py.RSplit(homeArn, ":", 1)[^1] == Py.RSplit(farArn, ":", 1)[^1],
            "the two queues must share a name and differ only by region");

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await SetPolicy(home, homeUrl, Policy(roleArn, homeArn, farArn));
        var creds = await Assume(ctx, roleArn, Session);
        var roleHome = ctx.Client(credentials: creds);
        var roleFar = ctx.Client(region: altRegion, credentials: creds);

        var seen = await UntilAllowed(() => roleHome.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = homeUrl,
            AttributeNames = ["QueueArn"],
        }));
        Ensure((seen.Attributes ?? [])["QueueArn"] == homeArn, $"role read {Py.Repr((seen.Attributes ?? []))}");

        var stored = JsonNode.Parse(
            ((await home.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = homeUrl, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        var sendStmt = (stored!["Statement"]!.AsArray().Where(s => Py.Equal(s?["Sid"], "send"))).First();
        Ensure(Py.Equal(sendStmt!["Resource"], farArn), $"the home policy should store the other region's ARN as written, got {Py.Repr(sendStmt)}");

        var err = await Error(() => roleHome.SendMessageAsync(new SendMessageRequest { QueueUrl = homeUrl, MessageBody = "home-under-far" }));
        Ensure(err.ErrorCode == "AccessDenied", $"send home under a far-region statement gave {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "sendmessage", homeArn), $"got {Py.Repr(err.Message)}");
        err = await Error(() => roleFar.SendMessageAsync(new SendMessageRequest { QueueUrl = farUrl, MessageBody = "far-via-home" }));
        Ensure(err.ErrorCode == "AccessDenied", $"the home queue's policy must not authorize sends to the far queue; got {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "sendmessage", farArn), $"got {Py.Repr(err.Message)}");

        await SetPolicy(home, homeUrl, Policy(roleArn, homeArn, homeArn));
        var body = $"home-under-home-{roleName}";
        await UntilAllowed(() => roleHome.SendMessageAsync(new SendMessageRequest { QueueUrl = homeUrl, MessageBody = body }), timeoutS: 180.0);
        err = await Error(() => roleFar.SendMessageAsync(new SendMessageRequest { QueueUrl = farUrl, MessageBody = "far-still" }));
        Ensure(err.ErrorCode == "AccessDenied", $"the far queue must stay closed; got {Py.Repr(err)}");

        var onHome = await Poll(
            async () => ((await home.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = homeUrl,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
            })).Messages ?? []),
            msgs => msgs!.Count > 0,
            timeoutS: 30.0);
        Ensure(
            (onHome!.Select(m => m.Body).ToList()).SequenceEqual([body]),
            $"the home queue held {Py.Repr(onHome!.Select(m => m.Body).ToList())}, expected [{Py.Repr(body)}]");
        var onFar = ((await alt.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = farUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);
        Ensure(Py.Equal(onFar, Array.Empty<object>()), $"the far queue must hold nothing; it held {Py.Repr(onFar.Select(m => m.Body).ToList())}");
    }

    private static string OtherRegion(string region)
    {
        return region != "us-east-1" ? "us-east-1" : "us-west-2";
    }

    private static async Task DeleteQuietly(AmazonSQSClient sqs, string url)
    {
        try
        {
            await sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != NoSuchQueue)
            {
                throw;
            }
        }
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
