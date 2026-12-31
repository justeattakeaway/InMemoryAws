// Translated from behavioral/sqs/check_queue_policy_source_arn_condition_denies_a_direct_caller.py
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

/// <summary>sqs.queue-policy-source-arn-condition-denies-a-direct-caller</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicySourceArnConditionDeniesADirectCaller
{
    private const string Check = "queue-policy-source-arn-condition-denies-a-direct-caller";

    private const string Session = "sim2real-behav-direct";

    /// <summary>
    /// An Allow conditioned on ArnEquals aws:SourceArn denies a direct SendMessage (no source ARN):
    /// AccessDenied, nothing enqueued, while an unconditioned read grant works. Rewriting it as
    /// ArnEqualsIfExists lets the same session send, so Condition blocks are actually evaluated.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-source-arn-condition-denies-a-direct-caller")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-srcarn-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        var sourceArn = $"arn:aws:sns:{ctx.Region}:{account}:{FidelityContext.UniqueName("sim2real-behav-topic-")}";

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await SetPolicy(sqs, url, Policy(roleArn, queueArn, new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } }));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));

        // Barrier: the unconditioned statement is in force, so the policy as a whole is.
        var seen = await UntilAllowed(() => roleSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["QueueArn"],
        }));
        Ensure((seen.Attributes ?? [])["QueueArn"] == queueArn, $"role read QueueArn {Py.Repr((seen.Attributes ?? []))}");

        var err = await Error(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "no-source-arn" }));
        Ensure(err.ErrorCode == "AccessDenied", $"a direct send under an aws:SourceArn condition gave {Py.Repr(err)}");
        Ensure(err.Message == Denied(caller, "sendmessage", queueArn), $"got {Py.Repr(err.Message)}");
        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        var sendStmt = (stored!["Statement"]!.AsArray().Where(s => Py.Equal(s?["Sid"], "send"))).First();
        Ensure(
            Py.Equal(sendStmt!["Condition"], new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } }),
            $"stored condition was {Py.Repr(sendStmt?["Condition"])}");
        // Effect absent: nothing was enqueued by the refused send.
        var held = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);
        Ensure(Py.Equal(held, Array.Empty<object>()), $"a refused send must enqueue nothing; owner received {Py.Repr(held)}");

        // Restore: the same key under IfExists matches its absence.
        await SetPolicy(
            sqs,
            url,
            Policy(roleArn, queueArn, new JsonObject { ["ArnEqualsIfExists"] = new JsonObject { ["aws:SourceArn"] = sourceArn } }));
        var body = $"if-exists-{roleName}";
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body }), timeoutS: 180.0);
        var got = await Poll(
            async () => ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []),
            msgs => msgs!.Count > 0,
            timeoutS: 30.0);
        Ensure(
            (got!.Select(m => m.Body).ToList()).SequenceEqual([body]),
            $"owner received {Py.Repr(got!.Select(m => m.Body).ToList())}, expected [{Py.Repr(body)}]");
    }

    private static JsonNode? Policy<T>(string roleArn, string queueArn, T sendCondition)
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
                    ["Resource"] = queueArn,
                    ["Condition"] = ToJson(sendCondition),
                }),
        };
    }
}
