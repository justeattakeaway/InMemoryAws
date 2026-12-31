// Translated from behavioral/sqs/check_queue_policy_action_names_outside_the_sqs_action_list_rejected.py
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

/// <summary>sqs.queue-policy-action-names-outside-the-sqs-action-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyActionNamesOutsideTheSqsActionListRejected
{
    private const string Check = "queue-policy-action-names-outside-the-sqs-action-list-rejected";

    private const string Session = "sim2real-behav-actions";
    private static readonly (string, string, string, string, string) RefusedActions = ("sqs:Send*", "sqs:*Message", "sqs:SendMessageBatch", "sqs:Bogus", "*");

    /// <summary>
    /// Queue-policy Actions outside SQS's action list (partial wildcards, batch names, unknown, bare "*")
    /// are refused with InvalidParameterValue and leave the existing policy in force; a lower-case
    /// "sqs:sendmessage" is stored as written and enforced, and "sqs:*" is accepted.
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-policy-action-names-outside-the-sqs-action-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-actions-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account, Check);
        await SetPolicy(sqs, url, Policy(roleArn, queueArn, "sqs:sendmessage"));
        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        Ensure(Py.Equal(stored!["Statement"]![0]!["Action"], "sqs:sendmessage"), $"stored Action {Py.Repr(stored!["Statement"]![0])}");
        var roleSqs = ctx.Client(credentials: await Assume(ctx, roleArn, Session));
        await UntilAllowed(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "lower-case-action" }));

        foreach (var action in new[] { RefusedActions.Item1, RefusedActions.Item2, RefusedActions.Item3, RefusedActions.Item4, RefusedActions.Item5 })
        {
            var err = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = url,
                Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(Policy(roleArn, queueArn, action)) },
            }));
            Ensure(err.ErrorCode == "InvalidParameterValue", $"Action {Py.Repr(action)} gave {Py.Repr(err)}");
            Ensure(
                err.Message == $"Value {action} for parameter ActionName is invalid. Reason: Please refer to the appropriate WSDL for a list of valid actions.",
                $"Action {Py.Repr(action)}: got {Py.Repr(err.Message)}");
            var after = JsonNode.Parse(
                ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
            Ensure(Py.Equal(after, stored), $"a refused Action {Py.Repr(action)} changed the stored policy to {Py.Repr(after)}");
        }

        // Effect absent: the original grant is still enforced after every refused update.
        await roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "after-refused-updates" });

        await SetPolicy(sqs, url, Policy(roleArn, queueArn, "sqs:*"));
        stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        Ensure(Py.Equal(stored!["Statement"]![0]!["Action"], "sqs:*"), $"stored Action {Py.Repr(stored!["Statement"]![0])}");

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
            bodies.Order(StringComparer.Ordinal).ToList().SequenceEqual(["after-refused-updates", "lower-case-action"]),
            $"owner received {Py.Repr(bodies.Order(StringComparer.Ordinal).ToList())}");
    }

    private static JsonNode? Policy(string roleArn, string queueArn, string action)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "role",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = action,
                ["Resource"] = queueArn,
            }),
        };
    }
}
