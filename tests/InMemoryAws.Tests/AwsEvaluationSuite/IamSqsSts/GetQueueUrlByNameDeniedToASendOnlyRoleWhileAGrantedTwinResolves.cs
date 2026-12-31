// Translated from behavioral/iam__sqs__sts/check_get_queue_url_by_name_denied_to_a_send_only_role_while_a_granted_twin_resolves.py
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
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.get-queue-url-by-name-denied-to-a-send-only-role-while-a-granted-twin-resolves</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetQueueUrlByNameDeniedToASendOnlyRoleWhileAGrantedTwinResolves
{
    private const string Check = "get-queue-url-by-name-denied-to-a-send-only-role-while-a-granted-twin-resolves";

    private const string Session = "sim2real-name-lookup";
    private static readonly (string, string) GoneQueue = ("AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist");

    /// <summary>
    /// A send-only role reaches a queue by URL, but its lookup by name is refused with the missing-queue
    /// code and a message unlike a never-created name's; a twin granted sqs:GetQueueUrl resolves the name
    /// to the queue's own URL and a send through it arrives. Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/troubleshooting-access-denied.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.get-queue-url-by-name-denied-to-a-send-only-role-while-a-granted-twin-resolves")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;

        var name = FidelityContext.UniqueName("sim2real-xsvc-lookup-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), GoneQueue.Item1, GoneQueue.Item2));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var sendOnly = await MakeRole(ctx, iam, "sim2real-xsvc-sendonly-", ["sqs:SendMessage"], queueArn);
        var lookup = await MakeRole(ctx, iam, "sim2real-xsvc-lookup-", ["sqs:GetQueueUrl", "sqs:SendMessage"], queueArn);
        var sendSqs = ctx.Client(credentials: await SessionCreds(ctx, sendOnly));
        var lookupSqs = ctx.Client(credentials: await SessionCreds(ctx, lookup));
        var missing = "AWS.SimpleQueueService.NonExistentQueue";

        // Controls: the send grant alone reaches the queue by URL, and the twin holding
        // sqs:GetQueueUrl resolves the name to the queue's own URL and sends through it.
        var byUrl = $"sent-by-url-{name}";
        await RetryDenied(() => sendSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = byUrl }), "AccessDenied");
        var got = await Drain(sqs, url, 1);
        Ensure(got.SequenceEqual([byUrl]), $"the send by URL delivered {Py.Repr(got)}, expected [{Py.Repr(byUrl)}]");
        string resolved = (await RetryDenied(() => lookupSqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }), missing)).QueueUrl;
        Ensure(resolved == url, $"the granted lookup resolved {Py.Repr(name)} to {Py.Repr(resolved)}, expected {Py.Repr(url)}");
        var byName = $"sent-by-resolved-name-{name}";
        await lookupSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = resolved, MessageBody = byName });
        got = await Drain(sqs, url, 1);
        Ensure(got.SequenceEqual([byName]), $"the send through the resolved URL delivered {Py.Repr(got)}, expected [{Py.Repr(byName)}]");

        // A denied lookup answers with the missing-queue code; its message, unlike a missing name's,
        // also allows for a lack of access.
        var denied = await Refusal(() => sendSqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        var expected = (missing, "The specified queue does not exist or you do not have access to it.");
        Ensure(denied == expected, $"the name lookup without sqs:GetQueueUrl gave {Py.Repr(denied)}, expected {Py.Repr(expected)}");
        var neverCreated = await Refusal(() => sendSqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = $"{name}-absent" }));
        expected = (missing, "The specified queue does not exist.");
        Ensure(neverCreated == expected, $"the lookup of a name never created gave {Py.Repr(neverCreated)}, expected {Py.Repr(expected)}");
    }

    /// <summary>
    /// A role this account may assume, allowed `actions` on the queue alone; returns its ARN.
    /// </summary>
    private static async Task<string> MakeRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix, string[] actions, string queueArn)
    {
        var role = FidelityContext.UniqueName(prefix);
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => RemoveRole(iam, role), "NoSuchEntity"));
        await PutAllow(iam, role, "queue-access", ToJson(actions), queueArn);
        return $"arn:aws:iam::{ctx.Account}:role/{role}";
    }

    private static async Task PutAllow(AmazonIdentityManagementServiceClient iam, string role, string policyName, JsonNode? actions, string resource)
    {
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = policyName, PolicyDocument = Dumps(doc) });
    }

    private static async Task RemoveRole(AmazonIdentityManagementServiceClient iam, string role)
    {
        foreach (var policyName in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policyName });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
    }

    /// <summary>
    /// Credentials of a fresh session on `role_arn`; a new trust policy is retried while it propagates.
    /// </summary>
    private static async Task<AWSCredentials> SessionCreds(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 15)));
        }

        throw Fail("AssumeRole never succeeded");
    }

    /// <summary>
    /// `call()` retried while it answers `code`: a new inline policy takes effect after a delay.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> call, string code)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 45)));
        }

        throw Fail($"still {code} after 10 attempts");
    }

    /// <summary>
    /// `(code, message)` of the error `call()` raises; a success fails with what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, result => $"expected a refusal, the call returned {Py.Repr(result)}");

    /// <summary>
    /// Bodies received (and deleted) from `url` until `want` arrive or 40 s pass.
    /// </summary>
    private static async Task<List<string>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        List<string> bodies = [];
        var deadline = FidelityTime.Monotonic() + 40.0;

        while (bodies.Count < want && FidelityTime.Monotonic() < deadline)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });

            foreach (var m in (resp.Messages ?? []))
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return bodies;
    }
}
