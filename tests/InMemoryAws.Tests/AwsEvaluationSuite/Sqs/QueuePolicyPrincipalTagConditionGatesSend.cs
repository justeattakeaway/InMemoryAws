// Translated from behavioral/sqs/check_queue_policy_principal_tag_condition_gates_send.py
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

/// <summary>sqs.queue-policy-principal-tag-condition-gates-send</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyPrincipalTagConditionGatesSend
{
    private const string Check = "queue-policy-principal-tag-condition-gates-send";

    private const string Session = "sim2real-behav-abac";
    private const string TagKey = "sim2real-team";

    /// <summary>
    /// A queue policy conditioned on aws:PrincipalTag/sim2real-team = "blue" admits a blue-tagged role and
    /// refuses a red one with AccessDenied, enqueueing nothing; after retagging red to blue a new session
    /// of it is admitted.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-principal-tag-condition-gates-send")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-abac-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (blueName, blueArn) = await CreateRole(ctx, account, Check, team: "blue");
        var (redName, redArn) = await CreateRole(ctx, account, Check, team: "red");
        await SetPolicy(
            sqs,
            url,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "blue-team-sends",
                    ["Effect"] = "Allow",
                    ["Principal"] = "*",
                    ["Action"] = "sqs:SendMessage",
                    ["Resource"] = queueArn,
                    ["Condition"] = new JsonObject
                    {
                        ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{TagKey}"] = "blue", ["aws:PrincipalAccount"] = account },
                    },
                }),
            });
        var blueSqs = ctx.Client(credentials: await Assume(ctx, blueArn, Session));
        var redSqs = ctx.Client(credentials: await Assume(ctx, redArn, Session));

        var blueBody = $"from-blue-{blueName}";
        await UntilAllowed(() => blueSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = blueBody }));

        var err = await Error(() => redSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "from-red-while-red" }));
        Ensure(err.ErrorCode == "AccessDenied", $"a red-tagged role's send gave {Py.Repr(err)}");
        var redCaller = $"arn:aws:sts::{account}:assumed-role/{redName}/{Session}";
        Ensure(err.Message == Denied(redCaller, "sendmessage", queueArn), $"got {Py.Repr(err.Message)}");

        var first = await Drain(sqs, url, 1);
        Ensure(first.SequenceEqual([blueBody]), $"only the blue role's message may be enqueued; owner received {Py.Repr(first)}");

        await iam.TagRoleAsync(new TagRoleRequest { RoleName = redName, Tags = [new IamTag { Key = TagKey, Value = "blue" }] });
        var retaggedSqs = ctx.Client(credentials: await Assume(ctx, redArn, Session));
        var redBody = $"from-red-after-retag-{redName}";
        await UntilAllowed(() => retaggedSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = redBody }), timeoutS: 180.0);
        var second = await Drain(sqs, url, 1);
        Ensure(second.SequenceEqual([redBody]), $"after the retag the owner received {Py.Repr(second)}, expected [{Py.Repr(redBody)}]");
    }

    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, int n, double timeoutS = 30.0)
    {
        List<string> bodies = [];
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (bodies.Count < n && FidelityTime.Monotonic() < deadline)
        {
            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
            })).Messages ?? []))
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var extra = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? []);
        return (List<string>)[.. bodies, .. extra.Select(m => m.Body).ToList()];
    }
}
