// Translated from behavioral/sqs/check_overly_permissive_cross_account_receive_denied.py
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

/// <summary>sqs.overly-permissive-cross-account-receive-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class OverlyPermissiveCrossAccountReceiveDenied
{
    private const string Check = "overly-permissive-cross-account-receive-denied";

    /// <summary>
    /// ReceiveMessage by an IAM principal the queue does not grant is denied with the exact AccessDenied
    /// message and the queue polls to one visible message; AddPermission plus an identity-based allow then
    /// lets the same principal receive and delete it.
    /// </summary>
    [Test]
    [DisplayName("sqs.overly-permissive-cross-account-receive-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var sts = ctx.Sts;
        var ownAccountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-ovp-recv-"),
            Tags = new Dictionary<string, string> { ["sim2real-check"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "cross-account-guarded-body" });
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (userName, accessKeyId, secretAccessKey) = await CreateRestrictedIamUser(ctx);
        var restrictedSqs = ctx.Client(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
        await WaitForCredentialsActive(ctx, accessKeyId, secretAccessKey);

        // baseline: with no queue policy at all, an IAM principal whose own identity policy
        // grants no SQS permissions is denied (no AddPermission grant => no access)
        var err = await ClientError(() => restrictedSqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 1 }));
        Ensure(err.ErrorCode == "AccessDenied", $"expected AccessDenied for an ungranted principal, got {Py.Repr(err)}");
        var userArn = $"arn:aws:iam::{ownAccountId}:user/{userName}";
        Ensure(err.Message == DeniedMessage(userArn, "sqs:receivemessage", queueArn), $"got {Py.Repr(err)}");

        // effect absent: the message is still on the queue, untouched by the denied attempt
        await PollQueueCounters(ctx, sqs, url, new Dictionary<string, string?> { ["ApproximateNumberOfMessages"] = "1" });

        // positive control: granting the caller's own account ReceiveMessage+DeleteMessage
        // via AddPermission (queue resource policy) together with an IAM identity-based
        // allow (either policy type is sufficient for same-account access per AWS docs)
        // lets the same IAM user receive and delete it. AddPermission normally grants another
        // account; with a single account the grant names our own.
        var allowLabel = FidelityContext.UniqueName("AllowRecvLabel");
        ctx.OnCleanup(() => Ignore(
            () => sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = allowLabel }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "NoSuchEntity",
            "QueueDoesNotExist"));
        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url,
            Label = allowLabel,
            AWSAccountIds = [ownAccountId],
            Actions = ["ReceiveMessage", "DeleteMessage"],
        });
        await GrantIdentityPolicy(ctx, userName, new JsonArray("sqs:ReceiveMessage", "sqs:DeleteMessage"), queueArn);

        var message = await PollReceiveUntilAllowed(restrictedSqs, url, timeoutS: 120, intervalS: 3);
        Ensure(message.Body == "cross-account-guarded-body", $"expected the originally-sent body once granted, got {Py.Repr(message.Body)}");
        await restrictedSqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = message.ReceiptHandle });
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// Poll GetQueueAttributes until every named counter equals its expected string value. The
    /// ApproximateNumberOf* counters may lag up to a minute after producers stop (SQS GetQueueAttributes
    /// docs), so a single read is not a verdict.
    /// </summary>
    private static async Task<Dictionary<string, string>> PollQueueCounters(FidelityContext ctx, AmazonSQSClient sqs, string queueUrl, Dictionary<string, string?> expected, double capS = 90.0)
    {
        var budgetS = BudgetS(ctx, capS);
        var start = FidelityTime.Monotonic();
        var stop = start + Math.Min(capS, budgetS);

        while (true)
        {
            var attrs = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = queueUrl,
                AttributeNames = expected.Keys.ToList(),
            })).Attributes ?? []);
            var observed = expected.Keys.ToDictionary(name => name, name => attrs.GetValueOrDefault(name));

            if (Py.Equal(observed, expected))
            {
                return attrs;
            }

            if (FidelityTime.Monotonic() >= stop)
            {
                if (budgetS < capS)
                {
                    throw Fail(
                        $"the check's time budget ran out after {FidelityTime.Monotonic() - start:F1}s, before the {capS}s counter wait ended (last observed {Py.Repr(observed)}); not graded");
                }

                throw Fail($"queue counters never reached {Py.Repr(expected)}; last observed {Py.Repr(observed)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// The exact AccessDenied message real SQS returns for a principal with no identity grant.
    /// </summary>
    private static string DeniedMessage(string userArn, string action, string queueArn)
    {
        return $"User: {userArn} is not authorized to perform: {action} on resource: {queueArn} because no identity-based policy allows the {action} action";
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError(Func<Task<ReceiveMessageResponse>> fn)
    {
        ReceiveMessageResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be denied, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task<(string, string, string)> CreateRestrictedIamUser(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-sqs-restricted-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real-check", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));
        return (userName, accessKeyId, key.SecretAccessKey);
    }

    private static async Task GrantIdentityPolicy(FidelityContext ctx, string userName, JsonNode? action, string resourceArn)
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
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action?.DeepClone(), ["Resource"] = resourceArn }),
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

    private static async Task<Message> PollReceiveUntilAllowed(AmazonSQSClient restrictedSqs, string url, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                var resp = await restrictedSqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 2 });
                var msgs = (resp.Messages ?? []);

                if (msgs.Count > 0)
                {
                    return msgs[0];
                }
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"ReceiveMessage never became allowed after grant; last code={lastCode}");
    }
}
