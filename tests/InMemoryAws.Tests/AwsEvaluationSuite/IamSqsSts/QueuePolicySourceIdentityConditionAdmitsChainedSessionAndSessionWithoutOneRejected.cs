// Translated from behavioral/iam__sqs__sts/check_queue_policy_source_identity_condition_admits_chained_session_and_session_without_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.queue-policy-source-identity-condition-admits-chained-session-and-session-without-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicySourceIdentityConditionAdmitsChainedSessionAndSessionWithoutOneRejected
{
    private const string Check = "queue-policy-source-identity-condition-admits-chained-session-and-session-without-one-rejected";

    private const double PropagationS = 120.0;

    /// <summary>
    /// A queue policy allowing a role only for one aws:SourceIdentity admits the session that set it and a
    /// chained session that inherited it, and refuses a session of that role without one. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_monitor.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.queue-policy-source-identity-condition-admits-chained-session-and-session-without-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        var sts = ctx.Sts;

        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        var root = $"arn:{partition}:iam::{ctx.Account}:root";
        var senderName = FidelityContext.UniqueName("sim2real-xsvc-srcid-");
        var senderArn = $"arn:{partition}:iam::{ctx.Account}:role/{senderName}";
        var sourceIdentity = "auditor-" + FidelityContext.UniqueName("").Trim("-".ToCharArray())[^8..];

        var launcherName = FidelityContext.UniqueName("sim2real-xsvc-srcid-launch-");
        var launcherArn = await Role(
            ctx,
            iam,
            launcherName,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = root },
                    ["Action"] = "sts:AssumeRole",
                }),
            },
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                    ["Resource"] = senderArn,
                }),
            });
        var gotArn = await Role(
            ctx,
            iam,
            senderName,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = root },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                }),
            },
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
                    ["Resource"] = senderArn,
                }),
            });
        Ensure(gotArn == senderArn, $"CreateRole returned {Py.Repr(gotArn)}, expected {Py.Repr(senderArn)}");
        Ensure(
            Py.FullMatch($@"arn:{Regex.Escape(partition)}:iam::{ctx.Account}:role/{Regex.Escape(launcherName)}", launcherArn).Success,
            $"CreateRole returned {Py.Repr(launcherArn)} for {Py.Repr(launcherName)}");

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-srcidq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(
            () => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "QueueDoesNotExist"));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        Ensure(
            queueArn == $"arn:{partition}:sqs:{ctx.Region}:{ctx.Account}:{queueName}",
            $"GetQueueAttributes returned QueueArn {Py.Repr(queueArn)} for queue {Py.Repr(queueName)}");

        var launcher = await Assume(sts, launcherArn, "launcher", new AssumeRoleRequest());
        var launcherSts = ctx.StsClient(credentials: Creds(launcher));
        var marked = await Assume(launcherSts, senderArn, "marked", new AssumeRoleRequest { SourceIdentity = sourceIdentity });
        var bare = await Assume(launcherSts, senderArn, "unmarked", new AssumeRoleRequest());
        Ensure(
            marked.SourceIdentity == sourceIdentity,
            $"AssumeRole echoed SourceIdentity {Py.Repr(marked.SourceIdentity)}, expected {Py.Repr(sourceIdentity)}");
        Ensure(bare.SourceIdentity is null, $"a session assumed without SourceIdentity reported {Py.Repr(bare.SourceIdentity)}");
        // The chained hop passes no SourceIdentity; the one its caller set carries over.
        var chained = await Assume(ctx.StsClient(credentials: Creds(marked)), senderArn, "chained", new AssumeRoleRequest());
        Ensure(
            chained.SourceIdentity == sourceIdentity,
            $"the chained session reported SourceIdentity {Py.Repr(chained.SourceIdentity)}, expected the inherited {Py.Repr(sourceIdentity)}");

        var policy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SendOnlyWithSourceIdentity",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = senderArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceIdentity"] = sourceIdentity } },
            }),
        });
        await SetPolicy(sqs, url, policy);

        var budget = Budget(ctx, PropagationS);
        await SendOnceLive(
            ctx.Client(credentials: Creds(marked)),
            url,
            "marked",
            Denial(marked.AssumedRoleUser.Arn, queueArn),
            budget,
            "the session that set the source identity");

        var bareArn = bare.AssumedRoleUser.Arn;
        Ensure(
            bareArn == $"arn:{partition}:sts::{ctx.Account}:assumed-role/{senderName}/unmarked",
            $"AssumeRole returned session ARN {Py.Repr(bareArn)}");
        var refused = await Send(ctx.Client(credentials: Creds(bare)), url, "unmarked");
        var expected = Denial(bareArn, queueArn);
        Ensure(Py.Equal(refused, expected), $"a session of the role with no source identity got {Py.Repr(refused)}; expected {Py.Repr(expected)}");

        await SendOnceLive(
            ctx.Client(credentials: Creds(chained)),
            url,
            "chained",
            Denial(chained.AssumedRoleUser.Arn, queueArn),
            budget,
            "the chained session that inherited the source identity");
        var delivered = await Drain(sqs, url, new HashSet<string> { "marked", "chained" }, budget);
        Ensure(
            !delivered.Contains("unmarked"),
            $"the refused send was delivered anyway; the queue held {Py.Repr(delivered.Order(StringComparer.Ordinal).ToList())}");
    }

    private static double Budget(FidelityContext ctx, double cap)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? cap : Math.Max(10.0, Math.Min(cap, left!.Value - 90.0));
    }

    /// <summary>
    /// AssumeRole, retried only while new roles and grants are refused, at most ten attempts.
    /// </summary>
    private static async Task<AssumeRoleResponse> Assume(AmazonSecurityTokenServiceClient sts, string roleArn, string name, AssumeRoleRequest extra)
    {
        var pause = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(
                    With(extra, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = name;
                        r.DurationSeconds = 900;
                    }));
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.6, 15.0);
        }

        throw Fail("unreachable");
    }

    private static AWSCredentials Creds(AssumeRoleResponse assumed)
    {
        var c = assumed.Credentials;
        return c;
    }

    /// <summary>
    /// SendMessage's MessageId, or the (code, message) that refused it.
    /// </summary>
    private static async Task<object> Send(AmazonSQSClient sqs, string url, string body)
    {
        try
        {
            return (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }
    }

    /// <summary>
    /// The refusal SQS gives a same-account session that no policy lets send to the queue.
    /// </summary>
    private static (string, string) Denial(string sessionArn, string queueArn)
    {
        return ("AccessDenied", $"User: {sessionArn} is not authorized to perform: sqs:sendmessage on resource: {queueArn} because no identity-based policy allows the sqs:sendmessage action");
    }

    /// <summary>
    /// SendMessage repeated while it gets `denied`, the policy not yet in force; raises on timeout.
    /// </summary>
    private static async Task<string> SendOnceLive(AmazonSQSClient sqs, string url, string body, (string, string) denied, double budgetS, string who)
    {
        var end = FidelityTime.Monotonic() + budgetS;
        var pause = 2.0;

        while (true)
        {
            var got = await Send(sqs, url, body);

            if (got is string messageId)
            {
                return messageId;
            }

            if (!Py.Equal(got, denied) || FidelityTime.Monotonic() >= end)
            {
                throw Fail($"{who}: SendMessage refused for {budgetS:F0}s, last {Py.Repr(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 8.0);
        }
    }

    /// <summary>
    /// Receive and delete until every body in `want` has arrived; returns all distinct bodies.
    /// </summary>
    private static async Task<HashSet<string>> Drain(AmazonSQSClient sqs, string url, HashSet<string> want, double budgetS)
    {
        var end = FidelityTime.Monotonic() + budgetS;
        var got = new HashSet<string>();

        while (!want.IsSubsetOf(got))
        {
            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"received {Py.Repr(got)}, never {Py.Repr(want.Except(got).ToHashSet().Order(StringComparer.Ordinal).ToList())}");
            }

            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                VisibilityTimeout = 60,
            })).Messages ?? []))
            {
                got.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return got;
    }

    /// <summary>
    /// SetQueueAttributes, retried while SQS does not yet resolve a new role as a principal.
    /// </summary>
    private static async Task SetPolicy(AmazonSQSClient sqs, string url, string policy)
    {
        var pause = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
                {
                    QueueUrl = url,
                    Attributes = new Dictionary<string, string> { ["Policy"] = policy },
                });
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "InvalidAttributeValue" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.6, 15.0);
        }
    }

    private static async Task<string> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? trust, JsonNode? inline)
    {
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "session-use", PolicyDocument = Dumps(inline) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "session-use" }),
            "NoSuchEntity"));
        return arn;
    }
}
