// Translated from behavioral/iam__sqs__sts/check_queue_policy_naming_one_role_session_admits_it_and_a_sibling_session_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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

/// <summary>iam__sqs__sts.queue-policy-naming-one-role-session-admits-it-and-a-sibling-session-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyNamingOneRoleSessionAdmitsItAndASiblingSessionRejected
{
    private const string Check = "queue-policy-naming-one-role-session-admits-it-and-a-sibling-session-rejected";

    private const double PropagationS = 120.0;

    /// <summary>
    /// A queue policy whose Principal is one assumed-role session ARN lets that session send, while another
    /// session of the same role is refused AccessDenied until the policy names it too. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.queue-policy-naming-one-role-session-admits-it-and-a-sibling-session-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        var sts = ctx.Sts;

        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        var roleName = FidelityContext.UniqueName("sim2real-xsvc-sessprinc-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:{Regex.Escape(partition)}:iam::{ctx.Account}:role/{Regex.Escape(roleName)}", roleArn).Success,
            $"CreateRole returned {Py.Repr(roleArn)} for role {Py.Repr(roleName)}");

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-sessq-");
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

        var grantedName = "granted-session";
        var otherName = "sibling-session";
        var granted = await Session(sts, roleArn, grantedName);
        var other = await Session(sts, roleArn, otherName);
        var grantedArn = granted.AssumedRoleUser.Arn;
        var otherArn = other.AssumedRoleUser.Arn;

        foreach (var (name, arn) in new[] { (grantedName, grantedArn), (otherName, otherArn) })
        {
            Ensure(
                arn == $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/{name}",
                $"AssumeRole returned session ARN {Py.Repr(arn)} for session {Py.Repr(name)}");
        }

        var grantedSqs = ctx.Client(credentials: Creds(granted));
        var otherSqs = ctx.Client(credentials: Creds(other));

        await SetPolicy(sqs, url, Policy(queueArn, new JsonArray((JsonNode?)grantedArn)));
        var budget = Budget(ctx, PropagationS);
        await UntilSent(grantedSqs, url, "from-granted", Denial(grantedArn, queueArn), budget, "the session the policy names");

        var refused = await SendOutcome(otherSqs, url, "from-sibling");
        var expected = Denial(otherArn, queueArn);
        Ensure(
            Py.Equal(refused, expected),
            $"a session of the same role that the queue policy does not name got {Py.Repr(refused)}; expected {Py.Repr(expected)}");

        var delivered = await Bodies(sqs, url, new HashSet<string> { "from-granted" }, budget);
        Ensure(
            !delivered.Contains("from-sibling"),
            $"the refused send was delivered anyway; the queue held {Py.Repr(delivered.Order(StringComparer.Ordinal).ToList())}");

        // The one change: the policy names the sibling session as well.
        await SetPolicy(sqs, url, Policy(queueArn, new JsonArray(grantedArn, otherArn)));
        await UntilSent(otherSqs, url, "from-sibling", Denial(otherArn, queueArn), budget, "the sibling once the policy names it");
        await Bodies(sqs, url, new HashSet<string> { "from-sibling" }, budget);
    }

    private static double Budget(FidelityContext ctx, double cap)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? cap : Math.Max(10.0, Math.Min(cap, left!.Value - 90.0));
    }

    /// <summary>
    /// AssumeRole, retried only while a new role's trust is refused, bounded at ten attempts.
    /// </summary>
    private static async Task<AssumeRoleResponse> Session(AmazonSecurityTokenServiceClient sts, string roleArn, string name)
    {
        var pause = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = name, DurationSeconds = 900 });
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

    /// <summary>
    /// SendMessage's MessageId, or the (code, message) that refused it.
    /// </summary>
    private static async Task<object> SendOutcome(AmazonSQSClient sqs, string url, string body)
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
    /// Repeat SendMessage while it gets `denied`, the policy not yet in force; raises on timeout.
    /// </summary>
    private static async Task<string> UntilSent(AmazonSQSClient sqs, string url, string body, (string, string) denied, double budgetS, string about)
    {
        var end = FidelityTime.Monotonic() + budgetS;
        var pause = 2.0;

        while (true)
        {
            var got = await SendOutcome(sqs, url, body);

            if (got is string messageId)
            {
                return messageId;
            }

            if (!Py.Equal(got, denied) || FidelityTime.Monotonic() >= end)
            {
                throw Fail($"{about}: SendMessage still refused after {budgetS:F0}s: {Py.Repr(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 8.0);
        }
    }

    /// <summary>
    /// Receive (and delete) until every body in `want` arrived; returns every distinct body seen.
    /// </summary>
    private static async Task<HashSet<string>> Bodies(AmazonSQSClient sqs, string url, HashSet<string> want, double budgetS)
    {
        var end = FidelityTime.Monotonic() + budgetS;
        var seen = new HashSet<string>();

        while (!want.IsSubsetOf(seen))
        {
            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail(
                    $"queue delivered {Py.Repr(seen.Order(StringComparer.Ordinal).ToList())}; still missing {Py.Repr(want.Except(seen).ToHashSet().Order(StringComparer.Ordinal).ToList())}");
            }

            var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                VisibilityTimeout = 60,
            })).Messages ?? []);

            foreach (var m in msgs)
            {
                seen.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return seen;
    }

    private static string Policy(string queueArn, JsonNode? principals)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SessionSend",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principals?.DeepClone() },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
            }),
        });
    }

    /// <summary>
    /// SetQueueAttributes, retried while SQS does not yet resolve a new principal.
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

    private static AWSCredentials Creds(AssumeRoleResponse assumed)
    {
        var c = assumed.Credentials;
        return c;
    }
}
