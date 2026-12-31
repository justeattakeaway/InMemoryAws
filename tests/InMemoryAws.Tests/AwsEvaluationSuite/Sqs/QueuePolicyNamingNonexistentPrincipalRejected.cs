// Translated from behavioral/sqs/check_queue_policy_naming_nonexistent_principal_rejected.py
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

/// <summary>sqs.queue-policy-naming-nonexistent-principal-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyNamingNonexistentPrincipalRejected
{
    private const string Check = "queue-policy-naming-nonexistent-principal-rejected";

    private const string Session = "sim2real-behav-grantee";

    /// <summary>
    /// A queue policy naming a nonexistent role is refused with InvalidAttributeValue by SetQueueAttributes
    /// (existing policy stays in force) and by CreateQueue (no queue created); a policy naming an existing
    /// role is accepted and reads back with that principal.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-naming-nonexistent-principal-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-ghostpol-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        // Positive control first: a policy naming a role that exists is accepted and enforced.
        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        var good = Policy(roleArn, queueArn);
        await SetPolicy(sqs, url, good?.DeepClone());
        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        Ensure(
            Py.Equal(stored!["Statement"]![0]!["Principal"], new JsonObject { ["AWS"] = roleArn }),
            $"stored principal {Py.Repr(stored!["Statement"]![0])}");
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "before-refused-update" }));

        var ghostArn = $"arn:aws:iam::{account}:role/{FidelityContext.UniqueName("sim2real-behav-neverexisted-")}";
        var err = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(Policy(ghostArn, queueArn)) },
        }));
        Ensure(err.ErrorCode == "InvalidAttributeValue", $"a policy naming a nonexistent role gave {Py.Repr(err)}");
        Ensure(err.Message == "Invalid value for the parameter Policy.", $"got {Py.Repr(err.Message)}");

        // Effect absent: the existing policy is untouched and still enforced for its grantee.
        var after = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        Ensure(Py.Equal(after, stored), $"a refused update changed the stored policy to {Py.Repr(after)}");
        var body = $"after-refused-update-{roleName}";
        await roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });

        var ghostQueue = FidelityContext.UniqueName("sim2real-behav-ghostq-");
        err = await Error(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = ghostQueue,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(Policy(ghostArn, queueArn)) },
        }));
        Ensure(err.ErrorCode == "InvalidAttributeValue", $"CreateQueue with a nonexistent principal gave {Py.Repr(err)}");
        Ensure(err.Message == "Invalid value for the parameter Policy.", $"got {Py.Repr(err.Message)}");
        err = await Error(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = ghostQueue }));
        Ensure(err.ErrorCode == "AWS.SimpleQueueService.NonExistentQueue", $"the refused CreateQueue left a queue: {Py.Repr(err)}");
        Ensure(err.Message == "The specified queue does not exist.", $"got {Py.Repr(err.Message)}");

        List<string> bodies = [];
        var deadline = FidelityTime.Monotonic() + 30.0;

        while (bodies.Count < 2 && FidelityTime.Monotonic() < deadline)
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

        Ensure(
            bodies.Order(StringComparer.Ordinal).ToList().SequenceEqual(new[]
            {
                "before-refused-update",
                body,
            }.Order(StringComparer.Ordinal).ToList()),
            $"owner received {Py.Repr(bodies)}");
    }

    private static JsonNode? Policy(string principalArn, string queueArn)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "grantee",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principalArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
            }),
        };
    }
}
