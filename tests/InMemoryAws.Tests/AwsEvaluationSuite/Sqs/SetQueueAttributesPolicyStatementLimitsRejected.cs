// Translated from behavioral/sqs/check_set_queue_attributes_policy_statement_limits_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.set-queue-attributes-policy-statement-limits-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetQueueAttributesPolicyStatementLimitsRejected
{
    private const string Check = "set-queue-attributes-policy-statement-limits-rejected";

    private const double PrincipalPropagationS = 180;

    /// <summary>
    /// SetQueueAttributes rejects a Policy document over 8,192 bytes, a statement with more than 10
    /// conditions, more than 7 actions, or more than 50 principals, each with its exact message and nothing
    /// stored; a document one under each bound persists. Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-basic-architecture.html
    /// </summary>
    [Test]
    [DisplayName("sqs.set-queue-attributes-policy-statement-limits-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var accountId = ctx.Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-polstmt-"),
            Tags = new Dictionary<string, string> { ["sim2real-check"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var arn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        await CheckSizeLimit(sqs, url, arn, accountId);
        await CheckConditionLimit(sqs, url, arn, accountId);
        await CheckActionLimit(sqs, url, arn, accountId);
        await CheckPrincipalLimit(ctx, sqs, iam, url, arn);
    }

    /// <summary>
    /// A Policy document whose serialized size exceeds 8,192 bytes is refused; a small one with the
    /// identical shape persists.
    /// </summary>
    private static async Task CheckSizeLimit(AmazonSQSClient sqs, string url, string arn, string accountId)
    {
        var oversized = PolicyWithCondition(arn, accountId, new JsonObject { ["aws:SourceAccount"] = new string('x', 7900) });
        Ensure(Dumps(oversized).Length > 8192, "the oversized probe must itself exceed the bound");
        var (code, message) = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(oversized) },
        }));
        Ensure(code == "OverLimit", $"oversized Policy: expected OverLimit, got {Py.Repr(code)}");
        Ensure(message == "Submitted policy is over max allowed size.", $"oversized Policy: unexpected message {Py.Repr(message)}");
        await AssertNoPolicy(sqs, url, "oversized Policy");

        var small = PolicyWithCondition(arn, accountId, new JsonObject { ["aws:SourceAccount"] = new string('x', 10) });
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(small) },
        });
        var stored = await GetPolicy(sqs, url);
        Ensure(Py.Equal(stored, small), $"a well-under-size Policy did not persist verbatim: {Py.Repr(stored)}");
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });
    }

    /// <summary>
    /// A statement with 11 conditions is refused; the same statement with 10 persists.
    /// </summary>
    private static async Task CheckConditionLimit(AmazonSQSClient sqs, string url, string arn, string accountId)
    {
        JsonNode? conditions11 = new JsonObject
        {
            ["StringEquals"] = ToJson(Enumerable.Range(0, 11).ToDictionary(i => $"aws:PrincipalTag/sim2real{i}", i => $"v{i}")),
        };
        var (code, message) = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(PolicyWithCondition(arn, accountId, null, conditions11?.DeepClone())) },
        }));
        Ensure(code == "OverLimit", $"11 conditions: expected OverLimit, got {Py.Repr(code)}");
        Ensure(
            message == "11 conditions were found in a statement from the submitted policy, max allowed is 10",
            $"11 conditions: unexpected message {Py.Repr(message)}");
        await AssertNoPolicy(sqs, url, "11-condition Policy");

        JsonNode? conditions10 = new JsonObject
        {
            ["StringEquals"] = ToJson(Enumerable.Range(0, 10).ToDictionary(i => $"aws:PrincipalTag/sim2real{i}", i => $"v{i}")),
        };
        var policy10 = PolicyWithCondition(arn, accountId, null, conditions10?.DeepClone());
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(policy10) },
        });
        var stored = await GetPolicy(sqs, url);
        Ensure(Py.Equal(stored, policy10), $"a 10-condition Policy did not persist verbatim: {Py.Repr(stored)}");
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });
    }

    /// <summary>
    /// A statement naming 8 actions is refused; the same statement with 7 persists.
    /// </summary>
    private static async Task CheckActionLimit(AmazonSQSClient sqs, string url, string arn, string accountId)
    {
        List<string> allActions = 
        [
            "SQS:SendMessage",
            "SQS:ReceiveMessage",
            "SQS:DeleteMessage",
            "SQS:GetQueueAttributes",
            "SQS:GetQueueUrl",
            "SQS:ChangeMessageVisibility",
            "SQS:PurgeQueue",
            "SQS:SetQueueAttributes",
        ];
        var (code, message) = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(PolicyWithActions(arn, accountId, ToJson(allActions))) },
        }));
        Ensure(code == "OverLimit", $"8 actions: expected OverLimit, got {Py.Repr(code)}");
        Ensure(
            message == "8 actions were found in a statement from the submitted policy, max allowed is 7",
            $"8 actions: unexpected message {Py.Repr(message)}");
        await AssertNoPolicy(sqs, url, "8-action Policy");

        var policy7 = PolicyWithActions(arn, accountId, ToJson(allActions.Take(7).ToList()));
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(policy7) },
        });
        var stored = await GetPolicy(sqs, url);
        Ensure(Py.Equal(stored, policy7), $"a 7-action Policy did not persist verbatim: {Py.Repr(stored)}");
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });
    }

    /// <summary>
    /// A statement naming 50 distinct IAM users persists; the same statement naming 51 is refused. SQS
    /// refuses a principal it cannot resolve yet with a generic message, so the 50-user policy and a policy
    /// naming the 51st user are retried until accepted before the 51-user refusal is sent.
    /// </summary>
    private static async Task CheckPrincipalLimit(FidelityContext ctx, AmazonSQSClient sqs, AmazonIdentityManagementServiceClient iam, string url, string arn)
    {
        List<string> users = [];

        foreach (var i in Enumerable.Range(0, 51))
        {
            var name = FidelityContext.UniqueName($"sim2real-behav-polprincipal-{i}-");
            var userArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
            users.Add(userArn);
        }

        var policy50 = PolicyWithPrincipals(arn, ToJson(users.Take(50).ToList()));
        await SetPolicyOncePrincipalsResolve(ctx, sqs, url, policy50?.DeepClone());
        var stored = await GetPolicy(sqs, url);
        JsonNode? storedPrincipals = Truthy(stored) ? stored!["Statement"]![0]!["Principal"]!["AWS"] : null;
        Ensure(
            Truthy(stored) && (storedPrincipals!.AsArray().Select(x => x!.GetValue<string>()).Order(StringComparer.Ordinal).ToList()).SequenceEqual(users.Take(50).ToList().Order(StringComparer.Ordinal).ToList()),
            $"a 50-principal Policy did not persist the same principal set: {Py.Repr(storedPrincipals)}");
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });

        await SetPolicyOncePrincipalsResolve(ctx, sqs, url, PolicyWithPrincipals(arn, ToJson(users.Skip(50).ToList())));
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = "" },
        });

        var (code, message) = await Error(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(PolicyWithPrincipals(arn, ToJson(users))) },
        }));
        Ensure(code == "InvalidAttributeValue", $"51 principals: expected InvalidAttributeValue, got {Py.Repr(code)}");
        Ensure(
            message == "Invalid value for the parameter 51 principals were found in a statement from the submitted policy, max allowed is 50.",
            $"51 principals: unexpected message {Py.Repr(message)}");
        await AssertNoPolicy(sqs, url, "51-principal Policy");
    }

    /// <summary>
    /// SetQueueAttributes(Policy), retried only while SQS cannot yet resolve a new IAM principal.
    /// </summary>
    private static async Task SetPolicyOncePrincipalsResolve(FidelityContext ctx, AmazonSQSClient sqs, string url, JsonNode? policy)
    {
        var timeoutS = BudgetS(ctx, PrincipalPropagationS);
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
                {
                    QueueUrl = url,
                    Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(policy) },
                });
                return;
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.Message != "Invalid value for the parameter Policy.")
                {
                    throw;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"SQS still refused the new IAM users as principals after {timeoutS:F0}s: {Py.Repr(err)}",
                        exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    /// <summary>
    /// A wait's timeout, bounded by the runner's remaining time so the wait fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    private static JsonNode? PolicyWithCondition(string arn, string accountId, JsonNode? condition, JsonNode? conditions = null)
    {
        // A bare account-id Principal reads back normalized to its root ARN; writing the root ARN
        // directly keeps the round-trip assertion about this check's own claim, not that normalization.
        JsonNode? stmt = new JsonObject
        {
            ["Sid"] = "SimReal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
            ["Action"] = "SQS:SendMessage",
            ["Resource"] = arn,
        };

        if (condition is not null)
        {
            stmt!["Condition"] = new JsonObject { ["StringEquals"] = condition?.DeepClone() };
        }
        else if (conditions is not null)
        {
            stmt!["Condition"] = conditions?.DeepClone();
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
    }

    private static JsonNode? PolicyWithActions(string arn, string accountId, JsonNode? actions)
    {
        JsonNode? stmt = new JsonObject
        {
            ["Sid"] = "SimReal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
            ["Action"] = actions?.DeepClone(),
            ["Resource"] = arn,
        };
        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
    }

    private static JsonNode? PolicyWithPrincipals(string arn, JsonNode? principals)
    {
        JsonNode? stmt = new JsonObject
        {
            ["Sid"] = "SimReal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = principals?.DeepClone() },
            ["Action"] = "SQS:SendMessage",
            ["Resource"] = arn,
        };
        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
    }

    private static async Task<JsonNode?> GetPolicy(AmazonSQSClient sqs, string url)
    {
        var raw = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? []).GetValueOrDefault("Policy");
        return raw is null ? null : JsonNode.Parse(raw!);
    }

    private static async Task AssertNoPolicy(AmazonSQSClient sqs, string url, string label)
    {
        var stored = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes ?? []).GetValueOrDefault("Policy");
        Ensure(stored is null, $"{label} was refused but a Policy is still stored: {Py.Repr(stored)}");
    }

    /// <summary>
    /// The (Code, Message) of the ClientError `fn` raises. An unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
}
