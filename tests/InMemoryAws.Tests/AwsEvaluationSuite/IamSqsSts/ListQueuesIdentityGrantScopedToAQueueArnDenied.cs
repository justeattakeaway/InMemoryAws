// Translated from behavioral/iam__sqs__sts/check_list_queues_identity_grant_scoped_to_a_queue_arn_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.list-queues-identity-grant-scoped-to-a-queue-arn-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListQueuesIdentityGrantScopedToAQueueArnDenied
{
    private const string Check = "list-queues-identity-grant-scoped-to-a-queue-arn-denied";

    private const string GoneQueue = "AWS.SimpleQueueService.NonExistentQueue";
    private const string SessionName = "sim2real-lq-scoped";
    private const string PolicyName = "list-queues-grant";

    /// <summary>
    /// An identity policy allowing sqs:ListQueues on one queue's ARN does not authorize ListQueues, while
    /// the same grant on the regional arn:aws:sqs:&lt;region&gt;:&lt;account&gt;:* resource lists that
    /// queue. Reference:
    /// https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-api-permissions-reference.html
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.list-queues-identity-grant-scoped-to-a-queue-arn-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var adminSqs = ctx.Sqs;
        var account = ctx.Account;
        var region = ctx.Region;

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-lqscope-");
        var queueUrl = (await adminSqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => adminSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), GoneQueue));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-lqscope-role-");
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
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        async Task Grant(string listResource)
        {
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Sid"] = "Attrs", ["Effect"] = "Allow", ["Action"] = "sqs:GetQueueAttributes", ["Resource"] = queueArn },
                    new JsonObject { ["Sid"] = "List", ["Effect"] = "Allow", ["Action"] = "sqs:ListQueues", ["Resource"] = listResource }),
            };
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = PolicyName, PolicyDocument = Dumps(doc) });
        }

        await Grant(queueArn);
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = PolicyName }),
            "NoSuchEntity"));
        var roleSqs = ctx.Client(credentials: await Assume(ctx, $"arn:aws:iam::{account}:role/{roleName}"));

        // Positive control: the same policy's queue-scoped GetQueueAttributes grant is in effect.
        Dictionary<string, string> attrs = ((await RetryOn(
            () => roleSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] }),
            "AccessDenied",
            ctx)).Attributes ?? []);
        Ensure(attrs.GetValueOrDefault("QueueArn") == queueArn, $"QueueArn should be {Py.Repr(queueArn)}, got {Py.Repr(attrs)}");

        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{SessionName}";
        var error = await Refusal(() => roleSqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = queueName }));
        var expected = ("AccessDenied", $"User: {caller} is not authorized to perform: sqs:listqueues on resource: arn:aws:sqs:{region}:{account}: because no identity-based policy allows the sqs:listqueues action");
        Ensure(error == expected, $"ListQueues granted on the queue ARN: expected {Py.Repr(expected)}, got {Py.Repr(error)}");

        // The refusal is not a stale policy: the stored grant still names the queue ARN.
        JsonNode? stored = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = PolicyName })).PolicyDocument);
        var listStmt = stored!["Statement"]!.AsArray().Where(s => Py.Equal(s?["Sid"], "List")).ToList();
        Ensure(listStmt.Count > 0 && Py.Equal(listStmt[0]!["Resource"], queueArn), $"stored ListQueues grant: {Py.Repr(listStmt)}");

        // The legal neighbour: the regional wildcard resource authorizes the identical request.
        await Grant($"arn:aws:sqs:{region}:{account}:*");
        var listed = await RetryOn(() => roleSqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = queueName }), "AccessDenied", ctx);
        var urls = (listed.QueueUrls ?? []);
        Ensure(urls.SequenceEqual([queueUrl]), $"ListQueues on the regional resource should return only {Py.Repr(queueUrl)}, got {Py.Repr(urls)}");
    }

    private static double WaitS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// Call `fn` until it stops raising `code` (IAM propagation), with bounded backoff.
    /// </summary>
    private static async Task<T> RetryOn<T>(Func<Task<T>> fn, string code, FidelityContext ctx, int attempts = 10)
    {
        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 120.0);
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt == attempts - 1 || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail($"call still refused with {code} after {attempts} attempts");
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var outValue = await RetryOn(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = SessionName }),
            "AccessDenied",
            ctx);
        var c = outValue.Credentials;
        return c;
    }

    /// <summary>
    /// `(code, message)` of the error `fn` raises; a success raises naming what came back.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");
}
