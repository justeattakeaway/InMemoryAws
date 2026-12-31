// Translated from behavioral/sqs/check_identity_policy_resourcetag_condition_gates_send_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.identity-policy-resourcetag-condition-gates-send-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityPolicyResourcetagConditionGatesSendMessage
{
    private const string Check = "identity-policy-resourcetag-condition-gates-send-message";

    private const string Session = "sim2real-behav-rtag";
    private const string TagKey = "team";

    /// <summary>
    /// A role whose identity policy allows sqs:SendMessage only when aws:ResourceTag/team equals "a" sends
    /// to a queue tagged team=a and is refused with AccessDenied on a queue tagged team=b, enqueueing
    /// nothing there.
    /// </summary>
    [Test]
    [DisplayName("sqs.identity-policy-resourcetag-condition-gates-send-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var urlA = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rtag-a-"),
            Tags = new Dictionary<string, string> { [TagKey] = "a", ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = urlA }), "AWS.SimpleQueueService.NonExistentQueue"));
        var arnA = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = urlA, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var urlB = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rtag-b-"),
            Tags = new Dictionary<string, string> { [TagKey] = "b", ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = urlB }), "AWS.SimpleQueueService.NonExistentQueue"));
        var arnB = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = urlB, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account);
        await PutRolePolicy(
            ctx,
            roleName,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "sqs:SendMessage",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{TagKey}"] = "a" } },
                }),
            });
        var restrictedSqs = ctx.Client(credentials: await Assume(ctx, roleArn));
        var callerArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";

        // Positive control: the condition's own value (team=a) is admitted, and the message
        // is actually delivered.
        var bodyA = $"allowed-{roleName}";
        string msgId = (await UntilAllowed(
            () => restrictedSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlA, MessageBody = bodyA }),
            BudgetS(ctx, 120.0))).MessageId;
        Ensure(!string.IsNullOrEmpty(msgId), "SendMessage to the team=a queue must succeed under the matching ResourceTag condition");
        var delivered = await ReceiveOne(sqs, urlA, BudgetS(ctx, 30.0));
        Ensure(delivered == bodyA, $"queue A must receive the allowed message; got {Py.Repr(delivered)}");

        // Break exactly one thing: same role, same action, a queue tagged team=b instead.
        var err = await Error(() => restrictedSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = urlB, MessageBody = "should-be-denied" }));
        Ensure(err.ErrorCode == "AccessDenied", $"expected AccessDenied for the team=b queue, got {Py.Repr(err)}");
        Ensure(err.Message == DeniedMessage(callerArn, arnB), $"got {Py.Repr(err)}");

        // Effect absent: the denied send enqueued nothing on queue B.
        var onB = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = urlB, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? []);
        Ensure(onB.Count == 0, $"a denied SendMessage must not have enqueued anything on queue B; received {Py.Repr(onB)}");
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s so the poll fails with its
    /// own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// The exact AccessDenied message real SQS returns when no identity-based policy statement's condition
    /// matches the action on this resource.
    /// </summary>
    private static string DeniedMessage(string callerArn, string queueArn)
    {
        return $"User: {callerArn} is not authorized to perform: sqs:sendmessage on resource: {queueArn} because no identity-based policy allows the sqs:sendmessage action";
    }

    /// <summary>
    /// The Error dict `fn` raises. An unexpected success raises too, naming what came back.
    /// </summary>
    private static async Task<AmazonServiceException> Error(Func<Task<SendMessageResponse>> fn)
    {
        SendMessageResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// Call `fn` until it stops raising AccessDenied (identity-policy propagation), bounded.
    /// </summary>
    private static async Task<SendMessageResponse> UntilAllowed(Func<Task<SendMessageResponse>> fn, double timeoutS, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                last = exc.ErrorCode;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"call never became allowed within {timeoutS}s (last={Py.Repr(last)})");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static async Task<string> ReceiveOne(AmazonSQSClient sqs, string url, double timeoutS, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 })).Messages ?? []);

            if (msgs.Count > 0)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msgs[0].ReceiptHandle });
                return msgs[0].Body;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"no message arrived on {Py.Repr(url)} within {timeoutS}s");
    }

    private static async Task<(string, string)> CreateRole(FidelityContext ctx, string account)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-rtag-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        return (name, role.Arn);
    }

    private static async Task<string> PutRolePolicy(FidelityContext ctx, string roleName, JsonNode? doc)
    {
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-behav-rtag-policy-");
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(doc) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }),
            "NoSuchEntity"));
        return policyName;
    }

    /// <summary>
    /// Session credentials for `role_arn`; AssumeRole retries only while the new trust propagates.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double intervalS = 3.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                if (FidelityTime.Monotonic() > deadline)
                {
                    throw new FidelityAssertionException($"role {roleArn} was never assumable", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        return c;
    }
}
