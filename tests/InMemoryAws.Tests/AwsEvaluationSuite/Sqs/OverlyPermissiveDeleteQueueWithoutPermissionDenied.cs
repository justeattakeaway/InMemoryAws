// Translated from behavioral/sqs/check_overly_permissive_delete_queue_without_permission_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.overly-permissive-delete-queue-without-permission-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class OverlyPermissiveDeleteQueueWithoutPermissionDenied
{
    /// <summary>
    /// DeleteQueue by an IAM principal with no identity-based permissions is denied with the exact
    /// AccessDenied message and leaves the queue intact; granting that principal sqs:DeleteQueue on the
    /// queue ARN lets the identical call succeed and the queue disappears.
    /// </summary>
    [Test]
    [DisplayName("sqs.overly-permissive-delete-queue-without-permission-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-behav-ovp-del-") })).QueueUrl;
        ctx.OnCleanup(() => Ignore(
            () => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "NoSuchEntity",
            "QueueDoesNotExist"));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (userName, accessKeyId, secretAccessKey) = await CreateRestrictedIamUser(ctx);
        var restrictedSqs = ctx.Client(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
        await WaitForCredentialsActive(ctx, accessKeyId, secretAccessKey);

        // baseline: with no grant at all, an IAM principal whose own identity policy grants
        // no SQS permissions is denied (same-account membership alone is not access)
        var err = await ExpectDenied(() => restrictedSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        Ensure(err.ErrorCode == "AccessDenied", $"expected AccessDenied denying an unpermissioned DeleteQueue, got {Py.Repr(err)}");
        var userArn = $"arn:aws:iam::{ctx.Account}:user/{userName}";
        Ensure(err.Message == DeniedMessage(userArn, "sqs:deletequeue", queueArn), $"got {Py.Repr(err)}");

        // effect absent: the queue still exists, with the same ARN, after the denied attempt
        var attrs = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? []);
        Ensure(
            attrs.GetValueOrDefault("QueueArn") == queueArn,
            $"the denied DeleteQueue must leave the queue exactly as it was (ARN {Py.Repr(queueArn)}), got {Py.Repr(attrs)}");

        // restore: granting that exact principal an identity-based sqs:DeleteQueue allow on
        // this queue's ARN -- the one thing that changes -- is what flips the identical call
        await GrantIdentityPolicy(ctx, userName, "sqs:DeleteQueue", queueArn);
        await PollDeleteUntilAllowed(restrictedSqs, url, timeoutS: 120, intervalS: 3);

        // terminal read: independent of the delete call, at the destination, until the
        // specific not-found code appears
        await PollUntil(() => QueueGone(sqs, url), timeoutS: 30, intervalS: 2);
    }

    /// <summary>
    /// The exact AccessDenied message real SQS returns for a principal with no identity grant.
    /// </summary>
    private static string DeniedMessage(string userArn, string action, string queueArn)
    {
        return $"User: {userArn} is not authorized to perform: {action} on resource: {queueArn} because no identity-based policy allows the {action} action";
    }

    /// <summary>
    /// True once GetQueueAttributes answers the not-found code; False while the queue still reads (a
    /// delete's propagation is not yet visible). Any other refusal raises.
    /// </summary>
    private static async Task<bool> QueueGone(AmazonSQSClient sqs, string url)
    {
        try
        {
            await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] });
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;

            if (code == "AWS.SimpleQueueService.NonExistentQueue")
            {
                return true;
            }

            throw new FidelityAssertionException($"unexpected refusal while polling for deletion: {Py.Repr(code)}", exc);
        }

        return false;
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises.
    /// </summary>
    private static async Task<AmazonServiceException> ExpectDenied(Func<Task<DeleteQueueResponse>> fn)
    {
        DeleteQueueResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected this DeleteQueue to be denied, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task<(string, string, string)> CreateRestrictedIamUser(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-sqs-restricted-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));
        return (userName, accessKeyId, key.SecretAccessKey);
    }

    private static async Task GrantIdentityPolicy(FidelityContext ctx, string userName, string action, string resourceArn)
    {
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-sqs-allow-");
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = resourceArn }),
            }),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "NoSuchEntity",
            "QueueDoesNotExist"));
    }

    private static async Task WaitForCredentialsActive(FidelityContext ctx, string accessKeyId, string secretAccessKey, double timeoutS = 60.0, double intervalS = 3.0)
    {
        var stsClient = ctx.StsClient(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"IAM access key never became usable: {lastExc?.Message}");
    }

    private static async Task PollDeleteUntilAllowed(AmazonSQSClient restrictedSqs, string url, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await restrictedSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url });
                return;
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"DeleteQueue never became allowed after grant; last code={lastCode}");
    }

    private static async Task PollUntil(Func<Task<bool>> predicate, double timeoutS = 60.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            if (await predicate())
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s");
    }
}
